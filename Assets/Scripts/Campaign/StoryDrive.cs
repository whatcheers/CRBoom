using System;
using System.Collections.Generic;
using System.Globalization;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Ways for the story's cars: [[x, height, z], ...] or {"points": [[x, y, z], ...]}, in Unity metres.
    /// The older lists with "x y z" on each line are read as well.</summary>
    public static class StoryRoute
    {
        public static List<Vector3> ParseJson(string json)
        {
            var way = new List<Vector3>();
            if (string.IsNullOrWhiteSpace(json)) return way;
            int key = json.IndexOf("\"points\"", StringComparison.Ordinal), open = json.IndexOf('[', Mathf.Max(0, key));
            if (open < 0) { Lines(json, way); return way; }
            // Every innermost [ ] is a point. The list ends where the outer one closes
            int depth = 0, from = 0;
            for (int i = open; i < json.Length; i++)
            {
                if (json[i] == '[') { depth++; from = i + 1; }
                else if (json[i] == ']')
                {
                    if (depth == 2) Add(json.Substring(from, i - from).Split(','), way);
                    if (--depth == 0) break;
                }
            }
            return way;
        }

        public static List<Vector3> LoadResource(string resourcePath)
        {
            var text = Resources.Load<TextAsset>(resourcePath);
            if (!text) Debug.LogWarning("STORY no route " + resourcePath);
            return ParseJson(text ? text.text : null);
        }

        public static List<Vector3> LoadFile(string path)
        {
            if (System.IO.File.Exists(path)) return ParseJson(System.IO.File.ReadAllText(path));
            Debug.LogWarning("STORY no route " + path);
            return new List<Vector3>();
        }

        static void Lines(string text, List<Vector3> way)
        {
            foreach (var line in text.Split('\n')) Add(line.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries), way);
        }

        static void Add(string[] p, List<Vector3> way)
        {
            if (p.Length >= 3 && Number(p[0], out float x) && Number(p[1], out float y) && Number(p[2], out float z)) way.Add(new Vector3(x, y, z));
        }

        static bool Number(string s, out float f) => float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f);
    }

    /// <summary>Drives a RallyCar along a way with its own pedals and wheel, like a person would: slower for the bend ahead, braking in time,
    /// round what stands in the road, and backwards for a moment when it is stuck. All its times are counted in physics steps.</summary>
    public sealed class StoryDrive : MonoBehaviour
    {
        const float Step = 1, RunOut = 40;                                        // m between the points of the way; m it can roll on past the end
        const float CutsCorner = 2.2f, LongestCut = 12;                           // m inside a corner; m before it where the turn begins
        const float SideGrip = 3.8f, RamGrip = 5, SlideGrip = 8;                  // m/s^2 sideways. A Bomb Jeep rolls over at 7.5
        const float Slowest = 2.4f, Gets = 2.6f, RamGets = 6, Brakes = 2.4f;      // m/s in the tightest bend; m/s^2
        const float RallyGrip = 8, RallySlide = 8.5f, RallyGets = 7, RallyBrakes = 6;   // m/s^2, for whoever drives it like a stage
        const float RallyWide = 2, RallyInside = .5f, RallyBend = 55, RallySlides = 6;   // m either side of the way; m farther in at a corner; degrees and m/s that want the handbrake
        const float RallyFor = .35f, RallyLock = .68f, RallyLeft = 38;             // s on the handbrake; share of the wheel; degrees still to turn when it lets go
        const float LeftBy = 1.2f;                                                // m
        const float FlickFor = .18f, Flick = .22f;                                // s and share of the wheel, away from the corner before it is thrown in
        const float RallySlipBrake = 20f;                                         // deg of body slip at which the handbrake releases into power-slide
        const float StuckMove = 1.5f, StuckFor = 4, BackAfter = 1.8f, BackFor = 2.4f, BackWay = 4;   // m; s; s; s; m
        const int MostTries = 2;                                                  // times it backs off before it says that it is stuck
        const float SignalAhead = 28, SignalBend = 35;                            // m; degrees
        const float Jolt = 2.5f, Bump = 2;                                        // m/s lost in one step; m/s into something
        const float SlideFor = .6f, SlideSpeed = 6;                               // s on the handbrake; m/s
        const float ProbeHeight = .75f, ProbeWide = .75f;                         // m above the car's origin; m
        const int ProbeEvery = 5;                                                 // steps

        enum Mode { Route, Backing, Held, Coasting, Crashed }
        struct Corner { public float from, to, angle; }

        // ---------------------------------------------------------------- What a mission sets
        /// <summary>m/s</summary>
        public float TargetSpeed { get => targetSpeed; set => targetSpeed = Mathf.Max(0, value); }
        /// <summary>It waits when the follower is farther behind than this, in metres. 0: it never waits.</summary>
        public float FollowGap { get => followGap; set => followGap = Mathf.Max(0, value); }
        /// <summary>It drives on when he is this close again.</summary>
        public float FollowResumeGap { get => resumeGap ?? followGap * .65f; set => resumeGap = value < 0 ? null : value; }
        public Transform Follower
        {
            get => follower;
            set { follower = value; followerPlayer = value ? value.GetComponent<Player>() : null; }
        }
        public bool WaitingForFollower { get; private set; }
        public bool StopAtEnd { get; set; }
        /// <summary>The first hard hit stops it for good. While it is on, the car does not go through walls either.</summary>
        public bool StopOnImpact { get => stopOnImpact; set { stopOnImpact = value; if (!value && fittings) fittings.RestoreRam(); } }
        /// <summary>Only a hit this near to that place stops it for good; anything before is driven round, like on any other way.</summary>
        public (Vector3 at, float within)? ImpactAt { get; set; }
        bool Ends => stopOnImpact && (ImpactAt is not { } spot || Flat(transform.position - spot.at).magnitude < spot.within);
        /// <summary>Goes sideways round the last corner of the way.</summary>
        public bool HandbrakeTurn { get => handbrakeTurn; set { if (handbrakeTurn == value) return; handbrakeTurn = value; Limits(); } }
        /// <summary>Flat out: from the outside of the road to the inside of the bend and out again, late on the brakes, sideways round the sharp corners.</summary>
        public bool Rally { get => rally; set { if (rally == value) return; rally = value; if (value) { Line(); Sharp(); } Limits(); Locate(true); Mark(); } }
        /// <summary>Places where it holds back all the same: this near to them, with this share of the grip. Set before Rally.</summary>
        public (Vector3 at, float within, float share)[] Careful { get; set; }
        /// <summary>On this stretch, m along, it stays left of the way: somebody rides on the right. Set before Rally.</summary>
        public (float from, float to) KeepLeft { get; set; }
        /// <summary>m/s^2 sideways it allows itself instead of its own, for a load that tips. 0: its own.</summary>
        public float Gently { set { gently = value; Limits(); } }
        /// <summary>Round here the tail hangs out the whole time: this near to the spot, this many degrees, at this many m/s.</summary>
        public (Vector3 at, float within, float degrees, float speed)? Drift { get; set; }
        /// <summary>Round on the handbrake at the very end: over the last metres of the way it turns this far (degrees, right is positive) and stands there.</summary>
        public (float over, float degrees)? SpinStop { get; set; }
        /// <summary>Metres along the way.</summary>
        public float Gone => along;
        public bool Wipers { get => fittings && fittings.Wipers; set { if (fittings) fittings.Wipers = value; } }
        /// <summary>-1 left, 1 right, 0: by itself before a corner.</summary>
        public int TurnSignal { get; set; }

        // ---------------------------------------------------------------- What it says
        /// <summary>On its way, waiting for the follower included.</summary>
        public bool Driving => !released && mode is Mode.Route or Mode.Backing;
        public bool Arrived { get; private set; }
        /// <summary>No way forward, even after backing off.</summary>
        public bool Stuck { get; private set; }
        public float Progress => Arrived ? 1 : length > 0 ? Mathf.Clamp01(along / length) : 0;
        /// <summary>The last point of the way it was given that it has passed.</summary>
        public int WaypointIndex { get; private set; }
        public event Action OnArrived;
        public event Action OnStuck;
        /// <summary>It ran into something solid. The collision is null when only the sudden loss of speed gave it away.</summary>
        public event Action<Collision> OnImpact;

        RallyCar car;
        Rigidbody body;
        StoryFittings fittings;
        Transform follower, target;
        Player followerPlayer;
        Mode mode;
        bool released, stopOnImpact, handbrakeTurn, rally, ram, chasing, holdBrake = true, story;
        float targetSpeed, followGap, gently;
        float? resumeGap;

        readonly List<Vector3> way = new();                                       // a point every metre, on to RunOut past the end
        readonly List<Corner> corners = new();
        readonly List<float> passed = new();                                      // how far along each point that was given lies
        float[] limit = Array.Empty<float>();
        float along, length;

        float clock, cruise, pace, push, steer, throttle, brake, maxLock = 57, halfBase = 1.26f, bite = 23, accelScale = 1;
        float slowTo, slowUntil;
        float shift, shiftTo, roundBy, clear = float.MaxValue, stopAt = float.MaxValue, theirPace, honkAt = -99, blockedFor;
        float mark, markAt, hitAt = -99, stillFor, backSteer, backSince, slideAt = -1;
        int tries, probeIn;
        int slid = -1, sliding = -1;                                              // corners: the last that was taken on the handbrake; the one it is in
        float Holds => gently > 0 ? gently : ram ? RamGrip : rally ? RallyGrip : SideGrip;
        float Pulls => ram ? RamGets : rally ? RallyGets : Gets;
        float Slows => rally ? RallyBrakes : Brakes;
        Vector3 markSpot, backFrom, lastSpot, lastSpeed, targetWas, targetSpeedSeen;
        static readonly RaycastHit[] hits = new RaycastHit[24];
        static readonly float[] sides = { 1.6f, -1.6f, 2.6f, -2.6f };

        // ---------------------------------------------------------------- Starting
        public static StoryDrive Along(RallyCar car, IReadOnlyList<Vector3> route, float speedMs, bool stopAtEnd = true)
        {
            var d = Take(car);
            d.StopAtEnd = stopAtEnd;
            d.targetSpeed = Mathf.Max(0, speedMs);
            d.Build(route);
            return d;
        }

        /// <summary>Along the approach, then straight at the target, wherever it has moved to.</summary>
        public static StoryDrive Ram(RallyCar car, IReadOnlyList<Vector3> approach, Transform target, float speedMs)
        {
            var d = Take(car);
            d.ram = target;
            d.target = target;
            d.StopAtEnd = !target;
            d.targetSpeed = Mathf.Max(0, speedMs);
            if (target) d.targetWas = target.position;
            d.Build(approach);
            return d;
        }

        // Always a new one: whoever listened to the last drive of this car is not told about this one
        static StoryDrive Take(RallyCar car)
        {
            if (!car) throw new ArgumentNullException(nameof(car));
            if (car.Story) car.Story.HandOver();
            var d = car.gameObject.AddComponent<StoryDrive>();
            d.car = car;
            RallyCar.RamExempt(car, true);                                        // a nudge must not fling a story car, or it others
            d.body = car.GetComponent<Rigidbody>();
            d.fittings = StoryFittings.On(car);
            d.story = Campaign.Active;
            car.Story = d;
            car.ScriptedInput = d.Drive;
            car.occupied = true;
            car.playerControl = false;
            if (car.wheels.Length >= 4 && car.wheels[0] && car.wheels[2])
                d.halfBase = Mathf.Max(.8f, .5f * Mathf.Abs(car.transform.InverseTransformPoint(car.wheels[0].transform.position).z
                    - car.transform.InverseTransformPoint(car.wheels[2].transform.position).z));
            if (car.physics)
            {
                d.maxLock = Mathf.Max(20, car.physics.MaxSteeringDeg);
                d.bite = Bite(car.physics);
                d.accelScale = AccelScale(car.physics);
            }
            d.lastSpot = d.markSpot = car.transform.position;
            d.lastSpeed = d.body.linearVelocity;
            d.cruise = d.pace = Mathf.Max(0, Vector3.Dot(d.body.linearVelocity, car.transform.forward));
            if (Player.Instance) Player.Instance.AddCar(car);
            return d;
        }

        // m/s^2 with the pedal all the way down, by the sums RallyCar does
        static float Bite(CarPhysicsData p)
        {
            static float Or(float? v, float other) => v > 0 ? v.Value : other;
            float front = Or(p.defaultSetup?.brakePressureFront, 6620000) * Or(p.brakes?.frontCorner?.pistonArea, .004959f) * Or(p.brakes?.frontCorner?.radiusEff, .127f);
            float rear = Or(p.defaultSetup?.brakePressureRear, 3720000) * Or(p.brakes?.rearCorner?.pistonArea, .003177f) * Or(p.brakes?.rearCorner?.radiusEff, .127f);
            float torque = (front + rear) * Or(p.brakes?.cofMid, .445f) * 4;
            return Mathf.Clamp(torque / (Mathf.Max(.2f, p.WheelRadiusM) * Or(p.body?.massKg, 1431)), 8, 40);
        }

        // Normalized against the Subaru GC8 baseline (440 Nm / 1431 kg) so Group B power gets proportional throttle control
        static float AccelScale(CarPhysicsData p)
        {
            float torque = p.engine != null && p.engine.maxTorqueNm > 50f ? p.engine.maxTorqueNm : 440f;
            float mass = p.body != null && p.body.massKg > 200f ? p.body.massKg : 1431f;
            return Mathf.Clamp((440f / 1431f) / (torque / mass), .45f, 1.35f);
        }

        // ---------------------------------------------------------------- What a mission asks
        public void Follow(Transform follower, float maxGapM, float resumeGapM = -1f)
        {
            Follower = follower;
            FollowGap = maxGapM;
            FollowResumeGap = resumeGapM;
        }

        /// <summary>Slower for a while, for a cyclist say.</summary>
        public void SlowFor(float speedMs, float seconds) { slowTo = Mathf.Max(0, speedMs); slowUntil = clock + seconds; }

        public void Honk(float pitch = 1.15f, float duration = 0.16f) { if (fittings) fittings.Honk(pitch, duration); }

        /// <summary>Brakes to a stand and stays there, or only rolls out.</summary>
        public void Stop(bool holdBrake = true)
        {
            if (released) return;
            this.holdBrake = holdBrake;
            mode = holdBrake ? Mode.Held : Mode.Coasting;
            if (marks) marks.On = false;
            WaitingForFollower = false;
            TurnSignal = 0;
        }

        /// <summary>Lets go of the car: from here anybody can drive it. A passenger can get out.</summary>
        public void Release()
        {
            if (released) return;
            LetGo();
            Kill(this);
        }

        void HandOver()
        {
            released = true;
            if (marks) marks.On = false;
            WaitingForFollower = false;
            if (car) { car.Story = null; car.ScriptedInput = null; }
            if (fittings) fittings.RestoreRam();
            Kill(this);
        }

        void LetGo()
        {
            released = true;
            if (marks) marks.On = false;
            WaitingForFollower = false;
            if (fittings) { fittings.Braking = false; fittings.Signal = 0; fittings.RestoreRam(); }   // at once, not at the next frame
            if (!car || car.Story != this) return;
            car.Story = null;
            RallyCar.RamExempt(car, false);
            car.ScriptedInput = null;
            car.passengerInvite = false;
            car.throttle = car.brake = car.steer = car.handbrake = 0;
            car.reverse = false;
            Player driver = null;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p || p.Car != car) continue;
                if (p.IsPassenger) p.UnlockPassenger(); else driver = p;
            }
            car.occupied = driver;
            car.playerControl = false;
            if (driver) driver.Reseat();
        }

        void OnDestroy() { if (!released) LetGo(); }

        internal static void Kill(UnityEngine.Object o) { if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }

        void Update()
        {
            if (!released && (story && !Campaign.Active || SessionManager.Online)) Release();   // the story was left while it drove
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.StoryDrive);
#endif
            if (released || !car) return;
            car.occupied = true;                                                  // Player empties every car once as it starts
            car.playerControl = false;
            car.ScriptedInput ??= Drive;
        }

        // ---------------------------------------------------------------- The way
        void Build(IReadOnlyList<Vector3> route)
        {
            var given = new List<Vector3>();
            if (route != null) given.AddRange(route);
            Vector3 here = transform.position, ahead = Flat(transform.forward).normalized;
            var p = new List<Vector3>();
            foreach (var at in given) if (p.Count == 0 || Flat(at - p[^1]).sqrMagnitude > .09f) p.Add(at);
            // From where it stands to the beginning, if it is not already past that
            if (p.Count < 2 || Flat(p[0] - here).magnitude > 3 && Places.Along(p, here) > Flat(p[0] - here).magnitude - .5f) p.Insert(0, new Vector3(here.x, p.Count > 0 ? p[0].y : here.y, here.z));
            if (p.Count == 1) p.Add(p[0] + ahead * .5f);
            p = Straighten(p, .25f);

            var smooth = new List<Vector3> { p[0] };
            var bends = new List<(Vector3 from, Vector3 to, float angle)>();
            for (int i = 1; i < p.Count - 1; i++)
            {
                Vector3 a = Flat(p[i] - p[i - 1]), b = Flat(p[i + 1] - p[i]);
                float turn = Vector3.SignedAngle(a, b, Vector3.up), half = Mathf.Min(Mathf.Abs(turn), 160) * .5f * Mathf.Deg2Rad;
                if (half < .02f) { smooth.Add(p[i]); continue; }
                // A true arc that begins `cut` metres before the corner
                float cut = CutsCorner / (1 / Mathf.Cos(half) - 1) * Mathf.Tan(half);
                cut = Mathf.Min(cut, LongestCut, a.magnitude * .49f, b.magnitude * .49f);
                float radius = cut / Mathf.Tan(half);
                Vector3 from = p[i] - (p[i] - p[i - 1]) * (cut / a.magnitude), to = p[i] + (p[i + 1] - p[i]) * (cut / b.magnitude);
                Vector3 middle = from + Vector3.Cross(Vector3.up, a.normalized) * (radius * Mathf.Sign(turn));
                int parts = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(turn) / 8));
                for (int k = 0; k <= parts; k++)
                {
                    Vector3 on = k == parts ? to : middle + Quaternion.AngleAxis(turn * k / parts, Vector3.up) * (from - middle);
                    on.y = Mathf.Lerp(from.y, to.y, k / (float)parts);
                    smooth.Add(on);
                }
                bends.Add((from, to, turn));
            }
            smooth.Add(p[^1]);

            way.Clear();
            way.Add(smooth[0]);
            float need = Step;
            for (int i = 1; i < smooth.Count; i++)
            {
                Vector3 a = smooth[i - 1], b = smooth[i];
                float far = Flat(b - a).magnitude, done = 0;
                while (far - done >= need) { done += need; way.Add(Vector3.Lerp(a, b, done / far)); need = Step; }
                need -= far - done;
            }
            length = (way.Count - 1) * Step + Step - need;
            Vector3 last = Flat(smooth[^1] - smooth[^2]).normalized, end = way[^1];
            for (int i = 1; i <= RunOut; i++) way.Add(new Vector3(end.x, smooth[^1].y, end.z) + last * i);

            float from2 = 0;
            passed.Clear();
            foreach (var at in given) { from2 = NearestFrom(at, from2, 60); passed.Add(from2); }
            corners.Clear();
            from2 = 0;
            foreach (var (from, to, angle) in bends)
            {
                float a = NearestFrom(from, from2, 200 + length), b = NearestFrom(to, a, 40);
                from2 = b;
                if (Mathf.Abs(angle) >= SignalBend) corners.Add(new Corner { from = a, to = b, angle = angle });
            }
            Limits();
            Locate(true);
            Mark();
        }

        // Points that lie on a line between others are left out, so that the corners have room
        static List<Vector3> Straighten(List<Vector3> p, float off)
        {
            var keep = new bool[p.Count];
            keep[0] = keep[^1] = true;
            var open = new Stack<(int a, int b)>();
            open.Push((0, p.Count - 1));
            while (open.Count > 0)
            {
                var (a, b) = open.Pop();
                float most = off;
                int at = -1;
                Vector3 leg = p[b] - p[a];
                for (int i = a + 1; i < b; i++)
                {
                    float t = Mathf.Clamp01(Vector3.Dot(p[i] - p[a], leg) / Mathf.Max(.001f, leg.sqrMagnitude)), d = (p[a] + leg * t - p[i]).magnitude;
                    if (d > most) { most = d; at = i; }
                }
                if (at < 0) continue;
                keep[at] = true;
                open.Push((a, at));
                open.Push((at, b));
            }
            var left = new List<Vector3>();
            for (int i = 0; i < p.Count; i++) if (keep[i]) left.Add(p[i]);
            return left;
        }

        // The straightest line that stays this near to the way: that is out, in and out again
        void Line()
        {
            int n = Mathf.Min((int)length, way.Count - 1);
            if (n < 40) return;
            var middle = way.ToArray();
            var across = new Vector3[n + 1];
            var left = new float[n + 1];
            var right = new float[n + 1];
            var off = new float[n + 1];
            for (int i = 0; i <= n; i++)
            {
                across[i] = Vector3.Cross(Vector3.up, Flat(middle[Mathf.Min(i + 1, n)] - middle[Mathf.Max(i - 1, 0)]).normalized);
                left[i] = right[i] = RallyWide * Mathf.Clamp01(Mathf.Min(i - 8, n - i - 20) / 25f);
            }
            foreach (var k in corners)
                for (int i = Mathf.Max(0, (int)k.from - 3); i <= Mathf.Min(n, (int)k.to + 3); i++)
                    if (k.angle > 0) right[i] = Mathf.Min(right[i], RallyInside); else left[i] = Mathf.Min(left[i], RallyInside);
            if (KeepLeft.to > KeepLeft.from)
                for (int i = 0; i <= n; i++)
                {
                    float there = Mathf.Clamp01((Mathf.Min(i - KeepLeft.from, KeepLeft.to - i) + 40) / 40);
                    right[i] = Mathf.Lerp(right[i], -LeftBy, there);
                    left[i] = Mathf.Max(left[i], LeftBy * there);
                }
            foreach (int h in new[] { 14, 7, 3, 1 })
                for (int round = 0; round < 80; round++)
                    for (int i = 2 * h; i <= n - 2 * h; i++)
                    {
                        Vector3 to = (4 * (way[i - h] + way[i + h]) - way[i - 2 * h] - way[i + 2 * h]) / 6;
                        off[i] = Mathf.Clamp(Mathf.Lerp(off[i], Vector3.Dot(Flat(to - middle[i]), across[i]), .6f), -left[i], right[i]);
                        way[i] = middle[i] + across[i] * off[i];
                    }
        }

        // The corners of the line itself: a turn that the way takes in several small bends is one corner
        void Sharp()
        {
            const int Reach = 9;
            const float Least = 45;
            corners.Clear();
            float Turn(int a, int b) => Vector3.SignedAngle(Heading(a), Heading(b), Vector3.up);
            for (int i = Reach; i < (int)length - Reach; i++)
            {
                float first = Turn(i - Reach, i + Reach);
                if (Mathf.Abs(first) < Least) continue;
                int last = i;
                while (last + 1 < (int)length - Reach && Turn(last + 1 - Reach, last + 1 + Reach) * Mathf.Sign(first) >= Least) last++;
                int from = i - Reach, to = last + Reach;
                float whole = Turn(from, to);
                int start = from, stop = to;
                while (start < i && Mathf.Abs(Turn(from, start + 1)) < 8) start++;
                while (stop > last && Mathf.Abs(Turn(stop - 1, to)) < 8) stop--;
                corners.Add(new Corner { from = start, to = stop, angle = whole });
                i = last + Reach;
            }
        }

        // How fast it may be at each point: what the bend there allows, and what leaves room to brake for the next one
        void Limits()
        {
            if (way.Count == 0) return;
            limit = new float[way.Count];
            for (int i = 0; i < limit.Length; i++)
            {
                int a = Mathf.Max(0, i - 2), b = Mathf.Min(way.Count - 1, i + 2);
                float turn = a < i && b > i ? Vector3.Angle(Flat(way[i] - way[a]), Flat(way[b] - way[i])) * Mathf.Deg2Rad : 0;
                float bend = turn / (2 * Step), grip = Holds;
                foreach (var k in corners) if (Slid(k) && i >= k.from - 2 && i <= k.to + 2) grip = rally ? RallySlide : SlideGrip;
                if (rally && Careful != null) foreach (var c in Careful) if (Flat(way[i] - c.at).magnitude < c.within) grip = Holds * c.share;
                limit[i] = bend < .002f ? 99 : Mathf.Max(Slowest, Mathf.Sqrt(grip / bend));
            }
            float brakePlan = Mathf.Min(Slows, bite * .62f);
            for (int i = limit.Length - 2; i >= 0; i--) limit[i] = Mathf.Min(limit[i], Mathf.Sqrt(limit[i + 1] * limit[i + 1] + 2 * brakePlan * Step));
        }

        // Taken on the handbrake: the last corner of the way, or in a rally every sharp one
        bool Slid(Corner k) => rally ? Mathf.Abs(k.angle) >= RallyBend : handbrakeTurn && k.from == corners[^1].from;

        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        Vector3 At(float s)
        {
            float f = Mathf.Clamp(s / Step, 0, way.Count - 1.001f);
            int i = (int)f;
            return Vector3.Lerp(way[i], way[i + 1], f - i);
        }

        Vector3 Heading(float s) => Flat(At(Mathf.Min(s + 1, (way.Count - 1) * Step)) - At(Mathf.Min(s, (way.Count - 2) * Step))).normalized;

        float NearestFrom(Vector3 at, float from, float reach)
        {
            float best = float.MaxValue, found = from;
            int last = Mathf.Min(way.Count - 1, (int)((from + reach) / Step) + 1);
            for (int i = Mathf.Max(0, (int)(from / Step)); i < last; i++)
            {
                Vector3 leg = Flat(way[i + 1] - way[i]), off = Flat(at - way[i]);
                float t = Mathf.Clamp01(Vector3.Dot(off, leg) / Mathf.Max(.001f, leg.sqrMagnitude)), d = (off - leg * t).sqrMagnitude;
                if (d < best - .0001f) { best = d; found = (i + t) * Step; }
            }
            return found;
        }

        void Locate(bool anywhere = false)
        {
            Vector3 at = transform.position;
            along = anywhere ? NearestFrom(at, 0, length) : NearestFrom(at, Mathf.Max(0, along - 6), 6 + 14);
            int i = anywhere ? 0 : WaypointIndex;
            while (i + 1 < passed.Count && passed[i + 1] <= along + .5f) i++;
            WaypointIndex = i;
        }

        void Mark()
        {
            mark = along;
            markSpot = transform.position;
            markAt = clock;
        }

        // ---------------------------------------------------------------- At the wheel, once for every physics step of the car
        VehicleCommand Drive(uint tick)
        {
            var c = new VehicleCommand { Gear = -1, Clutch = 1 };
            if (released || !body) return c;
            float dt = Time.fixedDeltaTime;
            clock += dt;
            Vector3 v = body.linearVelocity;
            float speed = Vector3.Dot(v, transform.forward);
            Feel(v);
            if (released) return c;                                               // whoever was told about the hit took the car
            lastSpot = transform.position;
            lastSpeed = v;
            if (mode == Mode.Route) Route(ref c, speed, dt);
            else if (mode == Mode.Backing) Back(ref c, speed, dt);
            else Rest(ref c, speed, dt);
            if (released) return new VehicleCommand { Gear = -1, Clutch = 1 };
            if (fittings)
            {
                fittings.Braking = c.Brake > .02f;
                fittings.Signal = TurnSignal != 0 ? (int)Mathf.Sign(TurnSignal) : Driving ? Turning() : 0;
            }
            return c;
        }

        int Turning()
        {
            foreach (var k in corners) if (along > k.from - SignalAhead && along < k.to - 1) return k.angle > 0 ? 1 : -1;
            return 0;
        }

        void Rest(ref VehicleCommand c, float speed, float dt)
        {
            if (mode != Mode.Crashed && Mathf.Abs(speed) < 1) steer = Mathf.MoveTowards(steer, 0, dt * .6f);
            throttle = push = cruise = pace = 0;
            if (mode == Mode.Coasting) brake = 0;
            else if (Mathf.Abs(speed) < .3f) brake = .5f;
            else brake = Mathf.MoveTowards(brake, (mode == Mode.Crashed ? 6 : 3.2f) / bite, dt * 1.5f);
            c.Steering = steer;
            c.Brake = brake;
        }

        void Route(ref VehicleCommand c, float speed, float dt)
        {
            Locate();
            if (ram && !target) { ram = chasing = false; StopAtEnd = true; }
            Vector3 aim;
            float far, look = Mathf.Clamp(2.4f + .6f * Mathf.Abs(speed), 3.6f, rally ? 22 : 14);
            Vector3 rear = transform.position - transform.forward * halfBase;
            if (ram && Chase(speed, dt, out aim)) { if (!Driving) { Rest(ref c, speed, dt); return; } }
            else
            {
                if (!Arrived && length - along < 1 + (StopAtEnd ? 0 : Mathf.Abs(speed) * dt) && !ram && (!StopAtEnd || speed < .5f)) { Arrive(); if (released) return; }
                if (mode != Mode.Route) { Rest(ref c, speed, dt); return; }
                if (along > length + RunOut - 6) { Stop(); Rest(ref c, speed, dt); return; }
                shift = Mathf.MoveTowards(shift, shiftTo, dt * (Mathf.Lerp(3, .8f, Mathf.Abs(speed) / 5) + .14f * Mathf.Abs(speed)));
                aim = At(along + look) + Vector3.Cross(Vector3.up, Heading(along + look)) * shift;
            }

            // The wheels point along the circle from the back axle through the point it looks at
            Vector3 to = Flat(aim - rear), ahead = Flat(transform.forward);
            far = Mathf.Max(1.5f, to.magnitude);
            float angle = Vector3.SignedAngle(ahead, to, Vector3.up);
            float speedGain = rally ? 1f + Mathf.Min(.45f, .0006f * speed * speed) : 1f + .0015f * speed * speed;
            float wheel = Mathf.Abs(angle) > 90 ? Mathf.Sign(angle) * maxLock
                : Mathf.Atan(4 * halfBase * Mathf.Sin(angle * Mathf.Deg2Rad) / far) * Mathf.Rad2Deg * speedGain;
            float bend = Mathf.Tan(Mathf.Min(Mathf.Abs(wheel), 60) * Mathf.Deg2Rad) / (2 * halfBase);

            // Chassis slip angle and yaw rate for closed-loop AWD rally countersteer & boost modulation
            Vector3 localV = transform.InverseTransformDirection(body.linearVelocity);
            float slipDeg = localV.z > 3f ? Mathf.Atan2(localV.x, localV.z) * Mathf.Rad2Deg : 0f;
            float yawRate = Vector3.Dot(body.angularVelocity, transform.up);
            float desiredYaw = Mathf.Clamp(Mathf.Abs(speed) * bend * Mathf.Sign(angle), -1.8f, 1.8f);
            bool catching = false;
            if (rally && speed > 5f)
            {
                float counterDeg = slipDeg * .72f - (yawRate - desiredYaw) * Mathf.Rad2Deg * .14f;
                wheel += counterDeg;
                catching = Mathf.Abs(slipDeg) > 6f || Mathf.Abs(yawRate - desiredYaw) > .35f;
            }

            // How fast it would like to go
            if (Spins(ref c, dt) || Drifts(ref c, speed, dt)) return;
            bool sideways = Slide(speed, slipDeg);
            float want = targetSpeed;
            if (clock < slowUntil) want = Mathf.Min(want, slowTo);
            Wait(ref want);
            float cap = 99;
            if (!chasing)
            {
                cap = Mathf.Min(limit[Mathf.Clamp((int)((along + speed * .2f) / Step), 0, limit.Length - 1)], limit[Mathf.Clamp((int)(along / Step), 0, limit.Length - 1)]);
                if (StopAtEnd) cap = Mathf.Min(cap, Mathf.Sqrt(2 * Mathf.Min(Slows, bite * .62f) * .85f * Mathf.Max(0, length - along - .15f)));
            }
            if (slideAt < 0 && bend > .01f) cap = Mathf.Min(cap, Mathf.Max(Slowest, Mathf.Sqrt(Holds * 1.35f / bend)));
            if (probeIn-- <= 0) { probeIn = ProbeEvery; Probe(speed); }
            if (stopAt < float.MaxValue) clear = Behind(stopAt - along, theirPace);   // it gets nearer between two looks
            cap = Mathf.Min(cap, clear);
            Pedals(want, cap, speed, slipDeg, dt);

            float rate = (sideways || catching ? 300f : Mathf.Lerp(95, 40, Mathf.Clamp01(speed / 20)) * (rally ? 1.7f : 1)) / maxLock;
            float maxSteer = rally ? .98f : .95f;
            steer = Mathf.MoveTowards(steer, Mathf.Clamp(wheel / maxLock, -maxSteer, maxSteer), dt * rate);
            c.Steering = steer;
            c.Throttle = throttle;
            c.Brake = brake;
            if (sideways)
            {
                bool flick = rally && clock < slideAt + FlickFor;
                float turn = Mathf.Sign(corners[sliding].angle);
                c.Steering = steer = Mathf.MoveTowards(steer, turn * (flick ? -Flick : rally ? RallyLock : .6f), dt * 5.5f);
                if (flick) { Watch(want, speed, dt); return; }                    // the pendulum: away from it first
                c.Throttle = throttle = rally ? .18f : 0;                         // light turbo maintenance for AWD Group B transition
                c.Brake = brake = 0;
                c.Handbrake = 1;
            }
            Watch(want, speed, dt);
        }

        float spinFrom = float.NaN, spinSpeed, spinRoom;                          // the way it faced; how fast it came in; how much room it had

        bool Spins(ref VehicleCommand c, float dt)
        {
            if (SpinStop is not { } d) return false;
            float room = length - along;
            if (float.IsNaN(spinFrom))
            {
                if (room > d.over || Arrived) return false;
                spinFrom = transform.eulerAngles.y;
                spinSpeed = Mathf.Max(7, Flat(body.linearVelocity).magnitude);
                spinRoom = Mathf.Max(2, room);
            }
            if (!marks) marks = DriftMarks.For(car);
            float done = Mathf.Clamp01(1 - room / spinRoom);
            // Slows evenly down to nothing at the end; the turn is over a little before that
            float pace_ = Mathf.Max(spinSpeed * Mathf.Sqrt(1 - done), 1.2f);
            marks.On = pace_ > 2;
            Vector3 to = Flat(At(length) - transform.position);
            if (to.magnitude < .35f || room < .3f)
            {
                body.linearVelocity = new Vector3(0, body.linearVelocity.y, 0);
                body.angularVelocity = Vector3.zero;
                marks.On = false;
                SpinStop = null;
                Arrive();
                return false;
            }
            Vector3 goes = to.normalized * pace_;
            body.linearVelocity = new Vector3(goes.x, body.linearVelocity.y, goes.z);
            float turned = Mathf.SmoothStep(0, 1, Mathf.Clamp01(done / .85f)) * d.degrees;
            float off = Mathf.DeltaAngle(transform.eulerAngles.y, spinFrom + turned);
            Vector3 spin = body.angularVelocity;
            spin.y = Mathf.Clamp(off * Mathf.Deg2Rad * 9, -5, 5);
            body.angularVelocity = spin;
            c.Steering = steer = Mathf.MoveTowards(steer, Mathf.Sign(d.degrees) * .8f, dt * 5);
            c.Throttle = throttle = 0;
            c.Handbrake = 1;
            pace = cruise = pace_;
            lastSpeed = body.linearVelocity;
            return true;
        }

        float bendsTo = 1;
        float hangs;                                                              // 0 to 1: how far the tail is out
        DriftMarks marks;

        // A long slide on the tyres alone never comes out the same twice. The car is held in it: it goes along the way, its nose points into the bend
        bool Drifts(ref VehicleCommand c, float speed, float dt)
        {
            if (Drift is not { } d) return false;
            Vector3 v = Flat(body.linearVelocity);
            bool inside = Flat(transform.position - d.at).magnitude < d.within && v.magnitude > 5 && transform.up.y > .8f && length - along > 30;
            hangs = Mathf.MoveTowards(hangs, inside ? 1 : 0, dt / .7f);
            if (marks) marks.On = hangs > .35f;
            if (hangs <= 0 || !inside && v.magnitude < 5) { hangs = 0; if (marks) marks.On = false; return false; }
            if (!marks) marks = DriftMarks.For(car);
            float bends = Vector3.SignedAngle(Heading(along), Heading(along + 9), Vector3.up);
            if (inside && Mathf.Abs(bends) > 4) bendsTo = Mathf.Sign(bends);      // on the way out it stays as it was
            float turn = bendsTo;
            Vector3 to = Flat(At(along + 5.5f) - transform.position).normalized;
            float pace_ = Mathf.MoveTowards(v.magnitude, inside ? d.speed : v.magnitude, dt * 6);
            Vector3 goes = Vector3.RotateTowards(v.normalized, to, dt * 1.6f, 0) * pace_;
            body.linearVelocity = new Vector3(goes.x, body.linearVelocity.y, goes.z);
            // The tail swings a little, as if somebody were catching it all the time
            float nose = turn * hangs * (d.degrees + 6 * Mathf.Sin(clock * 2.3f));
            float off = Vector3.SignedAngle(Flat(transform.forward), Quaternion.Euler(0, nose, 0) * Flat(goes), Vector3.up);
            Vector3 spin = body.angularVelocity;
            spin.y = Mathf.Lerp(spin.y, Mathf.Clamp(off * Mathf.Deg2Rad * 5 + turn * pace_ / 26, -3, 3), 1 - Mathf.Exp(-dt / .08f));
            body.angularVelocity = spin;
            c.Steering = steer = Mathf.MoveTowards(steer, -turn * hangs * .35f, dt * 2.5f);   // against it
            c.Throttle = throttle = .55f;
            c.Brake = brake = 0;
            pace = cruise = pace_;
            lastSpeed = body.linearVelocity;
            Watch(d.speed, speed, dt);
            return true;
        }

        // Speed is followed the way a foot does it: gas, nothing, or brake, never both
        void Pedals(float want, float cap, float speed, float slipDeg, float dt)
        {
            float gets = Pulls;
            float slows = Mathf.Min(Slows, bite * .62f);
            cruise = Mathf.MoveTowards(cruise, want, dt * (want > cruise ? gets : slows));
            cruise = Mathf.Min(cruise, Mathf.Max(0, speed) + 2.5f);
            float next = Mathf.Min(cruise, cap);
            if (next > pace) next = Mathf.Min(next, pace + gets * dt);
            float change = Mathf.Clamp((next - pace) / dt, rally ? -9 : -6, gets);
            pace = next;
            cruise = Mathf.Min(cruise, pace + 1);
            float off = pace - speed;
            if (pace < .05f && Mathf.Abs(speed) < .35f) { throttle = push = 0; brake = .5f; return; }
            if (pace > .3f && brake > .4f && speed < .5f) brake = 0;              // off the brake it stood on
            float get = change * .8f + (off < 0 ? 2.4f : 1.7f) * off;
            float gas = 0, stop = 0;
            if (get > -.35f && pace > .1f)
            {
                push = Mathf.Clamp(push + off * .16f * dt, 0, .6f * accelScale);
                gas = Mathf.Clamp01(push + (get + .4f) * .13f * accelScale / Mathf.Clamp(car.power, .35f, 1));
                if (rally)
                {
                    // Group B boost modulation: keep power through moderate AWD drift, taper before spinning out
                    float absSlip = Mathf.Abs(slipDeg);
                    if (absSlip > 35f) gas *= .1f;
                    else if (absSlip > 16f) gas *= Mathf.Lerp(1f, .28f, Mathf.InverseLerp(16f, 34f, absSlip));
                    if (car.MaxLateralSlip > .50f) gas *= Mathf.Lerp(1f, .55f, Mathf.InverseLerp(.50f, 1.1f, car.MaxLateralSlip));
                }
                if (car.MaxLongitudinalSlip > .35f && speed > 7) gas *= rally ? Mathf.Lerp(1f, .62f, Mathf.InverseLerp(.35f, .7f, car.MaxLongitudinalSlip)) : .6f;
            }
            else
            {
                push = Mathf.MoveTowards(push, 0, dt * .3f);
                if (get < -.7f || pace < .1f)
                    stop = Mathf.Clamp((-get - .4f) / bite, .02f, speed < 1.2f ? .1f : rally ? .90f : .34f);
                if (car.MaxLongitudinalSlip > .28f && speed > 7)
                    stop *= rally ? Mathf.Lerp(1f, .55f, Mathf.InverseLerp(.28f, .65f, car.MaxLongitudinalSlip)) : (car.MaxLongitudinalSlip > .35f ? .6f : 1f);
            }
            throttle = Mathf.MoveTowards(throttle, gas, dt * (gas > throttle ? 2.5f : 8));
            brake = Mathf.MoveTowards(brake, stop, dt * (stop > brake ? rally ? 5.0f : 1.6f : 5));
        }

        // Nobody should have to race after it, and nobody should lose it
        void Wait(ref float want)
        {
            if (followGap <= 0 || !follower) { WaitingForFollower = false; return; }
            Vector3 off = Flat((followerPlayer ? followerPlayer.Position : follower.position) - transform.position);
            float gap = off.magnitude;
            bool infront = Vector3.Dot(off, transform.forward) > gap * .6f;
            if (infront || gap <= Mathf.Min(FollowResumeGap, followGap)) WaitingForFollower = false;
            else if (gap > followGap) WaitingForFollower = true;
            if (WaitingForFollower) want = 0;
            else if (!infront) want *= Mathf.Lerp(1, .6f, Mathf.InverseLerp(.7f, 1, gap / followGap));
        }

        void Arrive()
        {
            Arrived = true;
            Stuck = false;
            if (StopAtEnd || ram) Stop();
            OnArrived?.Invoke();
        }

        bool InCarefulZone(Vector3 pos)
        {
            if (Careful == null) return false;
            foreach (var c in Careful) if (Flat(pos - c.at).magnitude < c.within) return true;
            return false;
        }

        bool Slide(float speed, float slipDeg)
        {
            if (!handbrakeTurn && !rally || corners.Count == 0) return false;
            float before = rally ? FlickFor : 0;
            if (slideAt < 0)
                for (int i = slid + 1; i < corners.Count; i++)
                {
                    var next = corners[i];
                    if (along + speed * (.3f + before) <= next.from) break;
                    if (along >= next.to || !Slid(next) || speed <= (rally ? RallySlides : SlideSpeed)) continue;
                    if (rally && InCarefulZone(At(next.from))) continue;
                    slid = sliding = i;
                    slideAt = clock;
                    break;
                }
            if (slideAt < 0) return false;
            if (clock > slideAt + 2) { slideAt = -1; return false; }
            var k = corners[sliding];
            float left = Vector3.SignedAngle(Flat(transform.forward), Heading(k.to + 2), Vector3.up) * Mathf.Sign(k.angle);
            if (rally && clock >= slideAt + before && Mathf.Abs(slipDeg) >= RallySlipBrake) { slideAt = -1; return false; }
            return clock < slideAt + before + (rally ? RallyFor : SlideFor) && left > (rally ? RallyLeft : 30);
        }

        // ---------------------------------------------------------------- Ramming
        // True once it has left the way and goes for the target
        bool Chase(float speed, float dt, out Vector3 aim)
        {
            Vector3 at = target.position, seen = (at - targetWas) / dt;
            targetWas = at;
            targetSpeedSeen = Vector3.Lerp(targetSpeedSeen, Flat(Vector3.ClampMagnitude(seen, 30)), 1 - Mathf.Exp(-dt / .3f));
            Vector3 off = Flat(at - transform.position);
            float far = off.magnitude;
            aim = at;
            if (!chasing)
            {
                bool near = far < 40 && Vector3.Angle(Flat(transform.forward), off) < 40 && Open(at, far);
                if (!near && length - along > Mathf.Max(8, speed * .8f)) return false;
                chasing = true;
                shift = shiftTo = 0;
                Mark();
            }
            // Where it will be by the time the car is there
            float takes = 0;
            for (int i = 0; i < 3; i++) takes = Mathf.Min(3, Flat(at + targetSpeedSeen * takes - transform.position).magnitude / Mathf.Max(6, speed));
            aim = at + targetSpeedSeen * takes;
            if (far < car.vehicleBounds.z * .5f + 1.1f) Arrive();
            return true;
        }

        bool Open(Vector3 at, float far)
        {
            Vector3 eye = transform.position + Vector3.up;
            at.y = eye.y;
            int count = Physics.RaycastNonAlloc(eye, at - eye, hits, far, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++) if (!Mine(hits[i].collider) && !IsTarget(hits[i].collider) && hits[i].normal.y < .5f) return false;
            return true;
        }

        bool Mine(Collider c) => c.transform.IsChildOf(transform);
        bool IsTarget(Collider c) => target && (c.transform.IsChildOf(target) || c.transform.root == target.root);

        // ---------------------------------------------------------------- What stands in the road
        void Probe(float speed)
        {
            clear = stopAt = float.MaxValue;
            if (Ends || chasing) { shiftTo = 0; return; }                 // it is meant to hit something
            float nose = car.vehicleBounds.z * .5f + .6f, reach = Mathf.Clamp(speed * 2.3f + 6, 8, rally ? 85 : 40);
            if (StopAtEnd) reach = Mathf.Min(reach, Mathf.Max(nose, length - along + nose));

            // Somebody on foot: it waits for him, and says so
            var you = Player.Instance;
            if (you && !you.Flying && you.Now is Player.State.OnFoot or Player.State.Down or Player.State.Splatted)
            {
                Vector3 local = transform.InverseTransformPoint(you.Position);
                if (local.z > 0 && local.z < reach && Mathf.Abs(local.x) < car.vehicleBounds.x * .5f + .35f && Mathf.Abs(local.y) < 2.5f) Before(local.z - nose - 1, 0);
            }
            if (clear < 1) { blockedFor += ProbeEvery * Time.fixedDeltaTime; if (blockedFor > 1.2f && clock > honkAt + 6) { honkAt = clock; Honk(); } }
            else blockedFor = 0;

            float middle = Lane(0, reach, out float theirs);
            if (middle >= reach) { shiftTo = 0; return; }
            if (theirs > 1.5f) { shiftTo = 0; Before(middle - nose - 2, theirs); return; }
            float best = middle, to = 0;
            if (shiftTo != 0) { float still = Lane(shiftTo, reach, out _); if (still >= reach) return; }
            foreach (float side in sides)
            {
                float room = Lane(side, reach, out _);
                if (room > best + .5f) { best = room; to = side; }
                if (room >= reach) break;
            }
            shiftTo = to;
            if (to != 0) roundBy = to;
            if (best < reach) Before(best - nose, 0);
            else if (Mathf.Abs(shift - shiftTo) > .6f) Before(middle - nose + 2, 1.5f);   // slower while it goes round
        }

        // Slow enough to stop this far on, or to stay behind what moves there
        void Before(float room, float theirs)
        {
            float allows = Behind(room, theirs);
            if (allows >= clear) return;
            clear = allows;
            stopAt = along + room;
            theirPace = theirs;
        }
        float Behind(float room, float theirs) => room <= .2f ? theirs * .8f : theirs + Mathf.Sqrt(2 * (rally ? RallyBrakes * .85f : 2.4f) * room);

        // How far the way is free, this far to the right of it
        float Lane(float side, float reach, out float theirs)
        {
            theirs = 0;
            Vector3 up = Vector3.up * ProbeHeight, from = transform.position + up;
            float gone = 0, height = transform.position.y - At(along).y;
            int legs = Mathf.Max(3, Mathf.CeilToInt(reach / 13));                 // short ones: a long one cuts the corner and meets a house
            for (int leg = 1; leg <= legs; leg++)
            {
                float s = along + reach * leg / legs;
                Vector3 to = At(s) + Vector3.Cross(Vector3.up, Heading(s)) * side;
                // A road that is higher or lower than the way says is followed all the same
                // Of what lies under that point, the surface nearest the way's own height: the roof of a car in the road is not the road
                float road = float.NaN, expected = to.y + height - RallyCarSpawner.RideHeight;
                int under = Physics.RaycastNonAlloc(new Vector3(to.x, to.y + height + 1.6f, to.z), Vector3.down, hits, 4, Player.World, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < under; i++)
                    if (hits[i].normal.y > .7f && !Mine(hits[i].collider) && !(Mathf.Abs(hits[i].point.y - expected) >= Mathf.Abs(road - expected))) road = hits[i].point.y;
                if (!float.IsNaN(road)) to.y = road + RallyCarSpawner.RideHeight;
                else if (side != 0) return gone;                                  // no road there
                else to.y += height;
                to += up;
                Vector3 step = to - from;
                float far = step.magnitude, best = far;
                if (far < .1f) continue;
                int count = Physics.SphereCastNonAlloc(from, ProbeWide, step / far, hits, far, Player.World, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    var hit = hits[i];
                    if (hit.distance <= 0 || hit.distance >= best || hit.normal.y > .55f || Mine(hit.collider) || IsTarget(hit.collider)) continue;
                    if (hit.point.y < Mathf.Lerp(from.y, to.y, hit.distance / far) - ProbeHeight) continue;   // a kerb
                    var thing = hit.rigidbody;
                    if (thing && !thing.isKinematic && thing.mass < 150) continue;
                    best = hit.distance;
                    theirs = thing ? Vector3.Dot(thing.linearVelocity, step / far) : 0;
                }
                gone += best;
                if (best < far) return gone;
                from = to;
            }
            return Mathf.Max(gone, reach);                                        // the inside of a bend is shorter, but free
        }

        // ---------------------------------------------------------------- Stuck
        void Watch(float want, float speed, float dt)
        {
            bool moved = chasing ? Flat(transform.position - markSpot).magnitude > StuckMove : along > mark + StuckMove;
            if (moved) { Mark(); Stuck = false; tries = 0; stillFor = 0; return; }
            if (want < .2f || Arrived && StopAtEnd || StopAtEnd && !ram && length - along < 1.2f) { Mark(); stillFor = 0; return; }   // it stands because it should
            stillFor = Mathf.Abs(speed) < .5f ? stillFor + dt : 0;
            if (Ends) { if (stillFor > 1 && clock > 2) Hit(null); return; }
            float since = clock - markAt;
            if (blockedFor > 0) { Mark(); stillFor = 0; return; }                 // somebody on foot, and he will move
            if (tries < MostTries && since > BackAfter && Mathf.Abs(speed) < .8f && transform.up.y > .5f && RoomBehind() > 1)
            {
                tries++;
                mode = Mode.Backing;
                backSince = clock;
                backFrom = transform.position;
                backSteer = Mathf.Abs(roundBy) < .1f || tries > 1 ? tries % 2 == 0 ? .2f : -.2f : -.2f * Mathf.Sign(roundBy);   // the nose swings to the free side
                return;
            }
            if (since < StuckFor || Stuck) { if (Stuck && since > StuckFor + 6) { tries = 0; Mark(); } return; }
            Stuck = true;
            OnStuck?.Invoke();
        }

        float RoomBehind()
        {
            Vector3 from = transform.position + Vector3.up * ProbeHeight;
            float nose = car.vehicleBounds.z * .5f, best = BackWay;
            int count = Physics.SphereCastNonAlloc(from, .7f, -transform.forward, hits, nose + BackWay, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (hits[i].distance > 0 && hits[i].normal.y < .55f && !Mine(hits[i].collider)) best = Mathf.Min(best, hits[i].distance + .7f - nose);
            var you = Player.Instance;
            if (you && you.Now == Player.State.OnFoot)
            {
                Vector3 local = transform.InverseTransformPoint(you.Position);
                if (local.z < 0 && Mathf.Abs(local.x) < 1.4f) best = Mathf.Min(best, -local.z - nose - .4f);
            }
            return best;
        }

        void Back(ref VehicleCommand c, float speed, float dt)
        {
            steer = Mathf.MoveTowards(steer, backSteer, dt * 2.5f);
            c.Steering = steer;
            c.Reverse = speed < .8f;
            float gone = Flat(transform.position - backFrom).magnitude;
            bool done = clock > backSince + BackFor || gone > BackWay || RoomBehind() < .5f;
            if (done)
            {
                throttle = 0;
                c.Brake = brake = .2f;
                if (speed < -.4f && clock < backSince + BackFor + 2) return;
                mode = Mode.Route;
                push = cruise = pace = 0;
                Locate();
                // From here it has as long as before to get past where it was
                markAt = clock;
                if (chasing) markSpot = transform.position;
                return;
            }
            brake = 0;
            throttle = Mathf.MoveTowards(throttle, speed > -2.2f ? .8f : 0, dt * 3);
            c.Throttle = c.Reverse ? throttle : 0;
            if (!c.Reverse) c.Brake = .2f;
        }

        // ---------------------------------------------------------------- Hits
        // CarRam slows the car without a collision, so a sudden loss of speed counts as well
        void Feel(Vector3 v)
        {
            if ((transform.position - lastSpot).sqrMagnitude > 64) { Locate(true); Mark(); return; }   // somebody put it elsewhere
            if (stopOnImpact && fittings) fittings.HoldRam();
            if (Driving && clock > hitAt + .3f && Flat(v - lastSpeed).magnitude > Jolt) Hit(null);
        }

        void OnCollisionEnter(Collision hit)
        {
            if (!Driving || hit.contactCount == 0 || clock < hitAt + .3f) return;
            var contact = hit.GetContact(0);
            bool wanted = IsTarget(hit.collider);
            if (!wanted)
            {
                if (Mathf.Abs(contact.normal.y) > .6f || contact.point.y < transform.position.y - .1f) return;   // the road, or a kerb
                if (Mathf.Abs(Vector3.Dot(hit.relativeVelocity, contact.normal)) < Bump) return;
                if (hit.rigidbody && !hit.rigidbody.isKinematic && hit.rigidbody.mass < 150) return;
            }
            Hit(hit);
        }

        void Hit(Collision hit)
        {
            hitAt = clock;
            bool there = ram && target && (hit != null ? IsTarget(hit.collider) : Flat(target.position - transform.position).magnitude < 8);
            if (Ends) { mode = Mode.Crashed; WaitingForFollower = false; TurnSignal = 0; }
            OnImpact?.Invoke(hit);
            if (there && !released && !Arrived) Arrive();
        }
    }

    /// <summary>What the cars do not have of their own: lamps that light, wipers that wipe, a horn. It stays on the car when the drive ends.</summary>
    sealed class StoryFittings : MonoBehaviour
    {
        const float Blink = 1.5f, Wipe = 1.1f;                                    // times a second; s there and back
        public bool Braking;
        public int Signal;
        public bool Wipers { get => wipers; set { wipers = value; if (value && blades == null) MakeWipers(); if (blades != null) foreach (var b in blades) b.pivot.gameObject.SetActive(value); } }

        RallyCar car;
        bool wipers, ramHeld;
        GameObject stop, left, right;
        (Transform pivot, Quaternion rest)[] blades;
        float blinkFrom, quietAt = -1;
        int blinking;
        AudioSource horn;
        static AudioClip hornSound;
        static Material red, amber, black;

        public static StoryFittings On(RallyCar car)
        {
            if (car.TryGetComponent(out StoryFittings f)) return f;
            f = car.gameObject.AddComponent<StoryFittings>();
            f.car = car;
            f.MakeLamps();
            return f;
        }

        // Somebody has to put the car's battering ram back, however the drive ended
        public void HoldRam()
        {
            if (!TryGetComponent(out CarRam ram)) return;
            ramHeld = true;
            StoryDrive.Kill(ram);
        }
        public void RestoreRam()
        {
            if (!ramHeld) return;
            ramHeld = false;
            if (!GetComponent<CarRam>()) gameObject.AddComponent<CarRam>();
            else ramHeld = Application.isPlaying;                                 // the old one is only gone at the end of the frame
        }

        void Update()
        {
            if (!car) return;
            if (!car.Story) { Braking = false; Signal = 0; }
            if (ramHeld && !(car.Story && car.Story.StopOnImpact)) RestoreRam();
            stop.SetActive(Braking);
            if (Signal != blinking) { blinking = Signal; blinkFrom = Time.time; }
            bool lit = blinking != 0 && (Time.time - blinkFrom) * Blink % 1 < .5f;
            left.SetActive(lit && blinking < 0);
            right.SetActive(lit && blinking > 0);
            if (wipers && blades != null)
            {
                float swing = .5f - .5f * Mathf.Cos(Time.time / Wipe * 2 * Mathf.PI);
                foreach (var b in blades) b.pivot.localRotation = b.rest * Quaternion.Euler(0, 0, Mathf.Lerp(78, -18, swing));
            }
            if (horn && quietAt > 0 && Time.time > quietAt)
            {
                horn.volume = Mathf.MoveTowards(horn.volume, 0, Time.deltaTime * 14);   // no click
                if (horn.volume <= 0) { horn.Stop(); quietAt = -1; }
            }
        }

        public void Honk(float pitch, float duration)
        {
            if (!horn)
            {
                var go = new GameObject("Sound Horn");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = Vector3.forward * 1.6f;
                horn = GameAudio.Source(go);
                horn.minDistance = 12;
                horn.loop = true;
                horn.clip = HornSound();
            }
            horn.pitch = pitch;
            horn.volume = .55f;
            horn.Play();
            quietAt = Time.time + duration;
        }

        // Two notes a third apart, a whole number of waves long so that it can go on
        static AudioClip HornSound()
        {
            if (hornSound) return hornSound;
            const int Rate = 44100;
            var data = new float[Rate / 2];
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)Rate * 2 * Mathf.PI, sum = 0;
                for (int k = 1; k <= 7; k++) sum += (Mathf.Sin(t * 400 * k) + Mathf.Sin(t * 504 * k)) / (k + 1);
                data[i] = (float)Math.Tanh(sum * .9f) * .5f;
            }
            hornSound = AudioClip.Create("Horn", data.Length, 1, Rate, false);
            hornSound.SetData(data, 0);
            return hornSound;
        }

        // ---------------------------------------------------------------- Lamps and wipers, sized to the body
        static Material Ink(Color c) => new(Shader.Find("Sprites/Default")) { color = c };   // unlit, and always in the build

        GameObject Box(Transform parent, Vector3 at, Vector3 size, Material ink)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(go.GetComponent<Collider>());                        // at once, or the car would hit its own lamps
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = ink;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        GameObject Group(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.SetActive(false);
            return go;
        }

        void MakeLamps()
        {
            if (!red) red = Ink(new Color(1, .08f, .05f));
            if (!amber) amber = Ink(new Color(1, .55f, .05f));
            var skin = Skin(out Bounds b);
            stop = Group("Story stop lamps");
            left = Group("Story left signal");
            right = Group("Story right signal");
            float high = Mathf.Lerp(b.min.y, b.max.y, .48f), low = Mathf.Lerp(b.min.y, b.max.y, .4f);
            for (int side = -1; side <= 1; side += 2)
            {
                var signal = (side < 0 ? left : right).transform;
                float wide = b.center.x + side * b.extents.x;
                Lamp(stop.transform, wide - side * .26f, high, -1, new Vector3(.24f, .1f, .06f), red);
                Lamp(signal, wide - side * .11f, high, -1, new Vector3(.1f, .1f, .06f), amber);
                Lamp(signal, wide - side * .16f, low, 1, new Vector3(.14f, .08f, .06f), amber);
            }

            void Lamp(Transform parent, float x, float y, int end, Vector3 size, Material ink)
            {
                // On the skin of the car there, not on the box round it
                float z = float.NegativeInfinity;
                if (skin != null)
                    foreach (var p in skin)
                        if (Mathf.Abs(p.x - x) < .2f && Mathf.Abs(p.y - y) < .16f) z = Mathf.Max(z, p.z * end);
                float edge = end * b.center.z + b.extents.z;
                if (z < edge - .6f) z = edge - .05f;
                Box(parent, new Vector3(x, y, z * end), size, ink);
            }
        }

        // The corners of the body's own model, as the car sees them. The size it says it has, if there is no such model
        List<Vector3> Skin(out Bounds box)
        {
            Vector3 size = car.vehicleBounds;
            box = new Bounds(new Vector3(0, size.y * .5f - RallyCarSpawner.RideHeight, 0), size);
            foreach (var f in GetComponentsInChildren<MeshFilter>())
            {
                if (f.name != "Body" || !f.sharedMesh || !f.sharedMesh.isReadable) continue;
                var points = new List<Vector3>();
                f.sharedMesh.GetVertices(points);
                if (points.Count == 0) continue;
                var turn = transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
                for (int i = 0; i < points.Count; i++) points[i] = turn.MultiplyPoint3x4(points[i]);
                var b = new Bounds(points[0], Vector3.zero);
                foreach (var p in points) b.Encapsulate(p);
                if (b.size.z < 2 || b.size.z > 9) continue;                       // not a car's body after all
                box = b;
                return points;
            }
            return null;
        }

        void MakeWipers()
        {
            if (!black) black = Ink(new Color(.03f, .03f, .035f));
            Skin(out Bounds b);
            // Foot and top of the windscreen: from the cabin's collision shape, else where most cars have it
            Vector3 foot = new(b.center.x, Mathf.Lerp(b.min.y, b.max.y, .66f), b.center.z + b.extents.z * .42f), top = foot + new Vector3(0, .36f, -.42f);
            foreach (var cabin in GetComponentsInChildren<Collider>())
            {
                if (cabin.name != "COL_Cabin") continue;
                float low = Mathf.Lerp(b.min.y, b.max.y, .68f), high = Mathf.Lerp(b.min.y, b.max.y, .88f);
                if (Front(cabin, low, out Vector3 a) && Front(cabin, high, out Vector3 z)) { foot = a; top = z; }
                break;
            }
            Vector3 up = (top - foot).normalized, normal = Vector3.Cross(up, Vector3.right).normalized;
            if (normal.z < 0) normal = -normal;
            float blade = Mathf.Clamp((top - foot).magnitude * 1.1f, .34f, .52f);
            blades = new (Transform, Quaternion)[2];
            for (int i = 0; i < 2; i++)
            {
                var pivot = new GameObject("Story wiper").transform;
                pivot.SetParent(transform, false);
                pivot.localPosition = foot + normal * .02f + Vector3.right * ((i == 0 ? -.36f : .12f) * b.extents.x * 1.2f);
                var rest = Quaternion.LookRotation(normal, up);
                pivot.localRotation = rest;
                Box(pivot, new Vector3(0, blade * .5f, .012f), new Vector3(.022f, blade, .018f), black);
                blades[i] = (pivot, rest);
            }
        }

        bool Front(Collider cabin, float y, out Vector3 at)
        {
            at = default;
            var ray = new Ray(transform.TransformPoint(new Vector3(0, y, 4)), -transform.forward);
            if (!cabin.Raycast(ray, out var hit, 6)) return false;
            at = transform.InverseTransformPoint(hit.point);
            return true;
        }
    }
}
