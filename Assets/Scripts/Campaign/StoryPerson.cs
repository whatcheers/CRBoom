using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

namespace CedarRally
{
    /// <summary>Someone in the story: stands, walks where told, looks at people, talks with the hands. Posed bone by bone, like the player.</summary>
    sealed class StoryPerson : MonoBehaviour
    {
        /// <summary>Everybody the story has standing in the city now.</summary>
        public static readonly System.Collections.Generic.List<StoryPerson> All = new();
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public enum Pose { Stand, Hold, HoldDoor, Point, Sit, Lie, Drive, Wave, WindUp, Slam }

        const float Pace = 1.5f, TurnSpeed = 260, Stride = 1.35f, Ease = 7;       // m/s; degrees a second; m of two steps; 1/s
        const float LookUp = 25, LookAside = 65, SeatDrop = .46f;                  // degrees; m the hips sink on a seat

        Transform hips, spine, head;
        readonly Transform[] arm = new Transform[2], elbow = new Transform[2], hand = new Transform[2], thigh = new Transform[2], shin = new Transform[2];
        Transform[] joints;
        Quaternion[] rest;
        Vector3 origin;
        readonly Queue<Vector3> way = new();
        System.Func<Vector3> look;
        AudioClip[] steps;
        float phase, effort, talk, pace = Pace, seed, seated, lying;
        Vector2 neck;
        HeadBobble bobble;
        Vector3 baseHeadScale, lastWorldPos, lastWorldVel;
        float lastYaw;
        bool headScaled;
        float[] blend = new float[System.Enum.GetValues(typeof(Pose)).Length];
        float? face;
        bool stepped;

        public string Speaker { get; private set; }
        public Pose Now { get; set; }
        public bool Walking => way.Count > 0;
        public Vector3 Head => head ? head.position : transform.position + Vector3.up * 1.55f;
        public Transform RightHand => hand[1];

        /// <summary>who is the prefab in Resources/Story, speaker the name in the script: the hands move when that name talks.</summary>
        public static StoryPerson Spawn(string who, string speaker, Vector3 at, float yaw, float size = 1)
        {
            var prefab = Resources.Load<GameObject>("Story/" + who);
            if (!prefab) { Debug.LogError("CAMPAIGN no person " + who); return null; }
            var go = Instantiate(prefab, at, Quaternion.Euler(0, yaw, 0));
            go.name = who;
            go.transform.localScale = Vector3.one * size;
            StoryStage.Keep(go);
            var p = go.AddComponent<StoryPerson>();
            p.Speaker = speaker;
            return p;
        }

        void Awake()
        {
            var rig = GetComponent<Animator>();
            Transform J(Bone id) => rig.GetBoneTransform(id);
            hips = J(Bone.Hips); spine = J(Bone.Spine); head = J(Bone.Head);
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                arm[i] = J(left ? Bone.LeftUpperArm : Bone.RightUpperArm);
                elbow[i] = J(left ? Bone.LeftLowerArm : Bone.RightLowerArm);
                hand[i] = J(left ? Bone.LeftHand : Bone.RightHand);
                thigh[i] = J(left ? Bone.LeftUpperLeg : Bone.RightUpperLeg);
                shin[i] = J(left ? Bone.LeftLowerLeg : Bone.RightLowerLeg);
            }
            rig.enabled = false;                                                  // nothing else moves the bones
            origin = hips.localPosition;
            HeadBobble.ApplyScale(head, ref baseHeadScale, ref headScaled);
            lastWorldPos = transform.position;
            lastYaw = transform.eulerAngles.y;
            joints = hips.GetComponentsInChildren<Transform>(true);
            rest = joints.Select(t => t.localRotation).ToArray();
            steps = GameAudio.Clips("step");
            seed = Random.value * 50;
            foreach (var r in GetComponentsInChildren<SkinnedMeshRenderer>()) r.updateWhenOffscreen = true;
        }

        /// <summary>Walks there, straight from point to point.</summary>
        public void WalkTo(params Vector3[] points) => Walk(Pace, points);
        public void Walk(float speed, params Vector3[] points)
        {
            pace = speed;
            way.Clear();
            foreach (var p in points) way.Enqueue(p);
            if (Now is Pose.Sit or Pose.Lie or Pose.Drive) Now = Pose.Stand;
        }

        public void Face(float yaw) => face = yaw;
        public void Face(Vector3 at) => face = Quaternion.LookRotation(Flat(at - transform.position) + Vector3.forward * .0001f).eulerAngles.y;
        /// <summary>Follows this with the eyes; null looks ahead again.</summary>
        public void Look(System.Func<Vector3> at) => look = at;
        public void LookAtPlayer() => look = () => Player.Instance ? Player.Instance.Position + Vector3.up * 1.5f : Head + transform.forward;

