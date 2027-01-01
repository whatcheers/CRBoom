using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// The city's ground as the digging sees it: which spots are lawn, how high they are, and what stays hard. Each map tile is read and sorted by square when somebody comes near it,
    /// beside the game. The lawns' collision is then kept in pieces of 4 x 4 squares, so that a hole in one costs next to nothing.
    /// </summary>
    public sealed class DirtCity
    {
        public const float SquareSize = 12.8f; const int Side = DirtSim.Side, PieceSquares = 4;
        /// <summary>Lawns in the order of the numbers in DirtSim.Lay, from 1.</summary>
        static readonly string[] Lawns = { "Ground_Grass", "Ground_Ground_base", "Ground_Scrub" };
        static readonly string[] LawnNames = { "Grass", "Ground base", "Scrub" };
        static readonly string[] Hard = { "Sidewalks", "Roads", "Parking lots", "Plazas", "Kerbs", "Railway", "Riverbed", "Ground base", "Far terrain" };
        // Built things on the ground are hard too, but not what hangs in the air on the interstate
        static readonly string[] Aloft = { "Girder", "Steel", "White", "Yellow", "Lamp", "Barrel", "Sign", "Deck", "Soffit", "Bridge" };
        static bool IsHardName(HashSet<string> known, string name) => known.Contains(name) || name.StartsWith("Landscape ") && !Array.Exists(Aloft, a => name.Contains(a));
        const byte IsHard = 0, IsBuilding = 4;
        struct Tri { public Vector3 a, b, c; public byte kind; public float low; }
        sealed class Source { public Mesh mesh; public Matrix4x4 place; public Bounds bounds; public byte kind; public MeshRenderer look; public MeshCollider solid; }
        /// <summary>One tile of the map. Asleep until somebody comes near.</summary>
        sealed class Region
        {
            public int x, z, x0, z0, wide, deep; public Rect box; public Tri[] tris; public int[] first, list; public (int key, Vector3[] soup)[] bags; public int fitted; public System.Threading.Tasks.Task work;
            public bool asked, ready, urgent; public float seen; public Mesh.MeshDataArray data; public bool holding; public List<Source> from; public readonly List<Source> lawns = new(); public readonly List<Piece> made = new();
        }
        /// <summary>One square of ground: heights in the world, and kinds as DirtSim.Lay wants them.</summary>
        public sealed class Ground { public int x, z; public float[] height; public byte[] kind; public int lawn; public float low, high; }
        sealed class Piece { public GameObject body; public MeshCollider solid; public Mesh mesh; public Vector3[] whole, now; public Rect box; public int at; }

        public readonly Vector2 corner; public readonly Vector2Int squares; readonly float cell;
        readonly List<Source> sources = new(); const float TileSize = PlayableArea.HalfTile * 2; const int TilesX = 6, TilesZ = 5, TileX0 = -1, TileZ0 = -3; readonly Region[] regions = new Region[TilesX * TilesZ];
        /// <summary>What a tile's lawns are painted with while it is awake: set by the site.</summary>
        public Func<Material, Material> Paint; public int LawnLayer { get; private set; }
        readonly List<Piece>[] pieces; readonly HashSet<Piece> holed = new(); readonly Vector3[] mapU = new Vector3[3], mapV = new Vector3[3]; public readonly Material[] materials = new Material[3];
        public Vector3 MapU(int k) => mapU[k]; public Vector3 MapV(int k) => mapV[k];
        public event Action<Collider> Changed;
        /// <summary>How far the grass picture is off from lying flat over the whole map, in repeats.</summary>
        public float MapError { get; private set; }

        public DirtCity(Vector2 corner, Vector2Int squares, float cell) { this.corner = corner; this.squares = squares; this.cell = cell; pieces = new List<Piece>[PiecesX * PiecesZ]; }
        int PiecesX => (squares.x + PieceSquares - 1) / PieceSquares; int PiecesZ => (squares.y + PieceSquares - 1) / PieceSquares;
        public bool Inside(int x, int z) => x >= 0 && z >= 0 && x < squares.x && z < squares.y;

        /// <summary>Notes every piece of ground on the map, a few milliseconds a frame. Copies nothing yet.</summary>
        public System.Collections.IEnumerator Survey()
        {
            for (int i = 0; i < regions.Length; i++)
            {
                var g = regions[i] = new Region { x = i % TilesX + TileX0, z = i / TilesX + TileZ0 }; g.box = new Rect((g.x - .5f) * TileSize, (g.z - .5f) * TileSize, TileSize, TileSize);
                g.x0 = Mathf.Max(0, Sq(g.box.xMin - corner.x)); g.z0 = Mathf.Max(0, Sq(g.box.yMin - corner.y)); g.wide = Mathf.Min(squares.x - 1, Sq(g.box.xMax - corner.x)) - g.x0 + 1; g.deep = Mathf.Min(squares.y - 1, Sq(g.box.yMax - corner.y)) - g.z0 + 1;
            }
            var known = new HashSet<string>(Hard); var clock = System.Diagnostics.Stopwatch.StartNew(); var all = UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None);
            foreach (var f in all)
            {
                if (clock.Elapsed.TotalMilliseconds > 10) { yield return null; clock.Restart(); }
                if (!f || !f.sharedMesh || !f.TryGetComponent<MeshRenderer>(out var look)) continue;
                var paint = look.sharedMaterial; int lawn = -1; string name = null;
                for (int k = 0; k < 3 && lawn < 0; k++) if (paint && (materials[k] == paint || !materials[k] && paint.name == Lawns[k])) lawn = k;
                name = f.name; bool isLawn = lawn >= 0 && name == LawnNames[lawn];
                bool house = !isLawn && f.TryGetComponent<BreakableBuilding>(out _); if (!isLawn && !house && !IsHardName(known, name)) continue;
                if (!f.sharedMesh.isReadable) { Debug.LogWarning($"DIRT {name} cannot be read"); continue; }
                var s = new Source { mesh = f.sharedMesh, place = f.transform.localToWorldMatrix, bounds = look.bounds, kind = isLawn ? (byte)(lawn + 1) : house ? IsBuilding : IsHard, look = look }; sources.Add(s);
                if (isLawn) { materials[lawn] = paint; LawnLayer = f.gameObject.layer; f.TryGetComponent(out s.solid); }
            }
        }

        // ---- tiles waking up ----
        static int TileOf(float metres) => Mathf.FloorToInt(metres / TileSize + .5f);
        Region RegionAt(int tx, int tz) => tx < TileX0 || tz < TileZ0 || tx >= TileX0 + TilesX || tz >= TileZ0 + TilesZ ? null : regions[tx - TileX0 + (tz - TileZ0) * TilesX];
        // A square on a border lies in two tiles, or four
        (int x0, int x1, int z0, int z1) TilesOf(int sx, int sz) { float x = corner.x + sx * SquareSize, z = corner.y + sz * SquareSize; return (TileOf(x), TileOf(x + SquareSize), TileOf(z), TileOf(z + SquareSize)); }
        /// <summary>Everything about this square's ground is known. If not, it asks for it.</summary>
        public bool Loaded(int sx, int sz)
        {
            var (x0, x1, z0, z1) = TilesOf(sx, sz); bool all = true;
            for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) if (RegionAt(x, z) is { ready: false } r) { all = false; Ask(r); r.urgent = true; }
            return all;
        }
        void Ask(Region r)
        {
            r.seen = Time.unscaledTime; if (r.asked) return; r.asked = true; r.from = new List<Source>(); var reach = Rect.MinMaxRect(corner.x + r.x0 * SquareSize, corner.y + r.z0 * SquareSize, corner.x + (r.x0 + r.wide) * SquareSize, corner.y + (r.z0 + r.deep) * SquareSize);
            foreach (var s in sources)
            {
                var b = s.bounds; if (!s.mesh || b.max.x < reach.xMin || b.min.x > reach.xMax || b.max.z < reach.yMin || b.min.z > reach.yMax) continue;
                // A lawn belongs to one tile, anything else to every tile it reaches
                if (s.kind is > 0 and < IsBuilding) { if (TileOf(b.center.x) != r.x || TileOf(b.center.z) != r.z) continue; r.lawns.Add(s); }
                r.from.Add(s);
            }
            r.data = Mesh.AcquireReadOnlyMeshData(r.from.ConvertAll(s => s.mesh)); r.holding = true; r.work = Task.Run(() => { Sort(r, reach); Cut(r); });
        }
        /// <summary>Call every frame. Wakes the tiles near these places and puts those far from all of them back to sleep, unless they have holes.</summary>
        public void Follow(List<Vector3> places, float near, float far, double milliseconds, Transform parent)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew(); bool busy = false; foreach (var r in regions) busy |= r.asked && !r.ready;
            foreach (var r in regions)
            {
                float away = float.MaxValue; foreach (var p in places) { float dx = Mathf.Max(r.box.xMin - p.x, p.x - r.box.xMax, 0), dz = Mathf.Max(r.box.yMin - p.z, p.z - r.box.yMax, 0); away = Mathf.Min(away, dx * dx + dz * dz); }
                if (away < near * near) { r.seen = Time.unscaledTime; if (!r.asked && !busy) { Ask(r); busy = true; } }
                if (r.asked && !r.ready && r.work.IsCompleted)
                {
                    if (r.holding) { r.data.Dispose(); r.holding = false; r.from = null; if (r.work.IsFaulted) Debug.LogException(r.work.Exception); }
                    if (!r.work.IsFaulted && Fit(r, parent, r.urgent ? milliseconds * 4 : milliseconds, clock))
                    {
                        if (Paint != null) foreach (var s in r.lawns) if (s.look) s.look.sharedMaterial = Paint(materials[s.kind - 1]);
                        r.ready = true; r.urgent = false;
                    }
                }
                else if (r.ready && away > far * far && Time.unscaledTime - r.seen > 20 && !r.made.Exists(p => cuts.ContainsKey(p))) Sleep(r);
            }
        }
        /// <summary>Sets what the lawns are painted with, also where they are awake already.</summary>
        public void Repaint(Func<Material, Material> paint) { Paint = paint; foreach (var r in regions) if (r.ready) foreach (var s in r.lawns) if (s.look) s.look.sharedMaterial = paint(materials[s.kind - 1]); }
        public int Awake { get { int n = 0; foreach (var r in regions) if (r is { ready: true }) n++; return n; } }
        public int Slept { get; private set; }
        void Sleep(Region r)
        {
            Slept++;
            foreach (var s in r.lawns) { if (s.look) s.look.sharedMaterial = materials[s.kind - 1]; if (s.solid) { s.solid.enabled = true; Changed?.Invoke(s.solid); } }
            foreach (var p in r.made) { pieces[p.at].Remove(p); holed.Remove(p); UnityEngine.Object.Destroy(p.body); UnityEngine.Object.Destroy(p.mesh); }
            r.made.Clear(); r.lawns.Clear(); r.tris = null; r.first = r.list = null; r.bags = null; r.fitted = 0; r.work = null; r.asked = r.ready = r.urgent = false;
        }

        /// <summary>Reads a tile's ground and sorts it by square. Runs beside the game.</summary>
        void Sort(Region r, Rect reach)
        {
            var parts = new List<Tri>[r.from.Count];
            Parallel.For(0, parts.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, n =>
            {
                var o = r.from[n]; var data = r.data[n]; var got = parts[n] = new List<Tri>(); var at = new Unity.Collections.NativeArray<Vector3>(data.vertexCount, Unity.Collections.Allocator.Persistent, Unity.Collections.NativeArrayOptions.UninitializedMemory);
                try
                {
                    data.GetVertices(at); for (int i = 0; i < at.Length; i++) at[i] = o.place.MultiplyPoint3x4(at[i]);
                    for (int s = 0; s < data.subMeshCount; s++)
                    {
                        var sub = data.GetSubMesh(s); if (sub.topology != MeshTopology.Triangles) continue; using var ids = new Unity.Collections.NativeArray<int>(sub.indexCount, Unity.Collections.Allocator.Persistent, Unity.Collections.NativeArrayOptions.UninitializedMemory); data.GetIndices(ids, s);
                        for (int i = 0; i + 2 < ids.Length; i += 3)
                        {
                            var t = new Tri { a = at[ids[i]], b = at[ids[i + 1]], c = at[ids[i + 2]], kind = o.kind, low = o.bounds.min.y };
                            if (Mathf.Max(t.a.x, Mathf.Max(t.b.x, t.c.x)) < reach.xMin || Mathf.Min(t.a.x, Mathf.Min(t.b.x, t.c.x)) > reach.xMax || Mathf.Max(t.a.z, Mathf.Max(t.b.z, t.c.z)) < reach.yMin || Mathf.Min(t.a.z, Mathf.Min(t.b.z, t.c.z)) > reach.yMax) { if (o.kind is 0 or IsBuilding) continue; }
                            got.Add(t);
                        }
                        if (o.kind is > 0 and < IsBuilding) LayPicture(o, data, at, ids);
                    }
                }
                finally { at.Dispose(); }
            });
            var tris = new Tri[parts.Sum(p => p.Count)]; int put = 0; foreach (var p in parts) { p.CopyTo(tris, put); put += p.Count; } r.tris = tris;
            var count = new int[r.wide * r.deep + 1];
            void Each(Action<int, int> give)
            {
                for (int i = 0; i < tris.Length; i++)
                {
                    ref var t = ref tris[i]; if (Mathf.Abs(Area(t)) < 1e-5f) continue;
                    int x0 = Mathf.Max(r.x0, Sq(Mathf.Min(t.a.x, Mathf.Min(t.b.x, t.c.x)) - corner.x)), x1 = Mathf.Min(r.x0 + r.wide - 1, Sq(Mathf.Max(t.a.x, Mathf.Max(t.b.x, t.c.x)) - corner.x));
                    int z0 = Mathf.Max(r.z0, Sq(Mathf.Min(t.a.z, Mathf.Min(t.b.z, t.c.z)) - corner.y)), z1 = Mathf.Min(r.z0 + r.deep - 1, Sq(Mathf.Max(t.a.z, Mathf.Max(t.b.z, t.c.z)) - corner.y));
                    for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) give(x - r.x0 + (z - r.z0) * r.wide, i);
                }
            }
            Each((s, _) => count[s + 1]++); for (int i = 1; i < count.Length; i++) count[i] += count[i - 1];
            var first = (int[])count.Clone(); var list = new int[count[^1]]; Each((s, i) => list[count[s]++] = i); r.list = list; r.first = first;
        }
        static int Sq(float metres) => Mathf.FloorToInt(metres / SquareSize);
        static float Area(in Tri t) => (t.b.x - t.a.x) * (t.c.z - t.a.z) - (t.c.x - t.a.x) * (t.b.z - t.a.z);

        // The pictures lie flat over the map, so one rule per lawn gives every spot its place in the picture
        readonly object pictures = new();
        void LayPicture(Source o, Mesh.MeshData data, Unity.Collections.NativeArray<Vector3> p, Unity.Collections.NativeArray<int> tri)
        {
            using var uv = new Unity.Collections.NativeArray<Vector2>(p.Length, Unity.Collections.Allocator.Persistent); data.GetUVs(0, uv);
            lock (pictures)
            {
                float biggest = 0; int k = o.kind - 1;
                if (mapU[k] == default) for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    Vector3 a = p[tri[i]], b = p[tri[i + 1]], c = p[tri[i + 2]]; float all = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z); if (Mathf.Abs(all) <= biggest) continue;
                    biggest = Mathf.Abs(all); Vector2 u = uv[tri[i]], ub = uv[tri[i + 1]] - u, uc = uv[tri[i + 2]] - u;
                    Vector3 Lay(float s, float sb, float sc) { float gx = (sb * (c.z - a.z) - sc * (b.z - a.z)) / all, gz = (sc * (b.x - a.x) - sb * (c.x - a.x)) / all; return new Vector3(gx, gz, s - gx * a.x - gz * a.z); }
                    mapU[k] = Lay(u.x, ub.x, uc.x); mapV[k] = Lay(u.y, ub.y, uc.y);
                }
                float before = MapError; for (int i = 0; i < p.Length; i += 97) MapError = Mathf.Max(MapError, Mathf.Abs(Vector3.Dot(mapU[k], new Vector3(p[i].x, p[i].z, 1)) - uv[i].x), Mathf.Abs(Vector3.Dot(mapV[k], new Vector3(p[i].x, p[i].z, 1)) - uv[i].y));
                if (MapError > .05f && MapError > before) Debug.LogWarning($"DIRT the picture of {LawnNames[k]} at {o.bounds.center} is off by {MapError:0.00}");
            }
        }

        /// <summary>The tiles that have a say about a square, with their part of the list.</summary>
        List<(Tri[] tris, int[] list, int from, int to)> Parts(int sx, int sz)
        {
            var got = new List<(Tri[], int[], int, int)>(1); var (x0, x1, z0, z1) = TilesOf(sx, sz);
            for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
            {
                if (RegionAt(x, z) is not { } r) continue; var tris = r.tris; var first = r.first; var list = r.list; int lx = sx - r.x0, lz = sz - r.z0; if (tris == null || first == null || list == null || lx < 0 || lz < 0 || lx >= r.wide || lz >= r.deep) continue;
                int s = lx + lz * r.wide; got.Add((tris, list, first[s], first[s + 1]));
            }
            return got;
        }

        /// <summary>Works out one square. Safe beside the game. Null where the map has no ground.</summary>
        public Ground Work(int sx, int sz)
        {
            if (!Inside(sx, sz)) return null;
            const int N = Side * Side; const float None = float.MinValue; var soft = new float[N]; var hard = new float[N]; var top = new float[N]; Array.Fill(soft, None); Array.Fill(hard, float.MaxValue); Array.Fill(top, None);
            var g = new Ground { x = sx, z = sz, height = new float[N], kind = new byte[N] }; float x0 = corner.x + sx * SquareSize, z0 = corner.y + sz * SquareSize; var parts = Parts(sx, sz);
            for (int pass = 0; pass < 3; pass++) foreach (var (tris, list, from, to) in parts)
                for (int j = from; j < to; j++)
                {
                    ref var t = ref tris[list[j]]; bool lawn = t.kind is > 0 and < IsBuilding; if (pass == 1 ? t.kind != IsHard : pass == 2 ? t.kind != IsBuilding : t.kind == IsBuilding) continue;
                    Vector3 a = t.a, b = t.b, c = t.c; float all = Area(t);
                    int ix0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - x0) / cell - .5f)), ix1 = Mathf.Min(Side - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - x0) / cell - .5f));
                    int iz0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - z0) / cell - .5f)), iz1 = Mathf.Min(Side - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - z0) / cell - .5f));
                    for (int z = iz0; z <= iz1; z++) for (int x = ix0; x <= ix1; x++)
                    {
                        float px = x0 + (x + .5f) * cell, pz = z0 + (z + .5f) * cell, v = ((px - a.x) * (c.z - a.z) - (c.x - a.x) * (pz - a.z)) / all, w = ((b.x - a.x) * (pz - a.z) - (px - a.x) * (b.z - a.z)) / all;
                        if (v < -1e-4f || w < -1e-4f || v + w > 1.0001f) continue;
                        float h = a.y + v * (b.y - a.y) + w * (c.y - a.y); int i = x + z * Side;
                        if (pass == 0) { if (!lawn) hard[i] = Mathf.Min(hard[i], h); else if (h > soft[i]) { soft[i] = h; g.kind[i] = t.kind; } }
                        // A road far over a lawn is a bridge: the lawn under it counts
                        else if (pass == 1) { if (h <= (soft[i] != None ? soft[i] : hard[i]) + 1 && h > top[i]) top[i] = h; }
                        else if (soft[i] != None && t.low < soft[i] + 1.5f) g.kind[i] |= 128;
                    }
                }
            int missing = 0;
            for (int i = 0; i < N; i++)
            {
                if (soft[i] == None && top[i] == None) { g.height[i] = None; missing++; continue; }
                if (soft[i] != None && top[i] < soft[i] - .02f) { g.height[i] = soft[i]; if (g.kind[i] < 128) g.lawn++; } else { g.height[i] = top[i]; g.kind[i] = 0; }
            }
            if (missing > N * 9 / 10) return null;
            // What nothing covers takes the height of a neighbour, and stays hard
            for (int turn = 0; missing > 0 && turn < 64; turn++) for (int k = 0; k < N; k++)
            {
                int i = turn % 2 == 0 ? k : N - 1 - k; if (g.height[i] != None) continue; int x = i % Side, z = i / Side; float h = x > 0 ? g.height[i - 1] : None; if (h == None && x < Side - 1) h = g.height[i + 1]; if (h == None && z > 0) h = g.height[i - Side]; if (h == None && z < Side - 1) h = g.height[i + Side];
                if (h != None) { g.height[i] = h; g.kind[i] = 0; missing--; }
            }
            if (missing > 0) return null;
            g.low = g.height.Min(); g.high = g.height.Max(); return g;
        }

        // ---- the lawns' collision, in pieces ----
        /// <summary>Cuts a tile's lawn collision into pieces beside the game; Fit then puts them in place.</summary>
        void Cut(Region r)
        {
            var bags = new Dictionary<int, List<Vector3>>(); var size = SquareSize * PieceSquares;
            foreach (var t in r.tris)
            {
                if (t.kind is 0 or IsBuilding) continue; var m = (t.a + t.b + t.c) / 3; int x = Mathf.Clamp(Mathf.FloorToInt((m.x - corner.x) / size), 0, PiecesX - 1), z = Mathf.Clamp(Mathf.FloorToInt((m.z - corner.y) / size), 0, PiecesZ - 1), key = (x + z * PiecesX) * 3 + t.kind - 1;
                if (!bags.TryGetValue(key, out var bag)) bags[key] = bag = new(); bag.Add(t.a); bag.Add(t.b); bag.Add(t.c);
            }
            r.bags = bags.Select(b => (b.Key, b.Value.ToArray())).ToArray();
        }
        public int PieceCount { get; private set; }
        /// <summary>Makes some of the pieces. True when the old collision is gone and all are there.</summary>
        bool Fit(Region r, Transform parent, double milliseconds, System.Diagnostics.Stopwatch clock)
        {
            for (; r.fitted < r.bags.Length; r.fitted++)
            {
                if (clock.Elapsed.TotalMilliseconds > milliseconds) return false;
                var (key, soup) = r.bags[r.fitted]; int k = key % 3; var p = new Piece { at = key / 3, whole = soup, now = soup, body = new GameObject(LawnNames[k]) { layer = LawnLayer }, mesh = new Mesh { name = "Lawn piece", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 } };
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue; foreach (var v in soup) { x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); z0 = Mathf.Min(z0, v.z); z1 = Mathf.Max(z1, v.z); } p.box = Rect.MinMaxRect(x0, z0, x1, z1);
                p.body.transform.SetParent(parent, false); p.solid = p.body.AddComponent<MeshCollider>(); var look = p.body.AddComponent<MeshRenderer>(); look.sharedMaterial = materials[k]; look.enabled = false;       // others ask it what the ground is made of
                Set(p, soup); if (PlayableArea.Active) PlayableArea.Active.RegisterLanding(p.solid); (pieces[p.at] ??= new()).Add(p); r.made.Add(p); PieceCount++;
            }
            foreach (var s in r.lawns) if (s.solid) s.solid.enabled = false; r.bags = Array.Empty<(int, Vector3[])>(); return true;
        }
        void Set(Piece p, Vector3[] soup)
        {
            p.now = soup; p.solid.sharedMesh = null; p.mesh.Clear(); if (soup.Length == 0) return;
            var id = new int[soup.Length]; for (int i = 0; i < id.Length; i++) id[i] = i; p.mesh.SetVertices(soup); p.mesh.SetTriangles(id, 0); p.solid.sharedMesh = p.mesh; Changed?.Invoke(p.solid);
        }
        readonly Dictionary<Piece, Dictionary<Vector2Int, Rect>> cuts = new();
        IEnumerable<Piece> Overlapping(int sx, int sz, Rect hole)
        {
            int px = sx / PieceSquares, pz = sz / PieceSquares;
            // A piece's triangles can reach over its edge
            for (int z = Mathf.Max(pz - 1, 0); z <= Mathf.Min(pz + 1, PiecesZ - 1); z++) for (int x = Mathf.Max(px - 1, 0); x <= Mathf.Min(px + 1, PiecesX - 1); x++)
                if (pieces[x + z * PiecesX] is { } here) foreach (var p in here) if (p.box.Overlaps(hole)) yield return p;
        }
        Rect HoleRect(int sx, int sz) => new(corner.x + sx * SquareSize + cell / 2, corner.y + sz * SquareSize + cell / 2, SquareSize, SquareSize);
        /// <summary>Takes a square out of the lawns' collision.</summary>
        public void Hole(int sx, int sz)
        {
            var hole = HoleRect(sx, sz);
            foreach (var p in Overlapping(sx, sz, hole))
            {
                if (!cuts.TryGetValue(p, out var holes)) cuts[p] = holes = new();
                if (!holes.TryAdd(new Vector2Int(sx, sz), hole)) continue;
                var rest = Without(p.now, hole, out bool hit);
                if (hit) { Set(p, rest); holed.Add(p); }
            }
        }
        public void Unhole(int sx, int sz)
        {
            foreach (var p in Overlapping(sx, sz, HoleRect(sx, sz)))
            {
                if (!cuts.TryGetValue(p, out var holes) || !holes.Remove(new Vector2Int(sx, sz))) continue;
                if (holes.Count == 0) cuts.Remove(p);
                if (!holed.Remove(p)) continue;
                var soup = p.whole;
                foreach (var hole in holes.Values)
                {
                    var rest = Without(soup, hole, out bool hit);
                    if (hit) soup = rest;
                }
                if (soup != p.whole) holed.Add(p);
                Set(p, soup);
            }
        }
        public void Mend() { foreach (var p in holed) Set(p, p.whole); holed.Clear(); cuts.Clear(); }
        public void Dispose() { foreach (var r in regions) if (r is { holding: true }) { try { r.work.Wait(); } catch (AggregateException) { } r.data.Dispose(); r.holding = false; } foreach (var here in pieces) if (here != null) foreach (var p in here) UnityEngine.Object.Destroy(p.mesh); }

        static Vector3[] Without(Vector3[] soup, Rect h, out bool hit)
        {
            var keep = new List<Vector3>(soup.Length + 60); hit = false; var inside = new List<Vector3>(); var stay = new List<Vector3>(); var next = new List<Vector3>();
            for (int i = 0; i < soup.Length; i += 3)
            {
                Vector3 a = soup[i], b = soup[i + 1], c = soup[i + 2];
                if (Mathf.Max(a.x, Mathf.Max(b.x, c.x)) <= h.xMin || Mathf.Min(a.x, Mathf.Min(b.x, c.x)) >= h.xMax || Mathf.Max(a.z, Mathf.Max(b.z, c.z)) <= h.yMin || Mathf.Min(a.z, Mathf.Min(b.z, c.z)) >= h.yMax) { keep.Add(a); keep.Add(b); keep.Add(c); continue; }
                hit = true; inside.Clear(); inside.Add(a); inside.Add(b); inside.Add(c);
                for (int e = 0; e < 4 && inside.Count > 2; e++)
                {
                    float Out(Vector3 q) => e == 0 ? h.xMin - q.x : e == 1 ? q.x - h.xMax : e == 2 ? h.yMin - q.z : q.z - h.yMax;
                    stay.Clear(); next.Clear();
                    for (int k = 0; k < inside.Count; k++)
                    {
                        var q = inside[k]; var r = inside[(k + 1) % inside.Count]; float dq = Out(q), dr = Out(r); if (dq >= 0) stay.Add(q); if (dq <= 0) next.Add(q);
                        if (dq * dr < 0) { var mid = Vector3.Lerp(q, r, dq / (dq - dr)); stay.Add(mid); next.Add(mid); }
                    }
                    for (int k = 1; k + 1 < stay.Count; k++) if (Vector3.Cross(stay[k] - stay[0], stay[k + 1] - stay[0]).sqrMagnitude > 1e-10f) { keep.Add(stay[0]); keep.Add(stay[k]); keep.Add(stay[k + 1]); }
                    (inside, next) = (next, inside);
                }
            }
            return keep.ToArray();
        }

        /// <summary>Height of the untouched ground at a spot, or nothing.</summary>
        public float? HeightAt(float x, float z)
        {
            int sx = Sq(x - corner.x), sz = Sq(z - corner.y); if (!Inside(sx, sz)) return null; float soft = float.MinValue, hard = float.MaxValue;
            foreach (var (tris, list, from, to) in Parts(sx, sz)) for (int j = from; j < to; j++)
            {
                ref var t = ref tris[list[j]]; if (t.kind == IsBuilding) continue; float all = Area(t), v = ((x - t.a.x) * (t.c.z - t.a.z) - (t.c.x - t.a.x) * (z - t.a.z)) / all, w = ((t.b.x - t.a.x) * (z - t.a.z) - (x - t.a.x) * (t.b.z - t.a.z)) / all;
                if (v < -1e-4f || w < -1e-4f || v + w > 1.0001f) continue; float h = t.a.y + v * (t.b.y - t.a.y) + w * (t.c.y - t.a.y); if (t.kind != IsHard) soft = Mathf.Max(soft, h); else hard = Mathf.Min(hard, h);
            }
            return soft != float.MinValue ? soft : hard != float.MaxValue ? hard : null;
        }
    }
}
