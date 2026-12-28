using System.Linq;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

namespace CedarRally
{
    // Poses are composed in character space so FBX bone roll never defines the bend axis.
    public partial class PlayerWalk
    {
        sealed class Limb
        {
            public Transform arm, elbow, hand, thigh, shin, foot;
            public Vector3 ankle;
            public Quaternion neutralFoot;
            public bool planted;
            public Vector3 contact;
        }

        const float SplatPopDuration = 0.35f;

        readonly Limb[] limbs = new Limb[2];
        Transform hips, spine, head, hair, necklace, hem, armature;
        Transform[] joints;
        Quaternion[] rest;
        Vector3 origin, lastTravel, direction, lean;
        Vector3 armatureRestPos, armatureRestScale, armatureUpAxis;
        Quaternion armatureRestRot = Quaternion.identity;
        Vector3 splatNormal = Vector3.up;
        float splatAge, splatPop;
        HeadBobble headBobble;
        RallyCar riderCar;
        Vector3 riderLastVel;
        float riderLastYaw;
        Vector3 hipScale;
        float crown, crownBaseScale;
        float lastYaw, effort, sprint, flight, landing, duck, pivot, sway, adjustment;

        void BindPose()
        {
            var animator = GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Transform Joint(Bone id) => animator.GetBoneTransform(id);
            hips = Joint(Bone.Hips);
            spine = Joint(Bone.Spine);
            head = Joint(Bone.Head);
            origin = hips.localPosition;
            hipScale = hips.localScale;
            float top = head.position.y;                                          // hair and hat stand above the head bone
            foreach (var skin in GetComponentsInChildren<SkinnedMeshRenderer>()) top = Mathf.Max(top, skin.bounds.max.y);
            crown = top - head.position.y;
            crownBaseScale = head && head.localScale.y > 0.01f ? head.localScale.y : 1f;
            if (hips && hips.parent && hips.parent != transform)
            {
                armature = hips.parent;
                armatureRestPos = armature.localPosition;
                armatureRestRot = armature.localRotation;
                armatureRestScale = armature.localScale;
                Vector3 upLocal = Quaternion.Inverse(armatureRestRot) * Vector3.up;
                armatureUpAxis = new Vector3(Mathf.Abs(upLocal.x), Mathf.Abs(upLocal.y), Mathf.Abs(upLocal.z));
            }
            joints = hips.GetComponentsInChildren<Transform>(true);
            rest = joints.Select(t => t.localRotation).ToArray();
            hair = joints.FirstOrDefault(t => t.name == "Hair");
            necklace = joints.FirstOrDefault(t => t.name == "Necklace");
            hem = joints.FirstOrDefault(t => t.name == "Hem");
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                var leg = limbs[i] = new Limb
                {
                    arm = Joint(left ? Bone.LeftUpperArm : Bone.RightUpperArm),
                    elbow = Joint(left ? Bone.LeftLowerArm : Bone.RightLowerArm),
                    hand = Joint(left ? Bone.LeftHand : Bone.RightHand),
                    thigh = Joint(left ? Bone.LeftUpperLeg : Bone.RightUpperLeg),
                    shin = Joint(left ? Bone.LeftLowerLeg : Bone.RightLowerLeg),
                    foot = Joint(left ? Bone.LeftFoot : Bone.RightFoot)
                };
                leg.neutralFoot = Quaternion.Inverse(transform.rotation) * leg.foot.rotation;
                leg.ankle = transform.InverseTransformPoint(leg.foot.position);
            }
            ResetGait();
        }

        void ResetGait()
        {
            jumpBuffer = pace = phase = effort = sprint = flight = landing = duck = pivot = sway = adjustment = 0;
            travel = lastTravel = direction = lean = Vector3.zero;
            headBobble.Reset();
            riderCar = null;
            riderLastVel = Vector3.zero;
            lastYaw = transform.eulerAngles.y;
            foreach (var l in limbs) if (l != null) l.planted = false;
        }

