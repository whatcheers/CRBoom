using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;
using static UnityEngine.HumanBodyBones;

namespace CedarRally
{
    /// <summary>
    /// Makes the player go limp when something hits him, and gets him back on his feet once he lies still.
    /// The body parts are built on the skeleton at the start, and only wake up when he falls.
    /// </summary>
    [DefaultExecutionOrder(10)]
    public partial class PlayerRagdoll : MonoBehaviour
    {
        const float HitSpeed = 3.5f, HitMomentum = 160f;                          // m/s and kg m/s at which something knocks him over
        const float HitReach = .38f, HitAhead = .62f;                             // m round him that counts, and how far past that to look for what arrives next step
        internal const float CrushMinMass = 350f;                                 // kg: columns, slabs, unshattered walls (excludes small/medium fragments)
        internal const float CrushMinSize = 1.2f;                                 // m: largest world-scaled BoxCollider dimension
        internal const float CrushMinDownSpeed = 5.0f;                            // m/s: steep airborne fall (ignores settled/rolling rubble)
        internal const float CrushMinDownRatio = 0.55f;                           // -vel.y / |vel|: sideways hits remain ragdoll knocks
        const float CrushDirectRadius = 0.35f;                                    // m: horizontal tolerance at predicted impact
        const float CrushGroundReach = 1.5f;                                      // m: requires solid surface below
        static readonly RaycastHit[] crushGroundHits = new RaycastHit[16];
        const float StillSpeed = .5f, StillFor = .7f, AtLeast = 1.3f, AtMost = 9f;
        const float GetUpBlend = .85f;

        // Degrees from the straight pose the model comes in
        const float ElbowLow = -5, ElbowHigh = 120, KneeLow = -2, KneeHigh = 125, HipLow = -85, HipHigh = 25;

        public Transform Pelvis { get; private set; }
        /// <summary>Still climbing to his feet.</summary>
        public bool Rising => gettingUp >= 0;
        public bool Airborne => player.Now == Player.State.Down && !Rising &&
            !Physics.SphereCast(Pelvis.position + Vector3.up * .2f, .18f, Vector3.down,
                out _, 1.12f, Player.World, QueryTriggerInteraction.Ignore);

        readonly List<Rigidbody> parts = new List<Rigidbody>();
        readonly Collider[] touching = new Collider[64];
        Transform[] bones;
        Vector3[] rest;                                                           // where each bone sits on its parent
        Quaternion[] lying;
        Vector3 lyingRoot;
        Transform head;
        Player player;
        PlayerWalk walk;
        PlayerCamera view;
        Animator rig;
        Vector3 pelvisFront;
        bool faceUp;
        Transform spine, leftThigh, rightThigh, leftKnee, rightKnee;
        Rigidbody chestBody, leftForearm, rightForearm;
        Collider chestCol, leftArmCol, rightArmCol;
        Vector3 leftHandLocal, rightHandLocal, chestTetherLocal;
        AudioClip[] latchClips;
        float fellAt, downSince, stillSince, gettingUp = -1;
        float ragdollPeakY, recentDownSpeed, recentDownHold;
        bool ragdollFallTracked;
        float limitLiftUntil;

        void Awake()
        {
            player = GetComponent<Player>();
            walk = GetComponent<PlayerWalk>();
            view = GetComponent<PlayerCamera>();
            rig = GetComponent<Animator>();
            Pelvis = Bone(Hips);
            pelvisFront = Pelvis.InverseTransformDirection(transform.forward);
            bones = Pelvis.GetComponentsInChildren<Transform>();
            rest = bones.Select(b => b.localPosition).ToArray();
            lying = new Quaternion[bones.Length];
            latchClips = GameAudio.Clips("step");
            RegisterLatchRagdoll();
            Build();
        }

        void OnDestroy()
        {
            ReleaseLatch(false);
            UnregisterLatchRagdoll();
        }

        Transform Bone(HumanBodyBones id) => rig.GetBoneTransform(id);

