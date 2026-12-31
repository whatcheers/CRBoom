using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// The city's ground as the digging sees it: which spots are lawn, how high they are, and what stays hard. Everything it reads is sorted by square once, when the map loads.
    /// The lawns' collision is kept in pieces of 4 x 4 squares, so that a hole in one costs next to nothing.
    /// </summary>
    public sealed class DirtCity
    {
        public const float SquareSize = 12.8f; const int Side = DirtSim.Side, PieceSquares = 4;
        /// <summary>Lawns in the order of the numbers in DirtSim.Lay, from 1.</summary>
        static readonly string[] Lawns = { "Ground_Grass", "Ground_Ground_base", "Ground_Scrub" };
        static readonly string[] LawnNames = { "Grass", "Ground base", "Scrub" };
        static readonly string[] Hard = { "Sidewalks", "Roads", "Parking lots", "Plazas", "Kerbs", "Railway", "Riverbed", "Ground base", "Far terrain", "Landscape Casino", "Landscape Churches", "Landscape McGrath Amphitheatre", "Landscape Mercy" };
        const byte IsHard = 0, IsBuilding = 4;
        struct Tri { public Vector3 a, b, c; public byte kind; public float low; }
        sealed class Source { public Vector3[] p; public Vector2[] uv; public int[] tri; public Matrix4x4 place; public byte kind; public float low; }
        /// <summary>One square of ground: heights in the world, and kinds as DirtSim.Lay wants them.</summary>
        public sealed class Ground { public int x, z; public float[] height; public byte[] kind; public int lawn; public float low, high; }
        sealed class Piece { public GameObject body; public MeshCollider solid; public Mesh mesh; public Vector3[] whole, now; public Rect box; }

        public readonly Vector2 corner; public readonly Vector2Int squares; readonly float cell;
        readonly List<Source> sources = new(); public readonly List<MeshRenderer> lawns = new(); readonly List<MeshCollider> oldSolids = new();
        Tri[] tris; int[] first, list; readonly List<Piece>[] pieces; readonly HashSet<Piece> holed = new(); readonly Vector3[] mapU = new Vector3[3], mapV = new Vector3[3]; public readonly Material[] materials = new Material[3];
        public Vector3 MapU(int k) => mapU[k]; public Vector3 MapV(int k) => mapV[k];
        public event Action<Collider> Changed;
        /// <summary>How far the grass picture is off from lying flat over the whole map, in repeats.</summary>
        public float MapError { get; private set; }

        public DirtCity(Vector2 corner, Vector2Int squares, float cell) { this.corner = corner; this.squares = squares; this.cell = cell; pieces = new List<Piece>[PiecesX * PiecesZ]; }
        int PiecesX => (squares.x + PieceSquares - 1) / PieceSquares; int PiecesZ => (squares.y + PieceSquares - 1) / PieceSquares;
        public bool Inside(int x, int z) => x >= 0 && z >= 0 && x < squares.x && z < squares.y;

        /// <summary>Copies what it needs out of Unity's meshes. Only this part has to run on the main thread. Lawns are only taken inside the area.</summary>
        public void Read(Rect area)
        {
            var known = new HashSet<string>(Hard);
            foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                if (!f.sharedMesh || !f.TryGetComponent<MeshRenderer>(out var look)) continue;
                var b = look.bounds; if (b.max.x < area.xMin + 1 || b.min.x > area.xMax - 1 || b.max.z < area.yMin + 1 || b.min.z > area.yMax - 1) continue;
                int lawn = look.sharedMaterial ? Array.IndexOf(Lawns, look.sharedMaterial.name) : -1; bool isLawn = lawn >= 0 && f.name == LawnNames[lawn];
                bool house = !isLawn && f.GetComponent<BreakableBuilding>(); if (!isLawn && !house && !known.Contains(f.name)) continue;
                if (!f.sharedMesh.isReadable) { Debug.LogWarning($"DIRT {f.name} cannot be read"); continue; }
                sources.Add(new Source { p = f.sharedMesh.vertices, uv = isLawn ? f.sharedMesh.uv : null, tri = f.sharedMesh.triangles, place = f.transform.localToWorldMatrix, kind = isLawn ? (byte)(lawn + 1) : house ? IsBuilding : IsHard, low = b.min.y });
                if (isLawn) { lawns.Add(look); materials[lawn] = look.sharedMaterial; if (f.TryGetComponent<MeshCollider>(out var solid)) oldSolids.Add(solid); }
            }
        }

        /// <summary>Sorts it all by square. Runs beside the game.</summary>
        public void Sort()
        {
            tris = new Tri[sources.Sum(s => s.tri.Length / 3)]; var starts = new int[sources.Count]; for (int i = 1; i < starts.Length; i++) starts[i] = starts[i - 1] + sources[i - 1].tri.Length / 3;
            Parallel.For(0, sources.Count, s =>
            {
                var o = sources[s]; var p = o.p; for (int i = 0; i < p.Length; i++) p[i] = o.place.MultiplyPoint3x4(p[i]);
                for (int i = 0; i < o.tri.Length; i += 3) tris[starts[s] + i / 3] = new Tri { a = p[o.tri[i]], b = p[o.tri[i + 1]], c = p[o.tri[i + 2]], kind = o.kind, low = o.low };
            });
            foreach (var o in sources) if (o.uv != null) LayPicture(o);
            sources.Clear();
            var count = new int[squares.x * squares.y + 1];
            void Each(Action<int, int> put)
            {
                for (int i = 0; i < tris.Length; i++)
                {
                    ref var t = ref tris[i]; if (Mathf.Abs(Area(t)) < 1e-5f) continue;
                    int x0 = Mathf.Max(0, Sq(Mathf.Min(t.a.x, Mathf.Min(t.b.x, t.c.x)) - corner.x)), x1 = Mathf.Min(squares.x - 1, Sq(Mathf.Max(t.a.x, Mathf.Max(t.b.x, t.c.x)) - corner.x));
                    int z0 = Mathf.Max(0, Sq(Mathf.Min(t.a.z, Mathf.Min(t.b.z, t.c.z)) - corner.y)), z1 = Mathf.Min(squares.y - 1, Sq(Mathf.Max(t.a.z, Mathf.Max(t.b.z, t.c.z)) - corner.y));
                    for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) put(x + z * squares.x, i);
                }
            }
            Each((s, _) => count[s + 1]++); for (int i = 1; i < count.Length; i++) count[i] += count[i - 1];
            first = (int[])count.Clone(); list = new int[count[^1]]; Each((s, i) => list[count[s]++] = i);
        }
        static int Sq(float metres) => Mathf.FloorToInt(metres / SquareSize);
        static float Area(in Tri t) => (t.b.x - t.a.x) * (t.c.z - t.a.z) - (t.c.x - t.a.x) * (t.b.z - t.a.z);

        // The pictures lie flat over the map, so one rule per lawn gives every spot its place in the picture
        void LayPicture(Source o)
        {
            float biggest = 0; int k = o.kind - 1; if (mapU[k] != default) return;
            for (int i = 0; i < o.tri.Length; i += 3)
            {
                Vector3 a = o.p[o.tri[i]], b = o.p[o.tri[i + 1]], c = o.p[o.tri[i + 2]]; float all = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z); if (Mathf.Abs(all) <= biggest) continue;
                biggest = Mathf.Abs(all); Vector2 u = o.uv[o.tri[i]], ub = o.uv[o.tri[i + 1]] - u, uc = o.uv[o.tri[i + 2]] - u;
                Vector3 Lay(float s, float sb, float sc) { float gx = (sb * (c.z - a.z) - sc * (b.z - a.z)) / all, gz = (sc * (b.x - a.x) - sb * (c.x - a.x)) / all; return new Vector3(gx, gz, s - gx * a.x - gz * a.z); }
                mapU[k] = Lay(u.x, ub.x, uc.x); mapV[k] = Lay(u.y, ub.y, uc.y);
            }
            for (int i = 0; i < o.p.Length; i += 97) MapError = Mathf.Max(MapError, Mathf.Abs(Vector3.Dot(mapU[k], new Vector3(o.p[i].x, o.p[i].z, 1)) - o.uv[i].x), Mathf.Abs(Vector3.Dot(mapV[k], new Vector3(o.p[i].x, o.p[i].z, 1)) - o.uv[i].y));
        }

        /// <summary>Works out one square. Safe beside the game. Null where the map has no ground.</summary>
        public Ground Work(int sx, int sz)
        {
            if (!Inside(sx, sz)) return null;
            const int N = Side * Side; const float None = float.MinValue; var soft = new float[N]; var hard = new float[N]; var top = new float[N]; Array.Fill(soft, None); Array.Fill(hard, float.MaxValue); Array.Fill(top, None);
            var g = new Ground { x = sx, z = sz, height = new float[N], kind = new byte[N] }; float x0 = corner.x + sx * SquareSize, z0 = corner.y + sz * SquareSize; int from = first[sx + sz * squares.x], to = first[sx + sz * squares.x + 1];
            for (int pass = 0; pass < 3; pass++)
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
        /// <summary>Cuts the lawns' collision into pieces beside the game; Fit then puts them in place.</summary>
        public void Cut()
        {
            var bags = new Dictionary<int, List<Vector3>>(); var size = SquareSize * PieceSquares;
            foreach (var t in tris)
            {
                if (t.kind is 0 or IsBuilding) continue; var m = (t.a + t.b + t.c) / 3; int x = Mathf.Clamp(Mathf.FloorToInt((m.x - corner.x) / size), 0, PiecesX - 1), z = Mathf.Clamp(Mathf.FloorToInt((m.z - corner.y) / size), 0, PiecesZ - 1), key = (x + z * PiecesX) * 3 + t.kind - 1;
                if (!bags.TryGetValue(key, out var bag)) bags[key] = bag = new(); bag.Add(t.a); bag.Add(t.b); bag.Add(t.c);
            }
            cutBags = bags.Select(b => (b.Key, b.Value.ToArray())).ToArray();
        }
        (int key, Vector3[] soup)[] cutBags; public int PieceCount { get; private set; }
        /// <summary>Makes some of the pieces. True when the old collision is gone and all are there.</summary>
        public bool Fit(Transform parent, int layer, double milliseconds)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (; PieceCount < cutBags.Length; PieceCount++)
            {
                if (clock.Elapsed.TotalMilliseconds > milliseconds) return false;
                var (key, soup) = cutBags[PieceCount]; int k = key % 3; var p = new Piece { whole = soup, now = soup, body = new GameObject(LawnNames[k]) { layer = layer }, mesh = new Mesh { name = "Lawn piece", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 } };
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue; foreach (var v in soup) { x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); z0 = Mathf.Min(z0, v.z); z1 = Mathf.Max(z1, v.z); } p.box = Rect.MinMaxRect(x0, z0, x1, z1);
                p.body.transform.SetParent(parent, false); p.solid = p.body.AddComponent<MeshCollider>(); var look = p.body.AddComponent<MeshRenderer>(); look.sharedMaterial = materials[k]; look.enabled = false;       // others ask it what the ground is made of
                Set(p, soup); if (PlayableArea.Active) PlayableArea.Active.RegisterLanding(p.solid); (pieces[key / 3] ??= new()).Add(p);
            }
            foreach (var s in oldSolids) if (s) s.enabled = false; cutBags = Array.Empty<(int, Vector3[])>(); return true;
        }
        void Set(Piece p, Vector3[] soup)
        {
            p.now = soup; p.solid.sharedMesh = null; p.mesh.Clear(); if (soup.Length == 0) return;
            var id = new int[soup.Length]; for (int i = 0; i < id.Length; i++) id[i] = i; p.mesh.SetVertices(soup); p.mesh.SetTriangles(id, 0); p.solid.sharedMesh = p.mesh; Changed?.Invoke(p.solid);
        }
        /// <summary>Takes a square out of the lawns' collision.</summary>
        public void Hole(int sx, int sz)
        {
            var hole = new Rect(corner.x + sx * SquareSize + cell / 2, corner.y + sz * SquareSize + cell / 2, SquareSize, SquareSize); int px = sx / PieceSquares, pz = sz / PieceSquares;
            // A piece's triangles can reach over its edge
            for (int z = Mathf.Max(pz - 1, 0); z <= Mathf.Min(pz + 1, PiecesZ - 1); z++) for (int x = Mathf.Max(px - 1, 0); x <= Mathf.Min(px + 1, PiecesX - 1); x++)
                if (pieces[x + z * PiecesX] is { } here) foreach (var p in here) if (p.box.Overlaps(hole)) { int was = p.now.Length; var rest = Without(p.now, hole, out bool hit); if (hit) { Set(p, rest); holed.Add(p); } }
        }
        public void Mend() { foreach (var p in holed) Set(p, p.whole); holed.Clear(); }
        public void Dispose() { foreach (var here in pieces) if (here != null) foreach (var p in here) UnityEngine.Object.Destroy(p.mesh); }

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
            for (int j = first[sx + sz * squares.x]; j < first[sx + sz * squares.x + 1]; j++)
            {
                ref var t = ref tris[list[j]]; if (t.kind == IsBuilding) continue; float all = Area(t), v = ((x - t.a.x) * (t.c.z - t.a.z) - (t.c.x - t.a.x) * (z - t.a.z)) / all, w = ((t.b.x - t.a.x) * (z - t.a.z) - (x - t.a.x) * (t.b.z - t.a.z)) / all;
                if (v < -1e-4f || w < -1e-4f || v + w > 1.0001f) continue; float h = t.a.y + v * (t.b.y - t.a.y) + w * (t.c.y - t.a.y); if (t.kind != IsHard) soft = Mathf.Max(soft, h); else hard = Mathf.Min(hard, h);
            }
            return soft != float.MinValue ? soft : hard != float.MaxValue ? hard : null;
        }
    }
}
