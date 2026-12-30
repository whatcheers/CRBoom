using System;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace CedarRally
{
    /// <summary>
    /// The giant CamBot's body. The clips move his top half; his legs are walked here, one planted foot locked in the world.
    /// Also carries a kinematic box for each main part, which is what things hit.
    /// </summary>
    public sealed class CamBotRig : MonoBehaviour
    {
        public const float Scale = 31.5f, Height = 87f, StepLength = 18.6f, StepSeconds = 3f, HoldSeconds = 1.5f;
        public const float SmashReach = 30f, SmashRadius = 14f, SmashSlow = 3f;   // m, m, times slower than the clip
        const float TurnPerStep = 20f, TurnInPlace = 45f, FaceTarget = 8f;        // degrees
        const float Arrive = 1f;                                                  // m; a last step goes this far past
        const float StompLift = 15f;                                              // m, when the story has him step on something
        const float LiftHeight = 5f;                                              // m the moving foot comes up
        const float Surge = .7f, Settle = .8f, AlertSeconds = 1f;                 // body speed swing between air and plant; m; s
        const float StrikeHeight = 12f, HandSpread = 4f, Crouch = 10f, MaxLean = 55f;   // m, m, m, degrees
        const float SwingSeconds = 1.2f, RestSeconds = .5f, RiseSeconds = 1.5f;   // of a smash: the blow, the pause on it, getting up
        const float HaulLean = 45f, HaulTwist = 70f, HaulRate = 2f;               // degrees, degrees, how fast an arm is taken up or given back per s
        const float TwistRate = 120f;                                             // degrees/s
        const float Stretch = .995f, MaxDrop = 9f;                                // of a straight leg; m the hips may come down
        const float WalkPlant = .27f;                                             // s into Walk where both feet are down
        const float KneelSeconds = 1.6f, GetUpSeconds = 3f, Hurry = 2.5f;       // down, up again; how much faster he ends a step to go down
        const float KneeHeight = 3f, KneelLean = 14f, KneelNod = 24f, BackFootAside = .6f;   // m off the ground; degrees; of the usual
        const float ShakeTurn = 13f, Shakes = 3.5f;                               // degrees his body swings each way as he gets up; how many times
        const float KneeBack = 35f;                                               // degrees the kneeling thigh leans back, clear of the front foot
        const float LookRate = 140f;                                              // degrees/s
        const float BlendRate = 2.5f, StepUp = 4f, RubbleLift = 1.5f;

        public AnimationClip idle, walk, alert, smash;                            // set by CamBotBuild

        public struct Limb { public string name; public Rigidbody body; public BoxCollider box; public Vector3 velocity; }

        public event Action<Vector3, float> Footfall;
        public event Action<Vector3, float> Struck;                               // where a smash lands, and its radius
        public event Action Woke, WindUp;                                         // he looks up; a smash starts
        public event Action<Vector3> Lifted;                                      // where a foot leaves the ground
        public IReadOnlyList<Limb> Limbs => limbs;
        /// <summary>How fast he walks, 1 when he is well.</summary>
        public float Pace { get; set; } = 1;
        /// <summary>On his way down to one knee, on it, or getting up.</summary>
        public bool Kneeling => mode == Mode.Kneeling || kneelWanted;
        /// <summary>On one knee, and not yet getting up.</summary>
        public bool Down => mode == Mode.Kneeling && kneelTime >= KneelSeconds && kneelTime < KneelSeconds + kneelFor;
        public float DownLeft => Down ? KneelSeconds + kneelFor - kneelTime : 0;
        /// <summary>What his eye is turned to, or null for straight ahead. A camera's head goes all the way round.</summary>
        public Vector3? Watch { get; set; }
        /// <summary>His knee meets the ground there.</summary>
        public event Action<Vector3> Knelt;
        /// <summary>He stops where he is once his foot is down, to use his eye, and walks on when this is let go.</summary>
        public bool Hold { get; set; }
        public bool Planted => Hold && mode == Mode.Rest;
        /// <summary>A smash, a walk or the turn before a smash is under way.</summary>
        public bool Busy => hasTarget || smashWanted || mode == Mode.Smashing;
        public Vector3 Position => transform.position;
        public Vector3 Velocity { get; private set; }
        public float FootSlide { get; private set; }

        enum Mode { Rest, Alerting, Stepping, Smashing, Kneeling }
        static readonly string[] Parts = { "hips", "torso", "head", "antenna", "panel",
            "thigh_L", "shin_L", "foot_L", "thigh_R", "shin_R", "foot_R",
            "upperarm_L", "forearm_L", "hand_L", "upperarm_R", "forearm_R", "hand_R" };
        static readonly string[] Grounds = { "Ground", "Sidewalks", "Roads", "Parking lots", "Plazas", "Grass", "Kerbs",
            "Scrub", "Railway", "Riverbed", "Far terrain", "Bridge decks", "Tower pad" };
        static readonly RaycastHit[] hits = new RaycastHit[128];

        struct Leg
        {
            public Transform thigh, shin, foot;
            public Quaternion thighBind, shinBind, footBind, footFlat;
            public float side, knee, yaw;
            public Vector3 at;                                                    // on the ground under the ankle
        }

        readonly Leg[] legs = new Leg[2];
        Limb[] limbs = new Limb[0];
        Transform[] parts;                                                        // the mesh each limb follows
        Vector3[] centres, was;
        GameObject limbRoot;
        struct Arm { public Transform upper, fore, hand; public Vector3 palm; public float side; }

        readonly Arm[] arms = new Arm[2];
        int haulArm;
        Vector3 haulTo, haulFace;
        float haulTwist;
        float haulWeight, haulWeightGoal, haulStoop, haulStoopGoal;               // of the one arm he picks things up with
        Transform[] upperBody;                                                    // his arms, body and head
        Quaternion[] upperBind;
        readonly bool[] armGone = new bool[2];
        bool kneelWanted;
        float kneelTime, kneelFor;
        int kneeLeg;
        Vector3 headAhead;                                                        // the way his eye looks, in the head's own frame
        Quaternion looking = Quaternion.identity;
        Transform root, hips, torso, head;
        Vector3 rootBindAt, hipsBind, footCentre;
        Quaternion rootBind;
        float halfWidth, ankle, footRadius;

        PlayableGraph graph;
        AnimationMixerPlayable mixer;
        AnimationClipPlayable[] plays;
        readonly float[] weights = new float[4];
        float walkHalf, walkTime, idleTime, alertTime, smashTime, strikeAt;
        int firstSwing;

        Mode mode;
        bool hasTarget, smashWanted, setOff, struck, strikeDue, landed, starting, closing;
        Vector3 target, smashAt, from, to, bodyFrom, bodyTo;
        float heading, headingFrom, headingTo, yawFrom, clock;                    // clock: seconds into the step, hold included
        int swing;

        void Awake()
        {
            var animator = GetComponentInChildren<Animator>();
            var all = animator.GetComponentsInChildren<Transform>();
            Transform Find(string n) => all.FirstOrDefault(t => t.name == n);
            hips = Find("hips");
            root = Find("root");

            // Turn him to face +Z and stand him on the origin, going by where his eye and feet are
            var pivot = animator.transform.parent;
            Vector3 look = Local((Find("eye") ?? Find("CamBot_eye")).position) - Local(hips.position);
            pivot.localRotation = Quaternion.Euler(0, -Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, 0) * pivot.localRotation;
            float sole = float.MaxValue;
            Bounds feet = default;
            for (int i = 0; i < 2; i++)
            {
                string s = i == 0 ? "_L" : "_R";
                legs[i].thigh = Find("thigh" + s);
                legs[i].shin = Find("shin" + s);
                legs[i].foot = Find("foot" + s);
                feet = Find("CamBot_foot" + s).GetComponent<Renderer>().bounds;
                sole = Mathf.Min(sole, feet.min.y);
            }
            Vector3 middle = (legs[0].foot.position + legs[1].foot.position) / 2;
            middle.y = sole;
            pivot.position += transform.position - middle;

            for (int i = 0; i < 2; i++)
            {
                ref var leg = ref legs[i];
                Vector3 hip = Local(leg.thigh.position), knee = Local(leg.shin.position), foot = Local(leg.foot.position);
                leg.side = Mathf.Sign(foot.x);
                leg.knee = Vector3.ProjectOnPlane(knee - hip, (foot - hip).normalized).z < -.05f ? -1 : 1;
                leg.thighBind = leg.thigh.localRotation;
                leg.shinBind = leg.shin.localRotation;
                leg.footBind = leg.foot.localRotation;
                leg.footFlat = Quaternion.Inverse(transform.rotation) * leg.foot.rotation;
                halfWidth += Mathf.Abs(foot.x) / 2;
                ankle += foot.y / 2;
            }
            torso = Find("torso");
            for (int i = 0; i < 2; i++)
            {
                string s = i == 0 ? "_L" : "_R";
                var arm = new Arm { upper = Find("upperarm" + s), fore = Find("forearm" + s), hand = Find("hand" + s) };
                var mesh = Find("CamBot_hand" + s).GetComponent<MeshFilter>();
                arm.palm = arm.hand.InverseTransformPoint(mesh.transform.TransformPoint(mesh.sharedMesh.bounds.center));
                arm.side = Mathf.Sign(Local(arm.hand.position).x);
                arms[i] = arm;
            }
            head = Find("head");
            headAhead = Quaternion.Inverse(head.rotation) * transform.forward;
            upperBody = new[] { torso, head, arms[0].upper, arms[0].fore, arms[0].hand, arms[1].upper, arms[1].fore, arms[1].hand };
            upperBind = upperBody.Select(t => t.localRotation).ToArray();
            // Sole plan from one foot mesh: how big, and how far ahead of the ankle its middle is
            var last = Find("CamBot_foot_R").GetComponent<MeshFilter>();
            var box = last.sharedMesh.bounds;
            Vector3 centre = Local(last.transform.TransformPoint(box.center)) - Local(legs[1].foot.position);
            footCentre = new Vector3(0, 0, centre.z);
            footRadius = (feet.extents.x + feet.extents.z) / 2;
            hipsBind = Local(hips.position);
            if (root) { rootBindAt = root.localPosition; rootBind = root.localRotation; }

            if (!smash) { Debug.LogWarning("CamBot: the prefab has no Smash clip, run CamBotBuild.Build"); smash = idle; }
            BuildGraph(animator);
            BuildLimbs(Find);
            Place(transform.position, transform.eulerAngles.y);
        }

        void BuildGraph(Animator animator)
        {
            animator.applyRootMotion = false;
            graph = PlayableGraph.Create("CamBot");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var clips = new[] { idle, walk, alert, smash };
            mixer = AnimationMixerPlayable.Create(graph, clips.Length);
            plays = new AnimationClipPlayable[clips.Length];
            for (int i = 0; i < clips.Length; i++)
            {
                plays[i] = AnimationClipPlayable.Create(graph, clips[i]);
                plays[i].SetApplyFootIK(false);
                graph.Connect(plays[i], 0, mixer, i);
            }
            AnimationPlayableOutput.Create(graph, "pose", animator).SetSourcePlayable(mixer);

            void Sample(int clip, float time)
            {
                for (int i = 0; i < 4; i++) mixer.SetInputWeight(i, i == clip ? 1 : 0);
                plays[clip].SetTime(time);
                graph.Evaluate(0);
            }
            // Which foot the first half of Walk lifts
            walkHalf = walk.length / 2;
            Sample(1, (WalkPlant + walkHalf / 2) % walk.length);
            firstSwing = legs[0].foot.position.y > legs[1].foot.position.y ? 0 : 1;
            // A smash lands when the hands are lowest
            float lowest = float.MaxValue;
            for (int i = 0; i <= 40; i++)
            {
                float time = smash.length * i / 40;
                Sample(3, time);
                float height = Mathf.Min(arms[0].hand.position.y, arms[1].hand.position.y);
                if (height < lowest - .01f) { lowest = height; strikeAt = time; }
            }
        }

        void BuildLimbs(Func<string, Transform> find)
        {
            limbRoot = new GameObject("CamBot limbs");
            var made = new List<Limb>();
            var follow = new List<Transform>();
            var middles = new List<Vector3>();
            foreach (var name in Parts)
            {
                var part = find("CamBot_" + name);
                if (!part || !part.TryGetComponent(out MeshFilter filter)) { Debug.LogWarning("CamBot: no part " + name); continue; }
                var go = new GameObject("CamBot limb " + name);
                go.transform.SetParent(limbRoot.transform, false);
                go.transform.SetPositionAndRotation(part.position, part.rotation);
                var body = go.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                var box = go.AddComponent<BoxCollider>();
                var bounds = filter.sharedMesh.bounds;
                Vector3 s = part.lossyScale;
                box.center = Quaternion.Inverse(part.rotation) * (part.TransformPoint(bounds.center) - part.position);
                box.size = Vector3.Scale(bounds.size, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));
                made.Add(new Limb { name = name, body = body, box = box });
                follow.Add(part);
                middles.Add(bounds.center);
            }
            limbs = made.ToArray();
            parts = follow.ToArray();
            centres = middles.ToArray();
            was = new Vector3[limbs.Length];
        }

        void OnDestroy()
        {
            if (graph.IsValid()) graph.Destroy();
            if (limbRoot) Destroy(limbRoot);
        }

        public void Place(Vector3 ground, float yaw)
        {
            heading = headingFrom = headingTo = yaw;
            var turn = Quaternion.Euler(0, yaw, 0);
            for (int i = 0; i < 2; i++)
            {
                legs[i].at = OnGround(ground + turn * new Vector3(legs[i].side * halfWidth, 0, 0), ground.y);
                legs[i].yaw = yaw;
            }
            mode = Mode.Rest;
            kneelTime = 0;
            hasTarget = smashWanted = Hold = setOff = kneelWanted = strikeDue = false;
            haulWeight = haulWeightGoal = haulStoop = haulStoopGoal = haulTwist = 0;
            swing = 0;
            from = to = legs[0].at;
            bodyFrom = bodyTo = new Vector3(ground.x, 0, ground.z);
            clock = alertTime = smashTime = sunk = 0;
            lift = LiftHeight;
            walkTime = WalkPlant;
            for (int i = 0; i < 4; i++) weights[i] = i == 0 ? 1 : 0;
            FootSlide = 0;
            Pose(0);
            Velocity = Vector3.zero;
            for (int i = 0; i < limbs.Length; i++)
            {
                var body = limbs[i].body;
                if (!body) continue;
                body.transform.SetPositionAndRotation(parts[i].position, parts[i].rotation);
                body.position = parts[i].position;
                body.rotation = parts[i].rotation;
                was[i] = parts[i].TransformPoint(centres[i]);
                limbs[i].velocity = Vector3.zero;
            }
        }

        public void WalkTo(Vector3 point)
        {
            target = point;
            hasTarget = true;
            if (setOff) return;
            setOff = true;                                                        // he looks up before his first step
            alertTime = 0;
            if (mode == Mode.Rest) mode = Mode.Alerting;
            Woke?.Invoke();
        }

        float sunk, lift = LiftHeight;
        /// <summary>Metres he is under the ground, all of him: the story has him rise. 0 is as usual.</summary>
        public float Sunk
        {
            get => sunk;
            set { transform.position += Vector3.down * (value - sunk); sunk = value; }
        }

        /// <summary>From standing: one foot goes up high and comes down with its middle here. side is 1 for the right one. False if he is on the move.</summary>
        public bool Stomp(float side, Vector3 onto)
        {
            if (mode != Mode.Rest || kneelWanted) return false;
            hasTarget = smashWanted = false;
            swing = Mathf.Sign(legs[0].side) == Mathf.Sign(side) ? 0 : 1;
            headingFrom = headingTo = heading;
            from = legs[swing].at;
            yawFrom = legs[swing].yaw;
            to = OnGround(onto - Quaternion.Euler(0, heading, 0) * footCentre, legs[1 - swing].at.y);
            bodyFrom = Flat((legs[0].at + legs[1].at) / 2);
            bodyTo = Flat((legs[1 - swing].at + to) / 2);
            starting = closing = landed = false;
            lift = StompLift;
            clock = 0;
            mode = Mode.Stepping;
            Lifted?.Invoke(from);
            return true;
        }

        public void Stand()
        {
            hasTarget = smashWanted = false;
            if (mode == Mode.Alerting) mode = Mode.Rest;
        }

        /// <summary>Turns to it and brings his hands down there. False while he is at one already.</summary>
        public bool Smash(Vector3 at)
        {
            if (smashWanted || mode == Mode.Smashing) return false;
            smashAt = at;
            smashWanted = true;
            hasTarget = false;
            if (mode == Mode.Alerting) mode = Mode.Rest;
            return true;
        }

        /// <summary>Down on one knee as soon as the step he is on is over, for this long. He takes up what he was doing afterwards.</summary>
        public void Kneel(float seconds, int leg)
        {
            if (Kneeling) return;
            kneelFor = seconds;
            kneeLeg = leg;
            kneelWanted = true;
            if (mode == Mode.Alerting) mode = Mode.Rest;
        }

        /// <summary>Gets up now, if he is down.</summary>
        public void GetUp()
        {
            if (Down) kneelFor = kneelTime - KneelSeconds;
        }

        /// <summary>The mesh a limb follows, or null once it is gone.</summary>
        public Transform Part(string name)
        {
            for (int i = 0; i < limbs.Length; i++) if (limbs[i].name == name && limbs[i].body) return parts[i];
            return null;
        }

        /// <summary>The limb no longer hits anything or can be hit. Its mesh is left to the caller.</summary>
        public void Detach(string name)
        {
            for (int i = 0; i < limbs.Length; i++)
            {
                if (limbs[i].name != name || !limbs[i].body) continue;
                Destroy(limbs[i].body.gameObject);
                limbs[i].body = null;
                limbs[i].box = null;
                limbs[i].velocity = Vector3.zero;
            }
        }

        /// <summary>One arm fewer: 0 is the left, 1 the right.</summary>
        public void LoseArm(int side)
        {
            armGone[side] = true;
            if (Arms == 0) smashWanted = false;
        }
        public int Arms => (armGone[0] ? 0 : 1) + (armGone[1] ? 0 : 1);
        public bool HasArm(int side) => !armGone[side];
        /// <summary>Which side of him an arm is on: -1 or 1 along his right.</summary>
        public float ArmSide(int arm) => arms[arm].side;
        public Vector3 Palm(int arm) => Palm(arms[arm]);
        public Vector3 Shoulder(int arm) => arms[arm].upper.position;
        /// <summary>Takes one hand towards a point, stooping as far as said (0 to 1) and turning his body to face.
        /// Call it every frame it should move.</summary>
        public void Haul(int arm, Vector3 goal, float stoop, Vector3 face)
        {
            haulArm = arm;
            haulTo = goal;
            haulFace = face;
            haulWeightGoal = 1;
            haulStoopGoal = stoop;
        }
        /// <summary>The arm goes back to what the clips do with it.</summary>
        public void LetGo() => haulWeightGoal = haulStoopGoal = 0;
        public Vector3 Bone(int leg) => legs[leg].shin.position;

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            Vector3 before = transform.position;
            Advance(dt);
            haulWeight = Mathf.MoveTowards(haulWeight, haulWeightGoal, HaulRate * dt);
            haulStoop = Mathf.MoveTowards(haulStoop, haulStoopGoal, HaulRate * .5f * dt);
            Pose(dt);
            if (sunk != 0) transform.position += Vector3.down * sunk;            // Pose has just put him back on the ground
            if (strikeDue)                                                        // after posing, so it is where the hands are
            {
                strikeDue = false;
                Vector3 at = armGone[0] ? Palm(arms[1]) : armGone[1] ? Palm(arms[0]) : (Palm(arms[0]) + Palm(arms[1])) / 2;
                if (Arms > 0) Struck?.Invoke(at, Arms == 2 ? SmashRadius : SmashRadius * .75f);
            }
            Velocity = (transform.position - before) / dt;
            for (int i = 0; i < limbs.Length; i++)
            {
                if (!limbs[i].body) continue;
                Vector3 now = parts[i].TransformPoint(centres[i]);
                limbs[i].velocity = (now - was[i]) / dt;
                was[i] = now;
            }
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.CamBotRig);
#endif
            for (int i = 0; i < limbs.Length; i++)
            {
                if (!limbs[i].body) continue;
                limbs[i].body.MovePosition(parts[i].position);
                limbs[i].body.MoveRotation(parts[i].rotation);
            }
        }

        // Spends the frame's time, carrying what is left over from one step into the next, so frame rate changes nothing
        void Advance(float left)
        {
            for (int guard = 0; left > 0 && guard < 16; guard++)
            {
                if (mode == Mode.Rest)
                {
                    Plan();
                    if (mode == Mode.Rest) break;
                }
                else if (mode == Mode.Alerting)
                {
                    float use = Mathf.Min(left, AlertSeconds - alertTime);
                    alertTime += use;
                    left -= use;
                    if (alertTime >= AlertSeconds - 1e-4f) mode = Mode.Rest;
                }
                else if (mode == Mode.Stepping)
                {
                    const float length = StepSeconds + HoldSeconds;
                    float rate = kneelWanted ? Hurry : Mathf.Max(.1f, Pace);
                    float use = Mathf.Min(left * rate, length - clock);
                    clock += use;
                    left -= use / rate;
                    if (!landed && clock >= StepSeconds - 1e-4f)
                    {
                        landed = true;
                        Footfall?.Invoke(to + Quaternion.Euler(0, headingTo, 0) * footCentre, footRadius);
                    }
                    if (clock < length - 1e-4f) continue;
                    legs[swing].at = to;
                    lift = LiftHeight;
                    legs[swing].yaw = heading = headingTo;
                    swing = 1 - swing;
                    mode = Mode.Rest;
                }
                else if (mode == Mode.Kneeling)
                {
                    bool above = kneelTime < KneelSeconds;
                    float use = Mathf.Min(left, KneelSeconds + kneelFor + GetUpSeconds - kneelTime);
                    kneelTime += use;
                    left -= use;
                    if (above && kneelTime >= KneelSeconds) Knelt?.Invoke(Flat(legs[kneeLeg].shin.position) + Vector3.up * legs[1 - kneeLeg].at.y);
                    if (kneelTime >= KneelSeconds + kneelFor + GetUpSeconds - 1e-4f) mode = Mode.Rest;
                }
                else
                {
                    float use = Mathf.Min(left, SmashLength - smashTime);
                    smashTime += use;
                    left -= use;
                    if (!struck && smashTime >= StrikeTime) struck = strikeDue = true;
                    if (smashTime >= SmashLength - 1e-4f) mode = Mode.Rest;
                }
            }
        }

        float StrikeTime => Mathf.Max(strikeAt * SmashSlow, SwingSeconds + .4f);
        float SmashLength => Mathf.Max(smash.length * SmashSlow, StrikeTime + RestSeconds + RiseSeconds);

        // Decides what comes next: a step, a smash, his knee, or nothing
        void Plan()
        {
            int stance = 1 - swing;
            Vector3 along = Quaternion.Euler(0, heading, 0) * Vector3.forward;
            float apart = Vector3.Dot(legs[0].at - legs[1].at, along);
            bool together = Mathf.Abs(apart) < .5f;
            float turn = 0, length = 0;
            bool wasStanding = together;

            if (kneelWanted)
            {
                kneelWanted = false;
                kneelTime = 0;
                if (!together) kneeLeg = apart > 0 ? 1 : 0;                       // the one behind goes down
                mode = Mode.Kneeling;
                return;
            }

            if (Hold) return;
            if (smashWanted)
            {
                float error = Bearing(smashAt, Position);
                if (together && Mathf.Abs(error) <= FaceTarget)
                {
                    smashWanted = false;
                    struck = false;
                    smashTime = 0;
                    mode = Mode.Smashing;
                    WindUp?.Invoke();
                    return;
                }
                turn = Mathf.Clamp(error, -TurnPerStep, TurnPerStep);
            }
            else if (hasTarget)
            {
                // Where he would stand if this foot came down beside the other
                Vector3 beside = legs[stance].at + Quaternion.Euler(0, heading, 0) * new Vector3(legs[swing].side * halfWidth, 0, 0);
                float distance = Vector3.ProjectOnPlane(target - beside, Vector3.up).magnitude;
                if (distance < Arrive) hasTarget = false;
                else
                {
                    float error = Bearing(target, beside);
                    turn = Mathf.Clamp(error, -TurnPerStep, TurnPerStep);
                    if (Mathf.Abs(error - turn) <= TurnInPlace)
                    {
                        length = distance <= StepLength + Arrive ? distance + Arrive : StepLength;
                        if (distance <= StepLength + Arrive) hasTarget = false;          // there: a new point now keeps him striding
                    }
                }
                if (!hasTarget && together && length <= 0) return;
            }
            else if (together) return;

            // A foot that is already ahead stays put and the other one comes up
            if (!together && Mathf.Sign(apart) == (swing == 0 ? 1 : -1)) { swing = stance; stance = 1 - swing; }
            headingFrom = heading;
            headingTo = heading + turn;
            from = legs[swing].at;
            yawFrom = legs[swing].yaw;
            Vector3 spot = legs[stance].at + Quaternion.Euler(0, headingTo, 0) * new Vector3(legs[swing].side * halfWidth * 2, 0, length);
            to = OnGround(spot, legs[stance].at.y);
            bodyFrom = Flat((legs[0].at + legs[1].at) / 2);
            bodyTo = Flat((legs[stance].at + to) / 2);
            starting = wasStanding && length > 0;
            closing = !wasStanding && length <= 0;
            clock = 0;
            landed = false;
            mode = Mode.Stepping;
            Lifted?.Invoke(from);
        }

        float Bearing(Vector3 point, Vector3 at)
        {
            Vector3 way = point - at;
            return way.x * way.x + way.z * way.z < .01f ? 0 : Mathf.DeltaAngle(heading, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg);
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        /// <summary>Streets, lawns and what lies under a building: all that stops his laser.</summary>
        internal static bool IsGround(Collider c) => c.name == "Pad" || c.name == "Debris floor" || !c.attachedRigidbody && Grounds.Any(n => c.name.StartsWith(n, StringComparison.Ordinal));

        // Streets and lawns only, plus a little for any rubble lying there
        static Vector3 OnGround(Vector3 at, float near)
        {
            int count = Physics.RaycastNonAlloc(new Vector3(at.x, near + StepUp, at.z), Vector3.down, hits, 40, Player.World, QueryTriggerInteraction.Ignore);
            float ground = float.MinValue, rubble = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                var c = hits[i].collider;
                float y = hits[i].point.y;
                var piece = c.GetComponentInParent<Piece>();
                var body = hits[i].rigidbody;
                if (piece ? piece.IsBroken : body && !body.isKinematic && !c.GetComponentInParent<RallyCar>()) rubble = Mathf.Max(rubble, y);
                else if (!piece && !body && Grounds.Any(n => c.name.StartsWith(n, StringComparison.Ordinal))) ground = Mathf.Max(ground, y);
            }
            if (ground == float.MinValue) ground = near;
            at.y = ground + Mathf.Clamp(rubble - ground, 0, RubbleLift);
            return at;
        }

        void Pose(float dt)
        {
            bool stepping = mode == Mode.Stepping;
            float air = stepping ? Mathf.Clamp01(clock / StepSeconds) : 1, u = Mathf.SmoothStep(0, 1, air);
            float held = stepping ? Mathf.Clamp01((clock - StepSeconds) / HoldSeconds) : 0;

            Vector3 moving = legs[swing].at;
            float movingYaw = legs[swing].yaw;
            if (stepping)
            {
                moving = Vector3.Lerp(from, to, u) + Vector3.up * (lift * Mathf.Sin(Mathf.PI * air));
                movingYaw = Mathf.LerpAngle(yawFrom, headingTo, u);
                heading = Mathf.LerpAngle(headingFrom, headingTo, u);
            }
            Vector3 body = stepping ? Vector3.Lerp(bodyFrom, bodyTo, Travel(clock / (StepSeconds + HoldSeconds))) : Flat((legs[0].at + legs[1].at) / 2);
            body.y = (legs[1 - swing].at.y + (stepping ? Mathf.Lerp(from.y, to.y, u) : legs[swing].at.y)) / 2;
            transform.SetPositionAndRotation(body, Quaternion.Euler(0, heading, 0));

            Animate(dt);
            if (root) { root.localPosition = rootBindAt; root.localRotation = rootBind; }
            Vector3 sway = (Local(hips.position) - hipsBind) * (1 - weights[1]);
            hips.position = transform.position + transform.rotation * (hipsBind + sway);
            foreach (var leg in legs)
            {
                leg.thigh.localRotation = leg.thighBind;
                leg.shin.localRotation = leg.shinBind;
                leg.foot.localRotation = leg.footBind;
            }

            // The legs are nearly straight, so the hips come down until both can reach
            float drop = 0;
            for (int i = 0; i < 2; i++)
            {
                Vector3 goal = (stepping && i == swing ? moving : legs[i].at) + Vector3.up * ankle, hip = legs[i].thigh.position;
                float reach = (Vector3.Distance(hip, legs[i].shin.position) + Vector3.Distance(legs[i].shin.position, legs[i].foot.position)) * Stretch;
                float out2 = Flat(goal - hip).sqrMagnitude;
                drop = Mathf.Max(drop, hip.y - goal.y - Mathf.Sqrt(Mathf.Max(0, reach * reach - out2)));
            }
            // A smash bends his knees: easing down with the blow, staying a moment, then up again
            float blow = 0, crouch = 0;
            if (mode == Mode.Smashing)
            {
                float k = Mathf.Clamp01((smashTime - StrikeTime + SwingSeconds) / SwingSeconds);
                float rise = Mathf.SmoothStep(0, 1, (smashTime - StrikeTime - RestSeconds) / RiseSeconds);
                blow = k * k * (1 - rise);
                crouch = Mathf.SmoothStep(0, 1, smashTime / StrikeTime) * (1 - rise);
            }
            float settle = Mathf.Sin(Mathf.PI * held);
            float kneel = mode == Mode.Kneeling ? Mathf.SmoothStep(0, 1, kneelTime / KneelSeconds) * (1 - Mathf.SmoothStep(0, 1, (kneelTime - KneelSeconds - kneelFor) / GetUpSeconds)) : 0;
            float stoop = Mathf.SmoothStep(0, 1, haulStoop);
            hips.position += Vector3.down * (Mathf.Max(Mathf.Min(drop, MaxDrop), Crouch * Mathf.Max(crouch, stoop)) + Settle * settle * settle);

            if (mode == Mode.Kneeling) { KneelPose(kneel); Look(dt); return; }

            for (int i = 0; i < 2; i++)
            {
                bool moves = stepping && i == swing;
                Vector3 goal = (moves ? moving : legs[i].at) + Vector3.up * ankle;
                Reach(legs[i], goal, moves ? movingYaw : legs[i].yaw);
                // Down means planted: the other foot, both at rest, or this one once it has landed
                if (moves && clock < StepSeconds) continue;
                Vector3 locked = moves ? to : legs[i].at;
                FootSlide = Mathf.Max(FootSlide, Flat(legs[i].foot.position - locked).magnitude);
            }
            if (mode == Mode.Smashing) Slam(crouch, blow);
            else if (haulWeight > 0 && !armGone[haulArm]) HaulPose(dt, stoop, Mathf.SmoothStep(0, 1, haulWeight));
            Look(dt);
        }

        // Turns and leans him to what one hand is after, and takes the hand there
        void HaulPose(float dt, float stoop, float weight)
        {
            Vector3 way = Flat(haulFace - torso.position);
            float twist = way.sqrMagnitude > 1 ? Mathf.Clamp(Vector3.SignedAngle(transform.forward, way, Vector3.up), -HaulTwist, HaulTwist) : 0;
            haulTwist = Mathf.MoveTowards(haulTwist, twist, TwistRate * dt);
            var turn = Quaternion.AngleAxis(haulTwist * weight, Vector3.up);
            torso.rotation = Quaternion.AngleAxis(HaulLean * stoop, turn * transform.right) * turn * torso.rotation;
            TakeHand(arms[haulArm], haulTo, weight);
        }

        // The front shin upright over its foot, the other knee on the ground under the hips with that foot laid flat behind.
        // Each leg is still solved to its ankle, with the knee steered from the usual way to the kneeling one.
        void KneelPose(float k)
        {
            Leg front = legs[1 - kneeLeg], back = legs[kneeLeg];
            Vector3 along = transform.forward, side = transform.right;
            float thigh = Vector3.Distance(front.thigh.position, front.shin.position), shin = Vector3.Distance(front.shin.position, front.foot.position);
            Vector3 joints = (front.thigh.position + back.thigh.position) / 2;
            float lean = KneeBack * Mathf.Deg2Rad;
            float ground = front.at.y, up = ground + KneeHeight + thigh * Mathf.Cos(lean);

            // The hips go a thigh's length behind the front knee
            Vector3 knee = front.at + Vector3.up * (ankle + shin * .999f);
            float aside = Vector3.Dot(knee - front.thigh.position, side), rise = knee.y - (up + front.thigh.position.y - joints.y);
            float reach = Mathf.Sqrt(Mathf.Max(0, thigh * thigh - aside * aside - rise * rise));
            Vector3 goal = joints + along * (Vector3.Dot(knee - front.thigh.position, along) - reach);
            goal.y = up;
            hips.position += (goal - joints) * k;
            torso.rotation = Quaternion.AngleAxis(KneelLean * k, transform.right) * torso.rotation;
            head.rotation = Quaternion.AngleAxis(KneelNod * k, transform.right) * head.rotation;
            // Shakes it off on the way up, his head a little behind his body
            float up_ = Mathf.Clamp01((kneelTime - KneelSeconds - kneelFor) / GetUpSeconds), swing_ = ShakeTurn * Mathf.Sin(Mathf.PI * up_);
            torso.rotation = Quaternion.AngleAxis(swing_ * Mathf.Sin(up_ * Shakes * 2 * Mathf.PI), Vector3.up) * torso.rotation;
            head.rotation = Quaternion.AngleAxis(swing_ * Mathf.Sin(up_ * Shakes * 2 * Mathf.PI - 1), Vector3.up) * head.rotation;

            Reach(front, front.at + Vector3.up * ankle, front.yaw, knee - front.thigh.position, k);

            Vector3 down = back.thigh.position + (Vector3.down * Mathf.Cos(lean) - along * Mathf.Sin(lean)) * thigh; // where the back knee ends up
            float high = ankle - KneeHeight, out_ = back.side * halfWidth * BackFootAside - Vector3.Dot(down - transform.position, side);
            Vector3 behind = down + Vector3.up * high + side * out_ - along * Mathf.Sqrt(Mathf.Max(0, shin * shin - high * high - out_ * out_));
            Vector3 foot = Vector3.Lerp(back.at + Vector3.up * ankle, behind, k) + Vector3.up * (LiftHeight * .5f * Mathf.Sin(Mathf.PI * k));
            Reach(back, foot, back.yaw, down - back.thigh.position, k);
        }

        // Turns his head from where the pose has it to what he is watching, no faster than LookRate
        void Look(float dt)
        {
            var goal = Quaternion.identity;
            Vector3 way = Watch.HasValue ? Watch.Value - head.position : Vector3.zero;
            if (Flat(way).sqrMagnitude > 1) goal = Quaternion.LookRotation(way) * Quaternion.Inverse(Quaternion.LookRotation(head.rotation * headAhead));
            looking = Quaternion.RotateTowards(looking, goal, LookRate * dt);
            head.rotation = looking * head.rotation;
        }

        // How far along its way the body is: never stopped between steps, slowest while both feet are down
        float Travel(float x)
        {
            float Even(float t) => t + Surge / (2 * Mathf.PI) * (Mathf.Sin(2 * Mathf.PI * (t - Peak)) + Mathf.Sin(2 * Mathf.PI * Peak));
            float Speed(float t) => 1 + Surge * Mathf.Cos(2 * Mathf.PI * (t - Peak));
            float along = Even(x);
            if (starting) along -= Speed(0) * x * (1 - x) * (1 - x);             // from standing
            if (closing) along -= Speed(1) * x * x * (x - 1);                    // to standing
            return along;
        }

        const float Peak = StepSeconds / 2 / (StepSeconds + HoldSeconds);         // fastest with the foot mid-air

        static Vector3 Palm(Arm a) => a.hand.TransformPoint(a.palm);

        // Bends one arm so that its palm is at the goal, elbow out and back; weight is how far from the clip to that
        void TakeHand(Arm a, Vector3 goal, float weight)
        {
            Quaternion upper = a.upper.localRotation, fore = a.fore.localRotation;
            Vector3 from = a.upper.position;
            float one = Vector3.Distance(from, a.fore.position), two = Vector3.Distance(a.fore.position, Palm(a));
            float far = Mathf.Clamp(Vector3.Distance(from, goal), Mathf.Abs(one - two) + .01f, (one + two) * .999f);
            Vector3 way = (goal - from).normalized;
            Vector3 elbowWay = Vector3.ProjectOnPlane(transform.rotation * new Vector3(a.side, -.3f, -.5f), way).normalized;
            float cos = Mathf.Clamp((one * one + far * far - two * two) / (2 * one * far), -1, 1);
            Vector3 elbow = from + way * (cos * one) + elbowWay * (Mathf.Sqrt(1 - cos * cos) * one);
            a.upper.rotation = Quaternion.FromToRotation(a.fore.position - from, elbow - from) * a.upper.rotation;
            a.fore.rotation = Quaternion.FromToRotation(Palm(a) - a.fore.position, goal - a.fore.position) * a.fore.rotation;
            a.upper.localRotation = Quaternion.Slerp(upper, a.upper.localRotation, weight);
            a.fore.localRotation = Quaternion.Slerp(fore, a.fore.localRotation, weight);
        }

        // Leans him over and puts both hands where the blow is to land
        void Slam(float lean, float blow)
        {
            Vector3 aim = Position + Vector3.ClampMagnitude(Flat(smashAt - Position), SmashReach) + Vector3.up * StrikeHeight;
            // Only as far over as the arms need
            float low = 0, high = MaxLean;
            Vector3 pivot = torso.position;
            float arm = Vector3.Distance(arms[0].upper.position, arms[0].fore.position) + Vector3.Distance(arms[0].fore.position, Palm(arms[0]));
            Vector3 shoulder = (arms[0].upper.position + arms[1].upper.position) / 2;
            Vector3 right = transform.right, spread = right * (arms[0].side * HandSpread);
            for (int i = 0; i < 10; i++)
            {
                float mid = (low + high) / 2;
                Vector3 at = pivot + Quaternion.AngleAxis(mid, right) * (shoulder - pivot);
                Vector3 off = arms[0].upper.position - shoulder;
                if (Vector3.Distance(at + off, aim + spread) > arm * .97f) low = mid;
                else high = mid;
            }
            torso.rotation = Quaternion.AngleAxis(high * lean, right) * torso.rotation;

            for (int i = 0; i < 2; i++)
                if (!armGone[i]) TakeHand(arms[i], aim + right * (arms[i].side * HandSpread), blow);
        }

        void Animate(float dt)
        {
            int playing = mode == Mode.Smashing ? 3 : mode == Mode.Alerting ? 2 : mode == Mode.Stepping ? 1 : 0;
            float sum = 0;
            for (int i = 0; i < 4; i++) sum += weights[i] = Mathf.MoveTowards(weights[i], i == playing ? 1 : 0, dt * BlendRate);
            if (mode == Mode.Stepping)
                walkTime = (WalkPlant + (swing == firstSwing ? 0 : walkHalf) + Mathf.SmoothStep(0, 1, clock / StepSeconds) * walkHalf) % walk.length;
            idleTime = (idleTime + dt) % idle.length;
            plays[0].SetTime(idleTime);
            plays[1].SetTime(walkTime);
            plays[2].SetTime(Mathf.Min(alertTime, alert.length));
            plays[3].SetTime(Mathf.Min(smashTime / SmashSlow, smash.length));
            for (int i = 0; i < 4; i++) mixer.SetInputWeight(i, weights[i] / sum);
            for (int i = 0; i < upperBody.Length; i++) upperBody[i].localRotation = upperBind[i];   // in case a clip leaves one alone
            graph.Evaluate(0);
        }

        // Bends one leg so that its ankle is at the goal, knee forward, foot flat
        void Reach(Leg leg, Vector3 goal, float yaw, Vector3 steer = default, float steered = 0)
        {
            Vector3 from = leg.thigh.position;
            float one = Vector3.Distance(from, leg.shin.position), two = Vector3.Distance(leg.shin.position, leg.foot.position);
            float far = Mathf.Clamp(Vector3.Distance(from, goal), Mathf.Abs(one - two) + .01f, (one + two) * .999f);
            Vector3 way = (goal - from).normalized;
            Vector3 kneeWay = Vector3.ProjectOnPlane(Quaternion.Euler(0, yaw, 0) * new Vector3(leg.side * .15f, 0, leg.knee), way).normalized;
            if (steered > 0) kneeWay = Vector3.Slerp(kneeWay, Vector3.ProjectOnPlane(steer, way).normalized, steered);
            float cos = Mathf.Clamp((one * one + far * far - two * two) / (2 * one * far), -1, 1);
            Vector3 knee = from + way * (cos * one) + kneeWay * (Mathf.Sqrt(1 - cos * cos) * one);
            leg.thigh.rotation = Quaternion.FromToRotation(leg.shin.position - from, knee - from) * leg.thigh.rotation;
            leg.shin.rotation = Quaternion.FromToRotation(leg.foot.position - leg.shin.position, goal - leg.shin.position) * leg.shin.rotation;
            leg.foot.rotation = Quaternion.Euler(0, yaw, 0) * leg.footFlat;
        }

        // In his own frame, in world metres
        Vector3 Local(Vector3 world) => Quaternion.Inverse(transform.rotation) * (world - transform.position);
    }
}