        void Build()
        {
            head = Bone(Head);
            spine = Bone(Spine);
            leftThigh = Bone(LeftUpperLeg);
            rightThigh = Bone(RightUpperLeg);
            leftKnee = Bone(LeftLowerLeg);
            rightKnee = Bone(RightLowerLeg);
            var hips = Box(Pelvis, 14, .01f, new Vector3(.30f, .18f, .20f));
            var chest = Box(Bone(Chest), 22, .09f, new Vector3(.32f, .32f, .21f));
            chestBody = chest;
            chestCol = chest.GetComponent<Collider>();
            chestTetherLocal = chest.transform.InverseTransformPoint(Bone(Chest).position + transform.up * .16f);
            Join(chest, hips, Vector3.up, -15, 15, 25, 15);
            var skull = Part(head, 11);
            var ball = head.gameObject.AddComponent<SphereCollider>();
            ball.center = head.InverseTransformVector(transform.up * .10f);
            ball.radius = .128f / Mathf.Abs(head.lossyScale.x);
            // Scale after sizing the local sphere so the collision volume grows with the mesh.
            head.localScale *= HeadBobble.HeadScale;
            var neck = skull.gameObject.AddComponent<ConfigurableJoint>();
            neck.connectedBody = chest;
            neck.axis = Local(skull, -Vector3.right);
            neck.secondaryAxis = Local(skull, Vector3.up);
            neck.xMotion = neck.yMotion = neck.zMotion = ConfigurableJointMotion.Locked;
            neck.angularXMotion = neck.angularYMotion = neck.angularZMotion = ConfigurableJointMotion.Limited;
            neck.lowAngularXLimit = new SoftJointLimit { limit = -68, bounciness = .25f };
            neck.highAngularXLimit = new SoftJointLimit { limit = 48, bounciness = .25f };
            neck.angularYLimit = new SoftJointLimit { limit = 42 };
            neck.angularZLimit = new SoftJointLimit { limit = 36 };
            neck.rotationDriveMode = RotationDriveMode.Slerp;
            neck.slerpDrive = new JointDrive { positionSpring = 36, positionDamper = 1.15f, maximumForce = 65 };
            neck.projectionMode = JointProjectionMode.PositionAndRotation;
            neck.projectionDistance = .035f;
            neck.projectionAngle = 10;
            foreach (bool left in new[] { true, false })
            {
                var elbow = left ? LeftLowerArm : RightLowerArm;
                var knee = left ? LeftLowerLeg : RightLowerLeg;
                var upperArm = Limb(left ? LeftUpperArm : RightUpperArm, elbow, 2.5f, .05f, 0);
                Join(upperArm, chest, Vector3.right, -50, 50, 100, 80);
                var handBone = left ? LeftHand : RightHand;
                var forearm = Limb(elbow, handBone, 2, .042f, .1f);
                Hinge(forearm, upperArm, left ? Vector3.up : Vector3.down, ElbowLow, ElbowHigh);
                if (left)
                {
                    leftForearm = forearm;
                    leftArmCol = forearm.GetComponent<Collider>();
                    leftHandLocal = forearm.transform.InverseTransformPoint(Bone(handBone).position);
                }
                else
                {
                    rightForearm = forearm;
                    rightArmCol = forearm.GetComponent<Collider>();
                    rightHandLocal = forearm.transform.InverseTransformPoint(Bone(handBone).position);
                }
                var thigh = Limb(left ? LeftUpperLeg : RightUpperLeg, knee, 8, .075f, 0);
                Join(thigh, hips, Vector3.right, HipLow, HipHigh, 25, 20);
                Hinge(Limb(knee, left ? LeftFoot : RightFoot, 4.5f, .055f, .08f), thigh, Vector3.right, KneeLow, KneeHigh);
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

        Rigidbody Box(Transform bone, float mass, float offset, Vector3 size)
        {
            var b = bone.gameObject.AddComponent<BoxCollider>();
            b.center = bone.InverseTransformVector(transform.up * offset);
            Vector3 Extent(Vector3 axis, float width)
            {
                var v = bone.InverseTransformVector(axis * width);
                return Vector3.Max(v, -v);
            }
            b.size = Extent(transform.right, size.x) + Extent(transform.up, size.y) + Extent(transform.forward, size.z);
            return Part(bone, mass);
        }

        Rigidbody Limb(HumanBodyBones from, HumanBodyBones to, float mass, float radius, float extra)
        {
            var bone = Bone(from);
            var delta = bone.InverseTransformPoint(Bone(to).position);
            var extent = Vector3.Max(delta, -delta);
            float scale = Mathf.Abs(bone.lossyScale.x);
            var c = bone.gameObject.AddComponent<CapsuleCollider>();
            c.direction = extent.x > extent.y && extent.x > extent.z ? 0 : extent.y > extent.z ? 1 : 2;
            c.radius = radius / scale;
            c.height = delta.magnitude + extra / scale;
            c.center = delta.normalized * (c.height / 2);
            return Part(bone, mass);
        }

        Vector3 Local(Rigidbody part, Vector3 direction) =>
            part.transform.InverseTransformDirection(transform.TransformDirection(direction));

        void Join(Rigidbody part, Rigidbody parent, Vector3 axis, float low, float high, float swing1, float swing2)
        {
            var j = part.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parent;
            j.axis = Local(part, axis);
            j.swingAxis = Local(part, axis == Vector3.right ? Vector3.forward : Vector3.right);
            j.lowTwistLimit = new SoftJointLimit { limit = low };
            j.highTwistLimit = new SoftJointLimit { limit = high };
            j.swing1Limit = new SoftJointLimit { limit = swing1 };
            j.swing2Limit = new SoftJointLimit { limit = swing2 };
            j.enableProjection = true;
        }

        // Unity counts a joint's angle the other way round from a bone's rotation, hence the axis pointing back
        void Hinge(Rigidbody part, Rigidbody parent, Vector3 bend, float low, float high)
        {
            var j = part.gameObject.AddComponent<ConfigurableJoint>();
            j.connectedBody = parent;
            j.axis = Local(part, -bend);
            j.secondaryAxis = Local(part, Vector3.forward);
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

        internal void InheritFall(float peakY)
        {
            ragdollPeakY = peakY;
            ragdollFallTracked = true;
            recentDownSpeed = 0f;
            recentDownHold = 0f;
        }

        /// <param name="sweptLegs">Hit low, as by a car: he goes over backwards onto it. Otherwise his head goes first.</param>
        public void Fall(Vector3 velocity, bool sweptLegs)
        {
            limitLiftUntil = 0;
            ReleaseLatch(false);
            gettingUp = -1;
            fellAt = downSince = stillSince = Time.time;
            if (!ragdollFallTracked)
            {
                ragdollPeakY = Pelvis.position.y;
                ragdollFallTracked = true;
            }
            else ragdollPeakY = Mathf.Max(ragdollPeakY, Pelvis.position.y);
            recentDownSpeed = Mathf.Max(0f, -velocity.y);
            recentDownHold = 0.16f;
            GoLimp(true);
            // The whole body turns over, and every limb goes its own way a little
            Vector3 spin = Vector3.ClampMagnitude(Vector3.Cross(Vector3.up, velocity) * (sweptLegs ? -.5f : .5f), 6) + Random.insideUnitSphere;
            foreach (var r in parts)
            {
                r.linearVelocity = velocity + Vector3.Cross(spin, r.transform.position - Pelvis.position) + Random.insideUnitSphere * Mathf.Min(1.5f, velocity.magnitude * .2f);
                r.angularVelocity = spin + Random.insideUnitSphere * 1.5f;
            }
        }

        internal void LimitExitLift() => limitLiftUntil = Time.time + .85f;

        // A curb or a swinging car can redirect the entire body's speed upwards.
        // Subtract only the shared lift so the limbs can still roll at road speed.
        void TrimLift()
        {
            float momentum = 0, mass = 0;
            foreach (var part in parts)
            {
                momentum += part.linearVelocity.y * part.mass;
                mass += part.mass;
            }
            float excess = momentum / mass - 1f;
            if (excess > 0)
                foreach (var part in parts) part.linearVelocity -= Vector3.up * excess;
        }

        public void Push(Vector3 velocity)
        {
            limitLiftUntil = 0;
            if (Latched && RidingDebris) velocity *= 0.25f;
            foreach (var r in parts) r.AddForce(velocity, ForceMode.VelocityChange);
            stillSince = Time.time;
        }

        /// <summary>Cancels ragdoll immediately when teleporting out of fly mode.</summary>
        public void ResetStanding()
        {
            ReleaseLatch(false);
            gettingUp = -1;
            ragdollFallTracked = false;
            recentDownSpeed = 0f;
            recentDownHold = 0f;
            GoLimp(false);
            for (int i = 0; i < bones.Length; i++) bones[i].localPosition = rest[i];
            walk.PoseStanding();
        }

        internal Rigidbody HipsBody => parts[0];

        internal void Correct(Vector3 at, Quaternion rotation, Vector3 speed, Vector3 spin)
        {
            Vector3 delta = at - HipsBody.position;
            if (delta.sqrMagnitude > 1f)
                foreach (var part in parts) part.position += delta;
            HipsBody.rotation = Quaternion.Slerp(HipsBody.rotation, rotation, .45f);
            HipsBody.linearVelocity = speed + Vector3.ClampMagnitude(delta * 8f, 6);
            HipsBody.angularVelocity = spin;
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.PlayerRagdoll);
#endif
            if (player.Replica) return;
            bool hosted = SessionManager.IsReplica;                               // the host says when he is hit and when he gets up
            if (player.Now == Player.State.OnFoot && !hosted) LookForHits();
            if (player.Now != Player.State.Down) { ReleaseLatch(false); canLatch = false; return; }
            if (Time.time < limitLiftUntil && !Latched) TrimLift();
            if (!hosted && (walk.FellOutOfWorld(Pelvis.position) || walk.InRiver(Pelvis.position))) { if (!player.Dead) GetUp(walk.Safe); return; }
            if (UpdateLatch(!player.Flying && player.Command.Climb))
            {
                ragdollPeakY = Pelvis.position.y;
                recentDownSpeed = 0f;
                recentDownHold = 0f;
                return;
            }
            ragdollPeakY = Mathf.Max(ragdollPeakY, Pelvis.position.y);
            float downSpeed = -HipsBody.linearVelocity.y;
            if (downSpeed >= recentDownSpeed)
            {
                recentDownSpeed = downSpeed;
                recentDownHold = 0.16f;
            }
            else
            {
                recentDownHold -= Time.fixedDeltaTime;
                if (recentDownHold <= 0f) recentDownSpeed = Mathf.Max(0f, downSpeed);
            }
            bool air = Airborne;
            if (!air && !hosted)
            {
                if (Physics.SphereCast(Pelvis.position + Vector3.up * 0.4f, 0.25f, Vector3.down, out var groundHit, 1.3f, Player.World, QueryTriggerInteraction.Ignore)
                    && groundHit.normal.y > 0.5f && !walk.InWater(groundHit.point, out _))
                {
                    float drop = ragdollPeakY - groundHit.point.y;
                    if (drop >= Player.SplatHeight && recentDownSpeed >= Player.SplatRagdollImpactSpeed)
                    {
                        player.Splat(groundHit.point, groundHit.normal);
                        return;
                    }
                }
                if (HipsBody.linearVelocity.magnitude < StillSpeed)
                {
                    ragdollPeakY = Pelvis.position.y;
                    recentDownSpeed = 0f;
                }
                if (!Latched && CanBeCrushed(false))
                {
                    int downCount = Physics.OverlapSphereNonAlloc(Pelvis.position + Vector3.up * 0.6f, 1.2f, touching, Player.World, QueryTriggerInteraction.Ignore);
                    if (TryFallingChunkCrush(downCount, new Vector3(Pelvis.position.x, Pelvis.position.y - 0.35f, Pelvis.position.z), false)) return;
                }
            }
            if (parts[0].linearVelocity.magnitude > StillSpeed) stillSince = Time.time;
            float down = Time.time - downSince;
            // A body can come to rest draped across a gap with nothing below its hips.
            if (air && Time.time - stillSince <= StillFor)
            {
                // Give the impact and roll time to play out even after a long fall.
                downSince = Time.time;
                if (!player.Flying) SteerAir(player.Command.Move, player.Command.Run);
                return;
            }
            if (!hosted && !player.Dead && down > AtLeast && (Time.time - stillSince > StillFor || down > AtMost)) GetUp(StandingRoom(Pelvis.position));
        }

        void SteerAir(Vector2 input, bool boost)
        {
            if (input.sqrMagnitude < .001f) return;
            Vector3 direction = Quaternion.Euler(0, view.Yaw, 0) * new Vector3(input.x, 0, input.y).normalized;
            Vector3 momentum = Vector3.zero;
            float mass = 0;
            foreach (var part in parts)
            {
                momentum += part.linearVelocity * part.mass;
                mass += part.mass;
            }
            // Preserve blast momentum. Only limit how much speed the player can add.
            float speed = Vector3.Dot(momentum, direction) / mass;
            float acceleration = Mathf.Clamp(((boost ? 18f : 12f) - speed) / Time.fixedDeltaTime, 0, boost ? 16f : 10f);
            foreach (var part in parts)
                part.AddForce(direction * acceleration, ForceMode.Acceleration);

            // Equal and opposite horizontal pushes roll the torso without adding lift.
            var chest = parts[1];
            Vector3 center = chest.worldCenterOfMass;
            Vector3 axis = Vector3.Cross(Vector3.up, direction);
            float spin = Vector3.Dot(chest.angularVelocity, axis);
            Vector3 push = direction * (135f * Mathf.Clamp01((7f - spin) / 3f));
            chest.AddForceAtPosition(push, center + Vector3.up * .24f);
            chest.AddForceAtPosition(-push, center - Vector3.up * .24f);
        }

        // Cars, rubble and anything else that comes at him fast enough. His own running into it does not count.
        void LookForHits()
        {
            if (Match.SafeLeft(player.PlayerId) > 0) return;
            Vector3 feet = transform.position, middle = feet + Vector3.up * .95f;
            int count = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * .5f, feet + Vector3.up * 1.8f, HitReach + HitAhead, touching, Player.World, QueryTriggerInteraction.Ignore);
            if (CanBeCrushed(true) && TryFallingChunkCrush(count, feet, true)) return;
            for (int i = 0; i < count; i++)
            {
                var other = touching[i].attachedRigidbody;
                if (!other || other.isKinematic || touching[i] is WheelCollider) continue;
                Vector3 point = touching[i].ClosestPoint(middle), at = other.GetPointVelocity(point), toward = middle - point;
                if (toward.sqrMagnitude < .0001f) toward = at;
                float speed = Vector3.Dot(at, toward.normalized);
                if (speed < HitSpeed || speed * other.mass < HitMomentum) continue;
                // Looked at further out only so that something fast is seen before the body stops it
                Vector3 beside = feet + Vector3.up * Mathf.Clamp(point.y - feet.y, .5f, 1.8f);
                if (Vector3.Distance(point, beside) - HitReach > speed * Time.fixedDeltaTime) continue;
                var car = other.GetComponent<RallyCar>();
                if (walk.RocketJumping && !car) continue;
                if (IsPendingOverheadCrush(touching[i], feet)) continue;
                float share = other.mass / (other.mass + 80);                     // a small piece hardly moves him, a car takes him along
                Match.Struck(player, car, speed, share);
                player.Knock(Vector3.ClampMagnitude(at * share + Vector3.up * Mathf.Min(4, speed * .25f), 25), car);
                return;
            }
        }

        internal static bool IsLargeCrushChunk(Piece piece, float mass, Vector3 worldSize) =>
            piece && piece.IsBroken && !piece.Resting && mass >= CrushMinMass
            && Mathf.Max(worldSize.x, Mathf.Max(worldSize.y, worldSize.z)) >= CrushMinSize;

        static Vector3 WorldBoxSize(BoxCollider box)
        {
            Vector3 s = box.transform.lossyScale;
            return new Vector3(
                Mathf.Abs(box.size.x * s.x),
                Mathf.Abs(box.size.y * s.y),
                Mathf.Abs(box.size.z * s.z));
        }

        static Vector3 ClosestPointOnOrientedBox(Vector3 point, Vector3 center, Quaternion rotation, Vector3 halfSize)
        {
            Vector3 local = Quaternion.Inverse(rotation) * (point - center);
            local.x = Mathf.Clamp(local.x, -halfSize.x, halfSize.x);
            local.y = Mathf.Clamp(local.y, -halfSize.y, halfSize.y);
            local.z = Mathf.Clamp(local.z, -halfSize.z, halfSize.z);
            return center + rotation * local;
        }

        bool CanBeCrushed(bool onFoot)
        {
            if (player.Replica || player.Flying || player.Dead || !SessionManager.AllowKnockback
                || (Campaign.Immune && player.IsLocal) || Match.SafeLeft(player.PlayerId) > 0)
                return false;
            return onFoot
                ? player.Now == Player.State.OnFoot && !(walk.RocketJumping && !walk.Grounded)
                : player.Now == Player.State.Down && !Latched;
        }

        bool TryFindCrushGround(Vector3 basePos, Transform ignorePiece, out Vector3 groundPoint, out Vector3 groundNormal)
        {
            groundPoint = basePos;
            groundNormal = Vector3.up;
            int count = Physics.RaycastNonAlloc(basePos + Vector3.up * 0.5f, Vector3.down, crushGroundHits,
                CrushGroundReach + 0.5f, Player.World, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            RaycastHit best = default;
            for (int i = 0; i < count; i++)
            {
                var hit = crushGroundHits[i];
                if (hit.distance >= bestDist || !hit.collider) continue;
                if (hit.transform == ignorePiece || hit.transform.IsChildOf(ignorePiece)) continue;
                if (hit.rigidbody && !hit.rigidbody.isKinematic) continue;
                if (hit.normal.y <= 0.45f || walk.InRiver(hit.point)) continue;
                best = hit;
                bestDist = hit.distance;
            }
            if (bestDist >= float.MaxValue) return false;
            groundPoint = best.point;
            groundNormal = best.normal.y > 0.5f ? best.normal : Vector3.up;
            return true;
        }

        bool EvaluateChunkCrush(Piece piece, Vector3 pieceCenter, Vector3 probePoint, Vector3 vel, Vector3 feet, bool onFoot, float stepDt)
        {
            float downSpeed = -vel.y;
            if (downSpeed < CrushMinDownSpeed) return false;
            float speed = vel.magnitude;
            if (speed < 0.001f || downSpeed < speed * CrushMinDownRatio) return false;
            float topOffset = onFoot ? PlayerWalk.Height : 0.6f;
            Vector3 bodyTop = feet + Vector3.up * topOffset;
            if (pieceCenter.y <= feet.y + (onFoot ? 0.85f : 0.35f) || probePoint.y < feet.y + (onFoot ? 0.65f : 0.15f))
                return false;
            float verticalGap = probePoint.y - bodyTop.y;
            float maxAheadTime = Mathf.Max(stepDt, Time.fixedDeltaTime) * 1.5f;
            if (verticalGap > downSpeed * maxAheadTime + 0.10f) return false;
            Vector3 impactPt = probePoint + (verticalGap > 0f ? vel * Mathf.Min(verticalGap / downSpeed, maxAheadTime) : Vector3.zero);
            float dx = impactPt.x - feet.x, dz = impactPt.z - feet.z;
            if (dx * dx + dz * dz > CrushDirectRadius * CrushDirectRadius) return false;
            if (verticalGap > 0.05f && Physics.Linecast(bodyTop, probePoint, out var shieldHit, Player.World, QueryTriggerInteraction.Ignore)
                && shieldHit.transform != piece.transform && !shieldHit.transform.IsChildOf(piece.transform))
                return false;
            if (!TryFindCrushGround(feet, piece.transform, out var groundPoint, out var groundNormal)) return false;
            player.Crush(groundPoint, groundNormal);
            return true;
        }

        bool IsPendingOverheadCrush(Collider col, Vector3 feet)
        {
            if (!CanBeCrushed(true) || col is not BoxCollider box) return false;
            var body = box.attachedRigidbody;
            if (!body || body.isKinematic || !box.TryGetComponent(out Piece piece)) return false;
            if (!IsLargeCrushChunk(piece, body.mass, WorldBoxSize(box))) return false;
            Vector3 bodyTop = feet + Vector3.up * PlayerWalk.Height;
            Vector3 probePoint = box.ClosestPoint(bodyTop);
            if (probePoint.y <= bodyTop.y || box.bounds.center.y <= feet.y + 0.85f) return false;
            Vector3 vel = body.GetPointVelocity(probePoint);
            float downSpeed = -vel.y;
            if (downSpeed < CrushMinDownSpeed || downSpeed < vel.magnitude * CrushMinDownRatio) return false;
            float verticalGap = probePoint.y - bodyTop.y;
            Vector3 impactPt = probePoint + vel * (verticalGap / downSpeed);
            float dx = impactPt.x - feet.x, dz = impactPt.z - feet.z;
            if (dx * dx + dz * dz > CrushDirectRadius * CrushDirectRadius) return false;
            if (Physics.Linecast(bodyTop, probePoint, out var shieldHit, Player.World, QueryTriggerInteraction.Ignore)
                && shieldHit.transform != piece.transform && !shieldHit.transform.IsChildOf(piece.transform))
                return false;
            return TryFindCrushGround(feet, piece.transform, out _, out _);
        }

        bool TryFallingChunkCrush(int overlapCount, Vector3 feet, bool onFoot)
        {
            Vector3 bodyTop = feet + Vector3.up * (onFoot ? PlayerWalk.Height : 0.6f);
            for (int i = 0; i < overlapCount; i++)
            {
                if (touching[i] is not BoxCollider box) continue;
                var body = box.attachedRigidbody;
                if (!body || body.isKinematic) continue;
                if (!box.TryGetComponent(out Piece piece)) continue;
                if (!IsLargeCrushChunk(piece, body.mass, WorldBoxSize(box))) continue;
                Vector3 probePoint = box.ClosestPoint(bodyTop);
                Vector3 vel = body.GetPointVelocity(probePoint);
                if (EvaluateChunkCrush(piece, box.bounds.center, probePoint, vel, feet, onFoot, Time.fixedDeltaTime))
                    return true;
            }
            return false;
        }

        internal bool TryCrushByBallisticPiece(Piece piece, Vector3 startCenter, Vector3 endCenter, Quaternion rotation, Vector3 halfSize, Vector3 velocity, float dt)
        {
            if (!piece || !piece.IsBroken || piece.Resting) return false;
            bool onFoot = player.Now == Player.State.OnFoot;
            if (!CanBeCrushed(onFoot)) return false;
            if (!onFoot && Airborne) return false;
            Vector3 feet = onFoot
                ? transform.position
                : new Vector3(Pelvis.position.x, Pelvis.position.y - 0.35f, Pelvis.position.z);
            float topOffset = onFoot ? PlayerWalk.Height : 0.6f;
            Vector3 bodyTop = feet + Vector3.up * topOffset;

            Vector3 r = rotation * Vector3.right, u = rotation * Vector3.up, f = rotation * Vector3.forward;
            float ex = Mathf.Abs(r.x) * halfSize.x + Mathf.Abs(u.x) * halfSize.y + Mathf.Abs(f.x) * halfSize.z;
            float ey = Mathf.Abs(r.y) * halfSize.x + Mathf.Abs(u.y) * halfSize.y + Mathf.Abs(f.y) * halfSize.z;
            float ez = Mathf.Abs(r.z) * halfSize.x + Mathf.Abs(u.z) * halfSize.y + Mathf.Abs(f.z) * halfSize.z;
            float pad = CrushDirectRadius + 0.15f;
            if (feet.x < Mathf.Min(startCenter.x, endCenter.x) - ex - pad || feet.x > Mathf.Max(startCenter.x, endCenter.x) + ex + pad
                || feet.z < Mathf.Min(startCenter.z, endCenter.z) - ez - pad || feet.z > Mathf.Max(startCenter.z, endCenter.z) + ez + pad
                || endCenter.y + ey < feet.y || startCenter.y - ey > bodyTop.y + 0.5f)
                return false;

            Vector3 midCenter = (startCenter + endCenter) * 0.5f;
            Vector3 probeEnd = ClosestPointOnOrientedBox(bodyTop, endCenter, rotation, halfSize);
            Vector3 probeMid = ClosestPointOnOrientedBox(bodyTop, midCenter, rotation, halfSize);
            bool useMid = (probeMid - bodyTop).sqrMagnitude < (probeEnd - bodyTop).sqrMagnitude;
            Vector3 chosenCenter = useMid ? midCenter : endCenter;
            Vector3 chosenProbe = useMid ? probeMid : probeEnd;
            return EvaluateChunkCrush(piece, chosenCenter, chosenProbe, velocity, feet, onFoot, dt);
        }

        // The nearest place with room to stand: where he lies, then around it, then on top of whatever buries him
        internal Vector3 StandingRoom(Vector3 from)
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

        internal float SinceFall => Time.time - fellAt;

        internal void GetUp(Vector3 at)
        {
            ReleaseLatch(false);
            ragdollFallTracked = false;
            recentDownSpeed = 0f;
            recentDownHold = 0f;
            // Keep the pose he lies in, while the object itself moves to where he will stand
            Vector3 hips = Pelvis.position, along = head.position - hips;
            var turn = Pelvis.rotation;
            GoLimp(false);
            along.y = 0;
            faceUp = Vector3.Dot(Pelvis.TransformDirection(pelvisFront), Vector3.up) > 0;
            if (faceUp) along = -along;
            if (along.sqrMagnitude > .01f) transform.rotation = Quaternion.LookRotation(along);
            player.StandUp(at);
            for (int i = 1; i < bones.Length; i++) bones[i].localPosition = rest[i];
            Pelvis.position = hips;
            Pelvis.rotation = turn;
            for (int i = 0; i < bones.Length; i++) lying[i] = bones[i].localRotation;
            lyingRoot = Pelvis.localPosition;
            gettingUp = 0;
            walk.PoseStanding();
        }

        void LateUpdate()
        {
            if (gettingUp < 0 || player.Now == Player.State.Down) return;
            gettingUp += Time.deltaTime;
            float t = Mathf.SmoothStep(0, 1, gettingUp / GetUpBlend);
            // Tuck both knees and push through a crouch before settling upright.
            float tuck = Mathf.Sin(Mathf.PI * t);
            void Bend(Transform bone, float angle) =>
                bone.rotation = Quaternion.AngleAxis(angle * tuck, transform.right) * bone.rotation;
            Pelvis.position -= Vector3.up * (.18f * tuck);
            Bend(spine, faceUp ? 48 : 32);
            Bend(leftThigh, -48);
            Bend(rightThigh, -34);
            Bend(leftKnee, 82);
            Bend(rightKnee, 74);
            for (int i = 0; i < bones.Length; i++) bones[i].localRotation = Quaternion.Slerp(lying[i], bones[i].localRotation, t);
            Pelvis.localPosition = Vector3.Lerp(lyingRoot, Pelvis.localPosition, t);
            if (gettingUp >= GetUpBlend) gettingUp = -1;
        }
    }
}
