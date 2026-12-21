using System.Linq;
using UnityEngine;
using static UnityEngine.HumanBodyBones;

namespace CedarRally
{
    /// <summary>
    /// Puts the launcher on the player's right shoulder and his hands on its grips, on top of whatever the walk animation does.
    /// When he is knocked down or getting up, the launcher stays in his right hand.
    /// </summary>
    [DefaultExecutionOrder(20)]                                                   // after the animation and the ragdoll
    public class LauncherPose : MonoBehaviour
    {
        // On the model, in metres: x right, y up, z towards the muzzle
        static readonly Vector3 TriggerGrip = new Vector3(0, -.165f, -.005f), RearGrip = new Vector3(0, -.14f, -.183f);
        static readonly Vector3 Breech = new Vector3(0, 0, -.72f), Seat = new Vector3(0, 0, .2475f);

        public Vector3 onShoulder = new Vector3(-.01f, .125f, .46f);              // the model's middle, from the shoulder joint
        public Vector3 wrist = new Vector3(.03f, .015f, -.085f);                 // from the grip's middle, for the right hand
        public float fingerCurl = 62f, kickBack = .09f, kickUp = 9f;

        public bool Held { get; set; }
        public bool RocketIn { set { if (rocket.activeSelf != value) rocket.SetActive(value); } }
        /// <summary>On his shoulder and pointing where he looks.</summary>
        public bool Ready => Held && weight > .9f;
        public Vector3 Nose => tube.TransformPoint(Seat + Vector3.forward * Rocket.Nose);
        public Vector3 Back => tube.TransformPoint(Breech);
        public Vector3 Forward => tube.forward;

        struct Arm { public Transform upper, fore, hand, index, little; public Transform[] fingers; public Quaternion[] closed; public float side; }

        Player player;
        PlayerWalk walk;
        PlayerCamera view;
        PlayerRagdoll ragdoll;
        Weapons weapons;
        Transform tube;
        GameObject rocket;
        Transform[] spine, posed;
        Quaternion[] last;
        Arm right, left;
        Vector3 inHand;
        Quaternion inHandTurn;
        Quaternion aim;
        float weight, kick;

        void Awake()
        {
            player = GetComponent<Player>();
            walk = GetComponent<PlayerWalk>();
            view = GetComponent<PlayerCamera>();
            ragdoll = GetComponent<PlayerRagdoll>();
            weapons = GetComponent<Weapons>();
            tube = Instantiate(Resources.Load<GameObject>("Weapons/Launcher")).transform;
            tube.name = "Launcher";
            rocket = tube.Find("Rocket").gameObject;
            foreach (var t in tube.GetComponentsInChildren<Transform>()) t.gameObject.layer = Player.Layer;
            var rig = GetComponent<Animator>();
            Transform Bone(HumanBodyBones id) => rig.GetBoneTransform(id);
            spine = new[] { Bone(Spine), Bone(Chest), Bone(UpperChest) }.Where(t => t).ToArray();
            right = MakeArm(false);
            left = MakeArm(true);
            posed = spine.Concat(new[] { right.upper, right.fore, right.hand, left.upper, left.fore, left.hand }).ToArray();
            last = new Quaternion[posed.Length];
            aim = transform.rotation;

            Arm MakeArm(bool isLeft)
            {
                var a = new Arm
                {
                    upper = Bone(isLeft ? LeftUpperArm : RightUpperArm),
                    fore = Bone(isLeft ? LeftLowerArm : RightLowerArm),
                    hand = Bone(isLeft ? LeftHand : RightHand),
                    index = Bone(isLeft ? LeftIndexProximal : RightIndexProximal),
                    little = Bone(isLeft ? LeftLittleProximal : RightLittleProximal),
                    side = isLeft ? -1 : 1
                };
                var thumbRoot = Bone(isLeft ? LeftThumbProximal : RightThumbProximal);
                a.fingers = a.hand.GetComponentsInChildren<Transform>().Where(t => t != a.hand).ToArray();
                var open = a.fingers.Select(f => f.localRotation).ToArray();
                Axes(a, out Vector3 along, out Vector3 up, out Vector3 palm);
                foreach (var f in a.fingers)                                      // knuckle first, so each joint adds its own bend
                {
                    bool thumb = thumbRoot && f.IsChildOf(thumbRoot);
                    f.rotation = Quaternion.AngleAxis(thumb ? 22 : fingerCurl, Vector3.Cross(along, palm)) * f.rotation;
                }
                a.closed = a.fingers.Select(f => f.localRotation).ToArray();
                for (int i = 0; i < a.fingers.Length; i++) a.fingers[i].localRotation = open[i];
                return a;
            }
        }

        void OnDestroy() { if (tube) Destroy(tube.gameObject); }

        // Which way a hand points, which way its index finger lies from the little one, and which way the palm faces
        static void Axes(Arm a, out Vector3 along, out Vector3 up, out Vector3 palm)
        {
            Transform index = a.index, little = a.little;
            along = ((index.position + little.position) / 2 - a.hand.position).normalized;
            up = Vector3.ProjectOnPlane(index.position - little.position, along).normalized;
            palm = Vector3.Cross(along, up) * a.side;
        }

        public void Kick() => kick = 1;

