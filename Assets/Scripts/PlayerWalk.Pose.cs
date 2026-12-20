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

        readonly Limb[] limbs = new Limb[2];
        Transform hips, spine, head, hair, necklace, hem;
        Transform[] joints;
        Quaternion[] rest;
        Vector3 origin, lastTravel, direction, lean;
        Vector2 neckAngle, neckSpeed;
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
            neckAngle = neckSpeed = Vector2.zero;
            lastYaw = transform.eulerAngles.y;
            foreach (var l in limbs) if (l != null) l.planted = false;
        }

        public void PoseStanding()
        {
            if (!hips) BindPose();
            ResetGait();
            Pose(0);
        }

        void LateUpdate()
        {
            if (player.Now == Player.State.Down || player.Now == Player.State.InCar) return;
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
                float stride = Mathf.Lerp(walkStride, runStride, sprint);
                float cadence = Mathf.Max(pace / stride, Mathf.Abs(pivot) * 1.8f);
                phase = Mathf.Repeat(phase + cadence * dt * (1 - flight), 1);
                sway = Mathf.Lerp(sway, lean.z + landing - flight * .5f, 1 - Mathf.Exp(-7 * dt));
                adjustment = Mathf.Repeat(Time.time, 8.7f);
                SwingHead(acceleration, dt);
            }
            Pose(dt);
        }

        void SwingHead(Vector3 acceleration, float dt)
        {
            // Pitch back on launch, roll away from lateral acceleration, then overshoot rest.
            float strideBob = Mathf.Cos(phase * 4 * Mathf.PI) * effort * (1 - flight);
            var target = new Vector2(-1.55f * acceleration.z + 23 * landing - 11 * flight + 6 * strideBob,
                acceleration.x - 8 * pivot);
            target = Vector2.ClampMagnitude(target, 45);
            int steps = Mathf.CeilToInt(dt * 120);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                neckSpeed += ((target - neckAngle) * 135 - neckSpeed * 6) * h;
                neckAngle += neckSpeed * h;
                neckAngle.x = Mathf.Clamp(neckAngle.x, -42, 35);
                neckAngle.y = Mathf.Clamp(neckAngle.y, -25, 25);
            }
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
            Rotate(head, -pitch * .72f - 3 * shift + neckAngle.x, 9 * step + 7 * shift, 6 * pivot + neckAngle.y);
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

        void PlaceFoot(Limb leg, int side, float cycle, float dt)
        {
            // Each support interval traverses exactly the distance covered by the controller.
            float support = Mathf.Lerp(.51f, .29f, sprint);
            bool stance = cycle < support;
            float swing = Mathf.InverseLerp(support, 1, cycle);
            float lift = Mathf.Sin(Mathf.PI * swing);
            float drive = stance ? .5f - cycle / support : Mathf.SmoothStep(-.5f, .5f, swing);
            float stride = Mathf.Lerp(walkStride, runStride, sprint);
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
