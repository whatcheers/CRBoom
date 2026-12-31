using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>Limits active physics while retaining visible flights and collidable wreckage.</summary>
    // StructureGraph can wake neighbours in LateUpdate. Retire bodies after it,
    // since Unity defers component destruction until the end of the frame.
    [DefaultExecutionOrder(1000)]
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

        public int RestingCount => resting.Count;
        internal int Moving => ActiveBodies + BallisticCount;
        public int ActiveBodies => ActiveStructural + ActiveFragments + SummitActive;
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
        readonly Dictionary<Vector3Int, HashSet<Piece>> pending = new();
        readonly Queue<Vector3Int> ready = new();
        readonly HashSet<Vector3Int> queued = new();
        readonly List<Piece> group = new(32);
        readonly Queue<Piece> retire = new();
        readonly List<(Piece piece, float score)> candidates = new List<(Piece, float)>();

        void Awake()
        {
            Instance = this;
            easyUntil = 0;
            gameObject.AddComponent<CityBlockBatch>();
        }

        static float easyUntil;
        /// <summary>Whole blocks are about to come down: for this long fewer pieces move at once, and what is far off comes to rest sooner.</summary>
        internal static void Ease(float seconds) => easyUntil = Mathf.Max(easyUntil, Time.time + seconds);
        static bool Giant => CedarRally.CamBotRaid.Active || CedarRally.PlantBlast.Going || Time.time < easyUntil;   // so much comes down that less of it may move at once
        internal static bool HeavyCollapse => CedarRally.PlantBlast.Going || Time.time < easyUntil;
        // The whole plant at once: 14000 pieces, and many more if every wall broke up again where it landed
        const int PlantStructural = 140, PlantFragments = 80, PlantShatters = 110;
        const int SmallGroup = 32, MaxGroup = 128;
        const double MergeMilliseconds = 2.5;
        static bool Plant => CedarRally.PlantBlast.Going;
        static int Enough => HeavyCollapse && !Plant ? 8 : 24;
        int plantShatters;
        bool leftovers, plantFell;                                                // it lies there, for as long as this city is loaded
        float nextLeftovers;
        readonly Queue<Piece> skinQueue = new();
        readonly HashSet<Piece> skinPending = new();
        const int SkinsPerFrame = 6;

        int StructuralBudget => HeavyCollapse ? Mathf.Min(activeStructuralBudget, PlantStructural) : Giant ? Mathf.Min(activeStructuralBudget, CedarRally.CamBotLoad.Structural) : activeStructuralBudget;
        int FragmentBudget => HeavyCollapse ? Mathf.Min(activeFragmentBudget, PlantFragments) : Giant ? Mathf.Min(activeFragmentBudget, CedarRally.CamBotLoad.Fragments) : activeFragmentBudget;

        const float SettleSpeed = 1.5f;                                           // m/s
        int settleCursor;

        // Far from the camera a piece that has all but stopped is put to rest without waiting for PhysX to agree
        void SettleFar(List<Piece> list, float beyond)
        {
#if DEVELOPMENT_BUILD
            using var sectionTimer = new CityMetrics.DebrisTimer(CityMetrics.DebrisSection.SettleFar);
#endif
            var eye = Camera.main;
            if (!eye) return;
            Vector3 from = eye.transform.position;
            for (int n = Mathf.Min(40, list.Count); n > 0 && list.Count > 0; n--)
            {
                int i = settleCursor++ % list.Count;
                var p = list[i];
                if (!p || !p.Body || p.Body.isKinematic || p.IsLatched || p.SummitDebris) continue;
                if ((p.Body.position - from).sqrMagnitude < beyond * beyond || p.Body.linearVelocity.sqrMagnitude > SettleSpeed * SettleSpeed) continue;
                if (!HasSupportBelow(p)) continue;
                list.RemoveAt(i);
                Settle(p);
            }
        }

        readonly List<MeshRenderer> rubble = new List<MeshRenderer>();
        int shadeCursor;

        int fragmentShade;
        bool shaded;

        // Nor do small loose fragments. Their shadows are given back when he has gone.
        void ShadeFragments()
        {
            float far = Giant || plantFell ? CedarRally.CamBotLoad.PieceShadow : 0;
            var eye = Camera.main;
            if (!eye) return;
            if (far <= 0)
            {
                if (!shaded) return;
                shaded = false;
                foreach (var p in debris) Shade(p, false);
                foreach (var p in fragments) Shade(p, false);
                foreach (var p in resting) Shade(p, false);
                return;
            }
            shaded = true;
            for (int n = Mathf.Min(64, fragments.Count); n > 0; n--)
            {
                var p = fragments[fragmentShade++ % fragments.Count];
                if (p) Shade(p, (p.transform.position - eye.transform.position).sqrMagnitude > far * far);
            }
        }

        internal static void Shade(Piece p, bool off)
        {
            if (!p || !p.TryGetComponent(out MeshRenderer r)) return;
            var mode = off ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
            if (r.shadowCastingMode != mode) r.shadowCastingMode = mode;
        }

        // Merged rubble far off casts no shadow. A few cells a frame are looked at.
        void ShadeRubble()
        {
            float far = Giant || plantFell ? CedarRally.CamBotLoad.RubbleShadow : 0;
            var eye = Camera.main;
            if (!eye) return;
            for (int n = 0; n < 24 && rubble.Count > 0; n++)
            {
                int i = shadeCursor++ % rubble.Count;
                var r = rubble[i];
                if (!r) { rubble[i] = rubble[rubble.Count - 1]; rubble.RemoveAt(rubble.Count - 1); continue; }
                var mode = far > 0 && r.bounds.SqrDistance(eye.transform.position) > far * far
                    ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
                if (r.shadowCastingMode != mode) r.shadowCastingMode = mode;
            }
        }

        bool diagnostics;
        float nextSample, worstMs;
        string report;

        void Update()
        {
            if (Plant) plantFell = true;
            if (HeavyCollapse) AdvanceFlights(Time.deltaTime, true);
            if (Input.GetKeyDown(KeyCode.F3)) diagnostics = !diagnostics;
            if (!diagnostics) return;
            worstMs = Mathf.Max(worstMs, Time.unscaledDeltaTime * 1000);
            if (Time.unscaledTime < nextSample) return;
            report = $"Debris    {Time.smoothDeltaTime * 1000:F1} ms    peak {worstMs:F1} ms\n" +
                     $"Bodies {ActiveBodies}    Flight {BallisticCount}    Resting {RestingCount}\n" +
                     $"Cosmetic {CosmeticDebris.Live}/675    Pooled {CosmeticDebris.Pooled}\n" +
                     $"World + rubble {CedarRally.StructuralReplication.DebrisBytesPerSecond / 1024:F1} KiB/s";
            worstMs = 0;
            nextSample = Time.unscaledTime + .25f;
        }

        void OnGUI()
        {
            if (diagnostics) GUI.Box(new Rect(14, 112, 310, 82), report ?? "");
        }

        public void Register(Piece p)
        {
            if (p.SummitDebris) summit.Add(p);
            else (p.IsFragment ? fragments : debris).Add(p);
            if (HeavyCollapse) { shaded = true; Shade(p, true); }                 // ShadeFragments gives it back to those close by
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

        public bool TakeShatter(Piece p)
        {
            if (Mounted) return false;
            if (Time.frameCount != shatterFrame) { shatterFrame = Time.frameCount; shatters = 0; }
            bool plant = plantFell && CedarRally.Places.InPenford(p.transform.position);
            if (plant && (plantShatters >= PlantShatters || shatters > 0)) return false;
            if (fragments.Count >= FragmentBudget * .8f || shatters++ >= shattersPerFrame) return false;
            if (plant) plantShatters++;
            return true;
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.DebrisManager);
#endif
            if (!HeavyCollapse) AdvanceFlights(Time.fixedDeltaTime, false);
            if (Giant && CedarRally.CamBotLoad.FarSettle > 0)
            {
                SettleFar(debris, CedarRally.CamBotLoad.FarSettle);
                SettleFar(fragments, CedarRally.CamBotLoad.FarSettle);
            }
            Trim(debris, Mounted ? Mathf.Min(96, activeStructuralBudget) : StructuralBudget);
            Trim(fragments, Mounted ? Mathf.Min(48, activeFragmentBudget) : FragmentBudget);
            Trim(summit, Mounted ? MountedSummitBudget : SummitBudget, true);
            // All of it is gone over in about ten seconds, so nothing is left hanging in the air for long
            if (!CedarRally.SessionManager.IsReplica) CheckSupports(Mathf.Clamp(resting.Count / 250, 8, Giant ? 32 : 40));
            if (Time.time < nextFreeze) return;
            nextFreeze = Time.time + freezeInterval;
            FreezeResting(debris);
            FreezeResting(fragments);
            FreezeResting(summit);
        }

        static readonly RaycastHit[] hits = new RaycastHit[32];

        // The exact shape of a piece stops only players: rubble passes through it, so it holds nothing up
        static bool IsSkin(Collider c) => c is MeshCollider && c.TryGetComponent(out Piece _);

        static bool Stable(RaycastHit hit)
        {
            if (hit.normal.y < .45f || IsSkin(hit.collider)) return false;
            var body = hit.rigidbody;
            if (body && CedarRally.CamBotCrush.Owns(body)) return false;    // rubble slides off the giant
            if ((Plant || Giant) && (body && !body.isKinematic || hit.collider.TryGetComponent(out Piece p) && !p.IsBroken)) return false;   // that is about to go too
            return !body || body.isKinematic || body.IsSleeping();
        }

        internal static bool HasSupportBelow(Piece p)
        {
            if (!p || !p.Box) return false;
            Bounds b = p.Box.bounds;
            float inset = Mathf.Min(0.10f, b.extents.y * 0.75f);
            var start = new Vector3(b.center.x, b.min.y + inset, b.center.z);
            var half = new Vector3(b.extents.x * .88f, .02f, b.extents.z * .88f);
            Quaternion rotation = Quaternion.identity;
            float maxHitY = b.min.y + 0.08f;
            if (p.SummitDebris)
            {
                start = b.center + Vector3.up * .15f;
                half = HalfSize(p.Box) * .98f;
                rotation = p.transform.rotation;
                maxHitY = b.center.y;
            }
            int count = Physics.BoxCastNonAlloc(start, half, Vector3.down, hits, rotation,
                .55f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (hits[i].transform != p.transform && hits[i].distance > 0 && hits[i].point.y <= maxHitY && Stable(hits[i])) return true;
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
#if DEVELOPMENT_BUILD
            using var sectionTimer = new CityMetrics.DebrisTimer(CityMetrics.DebrisSection.FreezeResting);
#endif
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
                if (!quiet || p.IsLatched || !HasSupportBelow(p)) continue;
                list.RemoveAt(i);
                Settle(p);
            }
        }

        void Settle(Piece p)
        {
            p.Freeze();
            p.Body.interpolation = RigidbodyInterpolation.None;
            p.transform.SetPositionAndRotation(p.Body.position, p.Body.rotation);
            ReplicaRest(p, true);
            retire.Enqueue(p);
        }

        internal void Laid(Piece p)
        {
            if (HeavyCollapse) { shaded = true; Shade(p, true); }
            ReplicaRest(p, true);
        }

        public void ReplicaRest(Piece p, bool settled)
        {
            if (!settled)
            {
                if (slots.TryGetValue(p, out int i)) RemoveResting(i);
                return;
            }
            if (slots.ContainsKey(p)) return;
            p.Resting = true;
            if (HeavyCollapse) { if (skinPending.Add(p)) skinQueue.Enqueue(p); }
            else p.Skin(true);
            slots.Add(p, resting.Count);
            resting.Add(p);
            Schedule(p);
        }

        static Vector3Int Cell(Piece p) => Vector3Int.FloorToInt(p.transform.position / 32f);

        void Schedule(Piece p)
        {
            if (pending.Count == 0 && !HeavyCollapse) nextLeftovers = Time.time + 1;
            var cell = Cell(p);
            if (!pending.TryGetValue(cell, out var bucket))
                pending.Add(cell, bucket = new HashSet<Piece>());
            bucket.Add(p);
            if (bucket.Count >= Enough && queued.Add(cell)) ready.Enqueue(cell);
        }

        // Release kinematic components after all physics steps and gameplay updates.
        // The independent box colliders remain in the static broadphase.
        void LateUpdate()
        {
            int retireMax = HeavyCollapse ? 128 : 32;
            for (int n = 0; n < retireMax && retire.Count > 0; n++)
            {
                var p = retire.Dequeue();
                if (p) p.ReleaseBody();
            }
            for (int n = 0; n < SkinsPerFrame && skinQueue.Count > 0; n++)
            {
                var p = skinQueue.Dequeue();
                skinPending.Remove(p);
                if (p && p.Resting) p.Skin(true);
            }
            // Let small arrivals share a mesh. Flush sparse cells once a second
            // and immediately after a heavy collapse ends.
            bool heavy = HeavyCollapse;
            if ((!heavy && leftovers) || (Time.time >= nextLeftovers && (heavy || pending.Count > 0)))
                QueueLeftovers();
            if (heavy)
            {
                leftovers = true;
                if (ready.Count > 0) BatchResting();
            }
            if (ready.Count > 0)
            {
                merging.Restart();
                while (ready.Count > 0 && merging.Elapsed.TotalMilliseconds < MergeMilliseconds) BatchResting();
            }
            ShadeRubble();
            ShadeFragments();
        }

        readonly System.Diagnostics.Stopwatch merging = new();

        // Cells where too few pieces came down to be worth a mesh of their own at once
        void QueueLeftovers()
        {
            leftovers = HeavyCollapse;
            nextLeftovers = Time.time + 1;
            foreach (var cell in pending)
                if (cell.Value.Count >= (Plant ? 8 : 2) && queued.Add(cell.Key)) ready.Enqueue(cell.Key);
        }

        void BatchResting()
        {
            var cell = ready.Dequeue();
            queued.Remove(cell);
            if (!pending.TryGetValue(cell, out var bucket)) return;
            group.Clear();
            // Keep ordinary batches local enough for the existing LOD and frustum tests.
            int limit = HeavyCollapse ? MaxGroup : SmallGroup;
            foreach (var member in bucket)
            {
                group.Add(member);
                if (group.Count == limit) break;
            }
            foreach (var member in group) bucket.Remove(member);
            if (bucket.Count == 0) pending.Remove(cell);
            else if (bucket.Count >= Enough && queued.Add(cell)) ready.Enqueue(cell);
            for (int i = group.Count - 1; i >= 0; --i)
            {
                var p = group[i];
                if (!p || !slots.ContainsKey(p) || !p.TryGetComponent(out MeshRenderer r) || !r.enabled ||
                    !p.TryGetComponent(out MeshFilter f) || !f.sharedMesh || !f.sharedMesh.isReadable)
                    group.RemoveAt(i);
            }
            if (group.Count == 0) return;
            if (group.Count == 1) { Schedule(group[0]); return; }
            var batch = new GameObject("Static rubble").AddComponent<FloorMesh>();
            batch.transform.SetParent(transform, false);
            batch.mergeOnStart = false;
            var members = group.ToArray();
            batch.Build(members, false);
            batch.Show();
            // Unity frustum-culls each cell. Cull sub-pixel rubble by screen size too.
            var lod = batch.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.015f, batch.GetComponentsInChildren<MeshRenderer>()) });
            lod.RecalculateBounds();
            rubble.AddRange(batch.GetComponentsInChildren<MeshRenderer>());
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
            if (batches.TryGetValue(p, out var batch) && batch.members.Length > SmallGroup)
            {
                int part = System.Array.IndexOf(batch.members, p);
                batch.mesh.Leave(part);
                batches.Remove(p);
                if (part >= 0) batch.members[part] = null;
                // Leave removes triangles in place. Retire the empty renderer
                // when the last piece wakes, without re-enabling old members.
                if (System.Array.TrueForAll(batch.members, member => member is null))
                    Destroy(batch.mesh.gameObject);
            }
            else if (batch.members != null)
            {
                batch.mesh.Unmerge();
                Destroy(batch.mesh.gameObject);
                foreach (var member in batch.members)
                {
                    batches.Remove(member);
                    if (member && member != p) Schedule(member);
                }
            }
            else if (p)
            {
                var cell = Cell(p);
                if (pending.TryGetValue(cell, out var bucket) && bucket.Remove(p) && bucket.Count == 0)
                    pending.Remove(cell);
            }
            if (p) { p.Resting = false; p.Skin(false); }
            resting[i] = resting[resting.Count - 1];
            slots[resting[i]] = i;
            resting.RemoveAt(resting.Count - 1);
            slots.Remove(p);
        }

        const float Slack = .25f;                                                 // m
        static readonly Collider[] near = new Collider[24];

        // Whether anything at all is against it. The box round a leaning piece is much bigger than the piece.
        static bool Touches(Piece p)
        {
            var box = p.Box;
            int count = Physics.OverlapBoxNonAlloc(p.transform.TransformPoint(box.center), HalfSize(box) + Vector3.one * Slack, near,
                p.transform.rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (near[i].transform != p.transform && !IsSkin(near[i]) && near[i].gameObject.layer != CedarRally.Player.Layer) return true;
            return false;
        }

        // One failed support can otherwise unmerge and wake a whole pile each
        // physics step. Distant plant neighbours get their own turn in the sweep.
        const float PlantNear = 120f;
        const int PlantWakesPerFrame = 2;
        int plantWakeFrame, plantWakes;

        void CheckSupports(int budget)
        {
#if DEVELOPMENT_BUILD
            using var sectionTimer = new CityMetrics.DebrisTimer(CityMetrics.DebrisSection.CheckSupports);
#endif
            int checks = Mathf.Min(resting.Count, budget);
            if (checks == 0) return;
            var eye = Camera.main;
            var player = CedarRally.Player.Instance;
            bool limitPlant = eye && player && !CedarRally.SessionManager.Online;
            Vector3 view = limitPlant ? eye.transform.position : default;
            Vector3 here = limitPlant ? player.Position : default;
            if (plantWakeFrame != Time.frameCount) { plantWakeFrame = Time.frameCount; plantWakes = 0; }
            while (checks-- > 0 && resting.Count > 0)
            {
                supportCursor %= resting.Count;
                var p = resting[supportCursor];
                if (!p || !p.Box) { RemoveResting(supportCursor); continue; }
                ++supportCursor;
                bool distantPlant = false;
                if (limitPlant && !p.SummitDebris)
                {
                    var bounds = p.Box.bounds;
                    distantPlant = (plantFell || bounds.SqrDistance(view) > PlantNear * PlantNear &&
                        bounds.SqrDistance(here) > PlantNear * PlantNear) && CedarRally.Places.InPenford(bounds.center);
                    if (distantPlant && plantWakes >= PlantWakesPerFrame) continue;
                }
                // Summit chunks can rest at any angle. Other settled chunks recheck their
                // own support after a supporting body is removed or blasted loose.
                if (HasSupportBelow(p) && (p.SummitDebris || Touches(p))) continue;
                // A failed check only establishes that this piece lost support.
                // Let the sweep check neighbours individually to avoid waking stable piles.
                p.Thaw();
                if (distantPlant) plantWakes++;
            }
        }

        static int CompareSummitCandidates((Piece piece, float score) a, (Piece piece, float score) b)
        {
            int priority = a.piece.SummitPriority.CompareTo(b.piece.SummitPriority);
            return priority == 0 ? a.score.CompareTo(b.score) : priority;
        }

        readonly List<Piece> keptLatched = new List<Piece>();

        void Trim(List<Piece> list, int max, bool prioritizeSummit = false)
        {
#if DEVELOPMENT_BUILD
            using var sectionTimer = new CityMetrics.DebrisTimer(CityMetrics.DebrisSection.Trim);
#endif
            if (list.Count <= max + (Giant ? CedarRally.CamBotLoad.TrimSlack : 0)) return;
            FreezeResting(list);
            int cap = Mathf.Max(1, max);
            if (list.Count <= cap) return;

            // Rank once per overflow, keeping latched, massive, fast and elevated bodies in PhysX.
            candidates.Clear();
            keptLatched.Clear();
            foreach (var p in list)
            {
                if (p.IsLatched) { keptLatched.Add(p); continue; }
                var body = p.Body;
                float score = body.mass * (1f + body.linearVelocity.magnitude +
                    Mathf.Sqrt(Mathf.Max(0, body.position.y)));
                candidates.Add((p, score));
            }
            int excess = candidates.Count - Mathf.Max(0, cap - keptLatched.Count);
            if (excess <= 0) { candidates.Clear(); keptLatched.Clear(); return; }
            if (prioritizeSummit) candidates.Sort(CompareSummitCandidates);
            else candidates.Sort((a, b) => a.score.CompareTo(b.score));
            list.Clear();
            for (int i = 0; i < keptLatched.Count; ++i) list.Add(keptLatched[i]);
            for (int i = 0; i < candidates.Count; ++i)
            {
                var p = candidates[i].piece;
                if (i >= excess) { list.Add(p); continue; }
                BeginFlight(p);
            }
            candidates.Clear();
            keptLatched.Clear();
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
            if (HeavyCollapse) body.interpolation = RigidbodyInterpolation.None;
        }

        static bool SweepSummit(Flight flight, Vector3 start, Vector3 sweep, out RaycastHit nearest)
        {
            nearest = default;
            float length = sweep.magnitude;
            if (length < .0001f) return false;
            int count = Physics.BoxCastNonAlloc(start, flight.halfSize, sweep / length, hits,
                flight.piece.Body.rotation, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float distance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                // Already-overlapping proxies may be part of the same collapsing shell.
                if (hits[i].distance <= 0 || hits[i].distance >= distance || IsSkin(hits[i].collider)) continue;
                nearest = hits[i];
                distance = hits[i].distance;
            }
            return distance < float.PositiveInfinity;
        }

        // Thousands of flights cost too much to go through several times a frame, so while the plant comes down it is once a drawn frame
        void AdvanceFlights(float dt, bool drawn)
        {
#if DEVELOPMENT_BUILD
            using var sectionTimer = new CityMetrics.DebrisTimer(CityMetrics.DebrisSection.AdvanceFlights);
#endif
            for (int i = flights.Count - 1; i >= 0; --i)
            {
                Flight f = flights[i];
                var p = f.piece;
                if (p && p.Body)
                {
                    var t = p.transform;
                    var offset = Vector3.Scale(p.Box.center, t.lossyScale);
                    var turned = drawn ? t.rotation : p.Body.rotation;
                    var start = (drawn ? t.position : p.Body.position) + turned * offset;
                    f.velocity += Physics.gravity * dt;
                    var center = start + f.velocity * dt;
                    var rotation = Quaternion.AngleAxis(f.spin.magnitude * dt * Mathf.Rad2Deg, f.spin) * turned;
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
                        rotation = p.Body.rotation;
                        landed = f.velocity.y <= 0 && Stable(contact);
                        if (!landed) f.velocity = Vector3.Reflect(f.velocity, contact.normal) * .35f;
                    }
                    else if (f.velocity.y <= 0 && Landing(origin, sweep, out var hit))
                    {
                        center = hit.point + Vector3.up * height;
                        landed = true;
                    }
                    var position = center - rotation * offset;
                    if (!CedarRally.SessionManager.IsReplica && p.Body && p.Body.mass >= CedarRally.PlayerRagdoll.CrushMinMass
                        && f.velocity.y <= -CedarRally.PlayerRagdoll.CrushMinDownSpeed)
                        CheckFlightCrush(p, start, center, rotation, f.halfSize, f.velocity, dt);
                    if (!landed && center.y > -500f)
                    {
                        if (drawn) { t.SetPositionAndRotation(position, rotation); flights[i] = f; continue; }
                        // Kinematic Move interpolates each render frame using the same
                        // fixed-step samples as dynamic debris, without moving the sweep.
                        p.Body.Move(position, rotation);
                        flights[i] = f;
                        continue;
                    }
                    p.Body.position = position;
                    p.Body.rotation = rotation;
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

        static void CheckFlightCrush(Piece p, Vector3 start, Vector3 center, Quaternion rotation, Vector3 halfSize, Vector3 velocity, float dt)
        {
            if (Mathf.Max(halfSize.x, Mathf.Max(halfSize.y, halfSize.z)) * 2f < CedarRally.PlayerRagdoll.CrushMinSize) return;
            if (-velocity.y < velocity.magnitude * CedarRally.PlayerRagdoll.CrushMinDownRatio) return;
            foreach (var player in CedarRally.PlayerRegistry.ConnectedPlayers)
            {
                if (!player || player.Replica || player.Dead || player.Flying) continue;
                if (player.Now != CedarRally.Player.State.OnFoot && player.Now != CedarRally.Player.State.Down) continue;
                if (player.Ragdoll) player.Ragdoll.TryCrushByBallisticPiece(p, start, center, rotation, halfSize, velocity, dt);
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
                    if (c.TryGetComponent(out Piece p) && p.Resting)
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
