using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Makes the player go limp when something hits him, and gets him back on his feet once he lies still.
    /// The body parts are built on the skeleton at the start, and only wake up when he falls.
    /// </summary>
    [DefaultExecutionOrder(10)]
    public class PlayerRagdoll : MonoBehaviour
    {
        const float HitSpeed = 3.5f, HitMomentum = 160f;                          // m/s and kg m/s at which something knocks him over
        const float StillSpeed = .5f, StillFor = .7f, AtLeast = 1.3f, AtMost = 9f;
        const float GetUpBlend = .55f;

        // Degrees from the straight pose the model comes in
        const float ElbowLow = -5, ElbowHigh = 120, KneeLow = -2, KneeHigh = 125, HipLow = -85, HipHigh = 25;

        public Transform skeleton;                                                // Bip01

        public Transform Pelvis { get; private set; }
        /// <summary>Still climbing to his feet.</summary>
        public bool Rising => gettingUp >= 0;

        readonly List<Rigidbody> parts = new List<Rigidbody>();
        readonly Collider[] touching = new Collider[32];
        Transform[] bones;
        Vector3[] rest;                                                           // where each bone sits on its parent
        Quaternion[] lying;
        Vector3 lyingRoot;
        Transform head;
        Player player;
        PlayerWalk walk;
        Animation clips;
        float downSince, stillSince, gettingUp = -1;

        void Awake()
        {
            player = GetComponent<Player>();
            walk = GetComponent<PlayerWalk>();
            clips = GetComponent<Animation>();
            bones = skeleton.GetComponentsInChildren<Transform>();
            rest = bones.Select(b => b.localPosition).ToArray();
            lying = new Quaternion[bones.Length];
            Build();
        }

        Transform Bone(string name) => bones.First(b => b.name == "Bip01 " + name);

        // Every bone runs along its own -X. Knees and elbows bend around Z.
        void Build()
        {
            Pelvis = Bone("Pelvis");
            head = Bone("Head");
            var hips = Box(Pelvis, 14, new Vector3(-.03f, 0, 0), new Vector3(.2f, .2f, .3f));
            var chest = Box(Bone("Spine1"), 22, new Vector3(-.17f, 0, 0), new Vector3(.34f, .21f, .32f));
            Join(chest, hips, Vector3.right, -15, 15, 25, 15);
            var skull = Part(head, 5);
            var ball = head.gameObject.AddComponent<SphereCollider>();
            ball.center = new Vector3(-.1f, .03f, 0);
            ball.radius = .11f;
            Join(skull, chest, Vector3.right, -30, 30, 30, 25);
            foreach (string s in new[] { "L ", "R " })
            {
                var upperArm = Limb(s + "UpperArm", s + "Forearm", 2.5f, .05f, 0);
                Join(upperArm, chest, Vector3.right, -40, 40, 70, 60);
                Hinge(Limb(s + "Forearm", s + "Hand", 2, .042f, .1f), upperArm, ElbowLow, ElbowHigh);
                var thigh = Limb(s + "Thigh", s + "Calf", 8, .075f, 0);
                Join(thigh, hips, Vector3.back, HipLow, HipHigh, 25, 15);
                Hinge(Limb(s + "Calf", s + "Foot", 4.5f, .055f, .08f), thigh, KneeLow, KneeHigh);
            }
            // Thin, light limbs spin up so easily that joints cannot hold them: make them a little harder to turn
            foreach (var r in parts) r.inertiaTensor = Vector3.Max(r.inertiaTensor, Vector3.one * .04f);
            GoLimp(false);
        }

        Rigidbody Part(Transform bone, float mass)
        {
            var r = bone.gameObject.AddComponent<Rigidbody>();
            r.mass = mass;
            r.linearDamping = .05f;
            r.angularDamping = .6f;
            r.maxDepenetrationVelocity = 3;
            r.maxLinearVelocity = 35;
            r.solverIterations = 20;
            r.solverVelocityIterations = 8;
            parts.Add(r);
            return r;
        }

        Rigidbody Box(Transform bone, float mass, Vector3 centre, Vector3 size)
        {
            var b = bone.gameObject.AddComponent<BoxCollider>();
            b.center = centre;
            b.size = size;
            return Part(bone, mass);
        }

        Rigidbody Limb(string from, string to, float mass, float radius, float extra)
        {
            var bone = Bone(from);
            float length = Bone(to).localPosition.magnitude + extra;
            var c = bone.gameObject.AddComponent<CapsuleCollider>();
            c.direction = 0;
            c.radius = radius;
            c.height = length;
            c.center = new Vector3(-length / 2, 0, 0);
            return Part(bone, mass);
        }

        static void Join(Rigidbody part, Rigidbody parent, Vector3 axis, float low, float high, float swing1, float swing2)
        {
            var j = part.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parent;
            j.axis = axis;
            j.swingAxis = axis == Vector3.right ? Vector3.forward : Vector3.right;
            j.lowTwistLimit = new SoftJointLimit { limit = low };
            j.highTwistLimit = new SoftJointLimit { limit = high };
            j.swing1Limit = new SoftJointLimit { limit = swing1 };
            j.swing2Limit = new SoftJointLimit { limit = swing2 };
            j.enableProjection = true;
        }

        // Unity counts a joint's angle the other way round from a bone's rotation, hence the axis pointing back
        static void Hinge(Rigidbody part, Rigidbody parent, float low, float high)
        {
            var j = part.gameObject.AddComponent<ConfigurableJoint>();
            j.connectedBody = parent;
            j.axis = Vector3.back;
            j.secondaryAxis = Vector3.right;
            j.xMotion = j.yMotion = j.zMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Locked;
            j.angularXMotion = ConfigurableJointMotion.Limited;
            j.lowAngularXLimit = new SoftJointLimit { limit = low };
            j.highAngularXLimit = new SoftJointLimit { limit = high };
            j.projectionMode = JointProjectionMode.PositionAndRotation;
            j.projectionDistance = .05f;
            j.projectionAngle = 10;
        }

        void GoLimp(bool on)
        {
            foreach (var r in parts)
            {
                r.collisionDetectionMode = on ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.Discrete;
                r.isKinematic = !on;
                r.interpolation = on ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
                r.GetComponent<Collider>().enabled = on;
            }
        }

        /// <param name="sweptLegs">Hit low, as by a car: he goes over backwards onto it. Otherwise his head goes first.</param>
        public void Fall(Vector3 velocity, bool sweptLegs)
        {
            gettingUp = -1;
            clips.enabled = false;
            downSince = stillSince = Time.time;
            GoLimp(true);
            // The whole body turns over, and every limb goes its own way a little
            Vector3 spin = Vector3.ClampMagnitude(Vector3.Cross(Vector3.up, velocity) * (sweptLegs ? -.5f : .5f), 6) + Random.insideUnitSphere;
            foreach (var r in parts)
            {
                r.linearVelocity = velocity + Vector3.Cross(spin, r.position - Pelvis.position) + Random.insideUnitSphere * Mathf.Min(1.5f, velocity.magnitude * .2f);
                r.angularVelocity = spin + Random.insideUnitSphere * 1.5f;
            }
        }

        public void Push(Vector3 velocity)
        {
            foreach (var r in parts) r.AddForce(velocity, ForceMode.VelocityChange);
            stillSince = Time.time;
        }

        /// <summary>Cancels ragdoll immediately when teleporting out of fly mode.</summary>
        public void ResetStanding()
        {
            gettingUp = -1;
            GoLimp(false);
            for (int i = 0; i < bones.Length; i++) bones[i].localPosition = rest[i];
            clips.enabled = true;
        }

        void FixedUpdate()
        {
            if (player.Now == Player.State.OnFoot) LookForHits();
            if (player.Now != Player.State.Down) return;
            if (walk.FellOutOfWorld(Pelvis.position) || walk.InRiver(Pelvis.position)) { GetUp(walk.Safe); return; }
            if (parts[0].linearVelocity.magnitude > StillSpeed) stillSince = Time.time;
            float down = Time.time - downSince;
            if (down > AtLeast && (Time.time - stillSince > StillFor || down > AtMost)) GetUp(StandingRoom(Pelvis.position));
        }

        // Cars, rubble and anything else that comes at him fast enough
        void LookForHits()
        {
            Vector3 feet = transform.position, middle = feet + Vector3.up * .95f;
            int count = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * .5f, feet + Vector3.up * 1.8f, .5f, touching, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var other = touching[i].attachedRigidbody;
                if (!other || other.isKinematic) continue;
                Vector3 point = touching[i].bounds.ClosestPoint(middle), at = other.GetPointVelocity(point), toward = middle - point;
                if (toward.sqrMagnitude < .0001f) toward = at;
                float speed = Vector3.Dot(at - walk.Velocity, toward.normalized);
                if (speed < HitSpeed || speed * other.mass < HitMomentum) continue;
                float share = other.mass / (other.mass + 80);                     // a small piece hardly moves him, a car takes him along
                player.Knock(Vector3.ClampMagnitude(at * share + Vector3.up * Mathf.Min(4, speed * .25f), 25), other.GetComponent<RallyCar>());
                return;
            }
        }

        // The nearest place with room to stand: where he lies, then around it, then on top of whatever buries him
        Vector3 StandingRoom(Vector3 from)
        {
            foreach (float up in new[] { .6f, 2.5f, 8f, 80f })
                for (int ring = 0; ring <= 8; ring++)
                    for (int i = 0; i < (ring == 0 ? 1 : 10); i++)
                    {
                        Vector3 at = from + Quaternion.Euler(0, i * 36, 0) * Vector3.forward * (ring * .7f) + Vector3.up * up;
                        if (up < 3 && Physics.Linecast(from + Vector3.up * .2f, at, Player.World, QueryTriggerInteraction.Ignore)) continue;   // not through a wall
                        if (Player.Ground(at, up + 3, out Vector3 ground) && Player.Clear(ground) && !walk.InRiver(ground)) return ground;
                    }
            return walk.Safe;
        }

        void GetUp(Vector3 at)
        {
            // Keep the pose he lies in, while the object itself moves to where he will stand
            Vector3 hips = Pelvis.position, along = head.position - hips;
            var turn = Pelvis.rotation;
            GoLimp(false);
            along.y = 0;
            if (along.sqrMagnitude > .01f) transform.rotation = Quaternion.LookRotation(along);
            player.StandUp(at);
            for (int i = 1; i < bones.Length; i++) bones[i].localPosition = rest[i];
            skeleton.position = hips;
            Pelvis.rotation = turn;
            for (int i = 0; i < bones.Length; i++) lying[i] = bones[i].localRotation;
            lyingRoot = skeleton.localPosition;
            gettingUp = 0;
            clips.enabled = true;
            var rise = clips["rise"];
            rise.layer = 1;
            rise.wrapMode = WrapMode.Once;
            rise.speed = 1.3f;
            rise.time = 0;
            rise.weight = 1;
            rise.enabled = true;
        }

        void LateUpdate()
        {
            if (gettingUp < 0 || player.Now == Player.State.Down) return;
            gettingUp += Time.deltaTime;
            float t = Mathf.SmoothStep(0, 1, gettingUp / GetUpBlend);
            for (int i = 0; i < bones.Length; i++) bones[i].localRotation = Quaternion.Slerp(lying[i], bones[i].localRotation, t);
            skeleton.localPosition = Vector3.Lerp(lyingRoot, skeleton.localPosition, t);
            if (gettingUp >= GetUpBlend) gettingUp = -1;
        }
    }
}
