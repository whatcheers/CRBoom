using System;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Cat 320D L, the common 20 tonne excavator. The tracks stand on the soil's heights like the bulldozer's; the arm moves at hydraulic speed and slows down under load.
    /// The bucket is a real hollow shell for the soil, so it scoops, carries and pours grains. Links are kinematic bodies that push cars and rubble, and break walls they work against.
    /// </summary>
    public sealed partial class Excavator : HeavyMachine
    {
        public static Excavator Active { get; private set; }
        // Published 320D L figures: 20.3 t, 110 kW at 1800 rpm, 11.5 rpm swing, boom 5.68 m, stick 2.9 m, 1.07 m3. It drives faster than the real 5.5 km/h: the city is large
        const float Mass = 20330, Power = 110000, TopSpeed = 2.4f, Gauge = 2.38f, Contact = 3.43f, ShoeWidth = .8f, TrackHeight = 1.02f;
        const float Boom = 5.68f, Stick = 2.9f, Tip = 1.55f, BucketWidth = 1.2f, Rated = 1800, AutoIdle = 800, LowIdle = 720;
        static readonly Vector3 Foot = new(0, 1.72f, .28f);
        static readonly Vector4 Fastest = new(66, 27, 44, 72), Quickness = new(62, 95, 170, 300), Lowest = new(-1e9f, -48, 24, -38), Highest = new(1e9f, 62, 148, 128), Parked = new(0, 34, 118, 62);

        public override string Label => "Excavator"; internal override Collider Shell => hull;
        public override Vector3 WorkPoint => placed ? transform.TransformPoint(now.scoop) : transform.position;

        // Levers, -1..1, from the driver or a test. Stick: + folds it in. Curl: + fills the bucket
        public float Throttle, Turn, Swing, Lift, Fold, Curl;
        public float BeltL { get; private set; } public float BeltR { get; private set; }
        public float Revs { get; private set; } = LowIdle; public float Strain { get; private set; }
        /// <summary>Oil that the arm asks for, 0..1, and how fast the house turns, 0..1.</summary>
        public float Flow { get; private set; } public float Turning => Mathf.Abs(rate.x) / Fastest.x;
        public float Load { get; private set; }                                     // kg in the bucket
        public float DigForce { get; private set; }                                 // N against the bucket
        /// <summary>Loudness of the newest knock of steel on something hard, and how many there were.</summary>
        public float Knock { get; private set; } public int Knocks { get; private set; }
        public float BucketSpeed { get; private set; }
        public int WallHits { get; private set; }
        public Vector3 TeethAt => transform.TransformPoint(now.teeth);
        public Vector4 Joints => angle;                                             // swing, boom, fold, curl in degrees

        struct Pose { public Quaternion house, boom, stick, bucket; public Vector3 foot, tip, pin, scoop, teeth; }
        Pose now; Vector4 angle = Parked, rate, aim = Parked; bool placed, cab, looking; float idle, wait, knockWait;
        BoxCollider hull, tail; Rigidbody boomBody, stickBody, bucketBody; BoxCollider bucketBack; readonly Collider[] touched = new Collider[48];
        Vector3 smoothPush; int epoch; float ease = 1, effort, blocked;

        public static Excavator Make(DirtSite site, Vector3 at, float yaw)
        {
            var e = new GameObject("Excavator").AddComponent<Excavator>(); e.site = site; e.transform.SetPositionAndRotation(at, Quaternion.Euler(0, yaw, 0)); Active = e;
            e.now = Solve(Parked); e.Model();
            e.hull = e.gameObject.AddComponent<BoxCollider>(); e.hull.center = new Vector3(0, .98f, 0); e.hull.size = new Vector3(Gauge + ShoeWidth, 1, 4.2f);
            e.tail = e.house.gameObject.AddComponent<BoxCollider>(); e.tail.center = new Vector3(0, 2, -.6f); e.tail.size = new Vector3(2.7f, 1.6f, 4);
            var b = e.Body = e.gameObject.AddComponent<Rigidbody>(); b.mass = Mass; b.centerOfMass = new Vector3(0, 1, 0); b.inertiaTensor = new Vector3(92000, 98000, 45000); b.inertiaTensorRotation = Quaternion.identity;
            b.angularDamping = .5f; b.interpolation = RigidbodyInterpolation.Interpolate; b.sleepThreshold = 0; b.maxDepenetrationVelocity = 1.5f;
            e.MakeLinks(); e.gameObject.AddComponent<ExcavatorEngine>().digger = e;
            return e;
        }
        void OnDestroy()
        {
            if (Active == this) Active = null; parts.Dispose(); belt?.Dispose();
            foreach (var r in new[] { boomBody, stickBody, bucketBody }) if (r) Destroy(r.gameObject);
        }
        protected override bool Mine(Rigidbody r) => r == Body || r == boomBody || r == stickBody || r == bucketBody;
        public override void PassThrough(Collider ground) { Physics.IgnoreCollision(hull, ground); Physics.IgnoreCollision(tail, ground); }

        // ---- the arm's geometry, in the machine's own space ----
        static Quaternion Raised(float degrees) => Quaternion.Euler(-degrees, 0, 0);           // +z points this far over the horizon, +y is its upper side
        static Pose Solve(Vector4 a)
        {
            Pose p; p.house = Quaternion.Euler(0, a.x, 0); p.boom = p.house * Raised(a.y); p.stick = p.house * Raised(a.y - a.z); p.bucket = p.house * Raised(a.y - a.z - a.w);
            p.foot = p.house * Foot; p.tip = p.foot + p.boom * Vector3.forward * Boom; p.pin = p.tip + p.stick * Vector3.forward * Stick;
            p.scoop = p.pin + p.bucket * new Vector3(0, .38f, .85f); p.teeth = p.pin + p.bucket * new Vector3(0, 0, Tip); return p;
        }
        // The bucket's shell, seen from the side: z from the hinge to the teeth, y to its back. The mouth is open at y = 0
        static readonly Vector2[] Shape = { new(Tip, 0), new(1.2f, .66f), new(.78f, .86f), new(.27f, .62f), new(.12f, .04f) };
        const float Plate = .16f;
        static readonly (Vector3 at, Quaternion turn, Vector3 half)[] Walls = MakeWalls();
        static (Vector3, Quaternion, Vector3)[] MakeWalls()
        {
            var w = new (Vector3, Quaternion, Vector3)[8];
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = new(0, Shape[i].y, Shape[i].x), b = new(0, Shape[i + 1].y, Shape[i + 1].x), along = b - a; var turn = Quaternion.LookRotation(along, Vector3.Cross(along, Vector3.right));
                var outward = turn * Vector3.up; if (Vector3.Dot(outward, (a + b) / 2 - new Vector3(0, .3f, .8f)) < 0) outward = -outward;
                w[i] = ((a + b) / 2 + outward * (Plate / 2), turn, new Vector3(BucketWidth / 2 + Plate / 2, Plate / 2, along.magnitude / 2 + .03f));
            }
            for (int s = 0; s < 2; s++)
            {
                float x = (s * 2 - 1) * (BucketWidth / 2 + Plate / 2); var lip = Quaternion.LookRotation(new Vector3(0, .66f, 1.2f - Tip));
                w[4 + s] = (new Vector3(x, .38f, .7f), Quaternion.identity, new Vector3(Plate / 2, .4f, .5f)); w[6 + s] = (new Vector3(x, .25f, 1.26f), lip, new Vector3(Plate / 2, .13f, .32f));
            }
            return w;
        }
        static readonly Vector3 HoldAt = new(0, .28f, .82f), HoldHalf = new(BucketWidth / 2, .62f, .76f);
        static readonly Vector3[] Corners = { new(-.55f, .03f, Tip), new(.55f, .03f, Tip), new(-.5f, .84f, .98f), new(.5f, .84f, .98f) };

        void MakeLinks()
        {
            Rigidbody Link(string name) { var r = new GameObject(name).AddComponent<Rigidbody>(); r.isKinematic = true; r.interpolation = RigidbodyInterpolation.None; return r; }
            BoxCollider Box(Rigidbody r, Vector3 at, Quaternion turn, Vector3 size) { var g = new GameObject("Box"); g.transform.SetParent(r.transform, false); g.transform.SetLocalPositionAndRotation(at, turn); var c = g.AddComponent<BoxCollider>(); c.size = size; return c; }
            boomBody = Link("Excavator boom"); stickBody = Link("Excavator stick"); bucketBody = Link("Excavator bucket");
            Box(boomBody, new Vector3(0, .5f, 1.55f), Raised(20), new Vector3(.5f, .6f, 2.6f)); Box(boomBody, new Vector3(0, .5f, 4.1f), Raised(-16), new Vector3(.45f, .55f, 2.8f));
            Box(stickBody, new Vector3(0, .1f, 1.1f), Quaternion.identity, new Vector3(.36f, .5f, 3.2f));
            for (int i = 0; i < Walls.Length; i++) { var c = Box(bucketBody, Walls[i].at, Walls[i].turn, Walls[i].half * 2); if (i == 1) bucketBack = c; }
            var own = new Collider[] { hull, tail };
            foreach (var r in new[] { boomBody, stickBody, bucketBody }) foreach (var c in r.GetComponentsInChildren<Collider>()) foreach (var o in own) Physics.IgnoreCollision(c, o);
            PlaceLinks(Body.position, Body.rotation, true);
        }
        void PlaceLinks(Vector3 at, Quaternion turn, bool jump)
        {
            void To(Rigidbody r, Vector3 p, Quaternion q) { p = at + turn * p; q = turn * q; if (jump) { r.position = p; r.rotation = q; r.transform.SetPositionAndRotation(p, q); } else { r.MovePosition(p); r.MoveRotation(q); } }
            To(boomBody, now.foot, now.boom); To(stickBody, now.tip, now.stick); To(bucketBody, now.pin, now.bucket);
        }

        public override void Put(Vector3 at, float heading)
        {
            Body.position = at; Body.rotation = Quaternion.Euler(0, heading, 0); transform.SetPositionAndRotation(at, Body.rotation); Body.linearVelocity = Body.angularVelocity = Vector3.zero;
            BeltL = BeltR = DigForce = Load = 0; angle = aim = Parked; rate = Vector4.zero; now = Solve(angle); placed = false; smoothPush = Vector3.zero; PlaceLinks(at, Body.rotation, true);
            if (Working == this) site.Soil?.ForgetReactions();
        }
        public override void TakeSeat(Player p) { base.TakeSeat(p); cab = false; eye = Vector3.zero; lookYaw = lookPitch = 0; aim = angle; }
        public override void LeaveSeat() { base.LeaveSeat(); Throttle = Turn = Swing = Lift = Fold = Curl = 0; aim = angle; }

        // ---- the driver ----
        void Update()
        {
            float dt = Time.deltaTime; if (dt <= 0) return;
            if (Driver && Driver.keyboard && !GameMenu.Open && !GameHUD.BlocksGameplay) Levers(dt);
            else if (!Remote) { Throttle = Turn = Swing = Lift = Fold = Curl = 0; aim = angle; }
            Animate(); if (OwnsSoil()) TellSoil(dt); else soilPlaced = false; WorkDust(dt);
        }
        void Levers(float dt)
        {
            Throttle = Mathf.MoveTowards(Throttle, Keys.Axis(Bind.MachineForward, Bind.MachineBack), dt * 2.5f);
            Turn = Mathf.MoveTowards(Turn, Keys.Axis(Bind.MachineRight, Bind.MachineLeft), dt * 3 * Keys.Steering);
            if (Keys.Down(Bind.Cab)) { cab = !cab; lookYaw = lookPitch = 0; eye = Vector3.zero; }
            if (Keys.Down(Bind.RecoverMachine)) site.RecoverMachine(this);
            var look = Driver.Command.LookDelta; looking = Keys.Held(Bind.LookAround);
            if (looking) { lookYaw = Mathf.Clamp(lookYaw + look.x * 2.4f, -170, 170); lookPitch = Mathf.Clamp(lookPitch - look.y * 1.8f, -25, 50); }
            else
            {
                float back = 1 - Mathf.Exp(-4 * dt); lookYaw -= lookYaw * back; lookPitch -= lookPitch * back;
                // The mouse says where the arm should go; the oil takes it there at its own speed
                aim.x = Mathf.Clamp(aim.x + look.x * 2.6f, angle.x - 75, angle.x + 75); aim.y = Mathf.Clamp(Mathf.Clamp(aim.y + look.y * 1.5f, angle.y - 14, angle.y + 14), Lowest.y, Highest.y);
            }
            aim.w = Mathf.Clamp(Mathf.Clamp(aim.w + Input.mouseScrollDelta.y * 15, angle.w - 50, angle.w + 50), Lowest.w, Highest.w);
            Swing = Chase(0); Lift = Chase(1); Fold = Keys.Axis(Bind.StickIn, Bind.StickOut);
            float keys = Keys.Axis(Bind.ToolUp, Bind.ToolDown); if (keys != 0) aim.w = angle.w; Curl = keys != 0 ? keys : Chase(3);
        }
        /// <summary>Lever that brings a joint to its aim and stops it there.</summary>
        float Chase(int j) { float off = aim[j] - angle[j]; return Mathf.Abs(off) < .12f ? 0 : Mathf.Clamp(Mathf.Sign(off) * Mathf.Sqrt(1.3f * Quickness[j] * Mathf.Abs(off)) / Fastest[j], -1, 1); }

        // ---- physics ----
        readonly Vector3[] at6 = new Vector3[6]; readonly float[] load6 = new float[6], along6 = new float[6], grip6 = new float[6], force6 = new float[6];
        void FixedUpdate()
        {
            float h = Time.fixedDeltaTime, weight = Mass * Physics.gravity.magnitude; var soil = site.Soil; var push = Vector3.zero;
            if (epoch != soil.ReactionEpoch) { epoch = soil.ReactionEpoch; smoothPush = Vector3.zero; }
            if (soilPlaced && Working == this && site.Awake_ && soil.HasReactions(Walls.Length)) for (int i = 0; i < Walls.Length; i++) push += soil.Force(i).force;
            smoothPush = Vector3.Lerp(smoothPush, Vector3.ClampMagnitude(push, 1.2f * weight), 1 - Mathf.Exp(-h / .08f)); DigForce = smoothPush.magnitude;
            var scoop = Body.position + Body.rotation * now.scoop; Load = Working == this && soilPlaced ? soil.Carried * 1350 : 0;

            MoveArm(h); float support = Ride(h, weight);

            // What the soil and hard ground do to the bucket comes back through the arm. It may rock the machine, not throw it. Hard ground may lift one end
            float supported = Mathf.Min(weight, support); if (Body.rotation * Vector3.up is { y: < .9f }) { smoothPush = Vector3.zero; prop = Vector3.zero; }
            var force = Vector3.ClampMagnitude(smoothPush, .45f * weight) + prop; var torque = Quaternion.Inverse(Body.rotation) * Vector3.Cross(scoop - Body.worldCenterOfMass, force);
            float hold = prop.y > 0 ? .4f : .2f, pitch = supported * Contact * hold, roll = supported * (Gauge + ShoeWidth) * hold;
            Body.AddForce(force); Body.AddRelativeTorque(new Vector3(Mathf.Clamp(torque.x, -pitch, pitch), Mathf.Clamp(torque.y, -pitch * .5f, pitch * .5f), Mathf.Clamp(torque.z, -roll, roll)) - new Vector3(0, swingKick, 0));
            // The arm's weight moves with it
            Vector3 Middle(Vector3 a, Vector3 b) => (a + b) / 2;
            Body.centerOfMass = (new Vector3(0, .55f, 0) * 7600 + now.house * new Vector3(0, 1.75f, -1.25f) * 9200 + Middle(now.foot, now.tip) * 1650 + Middle(now.tip, now.pin) * 900 + now.scoop * 980) / 20330;

            PlaceLinks(Body.position + Body.linearVelocity * h, Quaternion.Euler(Body.angularVelocity * (Mathf.Rad2Deg * h)) * Body.rotation, false);
            if (Driven) Work(h);
            if (Body.position.y < -60 && !site.Contains(Body.position)) site.RecoverMachine(this); else Surface(h);
        }

        Vector3 prop; float swingKick;
        float Depth(in Pose p, Vector3 at, Quaternion turn, out Vector3 worst)
        {
            float most = float.MinValue; worst = default;
            foreach (var c in Corners) { var q = at + turn * (p.pin + p.bucket * c); Under(q, out float bed, out _); if (bed - q.y > most) { most = bed - q.y; worst = q; } }
            return most;
        }
        void MoveArm(float h)
        {
            var lever = new Vector4(Swing, Lift, Fold, Curl); var was = rate; var at = Body.position; var turn = Body.rotation;
            // Pressure: the harder the soil pushes back along the way the bucket moves, the slower the oil flows
            // Project onto the requested cut even at stall. Reversing out of a bank unloads
            // the pump immediately, and curling engages the teeth before the shell moves far.
            var request = angle;
            for (int j = 0; j < 4; j++)
                request[j] = Mathf.Clamp(angle[j] + lever[j] * Fastest[j] * h, Lowest[j], Highest[j]);
            var ahead = Solve(request);
            var way = turn * Vector3.Lerp(ahead.scoop - now.scoop, ahead.teeth - now.teeth, .65f);
            float against = Mathf.Max(0, -Vector3.Dot(smoothPush, way.normalized));
            // The same cylinder torque delivers less tooth force at long reach.
            float reach = Vector3.ProjectOnPlane(now.teeth - now.foot, Vector3.up).magnitude;
            float breakout = Mathf.Lerp(130000, 96000, Mathf.InverseLerp(4, 9, reach));
            float want = 1 - Mathf.InverseLerp(10000, breakout, against);
            if (blocked > 0) { blocked -= h; want = Mathf.Min(want, .22f); }
            ease = Mathf.Lerp(ease, want, 1 - Mathf.Exp(-h / .07f));
            float asked = Mathf.Abs(Lift) + Mathf.Abs(Fold) + Mathf.Abs(Curl) + .7f * Mathf.Abs(Swing), share = asked > 1.9f ? 1.9f / asked : 1;      // two pumps for everything
            // Effective inertias in kg m². Only a fraction of the carried estimate is
            // coupled while soil slides in the shell. Gravity already acts through smoothPush.
            float cargo = .45f * Mathf.Clamp(Load, 0, 2400);
            float swingInertia = 42000 + cargo * Vector3.ProjectOnPlane(now.scoop, Vector3.up).sqrMagnitude;
            var response = new Vector4(42000 / swingInertia,
                1 / (1 + cargo * (now.scoop - now.foot).sqrMagnitude / 95000),
                1 / (1 + cargo * (now.scoop - now.tip).sqrMagnitude / 20000),
                1 / (1 + cargo * (now.scoop - now.pin).sqrMagnitude / 2500));
            for (int j = 0; j < 4; j++)
            {
                float pace = Fastest[j] * share * (j == 0 ? Mathf.Lerp(1, ease, .5f) : ease) * Mathf.InverseLerp(500, 1500, Revs);
                // Limit lateral acceleration of a loaded bucket at long reach.
                // Ease off as it empties so an unloaded return stays quick.
                if (j == 0) pace *= Mathf.Lerp(1, .66f, Mathf.Clamp01(cargo * reach / 4800));
                if (j == 1 && lever.y < 0) pace *= 1.25f;                            // its weight helps it down
                if (j == 1 && lever.y > 0) pace *= Mathf.Lerp(1, response.y, .45f);
                rate[j] = Mathf.MoveTowards(rate[j], lever[j] * pace, Quickness[j] * h * response[j]);
            }
            // One joint after the other, and none pushes the bucket into what cannot be dug
            float deep = Depth(now, at, turn, out var spot); var next = angle; var pose = now; float hit = 0;
            for (int j = 0; j < 4; j++)
            {
                if (rate[j] == 0) continue; var trial = next; trial[j] = Mathf.Clamp(trial[j] + rate[j] * h, Lowest[j], Highest[j]);
                if (trial[j] == next[j]) { if (j > 0 && Mathf.Abs(rate[j]) > .5f * Fastest[j]) hit = Mathf.Max(hit, .25f); rate[j] = 0; continue; }
                var p = Solve(trial); float d = Depth(p, at, turn, out var q);
                if (Crowds(pose, p, at, turn)) { hit = Mathf.Max(hit, .5f * Mathf.Abs(rate[j]) / Fastest[j]); rate[j] = 0; continue; }
                if (d > .07f && d > deep + 1e-4f) { hit = Mathf.Max(hit, Mathf.Clamp01((d - deep) / h / 1.6f)); rate[j] *= .2f; continue; }
                if (d > 0 && deep <= 0) hit = Mathf.Max(hit, Mathf.Clamp01((d - deep) / h / 1.6f));
                next = trial; pose = p; deep = d; spot = q;
            }
            angle = next; now = pose; if (hit > .12f) Bang(hit);
            // Standing on the bucket lifts the tracks, and dragging it holds the machine back
            prop = Vector3.zero;
            if (deep > 0) { var v = Body.GetPointVelocity(spot); prop.y = Mathf.Clamp(deep * 1.9e6f - v.y * 60000, 0, 125000); var slide = new Vector3(v.x, 0, v.z); prop -= Vector3.ClampMagnitude(slide / .15f, 1) * (.5f * prop.y); }
            swingKick = (rate.x - was.x) / h * Mathf.Deg2Rad * swingInertia;         // the tracks feel the house start and stop
            float moving = 0; for (int j = 1; j < 4; j++) moving += Mathf.Abs(lever[j]) * .5f; Flow = Mathf.Lerp(Flow, Mathf.Clamp01(moving + .35f * Mathf.Abs(Swing)), 1 - Mathf.Exp(-h / .09f));
        }
        HeavyMachine neighbour;
        /// <summary>The links are far stronger than a parked machine, so they stop beside it instead of throwing it.</summary>
        public void KeepOff(HeavyMachine other)
        {
            neighbour = other; foreach (var r in new[] { boomBody, stickBody, bucketBody }) foreach (var c in r.GetComponentsInChildren<Collider>()) foreach (var o in other.GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(c, o);
        }
        bool Crowds(in Pose was, in Pose next, Vector3 at, Quaternion turn)
        {
            if (!neighbour || (neighbour.Body.position - at).sqrMagnitude > 256) return false; float Gap(Vector3 local) { var q = at + turn * local; return (neighbour.Shell.ClosestPoint(q) - q).magnitude; }
            float a = Gap(next.scoop), b = Gap(next.teeth); return a < 1 && a < Gap(was.scoop) || b < .25f && b < Gap(was.teeth) + 1e-4f;
        }
        void Bang(float loud) { if (knockWait > 0) return; knockWait = .22f; Knock = Mathf.Clamp01(loud); Knocks++; }

        /// <summary>Tracks as on the bulldozer: springs on the ground, and a belt that grips.</summary>
        float Ride(float h, float weight)
        {
            float wantL = Mathf.Clamp(Throttle + Turn * .7f, -1, 1), wantR = Mathf.Clamp(Throttle - Turn * .7f, -1, 1), pull = 0, support = 0;
            Vector3 ahead = Body.rotation * Vector3.forward; ahead.y = 0; ahead.Normalize(); var across = Vector3.Cross(Vector3.up, ahead);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 6; i++)
                {
                    load6[i] = along6[i] = grip6[i] = force6[i] = 0; at6[i] = Body.position + Body.rotation * new Vector3(side * Gauge / 2, 0, (i / 5f - .5f) * Contact);
                    float top = Under(at6[i], out _, out bool dirt), sink = top + .04f - at6[i].y; if (sink <= 0) continue;
                    var v = Body.GetPointVelocity(at6[i]); float bearing = weight * (dirt && site.Soil.LooseAt(at6[i]) ? .22f : .5f);
                    load6[i] = Mathf.Clamp(sink * 520000 - v.y * 58000, 0, bearing); along6[i] = Vector3.Dot(v, ahead); grip6[i] = dirt ? .85f : .72f; support += load6[i];
                    Body.AddForceAtPosition(Vector3.up * load6[i] - across * (Mathf.Clamp(Vector3.Dot(v, across) / .15f, -1, 1) * .5f * load6[i]), at6[i] + Vector3.up * .1f);
                }
                const int Parts = 12; float speed = side < 0 ? BeltL : BeltR, want = (side < 0 ? wantL : wantR) * TopSpeed;
                for (int k = 0; k < Parts; k++)
                {
                    float ground = 0; for (int i = 0; i < 6; i++) { float f = Mathf.Clamp((speed - along6[i]) / .22f, -1, 1) * grip6[i] * load6[i]; ground += f; force6[i] += f / Parts; }
                    float room = want == 0 || want * speed < 0 ? 110000 : Mathf.Min(Power / 2 / Mathf.Max(Mathf.Abs(speed), .25f), 103000); speed += (Mathf.Clamp((want - speed) * 140000, -room, room) - ground) / 4200 * (h / Parts);
                }
                for (int i = 0; i < 6; i++) { Body.AddForceAtPosition(ahead * force6[i], at6[i] + Vector3.up * .1f); pull += Mathf.Abs(force6[i]); }
                if (side < 0) BeltL = speed; else BeltR = speed;
            }
            // Governor: full speed while it works, and back to idle by itself after a few seconds without a lever
            float drive = Mathf.Max(Mathf.Abs(wantL), Mathf.Abs(wantR)); bool busy = Flow > .03f || drive > .02f; idle = busy ? 0 : idle + h;
            float work = Mathf.Clamp01(Mathf.Max(Flow * (.25f + Mathf.InverseLerp(20000, 120000, DigForce)) + (blocked > 0 ? .5f : 0), drive * (.3f + pull / 220000))); Strain = Mathf.Lerp(Strain, work, 1 - Mathf.Exp(-h / .15f));
            float goal = !Driven ? LowIdle : idle < 3.5f ? Rated - 190 * Strain : AutoIdle; Revs = Mathf.Lerp(Revs, goal, 1 - Mathf.Exp(-h / (goal > Revs ? .28f : .4f)));
            knockWait -= h; return support;
        }

        /// <summary>Cars and walls that the bucket works against.</summary>
        void Work(float h)
        {
            var at = Body.position + Body.rotation * now.scoop; var turn = Body.rotation * now.bucket; var v = (at - lastScoop) / h; lastScoop = at; BucketSpeed = v.magnitude; wait -= h; if (v.sqrMagnitude > 400) return;
            bool pushing = v.sqrMagnitude > .02f || new Vector4(Swing, Lift, Fold, Curl).sqrMagnitude > .01f || Throttle != 0; if (!pushing) { effort = 0; return; }
            ParkedCarManager.PreparePush(bucketBack, v * h);
            int n = Physics.OverlapBoxNonAlloc(at + v.normalized * .15f, new Vector3(.8f, .62f, .95f), touched, turn, Player.World, QueryTriggerInteraction.Ignore); Piece target = null; float near = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var c = touched[i]; if (c.attachedRigidbody is { } r && Mine(r)) continue;
                if (c.TryGetComponent(out BreakableBuilding shell)) { if (!shell.sturdy) shell.Prepare(); continue; }
                if (!c.TryGetComponent(out Piece p)) continue;
                if (p.IsBroken) { if (p.Resting) p.Thaw(); continue; }
                if (!p.Structure || p.Structure.Building && p.Structure.Building.sturdy) continue;
                float d = (p.Box.ClosestPoint(at) - at).sqrMagnitude; if (d < near) { near = d; target = p; }
            }
            if (!target || SessionManager.IsReplica) { effort = Mathf.Max(0, effort - h); return; }
            if (effort == 0) Bang(Mathf.Clamp(v.magnitude / 3, .3f, 1)); blocked = .1f; effort += h; if (wait > 0 || effort < .3f) return;
            wait = .28f; WallHits++; Bang(.8f); var point = target.Box.ClosestPoint(at); var way = v.sqrMagnitude > .01f ? v.normalized : turn * Vector3.forward; float tough = Mathf.Max(.5f, target.Structure.crushResistance);
            // It digs the wall out a bite at a time; posts and floors take a few bites
            if (target.Wall) target.Wall.Hit(point - way * .3f, 1.9f, 2.8f * BreakableWall.FragmentHealth / tough, 1.6f); else target.TakeDamage(75 / tough, way * 1.5f);
        }
        Vector3 lastScoop;

        // ---- the soil ----
        readonly Vector3[] lastPos = new Vector3[9]; readonly Quaternion[] lastRot = new Quaternion[9]; float low = float.MinValue; bool soilPlaced;
        void TellSoil(float dt)
        {
            var soil = site.Soil; var p = transform.TransformPoint(now.pin); var r = transform.rotation * now.bucket; var teeth = transform.TransformPoint(now.teeth); placed = true;
            if ((p - lastPos[8]).sqrMagnitude > 4) soilPlaced = false; bool jump = !soilPlaced; if (jump) { soil.ForgetReactions(); smoothPush = Vector3.zero; }
            DirtSim.Collider Moving(int i, Vector3 at, Quaternion turn, Vector3 half)
            {
                if (jump) { lastPos[i] = at; lastRot[i] = turn; } var d = turn * Quaternion.Inverse(lastRot[i]); if (d.w < 0) d = new Quaternion(-d.x, -d.y, -d.z, -d.w);
                var c = new DirtSim.Collider { centre = lastPos[i], rotation = lastRot[i], extent = half, velocity = (at - lastPos[i]) / dt, spin = new Vector3(d.x, d.y, d.z) * (2 / dt), shape = DirtSim.Box, friction = .4f }; lastPos[i] = at; lastRot[i] = turn; return c;
            }
            for (int i = 0; i < Walls.Length; i++) soil.colliders[i] = Moving(i, p + r * Walls[i].at, r * Walls[i].turn, Walls[i].half);
            // Packed soil grips the curved back. Keep the lip and cheeks free to discharge.
            float packed = Mathf.InverseLerp(350, 1350, Load) * Mathf.Clamp01(Vector3.Dot(r * Vector3.down, Vector3.up));
            for (int i = 1; i <= 3; i++) soil.colliders[i].friction = .4f + .16f * packed;
            soil.hold = Moving(8, p + r * HoldAt, r, HoldHalf); soil.holding = true; soil.colliderCount = Walls.Length; soilPlaced = true;
            // Ground turns into grains only while the bucket is close to it
            var middle = transform.TransformPoint(now.scoop); float deepest = Mathf.Min(teeth.y, middle.y - .9f), top = Mathf.Max(teeth.y, p.y, middle.y + .9f), ground = site.Contains(middle) ? soil.TopAt(middle) : transform.position.y;
            bool digs = deepest < ground + .8f; soil.near = digs ? 3.2f : -1; soil.far = 4.6f; soil.level = deepest - .7f; if (Driven && DigForce > 3000) soil.Loosen(1.2f);      // steep sides and heaps left behind run down
            // The grid is 8 m high: the bucket is always inside, and as much of the ground under it as fits
            float want = Mathf.Max(Mathf.Min(deepest, ground) - 1, top + .5f - 8); low = jump ? want : Mathf.MoveTowards(low, want, 7 * dt); soil.focus = new Vector3(middle.x, low + 3.6f, middle.z);
        }
        float owed, lastLoad;
        void WorkDust(float dt)
        {
            var dust = DustEmitter.Instance; if (!dust || !Driven || !soilPlaced) return; var scoop = transform.TransformPoint(now.scoop); if (!site.Contains(scoop)) return;
            float ground = site.Soil.TopAt(scoop); bool digs = DigForce > 9000 && transform.TransformPoint(now.teeth).y < ground + .1f, pours = Load < lastLoad - 300 * dt && scoop.y > ground + .6f; lastLoad = Load;
            owed += dt * (digs ? 5 * Mathf.Clamp01(DigForce / 60000) : pours ? 9 : 0);
            for (; owed > 1; owed--) { var at = new Vector3(scoop.x, ground + .25f, scoop.z) + new Vector3(UnityEngine.Random.Range(-.7f, .7f), 0, UnityEngine.Random.Range(-.7f, .7f)); dust.Earth(at, new Vector3(UnityEngine.Random.Range(-.5f, .5f), UnityEngine.Random.Range(.3f, .8f), UnityEngine.Random.Range(-.5f, .5f)), UnityEngine.Random.Range(.7f, 1.6f), UnityEngine.Random.Range(.8f, 1.8f), .28f); }
        }

        // ---- camera and instruments ----
        internal void Cab(bool on) { cab = on; eye = Vector3.zero; lookYaw = lookPitch = 0; }
        float lookYaw, lookPitch; Vector3 eye;
        void LateUpdate()
        {
            glass.SetActive(!(cab && Driver)); if (!Driver || !Driver.fly) return; var view = Driver.fly.transform; var lens = view.GetComponentInChildren<Camera>(); var up = Quaternion.Euler(0, transform.eulerAngles.y + angle.x, 0); var bucket = transform.TransformPoint(now.scoop);
            if (cab)
            {
                var head = transform.TransformPoint(now.house * new Vector3(-.88f, 2.38f, .55f)); var to = Quaternion.Inverse(transform.rotation * now.house) * (bucket - head); float pitch = Mathf.Clamp(Mathf.Atan2(-to.y, Mathf.Max(to.z, 1)) * Mathf.Rad2Deg * .75f, -25, 42);
                view.SetPositionAndRotation(head, transform.rotation * now.house * Quaternion.Euler(pitch + lookPitch, lookYaw + 5, 0)); if (lens) lens.fieldOfView = 68; return;
            }
            var aimAt = Vector3.Lerp(transform.position + Vector3.up * 2.4f, bucket, .6f); var back = up * Quaternion.Euler(27 + lookPitch, 24 + lookYaw, 0) * Vector3.back; float far = 9.8f;
            int n = Physics.SphereCastNonAlloc(aimAt, .3f, back, hits, far, Player.World, QueryTriggerInteraction.Ignore); for (int i = 0; i < n; i++) if (!(hits[i].collider.attachedRigidbody is { } r && Mine(r)) && hits[i].distance > 0) far = Mathf.Min(far, hits[i].distance);
            var want = aimAt + back * Mathf.Max(far, 4.5f); eye = eye == Vector3.zero ? want : Vector3.Lerp(eye, want, 1 - Mathf.Exp(-7 * Time.deltaTime)); view.SetPositionAndRotation(eye, Quaternion.LookRotation(aimAt - eye)); if (lens) lens.fieldOfView = 55;
        }
        public override void DrawHud(float sw, float sh)
        {
            float speed = Mathf.Abs(Vector3.Dot(Body.linearVelocity, transform.forward)) * 3.6f, teeth = transform.TransformPoint(now.teeth).y - transform.position.y;
            Ui.Over(new Rect(0, sh - 112, sw, 36), $"320D     {Revs:0} rpm     {speed:0.0} km/h     Teeth {teeth:+0.0;-0.0;0.0} m     Bucket {Load / 1000:0.0} t", Ui.Body, Ui.Cream, TextAnchor.MiddleCenter);
            Ui.Over(new Rect(0, sh - 70, sw, 36), $"Mouse swing and boom     {Keys.Label(Bind.StickIn)} / {Keys.Label(Bind.StickOut)} stick in / out     Wheel or {Keys.Label(Bind.ToolUp)} / {Keys.Label(Bind.ToolDown)} bucket     {DriveKeys} drive     {Keys.Label(Bind.LookAround)} look     {Keys.Label(Bind.Cab)} cab     {Keys.Label(Bind.RecoverMachine)} recover     {Keys.Label(Bind.Use)} climb out", Ui.Body, Ui.Fade(Ui.Cream, .75f), TextAnchor.MiddleCenter);
        }
    }
}