        public void PoseStanding()
        {
            if (!hips) BindPose();
            ResetGait();
            Pose(0);
        }

        internal void StartSplat(Vector3 normal)
        {
            splatNormal = normal.sqrMagnitude > 0.01f ? normal.normalized : Vector3.up;
            splatAge = 0f;
            splatPop = 0f;
            if (hips) PoseSplatted(0f);
        }

        internal void BeginSplatPopBack()
        {
            splatPop = SplatPopDuration;
        }

        internal void ResetSplatPose()
        {
            splatPop = 0f;
            splatAge = 0f;
            splatNormal = Vector3.up;
            if (armature)
            {
                armature.localPosition = armatureRestPos;
                armature.localRotation = armatureRestRot;
                armature.localScale = armatureRestScale;
            }
        }

        Vector3 SquashScale(float wide, float flat)
        {
            var factor = new Vector3(
                Mathf.Lerp(wide, flat, armatureUpAxis.x),
                Mathf.Lerp(wide, flat, armatureUpAxis.y),
                Mathf.Lerp(wide, flat, armatureUpAxis.z));
            return Vector3.Scale(armatureRestScale, factor);
        }

        void LateUpdate()
        {
            if (!hips) return;
            if (player.Now != Player.State.InCar) hips.localScale = hipScale;     // full size again out of a low car
            if (player.Now == Player.State.Splatted)
            {
                if (player.Boned) PoseBones();
                else PoseSplatted(Time.deltaTime);
                return;
            }
            if (player.Now == Player.State.Down || player.Now == Player.State.InCar)
            {
                if (armature && splatPop > 0f) ResetSplatPose();
                if (player.Now == Player.State.InCar && player.Car) PoseRider(player.Car, player.IsPassenger);
                return;
            }
            float dt = Time.deltaTime;
            if (dt > 0)
            {
                float ease = 1 - Mathf.Exp(-17 * dt);
                float yaw = transform.eulerAngles.y;
                float turn = Mathf.DeltaAngle(lastYaw, yaw) / dt;
                lastYaw = yaw;
                pivot = Mathf.Lerp(pivot, Mathf.Clamp(turn / 280, -1, 1), ease);
                var acceleration = transform.InverseTransformDirection(travel - lastTravel) / dt;
                lean = Vector3.Lerp(lean, Vector3.ClampMagnitude(acceleration / 22, 1), ease);
                lastTravel = travel;
                if (pace > .05f) direction = transform.InverseTransformDirection(travel.normalized);
                effort = Mathf.Lerp(effort, Mathf.Clamp01(pace / 1.1f), ease);
                sprint = Mathf.Lerp(sprint, Mathf.InverseLerp(walkSpeed, runSpeed, pace), ease);
                flight = Mathf.MoveTowards(flight, air > .085f ? 1 : 0, dt * 10);
                landing = Mathf.MoveTowards(landing, 0, dt * 2.7f);
                float stride = Stride;
                float cadence = Mathf.Max(pace / stride, Mathf.Abs(pivot) * 1.8f);
                phase = Mathf.Repeat(phase + cadence * dt * (1 - flight), 1);
                sway = Mathf.Lerp(sway, lean.z + landing - flight * .5f, 1 - Mathf.Exp(-7 * dt));
                adjustment = Mathf.Repeat(Time.time, 8.7f);
                SwingHead(acceleration, dt);
            }
            Pose(dt);
            if (armature && splatPop > 0f)
            {
                splatPop = Mathf.Max(0f, splatPop - Mathf.Max(0f, dt));
                if (splatPop <= 0f) ResetSplatPose();
                else
                {
                    float u = 1f - splatPop / SplatPopDuration;
                    // Cartoon spring-back: flat/wide -> stretch overshoot around u=0.58 -> rest (1,1)
                    float flat, wide;
                    if (u < 0.58f)
                    {
                        float k = Mathf.SmoothStep(0f, 1f, u / 0.58f);
                        flat = Mathf.Lerp(0.055f, 1.14f, k);
                        wide = Mathf.Lerp(1.42f, 0.88f, k);
                    }
                    else
                    {
                        float k = Mathf.SmoothStep(0f, 1f, (u - 0.58f) / 0.42f);
                        flat = Mathf.Lerp(1.14f, 1f, k);
                        wide = Mathf.Lerp(0.88f, 1f, k);
                    }
                    Vector3 localNormal = transform.InverseTransformDirection(splatNormal);
                    armature.localRotation = Quaternion.Slerp(Quaternion.FromToRotation(Vector3.up, localNormal) * armatureRestRot, armatureRestRot, Mathf.SmoothStep(0f, 1f, u));
                    armature.localScale = SquashScale(wide, flat);
                    armature.localPosition = Vector3.Lerp(armatureRestPos + localNormal * 0.015f, armatureRestPos, Mathf.SmoothStep(0f, 1f, u));
                }
            }
        }

