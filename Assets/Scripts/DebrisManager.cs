using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>Limits active physics while retaining visible flights and collidable wreckage.</summary>
    public class DebrisManager : MonoBehaviour
    {
        public static DebrisManager Instance { get; private set; }

        public DestructionSettings tuning = new DestructionSettings();
        [Min(1)] public int activeStructuralBudget = 1000;
        [Tooltip("Wall fragments are small and counted separately.")]
        [Min(1)] public int activeFragmentBudget = 800;
        public int shattersPerFrame = 3;
        public float freezeInterval = .25f;

        const int SummitBudget = 192, MountedSummitBudget = 128;
        const float FullSummitPhysicsPriority = .29f;
        readonly List<Piece> debris = new List<Piece>(), fragments = new List<Piece>();
        readonly List<Piece> summit = new List<Piece>();
        float nextFreeze;
        int shatters, shatterFrame, supportCursor;

        public int ActiveStructural => debris.Count;
        public int ActiveFragments => fragments.Count;
        public int BallisticCount => flights.Count;
        public int SummitActive => summit.Count;
        public int SummitBallistic { get; private set; }
        public int Count => ActiveStructural + ActiveFragments + SummitActive + BallisticCount + resting.Count;

        struct Flight
        {
            public Piece piece;
            public Vector3 velocity, spin, halfSize;
            public bool summit;
        }

        readonly List<Flight> flights = new List<Flight>();
        readonly List<Piece> resting = new List<Piece>();
        readonly Dictionary<Piece, int> slots = new Dictionary<Piece, int>();
        readonly Dictionary<Piece, (FloorMesh mesh, Piece[] members)> batches = new Dictionary<Piece, (FloorMesh, Piece[])>();
        readonly List<Piece> pending = new List<Piece>();
        readonly List<(Piece piece, float score)> candidates = new List<(Piece, float)>();

        void Awake() { Instance = this; }

        public void Register(Piece p)
        {
            if (p.SummitDebris) summit.Add(p);
            else (p.IsFragment ? fragments : debris).Add(p);
        }

        public void RegisterSummitLaunch(Piece p)
        {
            if (p.SummitPriority >= FullSummitPhysicsPriority) summit.Add(p);
            else BeginFlight(p);
        }

        public void Forget(Piece p) { debris.Remove(p); }

        /// <summary>Whether a wall may break up on landing: only while there is room, and a few per frame.</summary>
        static bool Mounted => CedarRally.Player.Instance &&
            CedarRally.Player.Instance.Now == CedarRally.Player.State.Artillery;

        public bool TakeShatter()
        {
            if (Mounted) return false;
            if (Time.frameCount != shatterFrame) { shatterFrame = Time.frameCount; shatters = 0; }
            return fragments.Count < activeFragmentBudget * .8f && shatters++ < shattersPerFrame;
        }

        void FixedUpdate()
        {
            AdvanceFlights();
            Trim(debris, Mounted ? Mathf.Min(96, activeStructuralBudget) : activeStructuralBudget);
            Trim(fragments, Mounted ? Mathf.Min(48, activeFragmentBudget) : activeFragmentBudget);
            Trim(summit, Mounted ? MountedSummitBudget : SummitBudget, true);
            if (Time.time < nextFreeze) return;
            nextFreeze = Time.time + freezeInterval;
            FreezeResting(debris);
            FreezeResting(fragments);
            FreezeResting(summit);
            CheckSupports(32);
            BatchResting();
        }

        static readonly RaycastHit[] hits = new RaycastHit[32];

        static bool Stable(RaycastHit hit)
        {
            if (hit.normal.y < .45f) return false;
            var body = hit.rigidbody;
            return !body || body.isKinematic || body.IsSleeping();
        }

        internal static bool HasSupportBelow(Piece p)
        {
            if (!p || !p.Box) return false;
            Bounds b = p.Box.bounds;
            var start = new Vector3(b.center.x, b.min.y + .35f, b.center.z);
            var half = new Vector3(b.extents.x * .9f, .02f, b.extents.z * .9f);
            Quaternion rotation = Quaternion.identity;
            if (p.SummitDebris)
            {
                start = b.center + Vector3.up * .35f;
                half = HalfSize(p.Box) * .98f;
                rotation = p.transform.rotation;
            }
            int count = Physics.BoxCastNonAlloc(start, half, Vector3.down, hits, rotation,
                .65f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (hits[i].collider != p.Box && hits[i].distance > 0 && Stable(hits[i])) return true;
            return false;
        }

        static bool Landing(Vector3 origin, Vector3 sweep, out RaycastHit nearest)
        {
            nearest = default;
            int count = Physics.RaycastNonAlloc(origin, sweep, hits, sweep.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float distance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].distance >= distance || !Stable(hits[i])) continue;
                nearest = hits[i];
                distance = nearest.distance;
            }
            return distance < float.PositiveInfinity;
        }

        void FreezeResting(List<Piece> list)
        {
            for (int i = list.Count - 1; i >= 0; --i)
            {
                var p = list[i];
                if (!p || !p.Body) { list.RemoveAt(i); continue; }
                if (p.SummitDebris && p.Body.position.y < -500)
                {
                    list.RemoveAt(i);
                    p.Remove();
                    continue;
                }
                bool quiet = p.Body.IsSleeping() || (p.SummitDebris &&
                    p.Body.linearVelocity.sqrMagnitude < .04f && p.Body.angularVelocity.sqrMagnitude < .04f);
                if (!quiet || !HasSupportBelow(p)) continue;
                list.RemoveAt(i);
                Settle(p);
            }
        }

        void Settle(Piece p)
        {
            p.Freeze();
            slots.Add(p, resting.Count);
            resting.Add(p);
            if (!p.IsFragment) pending.Add(p);
        }

        // Retain cheap box proxies and the shared bone mesh of each fractured wall.
        // Whole pieces are combined in small batches so a blast can undo one locally.
        void BatchResting()
        {
            if (pending.Count < 4) return;
            var group = new List<Piece>(32);
            for (int i = pending.Count - 1; i >= 0 && group.Count < 32; --i)
            {
                var p = pending[i];
                pending.RemoveAt(i);
                if (!p || !slots.ContainsKey(p) || !p.TryGetComponent(out MeshRenderer r) || !r.enabled ||
                    !p.TryGetComponent(out MeshFilter f) || !f.sharedMesh || !f.sharedMesh.isReadable) continue;
                group.Add(p);
            }
            if (group.Count < 2) return;
            var batch = new GameObject("Static rubble").AddComponent<FloorMesh>();
            batch.transform.SetParent(transform, false);
            batch.mergeOnStart = false;
            var members = group.ToArray();
            batch.Build(members, false);
            batch.Show();
            foreach (var p in group) batches.Add(p, (batch, members));
        }

        public void Unbatch(Piece p)
        {
            if (!slots.TryGetValue(p, out int i)) return;
            RemoveResting(i);
            Register(p);
        }

        void RemoveResting(int i)
        {
            var p = resting[i];
            if (batches.TryGetValue(p, out var batch))
            {
                batch.mesh.Unmerge();
                Destroy(batch.mesh.gameObject);
                foreach (var member in batch.members)
                {
                    batches.Remove(member);
                    if (member && member != p) pending.Add(member);
                }
            }
            else if (p && !p.IsFragment) pending.Remove(p);
            resting[i] = resting[resting.Count - 1];
            slots[resting[i]] = i;
            resting.RemoveAt(resting.Count - 1);
            slots.Remove(p);
        }

        void CheckSupports(int budget)
        {
            int checks = Mathf.Min(resting.Count, budget);
            while (checks-- > 0 && resting.Count > 0)
            {
                supportCursor %= resting.Count;
                var p = resting[supportCursor];
                if (!p || !p.Body) { RemoveResting(supportCursor); continue; }
                ++supportCursor;
                // Summit chunks can rest at any angle. Other settled chunks recheck their
                // own support after a supporting body is removed or blasted loose.
                if (HasSupportBelow(p)) continue;
                p.Thaw();
                if (!p.SummitDebris) ThawAround(p.Box.bounds);
            }
        }

        static int CompareSummitCandidates((Piece piece, float score) a, (Piece piece, float score) b)
        {
            int priority = a.piece.SummitPriority.CompareTo(b.piece.SummitPriority);
            return priority == 0 ? a.score.CompareTo(b.score) : priority;
        }

        void Trim(List<Piece> list, int max, bool prioritizeSummit = false)
        {
            if (list.Count <= max) return;
            FreezeResting(list);
            int excess = list.Count - Mathf.Max(1, max);
            if (excess <= 0) return;

            // Rank once per overflow, keeping massive, fast and elevated bodies in PhysX.
            candidates.Clear();
            foreach (var p in list)
            {
                var body = p.Body;
                float score = body.mass * (1f + body.linearVelocity.magnitude +
                    Mathf.Sqrt(Mathf.Max(0, body.position.y)));
                candidates.Add((p, score));
            }
            if (prioritizeSummit) candidates.Sort(CompareSummitCandidates);
            else candidates.Sort((a, b) => a.score.CompareTo(b.score));
            list.Clear();
            for (int i = 0; i < candidates.Count; ++i)
            {
                var p = candidates[i].piece;
                if (i >= excess) { list.Add(p); continue; }
                BeginFlight(p);
            }
            candidates.Clear();
        }

        static Vector3 HalfSize(BoxCollider box)
        {
            Vector3 scale = box.transform.lossyScale;
            return Vector3.Scale(box.size,
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z))) * .5f;
        }

        void BeginFlight(Piece p)
        {
            var body = p.Body;
            flights.Add(new Flight {
                piece = p, velocity = body.linearVelocity, spin = body.angularVelocity,
                halfSize = HalfSize(p.Box), summit = p.SummitDebris
            });
            if (p.SummitDebris) SummitBallistic++;
            p.Box.enabled = false;
            p.Freeze();
        }

        static bool SweepSummit(Flight flight, Vector3 start, Vector3 sweep, out RaycastHit nearest)
        {
            nearest = default;
            float length = sweep.magnitude;
            if (length < .0001f) return false;
            int count = Physics.BoxCastNonAlloc(start, flight.halfSize, sweep / length, hits,
                flight.piece.transform.rotation, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float distance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                // Already-overlapping proxies may be part of the same collapsing shell.
                if (hits[i].distance <= 0 || hits[i].distance >= distance) continue;
                nearest = hits[i];
                distance = hits[i].distance;
            }
            return distance < float.PositiveInfinity;
        }

        void AdvanceFlights()
        {
            float dt = Time.fixedDeltaTime;
            for (int i = flights.Count - 1; i >= 0; --i)
            {
                Flight f = flights[i];
                var p = f.piece;
                if (p && p.Body)
                {
                    var t = p.transform;
                    var start = t.TransformPoint(p.Box.center);
                    f.velocity += Physics.gravity * dt;
                    var center = start + f.velocity * dt;
                    var rotation = Quaternion.AngleAxis(f.spin.magnitude * dt * Mathf.Rad2Deg, f.spin) * t.rotation;
                    var up = Quaternion.Inverse(rotation) * Vector3.up;
                    float height = Vector3.Dot(f.halfSize, new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z)));
                    // Sweep to the new bottom. Ignore side faces so fragments cannot hang on facades.
                    var bottom = center - Vector3.up * height;
                    var origin = start + Vector3.up * .05f;
                    var sweep = bottom - origin;
                    bool landed = false;
                    if (f.summit && p.SummitPriority >= FullSummitPhysicsPriority &&
                        SweepSummit(f, start, center - start, out var contact))
                    {
                        // Keep the swept orientation at contact and turn aside from walls.
                        center = start + (center - start).normalized * Mathf.Max(0, contact.distance - .02f);
                        rotation = t.rotation;
                        landed = f.velocity.y <= 0 && Stable(contact);
                        if (!landed) f.velocity = Vector3.Reflect(f.velocity, contact.normal) * .35f;
                    }
                    else if (f.velocity.y <= 0 && Landing(origin, sweep, out var hit))
                    {
                        center = hit.point + Vector3.up * height;
                        landed = true;
                    }
                    t.SetPositionAndRotation(center - rotation * Vector3.Scale(p.Box.center, t.lossyScale), rotation);
                    if (!landed && center.y > -500f) { flights[i] = f; continue; }
                    if (landed)
                    {
                        p.Box.enabled = true;
                        Settle(p);
                        if (!p.Rammed && DustEmitter.Instance && f.velocity.y < -8)
                            DustEmitter.Instance.Impact(center, -f.velocity.y);
                    }
                    else p.Remove(); // outside the world, below the riverbed
                }
                if (f.summit) SummitBallistic--;
                flights[i] = flights[flights.Count - 1];
                flights.RemoveAt(flights.Count - 1);
            }
        }

        /// <summary>Frozen pieces do not notice when what they lie on goes away, so cascade-wake touching kinematic pieces.</summary>
        public void ThawAround(Bounds b)
        {
            var queue = new Queue<Bounds>();
            queue.Enqueue(b);
            int thawed = 0;
            while (queue.Count > 0 && thawed < 64)
            {
                Bounds cur = queue.Dequeue();
                foreach (var c in Physics.OverlapBox(cur.center, cur.extents + Vector3.one * .35f))
                {
                    if (c.TryGetComponent(out Piece p) && p.Body && p.Body.isKinematic)
                    {
                        p.Thaw();
                        thawed++;
                        if (p.Box) queue.Enqueue(p.Box.bounds);
                    }
                }
            }
        }
    }
}
