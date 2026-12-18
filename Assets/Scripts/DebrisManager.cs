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

        readonly List<Piece> debris = new List<Piece>(), fragments = new List<Piece>();
        float nextFreeze;
        int shatters, shatterFrame, supportCursor;

        public int ActiveStructural => debris.Count;
        public int ActiveFragments => fragments.Count;
        public int BallisticCount => flights.Count;
        public int Count => ActiveStructural + ActiveFragments + BallisticCount + resting.Count;

        struct Flight
        {
            public Piece piece;
            public Vector3 velocity, spin, halfSize;
        }

        readonly List<Flight> flights = new List<Flight>();
        readonly List<Piece> resting = new List<Piece>();
        readonly Dictionary<Piece, int> slots = new Dictionary<Piece, int>();
        readonly Dictionary<Piece, (FloorMesh mesh, Piece[] members)> batches = new Dictionary<Piece, (FloorMesh, Piece[])>();
        readonly List<Piece> pending = new List<Piece>();
        readonly List<(Piece piece, float score)> candidates = new List<(Piece, float)>();

        void Awake() { Instance = this; }

        public void Register(Piece p) { (p.IsFragment ? fragments : debris).Add(p); }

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
            if (Time.time < nextFreeze) return;
            nextFreeze = Time.time + freezeInterval;
            FreezeResting(debris);
            FreezeResting(fragments);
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

        static bool HasSupportBelow(Piece p)
        {
            if (!p || !p.Box) return false;
            Bounds b = p.Box.bounds;
            var start = new Vector3(b.center.x, b.min.y + .35f, b.center.z);
            var half = new Vector3(b.extents.x * .9f, .02f, b.extents.z * .9f);
            int count = Physics.BoxCastNonAlloc(start, half, Vector3.down, hits, Quaternion.identity,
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
                if (!p.Body.IsSleeping() || !HasSupportBelow(p)) continue;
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
                if (HasSupportBelow(p)) continue;
                p.Thaw();
                ThawAround(p.Box.bounds);
            }
        }

        void Trim(List<Piece> list, int max)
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
            candidates.Sort((a, b) => a.score.CompareTo(b.score));
            list.Clear();
            for (int i = 0; i < candidates.Count; ++i)
            {
                var p = candidates[i].piece;
                if (i >= excess) { list.Add(p); continue; }
                var body = p.Body;
                flights.Add(new Flight {
                    piece = p, velocity = body.linearVelocity, spin = body.angularVelocity,
                    halfSize = Vector3.Scale(p.Box.size, p.transform.lossyScale) * .5f
                });
                p.Box.enabled = false;
                p.Freeze();
            }
            candidates.Clear();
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
                    if (f.velocity.y <= 0 && Landing(origin, sweep, out var hit))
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