        // Use the interpolated car transform after physics, without parenting the player's
        // controller or ragdoll to a vehicle that may be destroyed under them.
        void PoseRider(RallyCar vehicle, bool passenger)
        {
            var frame = vehicle.transform;
            var seat = vehicle.DriverHip;
            if (passenger) seat.x = -seat.x;
            transform.SetPositionAndRotation(frame.TransformPoint(seat) - Vector3.up * .95f,
                Quaternion.Euler(0, frame.eulerAngles.y, 0));
            for (int i = 0; i < joints.Length; ++i) joints[i].localRotation = rest[i];
            hips.localScale = hipScale;
            hips.position = frame.TransformPoint(seat);
            Rotate(spine, -8, 0, 0);
            Rotate(head, 8, 0, 0);
            // Under a low roof he slides down in the seat, then shrinks a little
            float headRatio = head && crownBaseScale > 0.01f ? head.localScale.y / crownBaseScale : 1f;
            float effectiveCrown = crown * Mathf.Max(1f, headRatio);
            float tall = head.position.y - hips.position.y + effectiveCrown;
            float over = Mathf.Max(0, seat.y + tall - vehicle.RoofOverSeat + .03f);
            float drop = Mathf.Min(over, .18f), size = Mathf.Clamp(1 - (over - drop) / tall, .76f, 1);
            drop = Mathf.Min(over - (1 - size) * tall, .24f);
            hips.localScale = hipScale * size;
            hips.position -= frame.up * drop;
            float dt = Time.deltaTime;
            var rb = vehicle.GetComponent<Rigidbody>();
            if (riderCar != vehicle)
            {
                riderCar = vehicle;
                riderLastVel = rb ? rb.linearVelocity : Vector3.zero;
                riderLastYaw = frame.eulerAngles.y;
                headBobble.Reset();
            }
            if (dt > 0f && rb)
            {
                Vector3 vel = rb.linearVelocity;
                Vector3 carAccel = frame.InverseTransformDirection(Vector3.ClampMagnitude((vel - riderLastVel) / dt, 40f));
                float yawRate = Mathf.DeltaAngle(riderLastYaw, frame.eulerAngles.y) / dt;
                riderLastVel = vel;
                riderLastYaw = frame.eulerAngles.y;
                var target = Vector2.ClampMagnitude(new Vector2(-1.25f * carAccel.z, 0.95f * carAccel.x - 0.08f * yawRate), 32f);
                headBobble.Step(target, dt, 110f, 5.0f, 28f, 28f, 26f);
            }
            bool closedRoof = !float.IsPositiveInfinity(vehicle.RoofOverSeat);
            float pitchWobble = Mathf.Clamp(headBobble.Angle.x * (closedRoof ? 0.35f : 0.65f), closedRoof ? -10f : -20f, closedRoof ? 10f : 20f);
            float rollWobble = Mathf.Clamp(headBobble.Angle.y * (closedRoof ? 0.40f : 0.70f), closedRoof ? -12f : -22f, closedRoof ? 12f : 22f);
            Rotate(head, pitchWobble, 0, rollWobble);
            for (int i = 0; i < limbs.Length; ++i)
            {
                var limb = limbs[i];
                int side = i == 0 ? -1 : 1;
                Rotate(limb.thigh, -94 - 70 * drop, 0, side * 6);
                Rotate(limb.shin, Mathf.Max(22, 70 - 300 * drop), 0, 0);   // legs out, the feet stay above the floor
                limb.foot.rotation = transform.rotation * limb.neutralFoot;
                Rotate(limb.arm, 0, 0, -side * 82);
                Rotate(limb.arm, passenger ? -8 : -41 - 90 * drop, 0, 0);    // the hands stay up at the wheel
                Rotate(limb.elbow, passenger ? -69 : -62, 0, 0);
            }
            hips.rotation = frame.rotation * Quaternion.Inverse(transform.rotation) * hips.rotation;
        }