        /// <summary>Puts something in the right hand.</summary>
        public void Give(GameObject thing, Vector3 offset, Vector3 turn)
        {
            thing.transform.SetParent(hand[1], true);
            thing.transform.SetPositionAndRotation(hand[1].position + transform.rotation * offset, transform.rotation * Quaternion.Euler(turn));
        }


        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        void Update()
        {
            float dt = Time.deltaTime, moving = 0;
            if (dt <= 0) return;
            float? yaw = face;
            if (way.Count > 0)
            {
                Vector3 to = Flat(way.Peek() - transform.position);
                float step = pace * dt;
                if (to.magnitude <= Mathf.Max(step, .01f)) way.Dequeue();             // at a high frame rate a step is under the 1 cm that is not walked
                if (to.sqrMagnitude > .0001f)
                {
                    var next = transform.position + Vector3.ClampMagnitude(to, step);
                    float ground = float.MinValue;                                // the street, not a car or a piece that lies on it
                    foreach (var hit in Physics.RaycastAll(next + Vector3.up * .7f, Vector3.down, 2, Player.World, QueryTriggerInteraction.Ignore))
                        if (!hit.collider.attachedRigidbody && !(hit.collider.TryGetComponent(out Piece loose) && loose.IsBroken) && hit.point.y > ground) ground = hit.point.y;
                    if (ground > float.MinValue) next.y = Mathf.Lerp(transform.position.y, ground, 1 - Mathf.Exp(-14 * dt));
                    transform.position = next;
                    yaw = Quaternion.LookRotation(to).eulerAngles.y;
                }
                moving = 1;
            }
            if (yaw is { } want) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.Euler(0, want, 0), TurnSpeed * dt);
            effort = Mathf.MoveTowards(effort, moving, dt * 4);
            phase = Mathf.Repeat(phase + effort * pace / Stride * dt, 1);
            bool talking = StoryTalk.Talking && StoryTalk.Speaker == Speaker;
            talk = Mathf.MoveTowards(talk, talking ? 1 : 0, dt * 3);
            for (int i = 0; i < blend.Length; i++) blend[i] = Mathf.Lerp(blend[i], i == (int)Now ? 1 : 0, 1 - Mathf.Exp(-Ease * dt));
        }

        void Rotate(Transform joint, float x, float y, float z)
        {
            if (!joint) return;
            var frame = transform.rotation;
            joint.rotation = frame * Quaternion.Euler(x, y, z) * Quaternion.Inverse(frame) * joint.rotation;
        }

        void LateUpdate()
        {
            for (int i = 0; i < joints.Length; i++) if (joints[i]) joints[i].localRotation = rest[i];
            hips.localPosition = origin;
            float t = Time.time + seed, beat = phase * Mathf.PI * 2, step = Mathf.Cos(beat) * effort, idle = 1 - effort;
            float sit = Mathf.Max(blend[(int)Pose.Sit], blend[(int)Pose.Drive]), lie = blend[(int)Pose.Lie];
            float still = idle * (1 - sit) * (1 - lie);
            hips.position += transform.up * (-.02f - .03f * effort * Mathf.Abs(Mathf.Sin(beat)) - SeatDrop * sit * transform.localScale.y) + transform.right * (.02f * Mathf.Sin(t * 1.1f) * still);
            Rotate(hips, 0, 7 * step, 2 * Mathf.Sin(t * 1.1f) * still);
            float nod = Mathf.Sin(t * 5.3f) * Mathf.Sin(t * 1.9f);
            float windUp = blend[(int)Pose.WindUp], slam = blend[(int)Pose.Slam];
            Rotate(spine, 1.5f * Mathf.Sin(t * 1.6f) * idle + 3 * talk * nod - 12f * windUp + 26f * slam, -14 * step + 4 * talk * Mathf.Sin(t * 1.3f), 0);

            // Eyes
            Vector2 aim = Vector2.zero;
            if (look != null && lie < .5f)
            {
                Vector3 to = Quaternion.Inverse(transform.rotation) * (look() - Head);
                if (to.sqrMagnitude > .01f)
                {
                    float side = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, up = -Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
                    if (Mathf.Abs(side) < 110) aim = new Vector2(Mathf.Clamp(up, -LookUp, LookUp), Mathf.Clamp(side, -LookAside, LookAside));
                }
            }
            neck = Vector2.Lerp(neck, aim, 1 - Mathf.Exp(-6 * Time.deltaTime));
            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                Vector3 pos = transform.position;
                if ((pos - lastWorldPos).sqrMagnitude > 9f)
                {
                    lastWorldPos = pos;
                    lastWorldVel = Vector3.zero;
                    lastYaw = transform.eulerAngles.y;
                    bobble.Reset();
                }
                else
                {
                    Vector3 vel = (pos - lastWorldPos) / dt;
                    Vector3 accel = transform.InverseTransformDirection(Vector3.ClampMagnitude((vel - lastWorldVel) / dt, 35f));
                    float turnRate = Mathf.DeltaAngle(lastYaw, transform.eulerAngles.y) / dt;
                    lastWorldPos = pos;
                    lastWorldVel = vel;
                    lastYaw = transform.eulerAngles.y;
                    float strideBob = Mathf.Cos(phase * 4f * Mathf.PI) * effort;
                    float talkBob = talk * (5f * nod + 2.5f * Mathf.Sin(t * 7.2f));
                    float idleBobX = still * 2.2f * Mathf.Sin(t * 1.9f);
                    float idleBobZ = still * 2.6f * Mathf.Sin(t * 1.4f + .7f);
                    Vector2 target = new(
                        -1.5f * accel.z + 6.5f * strideBob + talkBob + idleBobX,
                        1.1f * accel.x - .04f * turnRate + 4f * talk * Mathf.Sin(t * 3.8f) + idleBobZ);
                    target = Vector2.ClampMagnitude(target, 40f);
                    bobble.Step(target, dt, 120f, 4.8f, 42f, 35f, 28f);
                }
            }
            float wobbleMask = 1f - lie;
            Rotate(head, neck.x + 5 * talk * nod + bobble.Angle.x * wobbleMask, 0, 3 * talk * Mathf.Sin(t * 2.1f) + bobble.Angle.y * wobbleMask);
            head.rotation = Quaternion.AngleAxis(neck.y, Vector3.up) * head.rotation;

            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                float swing = -side * step * 28;
                // Down at the sides, then what the pose and the talk make of them
                float hold = Mathf.Max(blend[(int)Pose.Hold], i == 1 ? blend[(int)Pose.HoldDoor] * .2f : 0);
                float reach = i == 1 ? blend[(int)Pose.Point] : 0, door = i == 0 ? blend[(int)Pose.HoldDoor] : 0, drive = blend[(int)Pose.Drive], wave = i == 1 ? blend[(int)Pose.Wave] : 0;
                float rWind = i == 1 ? windUp : 0, rSlam = i == 1 ? slam : 0;
                float beatHand = talk * (1 - Mathf.Max(hold, reach, door, drive, wave, windUp, slam)) * (1 - lie) * (.55f + .45f * Mathf.Sin(t * 2.3f + i * 1.9f));
                Rotate(arm[i], 0, 0, side * (12 + 5 * beatHand + 8 * door + 14 * rWind - 90));
                Rotate(arm[i], swing + 6 - 14 * beatHand - 24 * hold - 82 * reach - 74 * door - 58 * drive - 150 * wave - 168 * rWind - 68 * rSlam - 14 * sit * (1 - drive), 0, 0);
                Rotate(elbow[i], -14 - 62 * beatHand - 66 * hold - 4 * reach - 6 * door - 34 * drive - 22 * rWind - 8 * rSlam - 38 * sit * (1 - drive), side * -12 * beatHand, wave * 32 * Mathf.Sin(t * 7));
                Rotate(hand[i], -12 * beatHand * Mathf.Sin(t * 4.7f + i), 0, side * 5);

                float leg = Mathf.Repeat(phase + (i == 0 ? 0 : .5f), 1) * Mathf.PI * 2, forward = Mathf.Cos(leg) * effort, bend = Mathf.Max(0, -Mathf.Sin(leg)) * effort;
                Rotate(thigh[i], -26 * forward - 14 * bend - 84 * sit, 0, side * 3 * sit);
                Rotate(shin[i], 6 * effort + 44 * bend + 84 * sit, 0, 0);
            }
            if (lie > .01f)
            {
                // Flat on the back, head where the back was
                hips.position = Vector3.Lerp(hips.position, transform.position + transform.up * .12f, lie);
                Rotate(hips, -90 * lie, 0, 0);
            }
            Steps(beat);
        }

        void Steps(float beat)
        {
            bool down = Mathf.Sin(beat) > 0;
            if (down == stepped) return;
            stepped = down;
            if (effort > .5f && steps.Length > 0 && GameAudio.Instance) GameAudio.Instance.Play(steps[Random.Range(0, steps.Length)], transform.position, .25f, Random.Range(.95f, 1.1f), 5);
        }
    }
}
