using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AlliantTower;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>
    /// Digging in every lawn on the map, 2 m deep. The city's ground stays as it is until something digs: then that square of 12.8 x 12.8 m gets real soil,
    /// and its neighbours follow when dirt is about to reach them. The soil's heights make the surface to see and the one to stand on, so people, cars and rubble need no changes.
    /// The dirt test flag also starts the player beside the dozer.
    /// </summary>
    [DefaultExecutionOrder(50)] // Consume the blade pose after Bulldozer.Update.
    public sealed class DirtSite : MonoBehaviour
    {
        const float Cell = .1f, Deep = 2f, SquareSize = DirtCity.SquareSize, Sunk = .3f, NearView = 75;
        const int Samples = 129, Room = 1000000, N = DirtSim.Side, Tile = 32, TilesAcross = N / Tile, Pages = 1400, FarStep = 4;
        // The whole map. The squares lie so that the first test's corner at Greene Square is one of theirs; downtown's 128 x 128 begin at DownX, DownZ
        internal const int DownX = 126, DownZ = 377, DownSide = 128;
        static readonly Vector2 Corner = new(354 - (91 + DownX) * SquareSize, 140 - (75 + DownZ) * SquareSize), PileAt = new(375.5f, 171.3f); static readonly Vector2Int Squares = new(760, 505);
        const float WakeAt = 320, SleepAt = 1400;                                      // m from a map tile: its ground is read, and forgotten
        const float PileRadius = 3.6f, PileHeight = 2.2f, Under = 20;                // Under: how far the soil's zero lies below the map's

        public static DirtSite Active { get; private set; }
        public DirtSim Soil { get; private set; } public DirtCity City { get; private set; }
        public bool Ready { get; private set; }
        public int RubbleBursts { get; private set; }
        public int RubbleGrains { get; private set; }
        static readonly Dictionary<Material, Color> matColorCache = new();
        public float OnRoad { get; private set; }
        public Vector3 StartSpot { get; private set; }
        public float StartYaw => 52.3f;
        /// <summary>The soil is being worked out. Otherwise it only lies there and costs nothing.</summary>
        public bool Awake_ { get; private set; }
        /// <summary>For the test, which measures the game without it.</summary>
        public bool Frozen, Hidden; public double Cost, WorstOpen, WorstDig; public readonly double[] Parts = new double[5]; readonly System.Diagnostics.Stopwatch clock = new();

        enum Look : byte { Fine, Lawn, Bare }
        /// <summary>What the game keeps of an open square.</summary>
        sealed class Plot { public DirtSim.Page page; public DirtCity.Ground ground; public TerrainData data; public TerrainCollider solid; public float low, tall, road; public float[] applied; public readonly Look[] looks = new Look[TilesAcross * TilesAcross]; public bool changed, loose, plain = true, busy; public Vector3 middle; }
        /// <summary>New heights of a square, worked out beside the game.</summary>
        sealed class Job { public Plot p; public readonly float[] tops = new float[N * N], east = new float[N], north = new float[N]; public readonly uint[] covers = new uint[N * N]; public float corner; public readonly Look[] looks = new Look[TilesAcross * TilesAcross]; public bool changed, loose, plain, shape; public float road; public readonly float[,] heights = new float[Samples, Samples]; }
        readonly Stack<Job> idle = new(); readonly ConcurrentQueue<Job> finished = new(); int jobs;
        readonly Dictionary<int, Plot> plots = new(); readonly List<Plot> order = new(); readonly List<DirtSim.Page> dressed = new(); readonly HashSet<int> pending = new(), never = new(); readonly ConcurrentQueue<(int age, int square, DirtCity.Ground ground)> worked = new(); int age, sweep; bool dressAgain;
        readonly Stack<(TerrainData data, TerrainCollider solid)> spare = new();
        Material clods, thrown, crumbs, sheet; readonly Material[] cityLawns = new Material[3]; Mesh[] tiles; Mesh wholeFar; MaterialPropertyBlock block; readonly List<Mesh> made = new();
        float quiet, settled = 99, dozerBlast = 99;

        static bool Wanted => SystemInfo.supportsComputeShaders
            && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null
            && Array.IndexOf(Environment.GetCommandLineArgs(), "-noDirt") < 0;
        static readonly int SquareId = Shader.PropertyToID("_Square");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            if (Wanted) SceneManager.sceneLoaded += (scene, _) => { if (scene.name == "DowntownWalk" && !Active) new GameObject("Dirt site").AddComponent<DirtSite>(); };
        }

        void Awake() => Active = this;

        IEnumerator Start()
        {
            yield return null; yield return null;
            var watch = System.Diagnostics.Stopwatch.StartNew(); City = new DirtCity(Corner, Squares, Cell); yield return City.Survey(); long read = watch.ElapsedMilliseconds;
            // Downtown first, for the dozer and its pile. It never goes back to sleep
            int home = Key(DownX + DownSide / 2, DownZ + DownSide / 2); places.Add(Vector3.zero);
            while (!City.Loaded(home % Squares.x, home / Squares.x) || !City.Loaded(DownX + 91, DownZ + 75)) { City.Follow(places, 1, float.MaxValue, 12, transform); if (watch.ElapsedMilliseconds > 60000) { Debug.LogError("DIRT downtown did not load"); enabled = false; yield break; } yield return null; }
            long cut = watch.ElapsedMilliseconds;
            for (int i = 0; i < 48; i++) { spare.Push(NewFloor()); if (i % 6 == 5) yield return null; }
            try { Build(); } catch (Exception e) { Debug.LogException(e); enabled = false; yield break; }
            Ready = true; Debug.Log($"DIRT ready in {watch.ElapsedMilliseconds} ms: survey {read}, downtown {cut - read}, {City.PieceCount} lawn pieces; pictures off by {City.MapError:0.000}");
        }

        void OnDestroy()
        {
            if (Active == this) Active = null;
            if (temporary && archive != null) EraseArchive();
            age++; Soil?.Dispose(); City?.Dispose(); foreach (var m in made) Destroy(m); foreach (var p in order) if (p.data) Destroy(p.data); foreach (var s in spare) Destroy(s.data); foreach (var m in new[] { clods, thrown, crumbs, sheet, cityLawns[0], cityLawns[1], cityLawns[2] }) if (m) Destroy(m);
        }

        public bool Contains(Vector3 p) => Ready && Soil.Has(p);

        void Build()
        {
            var origin = new Vector3(Corner.x, -Under, Corner.y);
            Soil = new DirtSim(origin, Squares, new Vector3Int(64, 20, 64), TestPaging ? (Soaking ? 96 : 32) : Pages, Cell, Room, 2.5f, 3, new[] { DirtSim.Soil.Dirt, DirtSim.Soil.Firm, DirtSim.Soil.Firm }) { near = 5, far = 6.5f };
            clods = new Material(Resources.Load<Shader>("Dirt/DirtClods")); thrown = new Material(clods.shader); thrown.EnableKeyword("FLYING"); crumbs = new Material(clods.shader); crumbs.EnableKeyword("CRUMBS"); sheet = new Material(Resources.Load<Shader>("Dirt/DirtGround")); block = new MaterialPropertyBlock();
            for (int k = 0; k < 3; k++)
            {
                var from = City.materials[k]; if (!from) continue; string end = k == 0 ? "" : (k + 1).ToString();
                var sc = from.mainTextureScale; var off = from.mainTextureOffset; var u = City.MapU(k); var v = City.MapV(k);
                sheet.SetTexture(k == 0 ? "_MainTex" : "_Tex" + end, from.mainTexture); sheet.SetColor("_Tint" + end, from.color);
                sheet.SetVector("_MapU" + end, new Vector4(u.x * sc.x, u.y * sc.x, u.z * sc.x + off.x, 0));
                sheet.SetVector("_MapV" + end, new Vector4(v.x * sc.y, v.y * sc.y, v.z * sc.y + off.y, 0));
                var m = cityLawns[k] = new Material(Resources.Load<Shader>("Dirt/DirtCity")) { name = from.name, color = from.color, mainTexture = from.mainTexture }; m.mainTextureScale = sc; m.mainTextureOffset = off; m.SetFloat("_Glossiness", from.GetFloat("_Glossiness")); m.SetFloat("_Metallic", from.GetFloat("_Metallic"));
                if (from.HasProperty("_BumpMap") && from.GetTexture("_BumpMap") is { } bump) { m.SetTexture("_BumpMap", bump); m.SetFloat("_BumpScale", from.HasProperty("_BumpScale") ? from.GetFloat("_BumpScale") : 1f); m.EnableKeyword("_NORMALMAP"); }
                if (from.HasProperty("_MetallicGlossMap") && from.GetTexture("_MetallicGlossMap") is { } ms) { m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICGLOSSMAP"); }
                if (from.HasProperty("_OcclusionMap") && from.GetTexture("_OcclusionMap") is { } ao) { m.SetTexture("_OcclusionMap", ao); m.SetFloat("_OcclusionStrength", from.HasProperty("_OcclusionStrength") ? from.GetFloat("_OcclusionStrength") : 1f); }
            }
            foreach (var m in new[] { clods, thrown, crumbs, sheet, cityLawns[0], cityLawns[1], cityLawns[2] })
            {
                if (!m) continue; m.SetBuffer("_Pages", Soil.Table); m.SetBuffer("_Squares", Soil.Squares); m.SetVector("_World", new Vector4(Squares.x, Squares.y)); m.SetFloat("_Cell", Cell); m.SetVector("_Origin", origin);
                if (m == sheet || m == clods || m == thrown || m == crumbs) { m.SetBuffer("_Tops", Soil.Tops); m.SetBuffer("_Cover", Soil.Cover); }
            }
            City.Repaint(m => cityLawns[Array.IndexOf(City.materials, m)] is { } own && own ? own : m);
            Soil.SendTableNow();
            // Every square uses the same few meshes: tiles with all columns for close by, and one with a quarter of them for far away
            Mesh Grid(int x0, int z0, int w, int step)
            {
                var ids = new List<Vector2>(); var tri = new List<int>(); int row = w / step + 1; for (int z = 0; z <= w; z += step) for (int x = 0; x <= w; x += step) ids.Add(new Vector2(x0 + x, z0 + z));
                for (int z = 0; z + 1 < row; z++) for (int x = 0; x + 1 < row; x++) { int a = x + z * row, b = a + row; tri.Add(a); tri.Add(b); tri.Add(a + 1); tri.Add(a + 1); tri.Add(b); tri.Add(b + 1); }
                var m = new Mesh { vertices = new Vector3[ids.Count], normals = new Vector3[ids.Count] }; m.SetUVs(0, ids); m.SetTriangles(tri, 0, false); m.bounds = new Bounds(new Vector3((x0 + w / 2f) * Cell, 0, (z0 + w / 2f) * Cell), new Vector3(w * Cell, 14, w * Cell)); m.UploadMeshData(true); made.Add(m); return m;
            }
            tiles = new Mesh[TilesAcross * TilesAcross]; for (int k = 0; k < tiles.Length; k++) tiles[k] = Grid(k % TilesAcross * Tile, k / TilesAcross * Tile, Tile, 1); wholeFar = Grid(0, 0, N, FarStep);

            StartSpot = new Vector3(363, (City.HeightAt(363, 161.7f) ?? 2.5f) + .05f, 161.7f);
            var dozer = Bulldozer.Make(this, StartSpot, StartYaw); foreach (var s in spare) dozer.PassThrough(s.solid);
            string[] under = { "Grass", "Ground base", "Scrub", "Sidewalks", "Roads", "Parking lots", "Plazas", "Kerbs", "Bridge decks", "Railway", "Far terrain" };
            foreach (var c in FindObjectsByType<MeshCollider>(FindObjectsSortMode.None)) if (under.Contains(c.name)) dozer.PassThrough(c);
            City.Changed += dozer.PassThrough; InitArchive(); Restart(false);
        }

        /// <summary>Fresh lawns, a fresh pile, and the bulldozer back where it began.</summary>
        public void Restart(bool erase = true)
        {
            if (erase && !EraseArchive()) return;
            age++; pending.Clear(); never.Clear(); unread.Clear(); waiting.Clear(); foreach (var p in order) GiveBack(p); order.Clear(); plots.Clear(); dressed.Clear(); Soil.Clear(); City.Mend(); OnRoad = 0; RubbleBursts = 0; RubbleGrains = 0;
            Bulldozer.Active.Put(StartSpot, StartYaw); OpenNow(Around(StartSpot, 9)); OpenNow(Around(new Vector3(PileAt.x, 0, PileAt.y), PileRadius + 1)); quiet = 0; Awake_ = true; Soil.Loosen(6); foreach (var p in order) Soil.Stir(p.page, 6); dressAgain = true;
        }

        // ---- opening squares ----
        readonly List<Vector3> places = new(); readonly HashSet<int> unread = new(); readonly List<(Vector3 at, float radius, float push, float until)> waiting = new();
        /// <summary>The ground of this square has been read. If not, it opens by itself once it is.</summary>
        bool Known(int s) { if (City.Loaded(s % Squares.x, s / Squares.x)) return true; unread.Add(s); return false; }
        void FollowMap()
        {
            places.Clear(); if (Player.Instance) places.Add(Player.Instance.Position); if (Camera.main) places.Add(Camera.main.transform.position); places.Add(Bulldozer.Active ? Bulldozer.Active.transform.position : StartSpot); places.Add(Vector3.zero);
            int awake = City.Awake; City.Follow(places, WakeAt, SleepAt, 2.5, transform);
            if (City.Awake <= awake) return;                                          // a tile came in: what waited for it goes ahead
            var now = unread.ToArray(); unread.Clear(); foreach (int s in now) OpenSoon(s);
            var late = waiting.ToArray(); waiting.Clear(); foreach (var b in late) if (Time.time < b.until) Dig(b.at, b.radius, b.push);
        }
        int Key(int x, int z) => x + z * Squares.x;
        List<int> Around(Vector3 p, float reach)
        {
            var l = new List<int>(); int x0 = Mathf.FloorToInt((p.x - reach - Corner.x) / SquareSize), x1 = Mathf.FloorToInt((p.x + reach - Corner.x) / SquareSize), z0 = Mathf.FloorToInt((p.z - reach - Corner.y) / SquareSize), z1 = Mathf.FloorToInt((p.z + reach - Corner.y) / SquareSize);
            for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) if (City.Inside(x, z)) l.Add(Key(x, z)); return l;
        }
        /// <summary>Works the squares out beside the game and opens them a few frames later.</summary>
        void OpenSoon(int s)
        {
            if (plots.ContainsKey(s) || never.Contains(s) || retry.Contains(s) || pending.Contains(s) || !Known(s)) return; pending.Add(s); int now = age; Task.Run(() => { DirtCity.Ground g = null; try { g = City.Work(s % Squares.x, s / Squares.x); } catch (Exception e) { Debug.LogException(e); } worked.Enqueue((now, s, g)); });
        }
        void OpenNow(List<int> want)
        {
            want.RemoveAll(s => plots.ContainsKey(s) || never.Contains(s) || retry.Contains(s) || !Known(s)); if (want.Count == 0) return; var got = new DirtCity.Ground[want.Count]; Parallel.For(0, got.Length, i => got[i] = City.Work(want[i] % Squares.x, want[i] / Squares.x)); for (int i = 0; i < got.Length; i++) Open(want[i], got[i]);
        }
        static float Pile(float x, float z) { float d = Vector2.Distance(new Vector2(x, z), PileAt); if (d > PileRadius * 1.2f) return 0; float a = Mathf.Atan2(z - PileAt.y, x - PileAt.x); return Mathf.Max(0, PileHeight * (1 - d / (PileRadius * (1 + .05f * Mathf.Sin(a * 3 + 1) + .04f * Mathf.Sin(a * 7))))); }
        readonly float[] up = new float[N * N];
        void Open(int s, DirtCity.Ground g)
        {
            pending.Remove(s); if (plots.ContainsKey(s)) return; if (g == null) { never.Add(s); return; }
            float x0 = Corner.x + g.x * SquareSize, z0 = Corner.y + g.z * SquareSize; float[] pile = null; if (new Rect(x0, z0, SquareSize, SquareSize).Overlaps(new Rect(PileAt.x - 5, PileAt.y - 5, 10, 10))) { pile = new float[N * N]; for (int i = 0; i < pile.Length; i++) pile[i] = Pile(x0 + (i % N + .5f) * Cell, z0 + (i / N + .5f) * Cell); }
            for (int i = 0; i < up.Length; i++) up[i] = g.height[i] + Under;
            if (Soil.FreeCount == 0) { retry.Add(s); return; }
            uint[] counts = null, covers = null;
            try
            {
                if (saved.Contains(s))
                {
                    var saved = archive.Read(ToFile(s));
                    counts = saved.counts; covers = saved.covers;
                }
            }
            catch (Exception e) { Failed(s, e); retry.Add(s); return; }
            var page = Soil.Lay(g.x, g.z, up, g.kind, Deep, pile);
            if (page == null) { retry.Add(s); return; }
            retry.Remove(s);
            if (counts != null) { Soil.Restore(page, counts, covers); Restores++; }
            var p = new Plot { page = page, ground = g, middle = new Vector3(x0 + SquareSize / 2, (g.low + g.high) / 2, z0 + SquareSize / 2) }; plots[s] = p; order.Add(p); p.low = g.low - Deep - .5f; p.tall = g.high - p.low + 7; var job = Take(p); Judge(job); Accept(job); if (counts != null) { Shape(job); if (job.shape) Give(job); } idle.Push(job); dressAgain = true;
        }
        void GiveBack(Plot p) { if (!p.solid) return; p.solid.gameObject.SetActive(false); spare.Push((p.data, p.solid)); p.solid = null; p.data = null; }
        (TerrainData, TerrainCollider) NewFloor()
        {
            var d = new TerrainData { heightmapResolution = Samples, alphamapResolution = 16, baseMapResolution = 16 }; d.SetDetailResolution(0, 8);
            var g = new GameObject("Grass") { layer = City.LawnLayer }; g.SetActive(false); g.transform.SetParent(transform, false); var c = g.AddComponent<TerrainCollider>(); c.terrainData = d; if (PlayableArea.Active) PlayableArea.Active.RegisterLanding(c); return (d, c);
        }

        void Update()
        {
            if (!Ready) return;
            clock.Restart(); FollowMap(); var dozer = Bulldozer.Active; float dt = Time.deltaTime;
            // Ground for the machine, a little ahead of it
            quiet = dozer && dozer.Driven ? 0 : quiet + dt; dozerBlast += dt; bool near = dozer && (quiet < 12 || dozerBlast < 12);
            if (near) { var at = dozer.transform.position; OpenNow(Around(at, 4)); foreach (int s in Around(at + dozer.Body.linearVelocity, 15)) OpenSoon(s); }
            while (Soil.Wanted.Count > 0) OpenSoon(Soil.Wanted.Dequeue());
            for (int i = 0; i < 2 && worked.TryDequeue(out var w); i++) if (w.age == age) Open(w.square, w.ground);
            WorstOpen = Math.Max(WorstOpen, clock.Elapsed.TotalMilliseconds);
            double t0 = clock.Elapsed.TotalMilliseconds, t1; void Lap(int k) { t1 = clock.Elapsed.TotalMilliseconds; Parts[k] += t1 - t0; t0 = t1; } Parts[0] += t0;
            // After a blast it runs a little longer than the dirt moves, so that the surface people stand on catches up
            Soil.machine = near; settled = Soil.Busy ? 0 : settled + dt; Awake_ = !Frozen && (near || settled < 1);
            if (Awake_ && dt > 0)
            {
                // Cover the same interval as the blade sweep, even when several physics
                // ticks precede one render. A parked machine needs no extra grid work.
                float elapsed = Mathf.Min(dt, .1f);
                int steps = dozer && dozer.Driven ? Mathf.CeilToInt(elapsed / Soil.step) + 1 : 12;
                Soil.Advance(elapsed, steps);
                if (Time.frameCount % 3 == 0) dressAgain = true;
            }
            Lap(1); Soil.ReadBack(); Lap(2);
            // A large blast can dirty hundreds of pages. Keep two worker slots
            // available to nearby surfaces while the rest rotate through the city.
            if (Soil.Restless && Player.Instance)
                QueueSurfaces(ref nearbySweep, Mathf.Min(3, jobs + 2), Player.Instance.Position);
            QueueSurfaces(ref sweep, 4, null);
            int budget = Soil.Restless ? 2 : 1;
            while (budget > 0 && finished.TryDequeue(out var job))
            {
                jobs--; job.p.busy = false;
                if (plots.TryGetValue(Key(job.p.page.x, job.p.page.z), out var still) && still == job.p)
                {
                    Accept(job);
                    if (job.shape) { Give(job); budget--; }
                }
                idle.Push(job);
            }
            PageTerrain(); Lap(3);
            if (Time.frameCount % 30 == 0) { float road = 0; foreach (var p in order) road += p.road; OnRoad = road; }
            if (!Hidden) Draw(); Lap(4);
            if (dt > 0) WorkDust(dozer, dt);
            Cost = clock.Elapsed.TotalMilliseconds;
        }


        int nearbySweep;
        void QueueSurfaces(ref int cursor, int limit, Vector3? focus)
        {
            for (int i = 0; i < order.Count && jobs < limit; i++)
            {
                cursor = (cursor + 1) % order.Count;
                var p = order[cursor];
                if (!p.page.news || p.busy) continue;
                if (focus.HasValue && (p.middle - focus.Value).sqrMagnitude > 36 * 36) continue;
                p.page.news = false; p.busy = true;
                var job = Take(p);
                jobs++;
                Task.Run(() =>
                {
                    try { Judge(job); Shape(job); }
                    catch (Exception e) { Debug.LogException(e); }
                    finished.Enqueue(job);
                });
            }
        }

        internal static readonly bool Soaking = Environment.GetCommandLineArgs().Contains("-dirtTest") && Environment.GetCommandLineArgs().Contains("-dirtSoak");
        static readonly bool TestPaging = Soaking || Environment.GetCommandLineArgs().Contains("-pagingTest");
        public int Restores { get; private set; }
        public int StorageFailures { get; private set; }
        internal int Waiting => retry.Count;
        internal void Prepare(Vector3 at) => OpenNow(Around(at, 9));
        DirtArchive archive;
        readonly HashSet<int> saved = new(), retry = new();
        readonly Dictionary<Plot, Task> writes = new();
        readonly HashSet<Plot> pristine = new();
        bool draining, temporary;
        float errorUntil, confirmUntil, nextRetry;
        int snapshots;
        public int Evictions { get; private set; }

        void InitArchive()
        {
            temporary = Campaign.Active || SessionManager.Online || Array.IndexOf(Environment.GetCommandLineArgs(), "-dirtTest") >= 0;
            string root = temporary ? Path.Combine(Application.temporaryCachePath, "soil-" + Guid.NewGuid().ToString("N"))
                : Path.Combine(Application.persistentDataPath, "DowntownSoil-v1");
            archive = new DirtArchive(root);
            foreach (string path in Directory.EnumerateFiles(root, "soil-????????.dirt*"))
                if (!path.EndsWith(".tmp") && int.TryParse(Path.GetFileName(path).Substring(5, 8),
                    System.Globalization.NumberStyles.HexNumber, null, out int key)) saved.Add(FromFile(key));
        }

        // Downtown's squares keep the numbers they had when there was only downtown, so older earthworks still load
        static int ToFile(int s) { int x = s % Squares.x - DownX, z = s / Squares.x - DownZ; return x >= 0 && z >= 0 && x < DownSide && z < DownSide ? x + z * DownSide : s + 0x100000; }
        static int FromFile(int f) => f >= 0x100000 ? f - 0x100000 : f % DownSide + DownX + (f / DownSide + DownZ) * Squares.x;

        void Failed(int key, Exception e)
        {
            StorageFailures++; errorUntil = Time.unscaledTime + 5;
            Debug.LogError($"Soil archive {key}: {e.GetBaseException().Message}");
        }

        void OnGUI()
        {
            if (Time.unscaledTime < errorUntil) GUI.Box(new Rect(20, 80, 460, 32), "Soil storage error. Check free space and the game log.");
            else if (Time.unscaledTime < confirmUntil) GUI.Box(new Rect(20, 80, 460, 32), "Press Shift + Backspace again to erase all saved earthworks.");
            else if (retry.Count > 0) GUI.Box(new Rect(20, 80, 320, 32), "Waiting for soil storage...");
        }

        public void RecoverMachine()
        {
            if (!Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift))
            {
                confirmUntil = 0;
                OpenNow(Around(StartSpot, 9));
                Bulldozer.Active.Put(StartSpot, StartYaw);
            }
            else if (Time.unscaledTime < confirmUntil) { confirmUntil = 0; Restart(); }
            else confirmUntil = Time.unscaledTime + 4;
        }

        bool EraseArchive()
        {
            try
            {
                foreach (var task in writes.Values) try { task.Wait(); } catch (AggregateException) { }
                archive.Reset();
                writes.Clear(); pristine.Clear(); retry.Clear(); saved.Clear(); draining = false;
                return true;
            }
            catch (Exception e) { Failed(-1, e); return false; }
        }

        float Distance(Plot p)
        {
            float d = Player.Instance ? Away(p.page, Player.Instance.Position) : float.MaxValue;
            if (Bulldozer.Active) d = Mathf.Min(d, Away(p.page, Bulldozer.Active.transform.position));
            return d;
        }

        bool Eligible(Plot p) => !p.busy && !p.page.news && Distance(p) > (TestPaging ? 45 * 45 : 150 * 150) && Soil.CanArchive(p.page)
            && !Occupied(p);

        readonly Collider[] nearbyBodies = new Collider[128];
        bool Occupied(Plot p)
        {
            if (!p.solid) return false;
            int n = Physics.OverlapBoxNonAlloc(p.middle, new Vector3(7, 6, 7), nearbyBodies, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (nearbyBodies[i].attachedRigidbody is { } body && !body.isKinematic) return true;
            return n == nearbyBodies.Length;
        }

        internal IEnumerator PagingCheck(Action<bool,string> pass)
        {
            int target = -1;
            var counts = new uint[N*N]; var covers = new uint[N*N];
            for (int s = 0; s < Squares.x * Squares.y && order.Count < Soil.Pages; s++)
            {
                int x = s % Squares.x, z = s / Squares.x;
                if (x < DownX + 30 || x > DownX + 90 || z < DownZ + 30 || z > DownZ + 90 || plots.ContainsKey(s)) continue;
                var g = City.Work(x,z);
                if (g == null || g.lawn < 100) continue;
                Open(s,g);
                if (!plots.TryGetValue(s,out var plot)) continue;
                if (target >= 0 && Distance(plot) <= Distance(plots[target])) continue;
                target = s;
                plot.page.covers.CopyTo(covers);
                for (int i = 0; i < counts.Length; i++)
                    counts[i] = g.kind[i] is > 0 and < 128 ? (60u << 12) | 3u : 0u;
                Soil.Restore(plot.page, counts, covers);
                plot.changed = true;
            }
            pass(target >= 0 && Soil.FreeCount == 0, "filled reduced page pool");
            if (target < 0) yield break;
            float until = Time.realtimeSinceStartup + 45;
            while (plots.ContainsKey(target) && Time.realtimeSinceStartup < until) yield return null;
            pass(!plots.ContainsKey(target), $"evicted modified patch, {Evictions} evictions");
            if (plots.ContainsKey(target)) yield break;
            OpenNow(new List<int> {target});
            bool done = false, same = false;
            if (plots.TryGetValue(target,out var restored) && Soil.TrySnapshot(restored.page,(a,b) =>
                { same = a != null && a.SequenceEqual(counts) && b.SequenceEqual(covers); done = true; }))
                while (!done && Time.realtimeSinceStartup < until) yield return null;
            pass(same, "GPU material counts and covers identical on return");
        }

        static bool Original(Plot p, uint[] counts, uint[] covers)
        {
            int soil = Mathf.RoundToInt(Deep / Cell * DirtSim.PerCell);
            int sod = Mathf.RoundToInt(.25f / Cell * DirtSim.PerCell);
            uint layers = (uint)(soil - sod) << 12 | (uint)sod << 24;
            var kinds = p.ground.kind;
            for (int i = 0; i < counts.Length; i++)
            {
                bool dug = kinds[i] is > 0 and < 128;
                if (counts[i] != (dug ? layers : 0u)) return false;
                int k = kinds[i] & 127;
                uint cover = (k > 0 ? 2u | (uint)(k - 1) << 24 : 0u) | (dug ? 16u : 72u) | (kinds[i] > 128 ? 128u : 0u);
                if (covers[i] != cover) return false;
            }
            return true;
        }

        void SavePlot(Plot p)
        {
            int epoch = age, key = Key(p.page.x, p.page.z);
            if (Soil.TrySnapshot(p.page, (counts, covers) =>
            {
                snapshots--;
                if (epoch != age || counts == null) return;
                if (!saved.Contains(key) && (Mathf.Abs(p.middle.x - PileAt.x) > 14 || Mathf.Abs(p.middle.z - PileAt.y) > 14) && Original(p, counts, covers))
                {
                    pristine.Add(p);
                    writes[p] = Task.CompletedTask;
                    return;
                }
                float road = p.road, laid = p.page.laid;
                writes[p] = Task.Run(() => archive.Write(ToFile(key), counts, covers, laid, road));
            })) snapshots++;
        }

        readonly List<Plot> completed = new();
        void FinishWrites()
        {
            completed.Clear();
            foreach (var pair in writes) if (pair.Value.IsCompleted) completed.Add(pair.Key);
            foreach (var p in completed)
            {
                var task = writes[p]; writes.Remove(p);
                int key = Key(p.page.x, p.page.z);
                if (task.IsFaulted) { Failed(key, task.Exception); continue; }
                if (!pristine.Remove(p)) saved.Add(key);
                if (!draining || !Eligible(p) || !Soil.SnapshotValid(p.page)) continue;
                if (p.solid) { City.Unhole(p.page.x, p.page.z); GiveBack(p); }
                Soil.Free(p.page); plots.Remove(key); order.Remove(p); dressAgain = true; Evictions++;
            }
        }

        void PageTerrain()
        {
            if (order.Count >= Soil.Pages * .8f || retry.Count > 0) draining = true;
            else if (order.Count <= Soil.Pages * .65f) draining = false;
            FinishWrites();
            if (retry.Count > 0 && Soil.FreeCount > 0 && Time.unscaledTime >= nextRetry)
            {
                int key = retry.First(); retry.Remove(key); OpenSoon(key);
                nextRetry = Time.unscaledTime + .05f;
            }
            if (saved.Count > 0 && Player.Instance && Time.frameCount % 8 == 0)
            {
                foreach (int key in Around(Player.Instance.Position, TestPaging ? 20 : 95))
                    if (saved.Contains(key)) OpenSoon(key);
            }
            if (!draining || snapshots + writes.Count >= 3 || Time.unscaledTime < errorUntil) return;
            Plot best = null; float far = -1;
            foreach (var p in order)
            {
                float distance = Distance(p);
                
                if (distance <= far || writes.ContainsKey(p) || !Eligible(p)) continue;
                best = p; far = distance;
            }
            if (best != null) SavePlot(best);
        }

        void OnApplicationQuit()
        {
            if (!Ready || temporary || SessionManager.Online || Campaign.Active) return;
            Soil.machine = false;
            for (int i = 0; Soil.Busy && i < 600; i++)
            {
                Soil.Advance(.05f);
                while (Soil.Wanted.Count > 0) OpenNow(new List<int> { Soil.Wanted.Dequeue() });
                Soil.ReadBack(); UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests();
            }
            Soil.SettleWindow();
            for (int i = 0; i < order.Count + 4; i++)
            {
                Soil.ReadBack(); UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests();
                if (i >= 2 && !Soil.Behind) break;
            }
            foreach (var task in writes.Values) try { task.Wait(); } catch (AggregateException) { }
            draining = false; FinishWrites();
            foreach (var p in order)
            {
                if (!Soil.CanArchive(p.page)) { Debug.LogWarning("Unsettled soil at quit"); continue; }
                SavePlot(p);
                if (snapshots >= 8) UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests();
                if (writes.Count >= 8) { foreach (var task in writes.Values) try { task.Wait(); } catch (AggregateException) { } FinishWrites(); }
            }
            UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests();
            foreach (var task in writes.Values) try { task.Wait(); } catch (AggregateException) { }
            FinishWrites();
        }

        /// <summary>Every explosion in the game comes past here. One C4 has radius 8 and push 14, and that is size 1.</summary>
        public static void Blast(Vector3 at, float radius, float push) { var me = Active; if (me && me.Ready && !(me.Frozen && me.Hidden)) { var c = System.Diagnostics.Stopwatch.StartNew(); me.Rock(at, radius, push); me.Dig(at, radius, push); me.WorstDig = Math.Max(me.WorstDig, c.Elapsed.TotalMilliseconds); } }
        static Color SampleMasonryColor(Material[] mats)
        {
            Material m = null;
            if (mats != null) foreach (var cand in mats) { if (!cand) continue; string ln = cand.name.ToLowerInvariant(); if (ln.Contains("glass") || ln.Contains("window")) continue; m = cand; break; }
            if (!m) return new Color(0.66f, 0.64f, 0.60f);
            if (matColorCache.TryGetValue(m, out var cached)) return cached;
            Color col = new Color(0.66f, 0.64f, 0.60f);
            bool sampled = false;
            if (m.mainTexture is Texture2D t && t.isReadable && t.width > 0 && t.height > 0)
            {
                try
                {
                    float sr = 0, sg = 0, sb = 0; int cnt = 0;
                    for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
                    {
                        var px = t.GetPixelBilinear((x + 0.5f) / 8f, (y + 0.5f) / 8f);
                        sr += px.r; sg += px.g; sb += px.b; cnt++;
                    }
                    if (cnt > 0) { var tint = m.HasProperty("_Color") ? m.color : Color.white; col = new Color(sr / cnt * tint.r, sg / cnt * tint.g, sb / cnt * tint.b); sampled = true; }
                }
                catch { }
            }
            if (!sampled)
            {
                string n = m.name.ToLowerInvariant();
                if (n.StartsWith("broken")) col = m.color;                        // the inside of a building has its own colour
                else if (n.Contains("brick"))
                {
                    float h = ((m.name.GetHashCode() & 0xff) / 255f - 0.5f) * 0.08f;
                    col = new Color(Mathf.Clamp01(0.58f + h), Mathf.Clamp01(0.28f + h * 0.5f), Mathf.Clamp01(0.21f + h * 0.4f));
                }
                else if (n.Contains("limestone") || n.Contains("stone") || n.Contains("church")) col = new Color(0.74f, 0.69f, 0.59f);
                else if (n.Contains("siding") || n.Contains("panel") || n.Contains("ribbed")) col = new Color(0.64f, 0.64f, 0.62f);
                else if (m.HasProperty("_Color") && m.color != Color.white) col = m.color;
            }
            matColorCache[m] = col;
            return col;
        }
        /// <summary>Converts broken building facade masonry or structural fracture seams into GPU rubble grains.</summary>
        public static bool TryEmitMasonry(Bounds worldBounds, Vector3 velocity, Material[] mats, float densityScale)
        {
            var me = Active;
            if (!me || !me.Ready || (me.Frozen && me.Hidden)) return false;
            var c = worldBounds.center;
            int home = me.Key(Mathf.FloorToInt((c.x - Corner.x) / SquareSize), Mathf.FloorToInt((c.z - Corner.y) / SquareSize)); if (!me.City.Inside(home % Squares.x, home / Squares.x) || !me.City.Loaded(home % Squares.x, home / Squares.x)) return false;
            me.OpenNow(me.Around(c, 4f));
            foreach (int s in me.Around(c, 14f)) if (me.plots.TryGetValue(s, out var p)) me.Soil.Stir(p.page, 12);
            float vol = Mathf.Max(0.05f, worldBounds.size.x * worldBounds.size.y * worldBounds.size.z);
            int count = Mathf.Clamp(Mathf.RoundToInt((float)(vol / me.Soil.GrainVolume) * 0.55f * densityScale), 48, 380);
            float spread = Mathf.Clamp(velocity.magnitude * 0.28f + 1.8f, 1.8f, 6.5f);
            int spawned = me.Soil.SpawnRubble(c, worldBounds.extents * 0.85f, velocity, spread, SampleMasonryColor(mats), count);
            if (spawned <= 0) return false;
            me.RubbleBursts++;
            me.RubbleGrains += spawned;
            me.Awake_ = true;
            me.dressAgain = true;
            return true;
        }
        void Rock(Vector3 at, float radius, float push)
        {
            var dozer = Bulldozer.Active; if (dozer)
            {
                var away = dozer.Body.worldCenterOfMass - at; float hit = 1 - away.magnitude / (radius * 1.2f);
                if (hit > 0) { away.y = 0; dozer.Body.AddForce((away.normalized + Vector3.up * .5f) * (push * .35f * hit), ForceMode.VelocityChange); }      // 20 tonnes: it rocks, it does not fly
            }
        }
        void Dig(Vector3 at, float radius, float push)
        {
            var dozer = Bulldozer.Active; float size = Mathf.Clamp(radius / 8 * Mathf.Clamp(push / 14, .4f, 1.3f), .3f, 2.6f), reach = 4 * size;
            var about = Around(at, reach); bool known = true; foreach (int s in about) known &= City.Loaded(s % Squares.x, s / Squares.x);
            if (!known) { if (waiting.Count < 64) waiting.Add((at, radius, push, Time.time + 15)); return; }       // far from everybody: the hole comes when the ground is read
            // On a roof or a bridge, or in the middle of a street, it digs nothing
            float? floor = Soil.Has(at) ? Soil.TopAt(at) : City.HeightAt(at.x, at.z); if (floor is not { } f || at.y > f + 2.2f * size || at.y < f - 4) return;
            var here = about; var fresh = here.Where(s => !plots.ContainsKey(s) && !never.Contains(s)).ToArray(); var got = new DirtCity.Ground[fresh.Length]; Parallel.For(0, got.Length, i => got[i] = City.Work(fresh[i] % Squares.x, fresh[i] / Squares.x));
            bool dirt = fresh.Length < here.Count; foreach (var g in got) dirt |= g != null && LawnWithin(g, at, 2.4f * size); if (!dirt) return;
            for (int i = 0; i < got.Length; i++) Open(fresh[i], got[i]);
            Soil.Blast(at, size); foreach (int s in Around(at, 7 * size)) if (plots.TryGetValue(s, out var p)) Soil.Stir(p.page, 12);
            if (dozer && (dozer.transform.position - at).sqrMagnitude < 400) dozerBlast = 0;
            if (size > .45f) StartCoroutine(BlastDust(at, size));
        }
        static bool LawnWithin(DirtCity.Ground g, Vector3 at, float reach)
        {
            float x0 = Corner.x + g.x * SquareSize, z0 = Corner.y + g.z * SquareSize; for (int z = 0; z < N; z += 3) for (int x = 0; x < N; x += 3) if (g.kind[x + z * N] is > 0 and < 128) { float dx = x0 + x * Cell - at.x, dz = z0 + z * Cell - at.z; if (dx * dx + dz * dz < reach * reach) return true; } return false;
        }

        // A brown cloud with the dirt, a skirt along the ground, then puffs where it comes down
        IEnumerator BlastDust(Vector3 at, float size)
        {
            var dust = DustEmitter.Instance; if (!dust || !Soil.Has(at) || Soil.TopAt(at) < at.y - 1.5f * size) yield break;
            for (int i = 0; i < 20; i++) dust.Earth(at + UnityEngine.Random.insideUnitSphere * size, new Vector3(UnityEngine.Random.Range(-3f, 3f), UnityEngine.Random.Range(4f, 15f), UnityEngine.Random.Range(-3f, 3f)) * size, UnityEngine.Random.Range(3f, 5.5f) * size, UnityEngine.Random.Range(2f, 4.5f), .5f);
            for (int i = 0; i < 20; i++) { var way = Quaternion.Euler(0, i * 360 / 20f + UnityEngine.Random.Range(-9f, 9f), 0) * Vector3.forward; dust.Earth(at + way * size + Vector3.up * .5f, way * (UnityEngine.Random.Range(8f, 14f) * size) + Vector3.up * .6f, UnityEngine.Random.Range(2.5f, 4.5f) * size, UnityEngine.Random.Range(1.6f, 3.4f), .45f); }
            yield return new WaitForSeconds(.9f);
            for (int i = 0; i < 26 && Ready; i++)
            {
                var off = UnityEngine.Random.insideUnitCircle * (11 * size); var p = at + new Vector3(off.x, 0, off.y); if (Contains(p)) { p.y = Soil.TopAt(p) + .15f; dust.Earth(p, new Vector3(off.x * .06f, .5f, off.y * .06f), UnityEngine.Random.Range(.7f, 1.8f), UnityEngine.Random.Range(.7f, 1.6f), .35f); }
                if (i % 2 == 0) yield return new WaitForSeconds(.07f);
            }
        }

        // The blade and the tracks raise some too
        float owedPuffs;
        void WorkDust(Bulldozer dozer, float dt)
        {
            var dust = DustEmitter.Instance; if (!dust || !dozer || !dozer.Driven || !Contains(dozer.transform.position)) return;
            float speed = dozer.Body.linearVelocity.magnitude; if (speed < .3f) return; bool pushes = dozer.BladeLoad > 8000;
            owedPuffs += dt * speed * (pushes ? 5 : 1.6f); var t = dozer.transform;
            for (; owedPuffs > 1; owedPuffs--)
            {
                float side = UnityEngine.Random.value < .5f ? -1 : 1; bool blade = pushes && UnityEngine.Random.value < .6f; var p = t.TransformPoint(blade ? new Vector3(side * UnityEngine.Random.Range(.4f, 1.8f), .5f, 3.3f) : new Vector3(side * 1.05f, .1f, -1.9f));
                if (Contains(p) && Soil.LooseAt(p)) dust.Earth(p, dozer.Body.linearVelocity * .3f + new Vector3(UnityEngine.Random.Range(-.6f, .6f), UnityEngine.Random.Range(.3f, .9f), UnityEngine.Random.Range(-.6f, .6f)), UnityEngine.Random.Range(.8f, 1.9f), UnityEngine.Random.Range(.8f, 2f), .3f);
            }
        }

        void Draw()
        {
            var cam = Camera.main; if (!cam) return; var eye = cam.transform.position;
            foreach (var m in new[] { clods, thrown, crumbs }) { m.SetBuffer("_Grains", Soil.Grains); m.SetBuffer("_Visible", Soil.Visible); m.SetFloat("_Radius", Cell * .5f); m.SetInt("_Capacity", Soil.capacity); m.SetVector("_GrainBase", Soil.GrainBase); }
            thrown.SetBuffer("_Flying", Soil.Flying); crumbs.SetBuffer("_Crumbs", Soil.Crumbs);
            if (dressAgain || Time.frameCount % 20 == 0) { dressAgain = false; dressed.Clear(); foreach (var p in order) if (p.loose && (p.middle - eye).sqrMagnitude < 110 * 110) dressed.Add(p.page); if (dressed.Count > DirtSim.CrumbMost) dressed.Sort((a, b) => Away(a, eye).CompareTo(Away(b, eye))); Soil.Dress(dressed); }
            foreach (var p in order)
            {
                var at = Matrix4x4.Translate(new Vector3(Corner.x + p.page.x * SquareSize, p.middle.y, Corner.y + p.page.z * SquareSize)); block.SetVector(SquareId, new Vector4(p.page.x * N, p.page.z * N, p.middle.y)); bool far = (p.middle - eye).sqrMagnitude > NearView * NearView;
                if (far || p.plain) Graphics.DrawMesh(wholeFar, at, sheet, 0, null, 0, block, !p.plain, true);
                else for (int k = 0; k < tiles.Length; k++) if (p.looks[k] != Look.Bare) Graphics.DrawMesh(tiles[k], at, sheet, 0, null, 0, block, p.looks[k] == Look.Fine, true);
            }
            var about = new Bounds(eye, Vector3.one * 500);
            Graphics.DrawProceduralIndirect(clods, about, MeshTopology.Triangles, Soil.DrawArgs, 0, null, null, UnityEngine.Rendering.ShadowCastingMode.Off);
            if (dressed.Count > 0) Graphics.DrawProceduralIndirect(crumbs, about, MeshTopology.Triangles, Soil.CrumbArgs, 0, null, null, UnityEngine.Rendering.ShadowCastingMode.Off);
            if (Soil.Restless) Graphics.DrawProceduralIndirect(thrown, about, MeshTopology.Triangles, Soil.FlyArgs, DirtSim.FlyDrawAt);
        }
        static float Away(DirtSim.Page p, Vector3 eye) { float x = Corner.x + (p.x + .5f) * SquareSize - eye.x, z = Corner.y + (p.z + .5f) * SquareSize - eye.z; return x * x + z * z; }

        Job Take(Plot p)
        {
            var job = idle.Count > 0 ? idle.Pop() : new Job(); job.p = p; job.shape = false; var here = p.page; here.tops.CopyTo(job.tops); here.covers.CopyTo(job.covers);
            // The last row of its surface belongs to the squares beside it
            DirtSim.Page east = Soil.At(here.x + 1, here.z), north = Soil.At(here.x, here.z + 1), both = Soil.At(here.x + 1, here.z + 1);
            for (int k = 0; k < N; k++) { job.east[k] = Next(east, p, 0, k, N - 1, k); job.north[k] = Next(north, p, k, 0, k, N - 1); } job.corner = Next(both, p, 0, 0, N - 1, N - 1); return job;
        }
        static float Stand(float top, DirtCity.Ground g, int i) { float h = top * Cell - Under; return g.kind[i] == 0 && h - g.height[i] < .03f ? h - Sunk : h; }
        float Next(DirtSim.Page n, Plot p, int x, int z, int ox, int oz)
        {
            if (n == null || !plots.TryGetValue(Key(n.x, n.z), out var q)) return Stand(p.page.tops[ox + oz * N], p.ground, ox + oz * N); return Stand(n.tops[x + z * N], q.ground, x + z * N);
        }

        /// <summary>Looks at a square's new heights: which parts are still lawn, which are bare road, how much dirt lies on the road.</summary>
        static void Judge(Job job)
        {
            var tops = job.tops; var covers = job.covers; var g = job.p.ground; double road = 0; bool changed = false, loose = false, plain = true;
            for (int t = 0; t < job.looks.Length; t++)
            {
                int x0 = t % TilesAcross * Tile, z0 = t / TilesAcross * Tile; bool lawn = true, bare = true;
                for (int z = z0; z <= Mathf.Min(z0 + Tile, N - 1); z++) for (int x = x0; x <= Mathf.Min(x0 + Tile, N - 1); x++)
                {
                    int i = x + z * N; bool own = x < x0 + Tile && z < z0 + Tile; float over = tops[i] * Cell - Under - g.height[i]; uint c = covers[i]; if ((c & 4) != 0) loose = true;
                    if (g.kind[i] != 0) { bare = false; if (over > .03f || over < -.03f || (c & 6) != 2) { lawn = false; if (g.kind[i] < 128 || over > .01f) changed = true; } }
                    else if (over > .005f) { lawn = bare = false; changed = true; if (own) road += over; } else if (lawn && !bare) lawn = false;
                }
                if (bare) lawn = false; job.looks[t] = bare ? Look.Bare : lawn ? Look.Lawn : Look.Fine; if (!lawn) plain = false;
            }
            job.road = (float)(road * Cell * Cell); job.changed = changed; job.loose = loose; job.plain = plain && !changed;
        }
        static void Accept(Job job) { var p = job.p; Array.Copy(job.looks, p.looks, p.looks.Length); p.road = job.road; p.changed = job.changed; p.loose = job.loose; p.plain = job.plain; }

        /// <summary>Works out the surface that everything stands on, once it differs from the city's own. Bare road stays below the city's.</summary>
        static void Shape(Job job)
        {
            var p = job.p; var g = p.ground; var tops = job.tops;
            if (p.applied == null)
            {
                float differs = 0; for (int i = 0; i < tops.Length; i++) differs = Mathf.Max(differs, Mathf.Abs(tops[i] * Cell - Under - g.height[i])); if (differs < .045f) return;
                p.applied = new float[Samples * Samples]; Array.Fill(p.applied, -99);
            }
            var was = p.applied; float most = 0;
            for (int z = 0; z < Samples; z++) for (int x = 0; x < Samples; x++)
            {
                float v = x < N && z < N ? Stand(tops[x + z * N], g, x + z * N) : x < N ? job.north[x] : z < N ? job.east[z] : job.corner; most = Mathf.Max(most, Mathf.Abs(v - was[x + z * Samples])); job.heights[z, x] = Mathf.Clamp01((v - p.low) / p.tall);
            }
            if (most < .015f) return; job.shape = true; for (int z = 0; z < Samples; z++) for (int x = 0; x < Samples; x++) was[x + z * Samples] = job.heights[z, x] * p.tall + p.low;
        }
        void Give(Job job)
        {
            var p = job.p; bool first = !p.solid; if (first)
            {
                (p.data, p.solid) = spare.Count > 0 ? spare.Pop() : NewFloor(); p.data.size = new Vector3(SquareSize, p.tall, SquareSize); p.solid.transform.position = new Vector3(Corner.x + p.page.x * SquareSize + Cell / 2, p.low, Corner.y + p.page.z * SquareSize + Cell / 2);
            }
            p.data.SetHeights(0, 0, job.heights); if (!first) return;
            p.solid.gameObject.SetActive(true); Bulldozer.Active?.PassThrough(p.solid); City.Hole(p.page.x, p.page.z);
        }

        /// <summary>Whether this spot is lawn that can be dug, going by an open square.</summary>
        public bool IsLawn(float x, float z)
        {
            int sx = Mathf.FloorToInt((x - Corner.x) / SquareSize), sz = Mathf.FloorToInt((z - Corner.y) / SquareSize); if (!plots.TryGetValue(Key(sx, sz), out var p)) return false; int cx = Mathf.Clamp((int)((x - Corner.x) / Cell) - sx * N, 0, N - 1), cz = Mathf.Clamp((int)((z - Corner.y) / Cell) - sz * N, 0, N - 1); return p.ground.kind[cx + cz * N] is > 0 and < 128;
        }
        public int OpenSquares => order.Count; public int SolidSquares => order.Count(p => p.solid);
    }
}