        // Only bones, on her feet: stock-still but for a shiver
        void PoseBones()
        {
            ResetSplatPose();
            ResetGait();
            Pose(0);
            float t = Time.time, shiver = 2.5f * Mathf.Sin(t * 46);
            Rotate(head, 8 * Mathf.Sin(t * 1.7f), shiver, 6 * Mathf.Sin(t * 2.3f));
            Rotate(limbs[0].arm, 0, 0, shiver);
            Rotate(limbs[1].arm, 0, 0, shiver);
        }

        void PoseSplatted(float dt)
        {
            splatAge += Mathf.Max(0f, dt);
            if (armature)
            {
                armature.localPosition = armatureRestPos;
                armature.localRotation = armatureRestRot;
                armature.localScale = armatureRestScale;
            }
            for (int i = 0; i < joints.Length; i++) joints[i].localRotation = rest[i];
            hips.localPosition = origin;
            hips.position = transform.position + transform.up * 0.16f;
            Rotate(hips, 90f, 0f, 0f);                                            // face down on the ground plane
            Rotate(spine, 0f, 6f, 0f);
            Rotate(head, -6f, 74f, 8f);                                           // cheek plastered sideways
            Rotate(hair, 18f, 0f, -14f);
            Rotate(hem, 14f, 0f, 8f);

            float twitch = Mathf.Exp(-Mathf.Pow((splatAge - 2.4f) / 0.14f, 2f)) * Mathf.Sin((splatAge - 2.4f) * 35f);
            var left = limbs[0];
            var right = limbs[1];
            if (left != null)
            {
                left.planted = false;
                // Left side is -X: +Y rotates arms forward toward head and legs outward away from center
                Rotate(left.arm, 0f, 18f, 0f);
                Rotate(left.elbow, 0f, 16f, 0f);
                Rotate(left.hand, 0f, 10f + 12f * twitch, 0f);
                Rotate(left.thigh, 0f, 28f, 0f);
                Rotate(left.shin, 0f, 12f, 0f);
                Rotate(left.foot, -78f, 35f, 0f);
            }
            if (right != null)
            {
                right.planted = false;
                // Right side is +X: -Y rotates arms forward toward head and legs outward away from center
                Rotate(right.arm, 0f, -12f, 0f);
                Rotate(right.elbow, 0f, -24f, 0f);
                Rotate(right.hand, 0f, -8f, 0f);
                Rotate(right.thigh, 0f, -22f, 0f);
                Rotate(right.shin, 0f, -16f - 8f * twitch, 0f);
                Rotate(right.foot, -78f, -40f, 0f);
            }

            if (armature)
            {
                float wobble = Mathf.Exp(-14f * splatAge) * Mathf.Cos(splatAge * 42f);
                float flat = Mathf.Clamp(0.055f - 0.025f * wobble, 0.028f, 0.085f);
                float wide = 1.42f + 0.18f * wobble;
                Vector3 localNormal = transform.InverseTransformDirection(splatNormal);
                armature.localRotation = Quaternion.FromToRotation(Vector3.up, localNormal) * armatureRestRot;
                armature.localScale = SquashScale(wide, flat);
                armature.localPosition = armatureRestPos + localNormal * 0.015f;
            }
        }

