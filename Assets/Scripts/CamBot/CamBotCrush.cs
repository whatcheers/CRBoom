using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// What the giant CamBot breaks as he walks. Sits beside CamBotRig. Buildings on the route ahead are split in advance,
    /// his limbs are swept each physics step, and what they pass through is queued and broken a few pieces at a time.
    /// Nothing here is credited to a player: no blast is ever remembered by the match.
    /// </summary>
    [RequireComponent(typeof(CamBotRig))]
    public sealed class CamBotCrush : MonoBehaviour
    {
        const int BreaksPerStep = 12, ShovesPerStep = 24, MostQueued = 2048;
        const float PrepareAhead = 80f, CorridorHalf = 22f;                       // m along the route, and to each side of it
        const int MostPreparing = 2;
        const float LandmarkGap = 2f, GiveUpPreparing = 20f;                      // s
        const float Margin = .4f;                                                 // m around each limb
        const float PushSpeed = 9f, PushUp = 1.5f, LimbCarry = .3f, RubbleSpeed = 5f; // m/s
        const float BuildingReach = 6f, BuildingDamage = 500f, BuildingRest = 1f; // a blow remembered for one not split yet
        const float SkywalkPush = 4f;
        const float FootReach = 12f, FootPush = 14f;                              // the least radius that takes trees and lamps
        const float FootShake = .5f, FootEdge = 1.2f;                             // m past the sole: a car half under it is caught too
        const float KnockLimbSpeed = 1.5f, KnockReach = .6f;                      // m/s, m
        const float Flattened = .6f;                                              // of a blow's radius: closer than this and you are flat for a while
        const float KnockAway = 8f, KnockUp = 5f;

        /// <summary>Set by the raid.</summary>
        public Vector3[] Route;
        public int Broken { get; private set; }
        public int Waiting => queue.Count;
        public int Prepared { get; private set; }
        /// <summary>Vehicles under his feet and fists so far.</summary>
        public int CarsFlattened { get; private set; }
        /// <summary>Where he has just broken something.</summary>
        public event System.Action<Vector3> Broke;

        readonly Dictionary<BreakableBuilding, int> took = new Dictionary<BreakableBuilding, int>();
        /// <summary>How many pieces of this building he has broken off himself.</summary>
        public int Took(BreakableBuilding building) => took.TryGetValue(building, out int n) ? n : 0;

        /// <summary>His laser took one.</summary>
        public void Burnt(BreakableBuilding building) => took[building] = Took(building) + 1;

        static readonly HashSet<Rigidbody> limbs = new HashSet<Rigidbody>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { limbs.Clear(); }

        /// <summary>Whether this body is one of his limbs, which rubble cannot rest on.</summary>
        public static bool Owns(Rigidbody body) => limbs.Contains(body);

        struct Ahead { public BreakableBuilding building; public float from, to; }

        readonly Collider[] near = new Collider[512];
        readonly Queue<Piece> queue = new Queue<Piece>(MostQueued);
        readonly HashSet<Piece> queued = new HashSet<Piece>();
        readonly Dictionary<BreakableBuilding, float> nextHit = new Dictionary<BreakableBuilding, float>();
        readonly List<Ahead> ahead = new List<Ahead>();
        readonly List<Vector4> footfalls = new List<Vector4>(8), strikes = new List<Vector4>(8); // where, and radius in w
        readonly BreakableBuilding[] preparing = new BreakableBuilding[MostPreparing];
        readonly float[] since = new float[MostPreparing];
        CamBotRig rig;
        Vector3[] planned;
        Vector3 way = Vector3.forward;
        float along, nextLandmark;
        int shoves;

        void Awake()
        {
            rig = GetComponent<CamBotRig>();
        }

        void OnEnable() { rig.Footfall += OnFootfall; rig.Struck += OnStruck; }

        void OnDisable()
        {
            rig.Footfall -= OnFootfall;
            rig.Struck -= OnStruck;
            Forget();
        }

        void Forget()
        {
            if (rig && rig.Limbs != null)
                foreach (var limb in rig.Limbs) limbs.Remove(limb.body);
            queue.Clear();
            queued.Clear();
            nextHit.Clear();
            footfalls.Clear();
            strikes.Clear();
        }

        // Only noted here: the work waits for the physics step
        void OnFootfall(Vector3 at, float radius) => footfalls.Add(new Vector4(at.x, at.y, at.z, radius));
        void OnStruck(Vector3 at, float radius) => strikes.Add(new Vector4(at.x, at.y, at.z, radius));

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.CamBotCrush);
#endif
            if (SessionManager.IsReplica) return;
            Vector3 v = rig.Velocity;
            v.y = 0;
            if (v.sqrMagnitude > .04f) way = v.normalized;
            shoves = 0;

            PrepareRoute();
            var list = rig.Limbs;
            if (list != null)
                for (int i = 0; i < list.Count; i++) Sweep(list[i]);
            for (int i = 0; i < footfalls.Count; i++) Step(footfalls[i], footfalls[i].w);
            for (int i = 0; i < strikes.Count; i++) Smashed(strikes[i], strikes[i].w);
            footfalls.Clear();
            strikes.Clear();
            BreakQueued();
        }

        void Sweep(CamBotRig.Limb limb)
        {
            if (!limb.body || !limb.box) return;
            if (!limbs.Contains(limb.body))
            {
                limbs.Add(limb.body);
                limb.box.excludeLayers |= 1 << Player.Layer;                      // people are knocked over, never pinned under him
            }
            var rotation = limb.body.rotation;
            Vector3 scale = limb.box.transform.lossyScale;
            scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            Vector3 centre = limb.body.position + rotation * Vector3.Scale(limb.box.center, limb.box.transform.lossyScale);
            Vector3 half = Vector3.Scale(limb.box.size, scale) * .5f + Vector3.one * Margin;

            // The space it takes up over the next step
            Vector3 move = Quaternion.Inverse(rotation) * limb.velocity * Time.fixedDeltaTime;
            Vector3 swept = centre + limb.velocity * (Time.fixedDeltaTime * .5f);
            Vector3 reach = half + new Vector3(Mathf.Abs(move.x), Mathf.Abs(move.y), Mathf.Abs(move.z)) * .5f;

            int count = Physics.OverlapBoxNonAlloc(swept, reach, near, rotation, Player.World, QueryTriggerInteraction.Ignore);
            float radius = Mathf.Max(BuildingReach, Mathf.Max(half.x, Mathf.Max(half.y, half.z)));
            for (int i = 0; i < count; i++) Meet(near[i], centre, radius, limb.velocity);
            Bump(limb);
        }

        void Meet(Collider c, Vector3 from, float radius, Vector3 limbVelocity)
        {
            if (!c || !c.enabled) return;
            if (c is BoxCollider)                                                 // each piece once, by its box
            {
                if (!c.TryGetComponent(out Piece piece)) return;
                if (piece.IsBroken) Shove(piece);
                else Enqueue(piece);
            }
            else if (c is MeshCollider)
            {
                if (c.TryGetComponent(out BreakableBuilding building))
                {
                    if (building.Ready || building.Collapsed) return;
                    if (nextHit.TryGetValue(building, out float ready) && Time.time < ready) return;
                    nextHit[building] = Time.time + BuildingRest;
                    Vector3 point = c.bounds.ClosestPoint(from);
                    building.Hit(point, radius, BuildingDamage, PushSpeed, way);
                    Broke?.Invoke(point);
                }
                else if (c.TryGetComponent(out Skywalk skywalk)) skywalk.Fall(way * SkywalkPush + limbVelocity * LimbCarry);
            }
        }

        // Whole but no structure: a building still being split
        void Enqueue(Piece piece)
        {
            if (!piece.Structure || queue.Count >= MostQueued || !queued.Add(piece)) return;
            queue.Enqueue(piece);
        }

        // Loose rubble in his way is carried along
        void Shove(Piece piece)
        {
            if (shoves >= ShovesPerStep) return;
            if (!piece.Resting && (!piece.Body || piece.Body.isKinematic)) return;
            float going = piece.Resting || !piece.Body ? 0 : Vector3.Dot(piece.Body.linearVelocity, way);
            if (going >= RubbleSpeed) return;
            shoves++;
            piece.Shove(way * (RubbleSpeed - going) + Vector3.up * PushUp);
        }

        void BreakQueued()
        {
            int done = 0;
            while (done < BreaksPerStep && queue.Count > 0)
            {
                var p = queue.Dequeue();
                queued.Remove(p);
                if (!p || p.IsBroken || !p.Box || !p.gameObject.activeInHierarchy) continue;
                if (p.Wall && !p.IsFragment && p.Wall.Shattered) continue;        // its fragments are met one by one
                Vector3 out_ = p.Box.bounds.center - rig.Position;
                out_.y = 0;
                Vector3 middle = p.Box.bounds.center;
                var of = p.Structure ? p.Structure.Building : null;
                // A wall never hit goes in one slab, which may break up where it lands
                p.Break((way + out_.normalized * .35f) * (PushSpeed * Random.Range(.6f, 1f)) + Vector3.up * PushUp);
                if (p && !p.IsBroken) continue;                                   // small fragments are gone at once
                Broken++; done++; Broke?.Invoke(middle);
                if (of) took[of] = Took(of) + 1;
            }
        }

        // His hands come down
        void Smashed(Vector3 at, float radius)
        {
            int count = Physics.OverlapSphereNonAlloc(at, radius, near, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++) Meet(near[i], at, radius, Vector3.zero);
            Step(at, radius);
        }

        // Parked cars somebody has driven go back among the parked ones, to be flattened with them
        void ParkDriven(Vector3 at, float reach)
        {
            if (!ParkedCarManager.Instance) return;
            var player = Player.Instance;
            for (int i = RallyCar.All.Count - 1; i >= 0; i--)
            {
                var car = RallyCar.All[i];
                if (!car || car.parkedCarIndex < 0 || !ParkedCarManager.Under(car.transform.position, at, reach)) continue;
                if (player && player.Car == car) player.Eject(way * 6 + Vector3.up * 14);
                if (car.occupied) continue;                                       // someone else's, over the network
                Vector3 p = car.transform.position;
                p.y = at.y;
                float yaw = car.transform.eulerAngles.y * Mathf.Deg2Rad;
                if (NetworkVehicle.Instance) NetworkVehicle.Instance.UnregisterDynamicCar(car, true, p, yaw);
                ParkedCarManager.Instance.DemoteOrDestroyFromNetwork(car.parkedCarIndex, true, p, yaw);
            }
        }

        void Step(Vector3 at, float radius)
        {
            // First what is under it, so that the blow round it does not throw that away
            int flat = 0;
            ParkDriven(at, radius + FootEdge);
            if (ParkedCarManager.Instance) flat += ParkedCarManager.Instance.Flatten(at, radius + FootEdge);
            if (Pack3FlavorManager.Instance) flat += Pack3FlavorManager.Instance.Flatten(at, radius + FootEdge);
            CarsFlattened += flat;
            if (flat > 0 && GameAudio.Instance) GameAudio.Instance.Rubble(at, 9000 + 3000 * Mathf.Min(flat, 6));
            if (CityLifeManager.Instance) CityLifeManager.Instance.Blast(at, Mathf.Max(radius, FootReach), FootPush);
            if (CameraShake.Instance) CameraShake.Instance.Shake(FootShake, at, FootShake);
            if (DustEmitter.Instance) DustEmitter.Instance.Impact(at, 25f, 90000f);

            var player = Player.Instance;
            if (!Standing(player)) return;
            Vector3 off = player.Position - at;
            if (Mathf.Abs(off.y) > 4f) return;
            off.y = 0;
            if (off.sqrMagnitude < radius * radius * Flattened * Flattened) { player.Splat(player.Position, Vector3.up); return; }
            if (off.sqrMagnitude < radius * radius) player.Knock(off.normalized * KnockAway + Vector3.up * KnockUp);
        }

        static bool Standing(Player p) => p && !p.Flying && p.Now != Player.State.Down && p.Now != Player.State.Splatted && p.Now != Player.State.InCar;

        void Bump(CamBotRig.Limb limb)
        {
            var player = Player.Instance;
            if (!Standing(player) || limb.velocity.sqrMagnitude < KnockLimbSpeed * KnockLimbSpeed) return;
            Vector3 middle = player.Position + Vector3.up;
            if ((limb.box.ClosestPoint(middle) - middle).sqrMagnitude > KnockReach * KnockReach) return;
            player.Knock(limb.velocity + way * KnockAway * .5f + Vector3.up * KnockUp);
        }

        // Splits buildings on the route before he gets there, nearest first
        void PrepareRoute()
        {
            if (Route == null || Route.Length < 2) return;
            if (planned != Route) Plan();
            along = Mathf.Max(along, Along(rig.Position));

            int free = -1;
            for (int i = 0; i < MostPreparing; i++)
                if (!preparing[i] || preparing[i].Ready || preparing[i].Collapsed || Time.time - since[i] > GiveUpPreparing) free = i;
            if (free < 0) return;

            for (int i = 0; i < ahead.Count; i++)
            {
                var a = ahead[i];
                if (a.from - along > PrepareAhead) break;
                var b = a.building;
                if (a.to < along - CorridorHalf || !b || b.Started || b.Collapsed || !b.isActiveAndEnabled) continue;
                if (b.core)                                                       // a landmark: a gap after the last one
                {
                    if (Time.time < nextLandmark) continue;
                    nextLandmark = Time.time + LandmarkGap;
                }
                preparing[free] = b;
                since[free] = Time.time;
                b.Prepare();
                Prepared++;
                return;                                                           // one per step
            }
        }

        // Once per route: which buildings stand on it, and between which distances along it
        void Plan()
        {
            planned = Route;
            along = 0;
            ahead.Clear();
            foreach (var b in FindObjectsByType<BreakableBuilding>())
            {
                if (!b.TryGetComponent(out MeshRenderer r)) continue;
                var bounds = r.bounds;
                float from = float.MaxValue, to = float.MinValue, run = 0;
                for (int i = 1; i < Route.Length; i++)
                {
                    Vector3 start = Route[i - 1], leg = Route[i] - start;
                    leg.y = 0;
                    float length = leg.magnitude;
                    for (float s = 0; s <= length; s += 4f)
                    {
                        Vector3 at = start + leg * (s / Mathf.Max(length, .01f));
                        at.y = bounds.center.y;
                        if (bounds.SqrDistance(at) > CorridorHalf * CorridorHalf) continue;
                        from = Mathf.Min(from, run + s);
                        to = Mathf.Max(to, run + s);
                    }
                    run += length;
                }
                if (from <= to) ahead.Add(new Ahead { building = b, from = from, to = to });
            }
            ahead.Sort((a, b) => a.from.CompareTo(b.from));
        }

        // How far along the route the nearest point to here is
        float Along(Vector3 here)
        {
            float best = float.MaxValue, at = 0, run = 0;
            for (int i = 1; i < Route.Length; i++)
            {
                Vector3 leg = Route[i] - Route[i - 1], off = here - Route[i - 1];
                leg.y = off.y = 0;
                float length = leg.magnitude;
                float t = length > .01f ? Mathf.Clamp01(Vector3.Dot(off, leg) / (length * length)) : 0;
                float d = (off - leg * t).sqrMagnitude;
                if (d < best) { best = d; at = run + t * length; }
                run += length;
            }
            return at;
        }
    }
}
