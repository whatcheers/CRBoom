using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Real windows: cuts an opening in the wall for each one, puts frames and clear glass in it and a furnished room behind it.
    /// Works on an open copy of the scene. Frames and glass go in the building's details, so they break along with its walls.
    /// </summary>
    public static partial class RealRooms
    {
        public const string Folder = "Assets/Generated/Rooms";
        const float Inset = .32f, GlassDepth = .1f;                               // rooms start behind the wall pieces, which are .3 thick
        const int GlassId = 2000, DetailId = 1000;                                // material numbers while the frames mesh is made

        class Opening
        {
            public Plane plane;
            public float floor = float.NaN;                                       // shops: street level inside
            public float s0, s1, y0, y1, glass;                                   // glass: depth behind the wall's face
            public bool painted, shop, deck;
            public Vector2 trim; public int material;                             // where the wall's picture shows the window frame
            public List<CutPolygon> shape;                                        // modelled glass, which may have an arch
        }

        class Plane
        {
            public Vector3 n, along; public float off;
            public List<CutPolygon> polys = new List<CutPolygon>();
            public List<Opening> open = new List<Opening>();
            public float S(Vector3 p) => Vector3.Dot(p, along);
            public Vector3 At(float s, float y, float depth) => along * s + n * (off - depth) + Vector3.up * y;
        }

        class Room
        {
            public Plane plane; public float s0, s1, y0, y1, front, depth; public int seed; public bool shop, deck, lobby; public int floor;
            public Vector3 At(float s, float y, float d) => plane.At(s, y, front + d);
            public bool Holds(Vector3 p)
            {
                float s = plane.S(p), d = plane.off - Vector3.Dot(p, plane.n) - front;
                return s > s0 - .03f && s < s1 + .03f && d > -.1f && d < depth && p.y > y0 - .03f && p.y < y1 + .03f;
            }
        }

        static float[][] wallRows;
        static Material glassMat, insideMat; static MeshStore meshStore;           // kept for the tower rooms
        static float gaps, windows;
        static int cut, skipped, modelled, hidden, roomCount, shallow;
        static readonly Dictionary<string, int> why = new Dictionary<string, int>();

        public static void Apply(WindowCompare.Entry[] entries, Transform root)
        {
            cut = skipped = modelled = hidden = roomCount = shallow = 0;
            gaps = windows = 0;
            why.Clear();
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder("Assets/Generated", "Rooms");
            wallRows = File.ReadLines("Assets/DowntownWalk/walls.csv").Skip(1).Select(l => l.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToArray();
            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.CreateAsset(store, Folder + "/Rooms.asset");
            var glass = new Material(Shader.Find("CRBoom/Room Glass"));
            AssetDatabase.CreateAsset(glass, Folder + "/Glass.mat");
            var inside = new Material(Shader.Find("CRBoom/Room Interior"));
            AssetDatabase.CreateAsset(inside, Folder + "/Interior.mat");
            glassMat = glass; insideMat = inside; meshStore = store;
            var made = new List<BuildingInterior>();
            foreach (var group in entries.GroupBy(e => e.building))
            {
                if (group.Key.core) continue;                                     // landmarks come after, with their own report
                var b = new Builder { b = group.Key, glass = glass, inside = inside, store = store };
                try { var i = b.Run(group.ToArray()); if (i) made.Add(i); }
                catch (System.Exception x) { Debug.LogError($"Rooms: {group.Key.name} failed: {x}"); }
            }
            AssetDatabase.SaveAssets();
            long tris = made.Sum(i => (long)(i.roomStart.Last() + i.furnitureStart.Last()) / 3);
            Debug.Log($"Real rooms: {made.Count} buildings, {cut} painted windows opened, {skipped} left painted, {modelled} modelled panes ({hidden} more were buried in walls), {roomCount} rooms ({shallow} shallow), {tris} interior triangles, {gaps / windows:P1} of the window area shows plain wall. Shallow because: {string.Join(", ", why.OrderByDescending(w => w.Value).Select(w => w.Key + " " + w.Value))}");
            made.AddRange(ApplyLandmarks(entries, glass, inside, store));
            root.gameObject.AddComponent<RoomView>().all = made.ToArray();
            AssetDatabase.SaveAssets();
        }

        /// <summary>Cuts up every building with its old and its new walls, and reports pieces that rest on nothing.</summary>
        public static void Check(WindowCompare.Entry[] entries, Dictionary<Renderer, Mesh> before)
        {
            int n = 0, oldBad = 0, newBad = 0; float worst = 0; string slow = "";
            foreach (var b in entries.Select(e => e.building).Distinct().Where(b => b.interior && !b.core))
            {
                int Bad(bool old)
                {
                    CutSource Source(MeshRenderer r)
                    {
                        if (!r) return null;
                        if (!old) return new CutSource(r.GetComponent<MeshFilter>().sharedMesh, r.transform.localToWorldMatrix);
                        return before.TryGetValue(r, out var m) ? new CutSource(m, r.transform.localToWorldMatrix) : null;
                    }
                    try { return new BuildingCutter(Source(b.GetComponent<MeshRenderer>()), Source(b.details), b.ground).Pieces.Count(p => p.restsOn.Any(j => j < 0)); }
                    catch (System.Exception x) { Debug.LogWarning($"Check {b.name} {(old ? "old" : "new")}: {x.Message}"); return 1; }
                }
                n++;
                if (Bad(true) > 0) oldBad++;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                int bad = Bad(false);
                if (bad > 0) { newBad++; Debug.Log($"Check: {b.name} has {bad} pieces on nothing"); }
                if (clock.Elapsed.TotalSeconds > worst) { worst = (float)clock.Elapsed.TotalSeconds; slow = b.name; }
            }
            Debug.Log($"Check: {n} buildings cut up, with pieces on nothing: {oldBad} before, {newBad} now. Slowest {worst:F1} s ({slow})");
            CheckLandmarks(entries);
        }

        static float Fract(float x) => x - Mathf.Floor(x);
        // The painter's own hash, so doors are opened where doors are painted
        static float H21(float x, float y)
        {
            float a = Fract(x * 123.34f), b = Fract(y * 456.21f), d = a * (a + 45.32f) + b * (b + 45.32f);
            return Fract((a + d) * (b + d));
        }

        class Painting
        {
            public Plane plane; public int material;
            public List<(Vector3 p, Vector2 m, Vector2 uv)> v = new List<(Vector3, Vector2, Vector2)>();
            public List<CutPolygon> polys = new List<CutPolygon>();
        }

        partial class Builder
        {
            public BreakableBuilding b; public Material glass, inside; public MeshStore store;
            public List<Bounds> columns; public int clash;                        // tower only: columns that furniture must keep clear of, and the boxes that hit one
            public readonly List<Plane> planes = new List<Plane>();
            readonly List<CutPolygon> rest = new List<CutPolygon>(), roofs = new List<CutPolygon>(), panes = new List<CutPolygon>();
            readonly HashSet<CutPolygon> buried = new HashSet<CutPolygon>();
            readonly List<Room> rooms = new List<Room>();
            readonly CutMesh trim = new CutMesh();
            Material[] detailMats;

            public BuildingInterior Run(WindowCompare.Entry[] entries)
            {
                var main = b.GetComponent<MeshRenderer>();
                var own = entries.FirstOrDefault(e => e.renderer == main);
                var mats = main.sharedMaterials;                                  // with the fake rooms, for windows that stay painted
                Read(own != null ? own.oldMesh : main.GetComponent<MeshFilter>().sharedMesh, main.transform, own != null ? own.oldMaterials : mats);
                var hung = b.details ? entries.FirstOrDefault(e => e.renderer == b.details) : null;
                if (b.details) ReadDetails(hung != null ? hung.oldMesh : b.details.GetComponent<MeshFilter>().sharedMesh, hung != null ? hung.oldMaterials : b.details.sharedMaterials);
                Panes();
                if (planes.All(p => p.open.Count == 0)) return null;
                PlaceRooms();

                // The wall with its openings
                var shell = new CutMesh();
                foreach (var p in rest) shell.Face(p.v, p.normal, p.material);
                foreach (var plane in planes)
                    foreach (var p in plane.polys)
                        foreach (var q in Cut(p, plane)) shell.Face(q.v, q.normal, q.material);
                var shellMesh = Save(shell, main.transform, b.name + " opened");
                main.GetComponent<MeshFilter>().sharedMesh = shellMesh;
                main.sharedMaterials = shell.tris.Keys.Select(k => mats[k]).ToArray();
                Compare(own, main, shellMesh);

                // Frames and glass
                foreach (var plane in planes) foreach (var o in plane.open) Fit(o);
                foreach (var p in panes) if (!buried.Contains(p)) trim.Face(p.v, p.normal, GlassId);
                if (!b.details)
                {
                    var go = new GameObject(b.name + " windows");
                    go.transform.SetParent(b.transform, false);
                    go.AddComponent<MeshFilter>();
                    b.details = go.AddComponent<MeshRenderer>();
                }
                var trimMesh = Save(trim, b.details.transform, b.name + " frames");
                b.details.GetComponent<MeshFilter>().sharedMesh = trimMesh;
                b.details.sharedMaterials = trim.tris.Keys.Select(k => k == GlassId ? glass : k >= DetailId ? detailMats[k - DetailId] : mats[k]).ToArray();
                b.details.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                Compare(hung, b.details, trimMesh);
                return Furnish();
            }

            // The comparison key now goes between fake rooms and real ones
            static void Compare(WindowCompare.Entry e, MeshRenderer r, Mesh mesh)
            {
                if (e == null) return;
                e.oldMesh = e.newMesh; e.oldMaterials = e.newMaterials;
                e.newMesh = mesh; e.newMaterials = r.sharedMaterials;
            }

            Mesh Save(CutMesh m, Transform at, string name)
            {
                for (int i = 0; i < m.verts.Count; i++) { m.verts[i] = at.InverseTransformPoint(m.verts[i]); m.normals[i] = at.InverseTransformDirection(m.normals[i]); }
                var mesh = m.ToMesh(name);
                mesh.RecalculateTangents();
                AssetDatabase.AddObjectToAsset(mesh, store);
                return mesh;
            }

            // ---- reading
            Plane PlaneOf(Vector3 n, float off)
            {
                var p = planes.Find(q => Vector3.Dot(q.n, n) > .9995f && Mathf.Abs(q.off - off) < .03f);
                if (p == null) planes.Add(p = new Plane { n = n, off = off, along = new Vector3(n.z, 0, -n.x).normalized });
                return p;
            }

            void Read(Mesh mesh, Transform at, Material[] mats)
            {
                var src = new CutSource(mesh, at.localToWorldMatrix);
                var metres = new List<Vector2>(); mesh.GetUVs(2, metres);
                var ids = new List<Vector2>(); mesh.GetUVs(3, ids);
                var painted = new Dictionary<int, Painting>();
                for (int s = 0; s < src.submeshes.Length; s++)
                {
                    bool glassy = mats[s].name.StartsWith("Detailed_Glass"), facade = mats[s].name.StartsWith("Facade_");
                    for (int i = 0; i < src.submeshes[s].Length; i += 3)
                    {
                        var t = src.Triangle(s, i);
                        if (t.normal.magnitude < 1e-7f) continue;
                        t.normal.Normalize();
                        if (glassy) { panes.Add(t); continue; }
                        if (Mathf.Abs(t.normal.y) >= .1f) { rest.Add(t); if (t.normal.y > 0) roofs.Add(t); continue; }
                        var plane = PlaneOf(t.normal, Vector3.Dot(t.v[0].p, t.normal));
                        plane.polys.Add(t);
                        if (!facade || metres.Count == 0 || ids.Count == 0) continue;
                        int id = Mathf.RoundToInt(ids[src.submeshes[s][i]].x);
                        if (id <= 0 || id >= wallRows.Length) continue;
                        if (!painted.TryGetValue(id, out var w)) painted[id] = w = new Painting { plane = plane, material = s };
                        w.polys.Add(t);
                        for (int k = 0; k < 3; k++) { int j = src.submeshes[s][i + k]; w.v.Add((src.verts[j], metres[j], src.uv0[j])); }
                    }
                }
                foreach (var w in painted) Open(wallRows[w.Key], w.Value);
            }

            // wall,x0,pitch_x,win_w,count_x,y0,pitch_y,win_h,count_y,shop_base,shop_top,shop_type,skin,seed,blinds,bay,open
            void Open(float[] w, Painting wall)
            {
                var plane = wall.plane;
                var lo = wall.v.OrderBy(c => c.m.x).First(); var hi = wall.v.OrderBy(c => c.m.x).Last();
                var dn = wall.v.OrderBy(c => c.m.y).First(); var up = wall.v.OrderBy(c => c.m.y).Last();
                float run = hi.m.x - lo.m.x, rise = up.m.y - dn.m.y;
                if (run < .3f || rise < .3f) return;
                float sign = Mathf.Sign(plane.S(hi.p) - plane.S(lo.p)), lift = dn.p.y - dn.m.y;
                void Add(float x0, float x1, float y0, float y1, bool shop, bool deck, float frame)
                {
                    x0 = Mathf.Max(x0, lo.m.x + .05f); x1 = Mathf.Min(x1, hi.m.x - .05f); y0 = Mathf.Max(y0, dn.m.y + .02f); y1 = Mathf.Min(y1, up.m.y - .05f);
                    if (x1 - x0 < .3f || y1 - y0 < .3f) return;
                    float a = plane.S(lo.p) + (x0 - lo.m.x) * sign, c = plane.S(lo.p) + (x1 - lo.m.x) * sign;
                    var o = new Opening { plane = plane, s0 = Mathf.Min(a, c), s1 = Mathf.Max(a, c), y0 = y0 + lift, y1 = y1 + lift, glass = GlassDepth, painted = true, shop = shop, deck = deck, material = wall.material };
                    if (shop) o.floor = w[9] + .03f + lift;
                    float fx = Mathf.Clamp(x0 - frame, lo.m.x, hi.m.x), fy = (y0 + y1) / 2;
                    o.trim = new Vector2(Mathf.Lerp(lo.uv.x, hi.uv.x, (fx - lo.m.x) / run), Mathf.Lerp(dn.uv.y, up.uv.y, (fy - dn.m.y) / rise));
                    float covered = wall.polys.Sum(p => Inside(p, o)?.Area() ?? 0);
                    if (covered < (o.s1 - o.s0) * (o.y1 - o.y0) * .97f) { skipped++; return; }
                    plane.open.Add(o); cut++;
                }
                float shopTop = float.MinValue;
                if (w[11] > .5f && w[11] < 1.5f && w[15] > .6f)
                {
                    shopTop = w[10];
                    for (int i = Mathf.FloorToInt(lo.m.x / w[15]); i * w[15] < hi.m.x; i++)
                    {
                        bool door = H21(i, w[13] * 37) >= .62f;
                        Add(i * w[15] + .22f, (i + 1) * w[15] - .22f, w[9] + (door ? .05f : .55f), w[10] - .63f, true, false, .04f);
                    }
                }
                if (w[4] < .5f || w[8] < .5f || w[2] < .1f || w[6] < .1f) return;
                bool open = w[16] > 2.5f && w[16] < 3.5f;
                for (int i = 0; i < w[4]; i++)
                    for (int k = 0; k < w[8]; k++)
                    {
                        float x = w[1] + i * w[2] + (w[2] - w[3]) / 2, y = w[5] + k * w[6];
                        if (y >= shopTop) Add(x, x + w[3], y, y + w[7], false, open, .055f);
                    }
            }

            void ReadDetails(Mesh mesh, Material[] mats)
            {
                detailMats = mats;
                var src = new CutSource(mesh, b.details.transform.localToWorldMatrix);
                for (int s = 0; s < src.submeshes.Length; s++)
                    for (int i = 0; i < src.submeshes[s].Length; i += 3)
                    {
                        var t = src.Triangle(s, i);
                        if (t.normal.magnitude < 1e-7f) continue;
                        t.normal.Normalize();
                        if (mats[s].name.StartsWith("Detailed_Glass")) panes.Add(t);
                        else trim.Face(t.v, t.normal, DetailId + s);
                    }
            }

            // Modelled glass: triangles that share corners and face the same way are one pane
            void Panes()
            {
                var link = Enumerable.Range(0, panes.Count).ToArray();
                int Root(int i) { while (link[i] != i) i = link[i] = link[link[i]]; return i; }
                var seen = new Dictionary<(Vector3Int, Vector3Int), int>();
                for (int i = 0; i < panes.Count; i++)
                    foreach (var c in panes[i].v)
                    {
                        var key = (Vector3Int.RoundToInt(c.p * 100), Vector3Int.RoundToInt(panes[i].normal * 10));
                        if (seen.TryGetValue(key, out int j)) link[Root(i)] = Root(j); else seen[key] = i;
                    }
                foreach (var g in Enumerable.Range(0, panes.Count).GroupBy(Root))
                {
                    var tris = g.Select(i => panes[i]).ToList();
                    Vector3 n = tris[0].normal;
                    if (Mathf.Abs(n.y) > .1f) continue;
                    var along = new Vector3(n.z, 0, -n.x).normalized;
                    var pts = tris.SelectMany(t => t.v).Select(c => c.p).ToArray();
                    float s0 = pts.Min(p => Vector3.Dot(p, along)), s1 = pts.Max(p => Vector3.Dot(p, along)), y0 = pts.Min(p => p.y), y1 = pts.Max(p => p.y), off = Vector3.Dot(pts[0], n);
                    if (s1 - s0 < .15f || y1 - y0 < .15f) continue;
                    Vector3 mid = along * (s0 + s1) / 2 + n * off + Vector3.up * (y0 + y1) / 2;
                    var plane = planes.Where(p => Vector3.Dot(p.n, n) > .97f && Mathf.Abs(Vector3.Dot(mid, p.n) - p.off) < 1.3f && (p.polys.Count == 0 || p.polys.Any(q => Near(q, p, mid))))
                        .OrderBy(p => Mathf.Abs(Vector3.Dot(mid, p.n) - p.off)).FirstOrDefault();
                    if (plane == null) planes.Add(plane = new Plane { n = n, along = along, off = off });
                    else { s0 = pts.Min(plane.S); s1 = pts.Max(plane.S); }
                    var pane = new Opening { plane = plane, s0 = s0, s1 = s1, y0 = y0, y1 = y1, glass = plane.off - Vector3.Dot(mid, plane.n), shape = tris };
                    // Glass behind an unbroken wall was never visible, so it gets no opening
                    if (pane.glass > .02f && plane.polys.Sum(p => Inside(p, pane)?.Area() ?? 0) > (s1 - s0) * (y1 - y0) * .5f) { hidden++; buried.UnionWith(tris); continue; }
                    plane.open.Add(pane);
                    modelled++;
                }
            }

            static bool Near(CutPolygon q, Plane p, Vector3 at)
            {
                float s = p.S(at);
                return s > q.v.Min(c => p.S(c.p)) - .5f && s < q.v.Max(c => p.S(c.p)) + .5f && at.y > q.v.Min(c => c.p.y) - .5f && at.y < q.v.Max(c => c.p.y) + .5f;
            }

            // ---- cutting
            static CutPolygon Inside(CutPolygon p, Opening o) =>
                p.Clip(Vector3.up, o.y0, false)?.Clip(Vector3.up, o.y1, true)?.Clip(o.plane.along, o.s0, false)?.Clip(o.plane.along, o.s1, true);

            static List<CutPolygon> Cut(CutPolygon wall, Plane plane)
            {
                var left = new List<CutPolygon> { wall };
                foreach (var o in plane.open.OrderBy(o => Mathf.Round(o.y0 * 10)).ThenBy(o => o.s0))
                {
                    var next = new List<CutPolygon>();
                    foreach (var p in left)
                    {
                        if (p.v.Max(c => c.p.y) <= o.y0 || p.v.Min(c => c.p.y) >= o.y1 || p.v.Max(c => plane.S(c.p)) <= o.s0 || p.v.Min(c => plane.S(c.p)) >= o.s1) { next.Add(p); continue; }
                        if (o.shape == null) { Take(p, new[] { (Vector3.up, o.y0, false), (Vector3.up, o.y1, true), (plane.along, o.s0, false), (plane.along, o.s1, true) }, next); continue; }
                        var work = new List<CutPolygon> { p };
                        foreach (var t in o.shape)
                        {
                            Vector2 At(int k) => new Vector2(plane.S(t.v[k].p), t.v[k].p.y);
                            Vector2 mid = (At(0) + At(1) + At(2)) / 3;
                            var sides = new (Vector3, float, bool)[3];
                            for (int k = 0; k < 3; k++)
                            {
                                Vector2 e = At((k + 1) % 3) - At(k), m = new Vector2(e.y, -e.x).normalized;
                                float limit = Vector2.Dot(m, At(k));
                                sides[k] = (plane.along * m.x + Vector3.up * m.y, limit, Vector2.Dot(m, mid) < limit);
                            }
                            var after = new List<CutPolygon>();
                            foreach (var q in work) Take(q, sides, after);
                            work = after;
                        }
                        next.AddRange(work);
                    }
                    left = next;
                }
                return left;
            }

            // Adds the parts outside a convex shape, given by its sides
            static void Take(CutPolygon p, (Vector3 axis, float limit, bool below)[] sides, List<CutPolygon> outside) => BuildingCutter.Take(p, sides, outside);

            // ---- frames and glass
            static float Front(Opening o) => Mathf.Max(0, o.glass) + Inset;       // where the room starts, behind the wall's face

            void Fit(Opening o)
            {
                var p = o.plane;
                CutVertex V(float s, float y, float d) => new CutVertex { p = p.At(s, y, d), a = o.trim };
                int m = o.painted ? o.material : planes.SelectMany(q => q.polys).Select(q => q.material).FirstOrDefault();
                void Quad(CutVertex a, CutVertex c, CutVertex e, CutVertex f, Vector3 n, int material) => trim.Face(new[] { a, c, e, f }, n, material);
                if (!o.painted && p.polys.Count > 0) { o.trim = p.polys[0].v[0].a; m = p.polys[0].material; }
                float d0 = o.painted ? 0 : Mathf.Max(0, o.glass), d1 = Front(o);
                Quad(V(o.s0, o.y0, d0), V(o.s0, o.y1, d0), V(o.s0, o.y1, d1), V(o.s0, o.y0, d1), p.along, m);
                Quad(V(o.s1, o.y0, d0), V(o.s1, o.y1, d0), V(o.s1, o.y1, d1), V(o.s1, o.y0, d1), -p.along, m);
                Quad(V(o.s0, o.y0, d0), V(o.s1, o.y0, d0), V(o.s1, o.y0, d1), V(o.s0, o.y0, d1), Vector3.up, m);
                Quad(V(o.s0, o.y1, d0), V(o.s1, o.y1, d0), V(o.s1, o.y1, d1), V(o.s0, o.y1, d1), Vector3.down, m);
                if (!o.painted || o.deck) return;

                Quad(V(o.s0, o.y0, GlassDepth), V(o.s1, o.y0, GlassDepth), V(o.s1, o.y1, GlassDepth), V(o.s0, o.y1, GlassDepth), p.n, GlassId);
                float w = o.s1 - o.s0, h = o.y1 - o.y0;
                const float half = .03f, f0 = .06f, f1 = .14f;
                void Bar(float s0, float s1, float y0, float y1)
                {
                    Quad(V(s0, y0, f0), V(s1, y0, f0), V(s1, y1, f0), V(s0, y1, f0), p.n, m);
                    Quad(V(s0, y0, f1), V(s1, y0, f1), V(s1, y1, f1), V(s0, y1, f1), -p.n, m);
                    if (y1 - y0 > s1 - s0)
                    {
                        Quad(V(s0, y0, f0), V(s0, y1, f0), V(s0, y1, f1), V(s0, y0, f1), -p.along, m);
                        Quad(V(s1, y0, f0), V(s1, y1, f0), V(s1, y1, f1), V(s1, y0, f1), p.along, m);
                    }
                    else Quad(V(s0, y1, f0), V(s1, y1, f0), V(s1, y1, f1), V(s0, y1, f1), Vector3.up, m);
                }
                // A raised frame over the painted one, whose edges are soft
                const float rim = .1f, out_ = -.03f;
                void Ring(float s0, float s1, float y0, float y1)
                {
                    Quad(V(s0, y0, out_), V(s1, y0, out_), V(s1, y1, out_), V(s0, y1, out_), p.n, m);
                    if (y1 - y0 > s1 - s0)
                    {
                        Quad(V(s0, y0, out_), V(s0, y1, out_), V(s0, y1, 0), V(s0, y0, 0), -p.along, m);
                        Quad(V(s1, y0, out_), V(s1, y1, out_), V(s1, y1, 0), V(s1, y0, 0), p.along, m);
                    }
                    else
                    {
                        Quad(V(s0, y1, out_), V(s1, y1, out_), V(s1, y1, 0), V(s0, y1, 0), Vector3.up, m);
                        Quad(V(s0, y0, out_), V(s1, y0, out_), V(s1, y0, 0), V(s0, y0, 0), Vector3.down, m);
                    }
                }
                Ring(o.s0 - rim, o.s0, o.y0, o.y1); Ring(o.s1, o.s1 + rim, o.y0, o.y1);
                Ring(o.s0 - rim, o.s1 + rim, o.y1, o.y1 + rim); Ring(o.s0 - rim, o.s1 + rim, o.y0 - rim, o.y0);
                int lights = o.shop ? Mathf.Clamp(Mathf.RoundToInt(w / 1.35f), 1, 3) : w > 1.5f ? Mathf.Max(1, Mathf.FloorToInt(w / 1.1f + .5f)) : 1;
                for (int i = 1; i < lights; i++) Bar(o.s0 + w * i / lights - half, o.s0 + w * i / lights + half, o.y0, o.y1);
                float cross = o.shop ? Mathf.Min(2.1f, h * .75f) : h * .52f;
                if (h > 1.1f) Bar(o.s0, o.s1, o.y0 + cross - half, o.y0 + cross + half);
            }

            // ---- rooms
            void PlaceRooms()
            {
                foreach (var plane in planes.OrderByDescending(p => p.open.Sum(o => (o.s1 - o.s0) * (o.y1 - o.y0))))
                    foreach (var row in plane.open.GroupBy(o => (o.shop ? 0 : Mathf.RoundToInt(o.y0 / .4f), Mathf.RoundToInt(o.y1 / .4f), o.shop, o.deck)).OrderBy(g => g.Min(o => o.y0)))
                    {
                        var run = new List<Opening>();
                        foreach (var o in row.OrderBy(o => o.s0))
                        {
                            if (Seen(o)) continue;                                // looks into a room that is there already
                            if (run.Count > 0 && (o.s1 - run[0].s0 > (o.shop ? 9 : o.deck ? 14 : 6.5f) || o.s0 - run[run.Count - 1].s1 > 3)) { Make(plane, run, o.s0); run.Clear(); }
                            run.Add(o);
                        }
                        if (run.Count > 0) Make(plane, run, float.MaxValue);
                    }
            }

            bool Seen(Opening o)
            {
                float area = (o.s1 - o.s0) * (o.y1 - o.y0);
                return rooms.Any(r => Behind(r, o, out var f) && Mathf.Max(0, Mathf.Min(f.xMax, o.s1) - Mathf.Max(f.xMin, o.s0)) * Mathf.Max(0, Mathf.Min(f.yMax, o.y1) - Mathf.Max(f.yMin, o.y0)) > area * .7f);
            }

            // Whether the room stands against the wall this opening is in, and the part of that wall it covers
            static bool Behind(Room r, Opening o, out Rect face)
            {
                face = default;
                if (Mathf.Abs(o.plane.off - Span(r, o.plane.n).hi - Front(o)) > .4f) return false;
                if (Mathf.Max(Mathf.Abs(Vector3.Dot(r.plane.n, o.plane.n)), Mathf.Abs(Vector3.Dot(r.plane.along, o.plane.n))) < .97f) return false;
                var s = Span(r, o.plane.along);
                face = Rect.MinMaxRect(s.lo, r.y0, s.hi, r.y1);
                return true;
            }

            // Makes room for the rooms already there that stand against the same wall
            void Settle(Room r, float front, float open0, float open1)
            {
                foreach (var o in rooms)
                {
                    if (o.y0 > r.y1 - .03f || o.y1 < r.y0 + .03f || Apart(r, o, r.plane) || Apart(r, o, o.plane)) continue;
                    if (o.y0 >= open1 - .1f) { r.y1 = Mathf.Max(open1 - .1f, o.y0); continue; }
                    if (o.y1 <= open0 + .1f) { r.y0 = Mathf.Min(open0 + .1f, o.y1); continue; }
                    if (Mathf.Abs(r.plane.off - Span(o, r.plane.n).hi - front) > .4f) continue;
                    var s = Span(o, r.plane.along);
                    if (s.lo <= r.s0 + .03f && s.hi < r.s1 - .5f) r.s0 = s.hi;
                    else if (s.hi >= r.s1 - .03f && s.lo > r.s0 + .5f) r.s1 = s.lo;
                    else if (s.lo > r.s0 && s.hi < r.s1) { if (s.lo - r.s0 > r.s1 - s.hi) r.s1 = s.lo; else r.s0 = s.hi; }
                }
            }

            void Make(Plane plane, List<Opening> run, float next)
            {
                float a = run[0].s0, z = run.Max(o => o.s1), y0 = run.Min(o => o.y0), y1 = run.Max(o => o.y1), h = y1 - y0, front = run.Max(Front);
                var first = run[0];
                // Half way to the neighbours, or up to the corner of the building
                float lo = a - .9f, hi = z + .9f;
                if (next < float.MaxValue) hi = Mathf.Min(hi, (z + next) / 2);
                foreach (var r in rooms.Where(r => r.plane == plane && r.y0 < y1 && r.y1 > y0))
                    if (r.s1 <= a + .02f) lo = Mathf.Max(lo, r.s1); else if (r.s0 >= z - .02f) hi = Mathf.Min(hi, r.s0);
                var walls = plane.polys.Where(p => p.v.Min(c => c.p.y) < y1 && p.v.Max(c => c.p.y) > y0).ToList();
                if (walls.Count > 0)
                {
                    float s0 = walls.Min(p => p.v.Min(c => plane.S(c.p))), s1 = walls.Max(p => p.v.Max(c => plane.S(c.p)));
                    if (lo < s0 + .6f) lo = Mathf.Min(a, s0 + Inset);
                    if (hi > s1 - .6f) hi = Mathf.Max(z, s1 - Inset);
                }
                int storeys = h > 4.6f && !first.shop ? Mathf.Max(1, Mathf.RoundToInt(h / 3.7f)) : 1;
                for (int i = 0; i < storeys; i++)
                {
                    var r = new Room { plane = plane, s0 = lo, s1 = hi, front = front, shop = first.shop, deck = first.deck };
                    r.y0 = storeys > 1 ? y0 + h * i / storeys : first.shop ? Mathf.Min(first.floor, y0 - .02f) : y0 - Mathf.Clamp(2.4f - h, .04f, .9f);
                    r.y1 = storeys > 1 ? y0 + h * (i + 1) / storeys : y1 + .25f;
                    r.seed = Mathf.Abs((Mathf.RoundToInt(lo * 10) * 73856 ^ Mathf.RoundToInt(r.y0 * 10) * 19349 ^ Mathf.RoundToInt(plane.off * 10) * 8349) % 100003);
                    float want = r.deck ? 11 : r.shop ? 8 : 4 + 2 * (float)new System.Random(r.seed).NextDouble();
                    bool ok = false;
                    for (int pass = 0; pass < 3 && !ok; pass++)
                    {
                        if (pass == 1) { r.s0 = Mathf.Max(lo, a - .05f); r.s1 = Mathf.Min(hi, z + .05f); }
                        if (pass == 2) r.y1 = Mathf.Min(r.y1, y1 + .02f);
                        var keep = (r.s0, r.s1, r.y0, r.y1);
                        for (float d = want; d > .8f && !ok; d *= .8f)
                        {
                            (r.s0, r.s1, r.y0, r.y1) = keep;
                            r.depth = d;
                            Settle(r, front, storeys > 1 ? r.y0 : y0, storeys > 1 ? r.y1 : y1);
                            ok = Free(r);
                        }
                        if (!ok) (r.s0, r.s1, r.y0, r.y1) = keep;
                    }
                    if (!ok)                                                      // at least something behind the glass
                    {
                        r.depth = .55f; shallow++;
                        Free(r);
                        string k = (run[0].painted ? r.shop ? "shop " : "painted " : "modelled ") + reason;
                        why[k] = why.TryGetValue(k, out int c) ? c + 1 : 1;
                        r.depth = .5f;
                    }
                    rooms.Add(r); roomCount++;
                }
            }

            string reason;
            bool Free(Room r)
            {
                for (int i = 0; i <= 4; i++)
                    for (int k = 0; k <= 3; k++)
                        if (!Under(r.At(Mathf.Lerp(r.s0 + .03f, r.s1 - .03f, i / 4f), r.y1, Mathf.Lerp(.03f, r.depth + .1f, k / 3f)))) { reason = "no roof above"; return false; }
                foreach (var o in rooms)
                {
                    if (o.y0 > r.y1 - .03f || o.y1 < r.y0 + .03f) continue;
                    if (!Apart(r, o, r.plane) && !Apart(r, o, o.plane))
                    {
                        reason = o.plane == r.plane ? Mathf.Min(o.y1 - r.y0, r.y1 - o.y0) < .6f ? "room above or below" : "room beside" : Vector3.Dot(o.plane.n, r.plane.n) > .97f ? "room on parallel wall" : Vector3.Dot(o.plane.n, r.plane.n) < -.97f ? "room opposite" : "room round the corner";
                        return false;
                    }
                }
                return true;
            }

            static (float lo, float hi) Span(Room r, Vector3 axis)
            {
                float a = Vector3.Dot(r.At(r.s0, 0, 0), axis), b = Vector3.Dot(r.At(r.s1, 0, 0), axis), c = Vector3.Dot(r.At(r.s0, 0, r.depth), axis), d = Vector3.Dot(r.At(r.s1, 0, r.depth), axis);
                return (Mathf.Min(Mathf.Min(a, b), Mathf.Min(c, d)), Mathf.Max(Mathf.Max(a, b), Mathf.Max(c, d)));
            }

            public static bool Apart(Room a, Room b, Plane axes)
            {
                foreach (var axis in new[] { axes.along, axes.n })
                {
                    var p = Span(a, axis); var q = Span(b, axis);
                    if (p.hi < q.lo + .03f || q.hi < p.lo + .03f) return true;
                }
                return false;
            }

            // Whether there is roof over this point
            bool Under(Vector3 p)
            {
                foreach (var t in roofs)
                {
                    Vector3 a = t.v[0].p, e = t.v[1].p - a, f = t.v[2].p - a, d = p - a;
                    float det = e.x * f.z - e.z * f.x;
                    if (Mathf.Abs(det) < 1e-6f) continue;
                    float u = (d.x * f.z - d.z * f.x) / det, v = (e.x * d.z - e.z * d.x) / det;
                    if (u > -.001f && v > -.001f && u + v < 1.001f && a.y + e.y * u + f.y * v >= p.y - .05f) return true;
                }
                return false;
            }

            // ---- the room meshes
            public class Soft
            {
                public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
                public readonly List<Color32> c = new List<Color32>();
                public readonly List<Vector4> u = new List<Vector4>();
                public readonly List<int> t = new List<int>();

                public void Face(IList<CutVertex> p, Vector3 normal, Color colour, float glow, float lottery)
                {
                    Vector3 turn = Vector3.zero;
                    for (int i = 2; i < p.Count; i++) turn += Vector3.Cross(p[i - 1].p - p[0].p, p[i].p - p[0].p);
                    bool flip = Vector3.Dot(turn, normal) < 0;
                    int first = v.Count;
                    colour.a = glow;
                    foreach (var q in p) { v.Add(q.p); n.Add(normal); c.Add(colour); u.Add(new Vector4(q.a.x, lottery, q.b.x, q.b.y)); }
                    for (int i = 2; i < p.Count; i++) { t.Add(first); t.Add(first + (flip ? i : i - 1)); t.Add(first + (flip ? i - 1 : i)); }
                }

                public Mesh ToMesh(string name, Transform at)
                {
                    var m = new Mesh { name = name, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                    m.SetVertices(v.Select(at.InverseTransformPoint).ToList()); m.SetNormals(n.Select(at.InverseTransformDirection).ToList());
                    m.SetColors(c); m.SetUVs(0, u); m.SetTriangles(t, 0);
                    m.RecalculateBounds();
                    return m;
                }
            }

            BuildingInterior Furnish()
            {
                var shell = new Soft(); var things = new Soft();
                List<int> a = new List<int>(), c = new List<int>();
                foreach (var r in rooms) { a.Add(shell.t.Count); c.Add(things.t.Count); Build(r, shell, things); }
                // Whatever an opening shows that is no room gets a plain wall, so nobody sees through the building
                foreach (var plane in planes)
                    foreach (var o in plane.open)
                    {
                        float d = Front(o) + .01f;
                        CutVertex V(float s, float y) => new CutVertex { p = plane.At(s, y, d), a = new Vector2(.5f, 0) };
                        var wall = new CutPolygon { normal = plane.n, v = new List<CutVertex> { V(o.s0, o.y0), V(o.s1, o.y0), V(o.s1, o.y1), V(o.s0, o.y1) } };
                        var seen = new Plane { n = plane.n, along = plane.along, off = plane.off };
                        foreach (var r in rooms) if (Behind(r, o, out var f)) seen.open.Add(new Opening { s0 = f.xMin - .02f, s1 = f.xMax + .02f, y0 = f.yMin - .02f, y1 = f.yMax + .02f });
                        foreach (var p in Cut(wall, seen)) { shell.Face(p.v, p.normal, new Color(.42f, .40f, .37f), 0, 1); gaps += p.Area(); }
                        windows += (o.s1 - o.s0) * (o.y1 - o.y0);
                    }
                a.Add(shell.t.Count); c.Add(things.t.Count);
                return Assemble(shell, things, a, c);
            }

            // The interior object, with the room meshes and where each room starts
            BuildingInterior Assemble(Soft shell, Soft things, List<int> a, List<int> c)
            {
                var go = new GameObject("Interior");
                go.transform.SetParent(b.transform, false);
                var made = go.AddComponent<BuildingInterior>();
                MeshRenderer Part(Soft s, string name)
                {
                    var mesh = s.ToMesh(b.name + " " + name, go.transform);
                    AssetDatabase.AddObjectToAsset(mesh, store);
                    var child = new GameObject(name);
                    child.transform.SetParent(go.transform, false);
                    child.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = child.AddComponent<MeshRenderer>();
                    r.sharedMaterial = inside; r.shadowCastingMode = ShadowCastingMode.Off;
                    r.reflectionProbeUsage = ReflectionProbeUsage.Off; r.lightProbeUsage = LightProbeUsage.Off;
                    return r;
                }
                made.rooms = Part(shell, "Rooms"); made.furniture = Part(things, "Furniture");
                made.roomStart = a.ToArray(); made.furnitureStart = c.ToArray();
                made.at = rooms.Select(r => r.At((r.s0 + r.s1) / 2, r.y0, r.depth / 2)).ToArray();
                b.interior = made;
                return made;
            }

            public void Build(Room r, Soft shell, Soft things)
            {
                var rnd = new System.Random(r.seed * 7 + 3);
                float R() => (float)rnd.NextDouble();
                float W = r.s1 - r.s0, H = r.y1 - r.y0, D = r.depth, lottery = R() * (r.shop ? .6f : 1);
                Color paint = Color.Lerp(new Color(.62f, .58f, .50f), R() > .5f ? new Color(.46f, .53f, .56f) : new Color(.60f, .50f, .40f), R() * .7f);
                Color floor = r.shop ? new Color(.33f, .28f, .22f) : Color.Lerp(new Color(.13f, .15f, .18f), new Color(.24f, .19f, .14f), R()), ceiling = new Color(.7f, .7f, .7f);
                if (r.deck) { lottery = .2f; paint = new Color(.36f, .35f, .33f); floor = new Color(.22f, .22f, .22f); ceiling = new Color(.32f, .31f, .30f); }
                var P = r.plane;
                CutVertex V(float x, float y, float z, float u, float v) => new CutVertex { p = r.At(r.s0 + x, r.y0 + y, z), a = new Vector2(z, 0), b = new Vector2(u, v) };
                void Side(CutVertex p, CutVertex q, CutVertex s, CutVertex t, Vector3 n, Color col)
                {
                    var left = new List<CutPolygon> { new CutPolygon { normal = n, v = new List<CutVertex> { p, q, s, t } } };
                    if (Mathf.Abs(n.y) < .5f)
                        foreach (var other in planes)                             // openings in the outside wall this one stands against
                        {
                            if (Vector3.Dot(other.n, -n) < .97f) continue;
                            float gap = other.off - Vector3.Dot(p.p, other.n);
                            if (gap < -.1f || gap > 2) continue;
                            var mine = other.open.Where(o => Mathf.Abs(gap - Front(o)) < .4f).Select(o => new Opening { s0 = o.s0, s1 = o.s1, y0 = o.y0, y1 = o.y1 }).ToList();
                            if (mine.Count == 0) continue;
                            var cutter = new Plane { n = other.n, along = other.along, off = other.off, open = mine };
                            left = left.SelectMany(x => Cut(x, cutter)).ToList();
                        }
                    foreach (var x in left) shell.Face(x.v, n, col, 0, lottery);
                }
                Side(V(0, 0, 0, -1, -1), V(W, 0, 0, 1, -1), V(W, 0, D, 1, 1), V(0, 0, D, -1, 1), Vector3.up, floor);
                Side(V(0, H, 0, -1, -1), V(W, H, 0, 1, -1), V(W, H, D, 1, 1), V(0, H, D, -1, 1), Vector3.down, ceiling);
                Side(V(0, 0, D, -1, -1), V(W, 0, D, 1, -1), V(W, H, D, 1, 1), V(0, H, D, -1, 1), P.n, paint);
                Side(V(0, 0, 0, -1, -1), V(0, 0, D, 1, -1), V(0, H, D, 1, 1), V(0, H, 0, -1, 1), P.along, paint * .9f);
                Side(V(W, 0, 0, -1, -1), V(W, 0, D, 1, -1), V(W, H, D, 1, 1), V(W, H, 0, -1, 1), -P.along, paint * .9f);
                Side(V(0, 0, 0, -1, -1), V(W, 0, 0, 1, -1), V(W, H, 0, 1, 1), V(0, H, 0, -1, 1), -P.n, paint);
                if (D < .9f) return;

                void Box(float x0, float x1, float y0, float y1, float z0, float z1, Color col, float glow = 0)
                {
                    if (x0 < .02f || x1 > W - .02f || y1 > H - .005f || z1 > D - .005f || z0 < .02f) return;
                    if (columns != null && glow == 0)
                    {
                        var lo = V(x0, y0, z0, 0, 0).p; var hi = lo;
                        foreach (var q in new[] { V(x1, y0, z0, 0, 0).p, V(x0, y1, z0, 0, 0).p, V(x1, y1, z0, 0, 0).p, V(x0, y0, z1, 0, 0).p, V(x1, y0, z1, 0, 0).p, V(x0, y1, z1, 0, 0).p, V(x1, y1, z1, 0, 0).p })
                        { lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); }
                        foreach (var c in columns)
                            if (lo.x < c.max.x - .001f && hi.x > c.min.x + .001f && lo.y < c.max.y - .001f && hi.y > c.min.y + .001f && lo.z < c.max.z - .001f && hi.z > c.min.z + .001f) { clash++; break; }
                    }
                    void F(Vector3 n, float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, float dx, float dy, float dz) =>
                        things.Face(new[] { V(ax, ay, az, 0, 0), V(bx, by, bz, 0, 0), V(cx, cy, cz, 0, 0), V(dx, dy, dz, 0, 0) }, n, col, glow, lottery);
                    F(Vector3.up, x0, y1, z0, x1, y1, z0, x1, y1, z1, x0, y1, z1);
                    F(P.n, x0, y0, z0, x1, y0, z0, x1, y1, z0, x0, y1, z0);
                    F(-P.n, x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1);
                    F(-P.along, x0, y0, z0, x0, y1, z0, x0, y1, z1, x0, y0, z1);
                    F(P.along, x1, y0, z0, x1, y1, z0, x1, y1, z1, x1, y0, z1);
                    if (y0 > .3f) F(Vector3.down, x0, y0, z0, x1, y0, z0, x1, y0, z1, x0, y0, z1);
                }

                // Lamps on the ceiling
                int lx = Mathf.Max(1, Mathf.RoundToInt(W / 2.6f)), lz = Mathf.Max(1, Mathf.RoundToInt(D / 2.4f));
                for (int i = 0; i < lx; i++)
                    for (int k = 0; k < lz; k++)
                    {
                        float x = W * (i + .5f) / lx, z = D * (k + .5f) / lz;
                        Box(x - .6f, x + .6f, H - .07f, H - .01f, z - .15f, z + .15f, new Color(.8f, .8f, .78f), 1);
                    }
                if (r.deck)
                {
                    for (float x = 1.5f; x < W - 1; x += 5) Box(x, x + .5f, 0, H - .02f, 4, 4.5f, paint);
                    return;
                }
                // Door in the back wall, and a picture or a notice board
                float door = Mathf.Lerp(.15f, Mathf.Max(.2f, W - 1.2f), R());
                Box(door - .07f, door + .97f, 0, 2.17f, D - .05f, D - .01f, new Color(.75f, .73f, .68f));
                Box(door, door + .9f, 0, 2.1f, D - .08f, D - .02f, new Color(.20f, .12f, .07f));
                float art = W * R();
                if (art > door + 1.2f || art + 1 < door) Box(art, art + .95f, 1.3f, 1.95f, D - .05f, D - .01f, new Color(.12f + .3f * R(), .2f, .15f + .25f * R()));

                Color wood = R() > .5f ? new Color(.30f, .19f, .11f) : new Color(.45f, .44f, .42f), dark = new Color(.05f, .05f, .055f);
                if (r.shop)
                {
                    float cx = W * .2f;
                    Box(cx, cx + Mathf.Min(2.6f, W * .5f), 0, 1.05f, D - 2.3f, D - 1.7f, wood);
                    Box(cx + .3f, cx + .7f, 1.05f, 1.35f, D - 2.1f, D - 1.9f, dark);
                    for (float z = 1.8f; z < D - 3; z += 1.9f)
                        for (float x = .9f; x < W - 2; x += 2.6f)
                        {
                            Box(x, x + 1.7f, 0, .12f, z, z + .6f, wood * .6f);
                            Box(x, x + 1.7f, .12f, 1.35f, z + .27f, z + .33f, wood);
                            for (int s = 0; s < 3; s++)
                                for (int g = 0; g < 4; g++)
                                    Box(x + .05f + g * .41f, x + .4f + g * .41f, .15f + s * .42f, .33f + s * .42f + .16f * R(), z + .05f, z + .26f, Color.HSVToRGB(R(), .5f, .25f + .4f * R()));
                        }
                    for (int s = 0; s < 4; s++) Box(.05f, .45f, .4f + s * .45f, .44f + s * .45f, 1, D - .4f, wood);
                    return;
                }
                void Chair(float x, float z, Color col)
                {
                    Box(x, x + .48f, .40f, .48f, z, z + .48f, col);
                    Box(x + .21f, x + .27f, .03f, .40f, z + .21f, z + .27f, dark);
                    Box(x, x + .48f, .48f, 1.0f, z + .44f, z + .49f, col);
                }
                Color cloth = Color.HSVToRGB(R(), .45f, .22f + .2f * R());
                float style = R();
                if (r.lobby) style = .9f;                                         // an office lobby is a sitting room, not a shop or an office floor
                if (style < .62f)                                                 // office: a desk for every 2.6 m
                    for (float x = .35f + R() * .5f; x + 1.5f < W; x += 2.6f)
                    {
                        float z = 1 + R() * .9f;
                        Box(x, x + 1.5f, .70f, .75f, z, z + .75f, wood);
                        Box(x + .03f, x + .43f, .02f, .70f, z + .05f, z + .7f, wood * .7f);
                        Box(x + 1.43f, x + 1.47f, .02f, .70f, z + .05f, z + .7f, wood * .7f);
                        Box(x + .6f, x + 1.15f, .86f, 1.2f, z + .3f, z + .34f, dark);
                        Box(x + .83f, x + .92f, .75f, .88f, z + .34f, z + .38f, dark);
                        Box(x + .65f, x + 1.1f, .75f, .77f, z + .48f, z + .62f, dark);
                        Chair(x + .6f, z + .85f, cloth);
                    }
                else if (style < .82f)                                            // meeting room
                {
                    float x0 = W * .25f, x1 = W * .75f, z = D * .42f;
                    Box(x0, x1, .70f, .75f, z, z + 1, wood);
                    Box((x0 + x1) / 2 - .25f, (x0 + x1) / 2 + .25f, .02f, .70f, z + .3f, z + .7f, wood * .7f);
                    for (float x = x0 + .1f; x < x1 - .4f; x += .75f) Chair(x, z + 1.1f, cloth);
                }
                else                                                              // sitting room
                {
                    float x = W * .2f, z = Mathf.Max(1.2f, D - 1.7f);
                    Box(x, x + 1.9f, .12f, .42f, z, z + .8f, cloth);
                    Box(x, x + 1.9f, .42f, .85f, z + .6f, z + .82f, cloth);
                    Box(x - .16f, x, .1f, .62f, z, z + .82f, cloth);
                    Box(x + 1.9f, x + 2.06f, .1f, .62f, z, z + .82f, cloth);
                    Box(x + .4f, x + 1.5f, .36f, .41f, z - 1, z - .5f, wood);
                    Box(x + .5f, x + 1.4f, .02f, .36f, z - .9f, z - .6f, wood * .7f);
                }
                // Cabinet or bookshelves along the back wall, plant by the window
                float c0 = W * R() * .7f;
                if (c0 + 1 < door || c0 > door + 1)
                {
                    if (R() < .5f) Box(c0, c0 + .95f, .02f, 1.35f, D - .5f, D - .03f, wood * .8f);
                    else
                        for (int s = 0; s < 5; s++)
                        {
                            Box(c0, c0 + .95f, .1f + s * .38f, .13f + s * .38f, D - .35f, D - .03f, wood);
                            if (s == 4) break;
                            for (int g = 0; g < 3; g++) Box(c0 + .04f + g * .3f, c0 + .2f + g * .3f + .1f * R(), .13f + s * .38f, .36f + s * .38f, D - .3f, D - .06f, Color.HSVToRGB(R(), .5f, .2f + .3f * R()));
                        }
                }
                if (R() < .4f)
                {
                    float x = R() < .5f ? .15f : W - .55f;
                    Box(x, x + .35f, .02f, .4f, .35f, .7f, new Color(.45f, .22f, .14f));
                    Box(x - .04f, x + .39f, .4f, 1.15f, .31f, .74f, new Color(.07f, .17f, .05f));
                }
            }
        }
    }
}