        void SwingHead(Vector3 acceleration, float dt)
        {
            // Pitch back on launch, roll away from lateral acceleration, then overshoot rest.
            float strideBob = Mathf.Cos(phase * 4 * Mathf.PI) * effort * (1 - flight);
            var target = new Vector2(-1.65f * acceleration.z + 24 * landing - 12 * flight + 7 * strideBob,
                1.05f * acceleration.x - 9 * pivot);
            target = Vector2.ClampMagnitude(target, 45);
            headBobble.Step(target, dt, 120f, 4.8f, 42f, 35f, 28f);
        }

        void Rotate(Transform joint, float x, float y, float z)
        {
            if (!joint) return;
            var frame = transform.rotation;
            joint.rotation = frame * Quaternion.Euler(x, y, z) * Quaternion.Inverse(frame) * joint.rotation;
        }

        void Pose(float dt)
        {
            for (int i = 0; i < joints.Length; i++) joints[i].localRotation = rest[i];
            hips.localPosition = origin;
            if (player.Climbing)
            {
                float reach = Mathf.Sin(Time.time * 9f);
                hips.position += transform.right * (.045f * reach);
                Rotate(spine, 8, -8 * reach, 0);
                Rotate(head, -24, 0, 0);
                for (int i = 0; i < 2; i++)
                {
                    var limb = limbs[i];
                    limb.planted = false;
                    int side = i == 0 ? -1 : 1;
                    float pull = side * reach;
                    Rotate(limb.arm, 0, 0, -side * 76);
                    Rotate(limb.arm, -103 - 37 * pull, 0, 0);
                    Rotate(limb.elbow, -44 + 26 * pull, 0, 0);
                    Rotate(limb.thigh, -48 + 28 * pull, 0, side * 12);
                    Rotate(limb.shin, 65 - 40 * pull, 0, 0);
                }
                return;
            }
            float beat = Mathf.PI * 2 * phase;
            float step = Mathf.Cos(beat) * effort;
            float bounce = .5f - .5f * Mathf.Cos(beat * 2);
            float idle = (1 - effort) * (1 - flight);
            float shift = Mathf.Sin(Time.time * 1.7f) * idle;
            float tug = Mathf.Sin(Mathf.PI * Mathf.Clamp01((adjustment - 7.5f) / 1.1f)) * idle;
            float drop = landing * .16f + duck * .21f;
            float bob = -.024f - drop + .008f * Mathf.Sin(Time.time * 3) * idle
                + effort * Mathf.Lerp(-.056f, -.105f, sprint) * (1 - bounce);
            hips.position += transform.up * bob + transform.right * (.028f * shift - .033f * step);
            Rotate(hips, 0, 9 * step, 3 * shift);
            float pitch = 18 * sprint + 15 * lean.z + 28 * duck + 23 * landing;
            Rotate(spine, pitch, -22 * step + 13 * pivot, -10 * pivot - 12 * lean.x - 5 * shift);
            Rotate(head, -pitch * .72f - 3 * shift + headBobble.Angle.x, 9 * step + 7 * shift, 6 * pivot + headBobble.Angle.y);
            Rotate(hair, 6 * sway, 0, -3 * pivot);
            Rotate(necklace, -5 * sway, 0, 4 * pivot);
            Rotate(hem, -9 * sway, 0, 3 * step);

            for (int i = 0; i < 2; i++)
            {
                var limb = limbs[i];
                int side = i == 0 ? -1 : 1;
                float panic = flight * Mathf.InverseLerp(-1, -7, velocity.y);
                float swing = -side * step * Mathf.Lerp(34, 60, sprint);
                float spread = 12 + effort * 8 + flight * 42 + panic * 50;
                Rotate(limb.arm, 0, 0, side * (spread - 90));
                Rotate(limb.arm, swing + 13 + 22 * sprint - flight * 24 + panic * Mathf.Sin(Time.time * 16 + side) * 70,
                    0, 0);
                Rotate(limb.elbow, -22 - 66 * sprint - 42 * flight - 92 * tug, -side * 35 * tug, 0);
                Rotate(limb.hand, -10 * tug, 0, side * 5);
                PlaceFoot(limb, side, Mathf.Repeat(phase + i * .5f, 1), dt);
            }
        }