        void LateUpdate()
        {
            bool shown = Held && !weapons.IsHolstered && !player.Climbing && player.Now != Player.State.InCar && player.Now != Player.State.Splatted;
            if (tube.gameObject.activeSelf != shown) tube.gameObject.SetActive(shown);
            bool up = shown && player.Now == Player.State.OnFoot && !ragdoll.Rising;
            walk.aimYaw = up && !player.Flying ? view.Yaw : (float?)null;
            float dt = Time.deltaTime;
            if (dt <= 0)                                                          // paused: the animation may have put the bones back
            {
                if (shown) Grip();
                if (weight > 0) for (int i = 0; i < posed.Length; i++) posed[i].localRotation = last[i];
                return;
            }
            if (player.Now == Player.State.Down || player.Now == Player.State.Splatted || player.Climbing) weight = 0;                      // the ragdoll, splat or climb has the arms now
            else weight = Mathf.MoveTowards(weight, up ? 1 : 0, dt * 4);
            kick = Mathf.MoveTowards(kick, 0, dt * 3.5f);
            if (shown) Grip();
            if (weight > 0) Pose(dt);
            if (weight < 1 && shown)
            {
                // Carried: hanging from the right hand, the way he last held it
                Vector3 at = right.hand.TransformPoint(inHand);
                var turn = right.hand.rotation * inHandTurn;
                if (weight > 0) tube.SetPositionAndRotation(Vector3.Lerp(at, tube.position, weight), Quaternion.Slerp(turn, tube.rotation, weight));
                else tube.SetPositionAndRotation(at, turn);
            }
            for (int i = 0; i < posed.Length; i++) last[i] = posed[i].localRotation;
        }

        // Applied after the locomotion pass resets the hands.
        void Grip()
        {
            for (int i = 0; i < right.fingers.Length; i++) right.fingers[i].localRotation = right.closed[i];
            if (weight > 0) for (int i = 0; i < left.fingers.Length; i++) left.fingers[i].localRotation = Quaternion.Slerp(left.fingers[i].localRotation, left.closed[i], weight);
        }

        void Pose(float dt)
        {
            float ease = Mathf.SmoothStep(0, 1, weight), recoil = kick * kick;
            var looking = player.Flying ? transform.rotation : Quaternion.Euler(view.Pitch, view.Yaw, 0);

            // The back turns and bends towards the aim
            float yaw = Mathf.Clamp(Mathf.DeltaAngle(transform.eulerAngles.y, looking.eulerAngles.y), -80, 80) * ease / spine.Length;
            float pitch = (Mathf.DeltaAngle(0, looking.eulerAngles.x) * .55f - kickUp * recoil) * ease / spine.Length;
            foreach (var s in spine)
                s.rotation = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(pitch, looking * Vector3.right) * s.rotation;

            // The tube lies on the shoulder and points at the target
            Vector3 shoulder = right.upper.position, middle = shoulder + looking * onShoulder, to = weapons.Target - middle;
            bool near = player.Flying || to.magnitude < 2.5f || Vector3.Angle(to, looking * Vector3.forward) > 25;
            aim = Quaternion.Slerp(aim, near ? looking : Quaternion.LookRotation(to), 1 - Mathf.Exp(-25 * dt));
            var turn = aim * Quaternion.Euler(-kickUp * recoil, 0, 0);
            tube.SetPositionAndRotation(shoulder + turn * (onShoulder + Vector3.back * (kickBack * recoil)), turn);

            Reach(right, TriggerGrip, ease);
            Reach(left, RearGrip, ease);
            if (weight < 1) return;
            inHand = right.hand.InverseTransformPoint(tube.position);
            inHandTurn = Quaternion.Inverse(right.hand.rotation) * tube.rotation;
        }

        // Bends one arm so that its hand closes around a grip
        void Reach(Arm a, Vector3 grip, float ease)
        {
            Quaternion upper = a.upper.localRotation, fore = a.fore.localRotation, hand = a.hand.localRotation;
            Vector3 goal = tube.TransformPoint(grip + new Vector3(wrist.x * a.side, wrist.y, wrist.z)), from = a.upper.position;
            float one = Vector3.Distance(from, a.fore.position), two = Vector3.Distance(a.fore.position, a.hand.position);
            float far = Mathf.Clamp(Vector3.Distance(from, goal), Mathf.Abs(one - two) + .01f, one + two - .005f);
            Vector3 way = (goal - from).normalized;
            Vector3 elbowWay = Vector3.ProjectOnPlane(tube.rotation * new Vector3(a.side * .45f, -1, -.1f), way).normalized;
            float cos = Mathf.Clamp((one * one + far * far - two * two) / (2 * one * far), -1, 1);
            Vector3 elbow = from + way * (cos * one) + elbowWay * (Mathf.Sqrt(1 - cos * cos) * one);
            a.upper.rotation = Quaternion.FromToRotation(a.fore.position - from, elbow - from) * a.upper.rotation;
            a.fore.rotation = Quaternion.FromToRotation(a.hand.position - a.fore.position, goal - a.fore.position) * a.fore.rotation;

            // Knuckles forward, index finger up, palm against the grip
            Axes(a, out Vector3 along, out Vector3 up, out _);
            a.hand.rotation = Quaternion.LookRotation(tube.forward, tube.up) * Quaternion.Inverse(Quaternion.LookRotation(along, up)) * a.hand.rotation;

            a.upper.localRotation = Quaternion.Slerp(upper, a.upper.localRotation, ease);
            a.fore.localRotation = Quaternion.Slerp(fore, a.fore.localRotation, ease);
            a.hand.localRotation = Quaternion.Slerp(hand, a.hand.localRotation, ease);
        }
    }
}