        // Boosting takes longer steps as well as quicker ones
        float Stride => Mathf.Lerp(walkStride, runStride, sprint) * Mathf.Sqrt(Mathf.Max(1, pace / runSpeed));

        void PlaceFoot(Limb leg, int side, float cycle, float dt)
        {
            // Each support interval traverses exactly the distance covered by the controller.
            float support = Mathf.Lerp(.51f, .29f, sprint);
            bool stance = cycle < support;
            float swing = Mathf.InverseLerp(support, 1, cycle);
            float lift = Mathf.Sin(Mathf.PI * swing);
            float drive = stance ? .5f - cycle / support : Mathf.SmoothStep(-.5f, .5f, swing);
            float stride = Stride;
            Vector3 offset = direction * (drive * stride * support * effort);
            offset.y = lift * (effort * (.13f + .22f * sprint) + .09f * Mathf.Abs(pivot));
            offset.x += side * ((aimYaw.HasValue ? .09f : .018f) + lift * .04f * effort);
            var target = transform.TransformPoint(leg.ankle + offset);
            bool standing = stance && flight < .05f && (effort > .25f || Mathf.Abs(pivot) > .16f);
            if (standing && leg.planted && (target - leg.contact).sqrMagnitude < .035f)
            {
                target.x = leg.contact.x;
                target.z = leg.contact.z;
            }
            var normal = Vector3.up;
            if (flight < 1 && Physics.Raycast(target + Vector3.up * .28f, Vector3.down, out var hit,
                .8f, Player.World, QueryTriggerInteraction.Ignore) && hit.normal.y > .55f)
            {
                target.y = hit.point.y + leg.ankle.y + offset.y;
                normal = hit.normal;
                if (standing && !leg.planted && pace > .45f && dt > 0) Footstep(hit.point);
            }
            else standing = false;
            leg.planted = standing;
            leg.contact = target;
            target = Vector3.Lerp(target, transform.TransformPoint(leg.ankle + new Vector3(side * .05f,
                side < 0 ? .32f : .22f, side < 0 ? .22f : -.32f)), flight);

            Quaternion sole = Quaternion.FromToRotation(Vector3.up, normal) * transform.rotation * leg.neutralFoot;
            Vector3 a = leg.thigh.position, b = leg.shin.position, c = leg.foot.position;
            float upper = Vector3.Distance(a, b), lower = Vector3.Distance(b, c);
            Vector3 axis = (target - a).normalized;
            float length = Mathf.Clamp(Vector3.Distance(a, target), .05f, upper + lower - .0001f);
            float along = (upper * upper - lower * lower + length * length) / (2 * length);
            Vector3 pole = Vector3.ProjectOnPlane(transform.forward + transform.right * (.12f * side), axis).normalized;
            Vector3 knee = axis * along + pole * Mathf.Sqrt(Mathf.Max(0, upper * upper - along * along));
            leg.thigh.rotation = Quaternion.FromToRotation(b - a, knee) * leg.thigh.rotation;
            leg.shin.rotation = Quaternion.FromToRotation(leg.foot.position - leg.shin.position,
                a + axis * length - leg.shin.position) * leg.shin.rotation;
            leg.foot.rotation = sole;
            Rotate(leg.foot, Mathf.Max(effort, Mathf.Abs(pivot)) * lift * (1 - 2 * swing) * 30 + flight * 24, 0, 0);
        }
    }
}
