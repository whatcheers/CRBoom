using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower.EditorTools
{
    // Under the I-380 bridges: thin slab, green plate girders with cross frames, hammerhead piers, sloped paving at
    // the abutments, gravel and the parking lot between 2nd and 3rd Ave, the LOW CLEARANCE signs. The old
    // "Bridge decks" triangles (0.9 m deep underside, skirts, square piers) are cut away under I-380, or they would
    // hide the girders. The road surface people drive on is in "Roads" and is not touched.
    public static partial class I380Builder
    {
        public static float GirderDepth = 1.3f, RampGirderDepth = 1f;      // m
        public static float StreetClear = 4.4f, WalkClear = 2.6f;          // m free under the girders
        public static float PierStep = 30f, PierShift = 12f;               // m along the bridge
        const float GStep = 4f, Cell = 1.5f, CapH = 1.1f, ColR = .5f, BearH = .15f;

        // Street grid of the west side: U along the avenues, V across them. From the OSM centre lines.
        static readonly Vector2 AveU = new Vector2(.902f, .431f), AveV = new Vector2(-.431f, .902f);
        const float ThirdV = -96.2f, SecondV = 19.1f;                      // m, 3rd and 2nd Ave SW along V

        const string CutSuffix = " (i380 cut)";

        static List<Mesh> cutMeshes = new List<Mesh>();
        static List<Chain> all;
        static Dictionary<(int, int), List<(Chain c, int k)>> near;        // samples by 16 m square
        static Dictionary<Chain, float[]> depths;
        static Dictionary<(int, int), float> groundY;                      // grid vertex heights under the bridges
        static Dictionary<(int, int), float> lotCells;                     // lot cell -> surface height
        static List<(Vector3 p, Vector3 f, Vector3 r)> columns;
        static int statCut, statFrames, statColumns, statMoved, statWalls, statPaving, statFill, statSigns, statTris, statRenderers;
        static float statGirderM, statGroundM2;

        static void ResetUnder()
        {
            cutMeshes = new List<Mesh>();
            depths = new Dictionary<Chain, float[]>();
            groundY = new Dictionary<(int, int), float>();
            lotCells = new Dictionary<(int, int), float>();
            columns = new List<(Vector3, Vector3, Vector3)>();
            statCut = statFrames = statColumns = statMoved = statWalls = statPaving = statFill = statSigns = statTris = statRenderers = 0;
            statGirderM = statGroundM2 = 0;
        }

        static string UnderStats() =>
            $"under: {statTris} triangles in {statRenderers} renderers, girder {statGirderM:F0} m, cross frames {statFrames}, columns {statColumns}, " +
            $"piers moved {statMoved}, river walls {statWalls}, paving {statPaving}, ground {statGroundM2:F0} m2 (gap cells {statFill}), signs {statSigns}, old deck triangles cut {statCut}";

        static void Under(Scene scene, List<Chain> chains)
        {
            all = chains;                              // near: filled by Junctions
            CutOldPaint(scene);
            var water = new List<MeshCollider>();      // the river has no collider of its own: lend it one while building
            foreach (var go in scene.GetRootGameObjects())
                foreach (var f in go.GetComponentsInChildren<MeshFilter>(true))
                    if (f.name == "River" && f.sharedMesh && !f.GetComponent<Collider>()) { var col = f.gameObject.AddComponent<MeshCollider>(); col.sharedMesh = f.sharedMesh; water.Add(col); }
            Physics.SyncTransforms();
            try
            {
                Ground(chains);
                foreach (var c in chains) depths[c] = Depths(c);
                foreach (var c in chains)
                    foreach (var (a, b) in Runs(c, k => SegBridge(c, k)))
                    {
                        Girders(c, a, b);
                        Piers(c, a, b);
                        Abutment(c, a, b, true); Abutment(c, a, b, false);
                    }
                Lot();
                Signs(chains);
            }
            finally { foreach (var col in water) UnityEngine.Object.DestroyImmediate(col); }

            foreach (var kv in builders)
            {
                if (kv.Key.Item1 >= 0 || kv.Value.t.Count == 0) continue;
                statTris += kv.Value.t.Count / 3; statRenderers++;
            }
            statRenderers += statSigns;                // the sign texts
        }

        // geometry merged by map region, not by chain, so the new materials cost few renderers
        static MB Region(Vector3 p, M m)
        {
            var key = (-1 - (p.z < -450 ? 0 : p.z < 500 ? 1 : 2), 0, (int)m);
            if (!builders.TryGetValue(key, out var b)) builders[key] = b = new MB();
            return b;
        }

        static (int, int) Square(Vector3 p) => ((int)Mathf.Floor(p.x / 16f), (int)Mathf.Floor(p.z / 16f));

        // is the point inside the deck of a carriageway that wins over this one (mainline over ramps, then lower index)?
        static bool Covered(Chain c, Vector3 pt)
        {
            var (cx, cz) = Square(pt);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (near.TryGetValue((cx + dx, cz + dz), out var l))
                        foreach (var (oc, ok) in l)
                        {
                            if (oc == c || (c.mainline && !oc.mainline) || (c.mainline == oc.mainline && oc.index > c.index)) continue;
                            var d = pt - oc.P[ok];
                            if (Mathf.Abs(d.y) > 2.5f || !SegBridge(oc, Mathf.Min(ok, oc.n - 2))) continue;
                            d.y = 0;
                            float lat = Vector3.Dot(d, oc.R[ok]);
                            if (lat > -(oc.W[ok] / 2 + ShL) + .2f && lat < oc.W[ok] / 2 + ShR - .2f && Mathf.Abs(Vector3.Dot(d, oc.F[ok])) < 1.5f) return true;
                        }
            return false;
        }

        // ---------------------------------------------------------------- the old deck mesh
        static IEnumerable<MeshFilter> OldDecks(Scene scene) =>
            scene.GetRootGameObjects().Where(g => g.name != RootName).SelectMany(g => g.GetComponentsInChildren<MeshFilter>(true)).Where(f => f.name == "Bridge decks");

        // a rerun starts from the imported mesh again
        static void RestoreOldDecks(Scene scene)
        {
            foreach (var f in OldDecks(scene))
            {
                if (f.sharedMesh && !f.sharedMesh.name.EndsWith(CutSuffix)) continue;
                var source = PrefabUtility.GetCorrespondingObjectFromSource(f);
                if (!source || !source.sharedMesh) { Debug.LogError($"I-380: no imported mesh for {f.transform.root.name}/{f.name}"); continue; }
                Swap(f, source.sharedMesh);
            }
        }

        static void Swap(MeshFilter f, Mesh mesh)
        {
            f.sharedMesh = mesh;
            var solid = f.GetComponent<MeshCollider>();
            if (solid) solid.sharedMesh = mesh;
            EditorUtility.SetDirty(f);
        }

        // cut: triangles whose centre is under an I-380 bridge and whose top is near that deck's road
        static void CutOldDecks(Scene scene)
        {
            foreach (var f in OldDecks(scene).ToList())
            {
                var mesh = f.sharedMesh;
                if (!mesh) continue;
                var world = Array.ConvertAll(mesh.vertices, f.transform.TransformPoint);
                var made = UnityEngine.Object.Instantiate(mesh);
                made.name = mesh.name + CutSuffix;
                int cut = 0;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var input = mesh.GetTriangles(s);
                    var output = new List<int>(input.Length);
                    for (int i = 0; i < input.Length; i += 3)
                    {
                        Vector3 a = world[input[i]], b = world[input[i + 1]], c = world[input[i + 2]];
                        Vector3 cr = Vector3.Cross(b - a, c - a);
                        float area = 0.5f * cr.magnitude;
                        bool isFlat = area > 1e-5f && Mathf.Abs(cr.y / (2f * area)) > 0.7f;
                        if (UnderI380((a + b + c) / 3f, Mathf.Max(a.y, Mathf.Max(b.y, c.y)), isFlat, area)) { cut++; continue; }
                        output.Add(input[i]); output.Add(input[i + 1]); output.Add(input[i + 2]);
                    }
                    made.SetTriangles(output, s);
                }
                if (cut == 0) { UnityEngine.Object.DestroyImmediate(made); continue; }
                statCut += cut;
                cutMeshes.Add(made);
                Swap(f, made);
            }
        }

        static bool NearBridge(Chain c, int k)
        {
            for (int j = Mathf.Max(0, k - 2); j <= Mathf.Min(c.n - 1, k + 2); j++) if (c.bridge[j]) return true;
            return false;
        }

        static bool UnderI380(Vector3 p, float top, bool isFlat, float area)
        {
            var (cx, cz) = Square(p);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (near.TryGetValue((cx + dx, cz + dz), out var l))
                        foreach (var (c, k) in l)
                        {
                            bool nearDeck = top >= c.raw[k] - 2.2f && top <= c.P[k].y + .85f;
                            bool pierBot = isFlat && area <= 2.5f && top < c.raw[k] - 2.2f && top <= 2.5f;
                            if (!NearBridge(c, k) || !c.valid[k] || (!nearDeck && !pierBot)) continue;
                            var d = p - c.P[k]; d.y = 0;
                            float lat = Vector3.Dot(d, c.R[k]);
                            if (lat > -(c.W[k] / 2 + ShL + 3f) && lat < c.W[k] / 2 + ShR + 3f && Mathf.Abs(Vector3.Dot(d, c.F[k])) <= c.step / 2 + .3f) return true;
                        }
            return false;
        }

        // ---------------------------------------------------------------- what is below a point
        enum Under0 { Gap, Ground, River, Blocked }
        struct Hit0 { public Under0 kind; public float y; public string name; }

        // highest surface below `from`; road-like surfaces above `deck` are the bridge's own and are passed through
        static Hit0 Probe(float x, float z, float from, float deck = float.MaxValue)
        {
            var best = new Hit0 { kind = Under0.Gap, y = float.MinValue, name = "" };
            foreach (var h in Physics.RaycastAll(new Vector3(x, from, z), Vector3.down, 90))
            {
                if (Mine(h.collider) || h.normal.y < .3f || h.point.y <= best.y) continue;
                string n = h.collider.name;
                if (h.point.y > deck && (n == "Roads" || n == "Sidewalks" || n == "Kerbs" || n.StartsWith("Bridge"))) continue;
                best.y = h.point.y; best.name = n;
                best.kind = h.collider.GetComponentInParent<BreakableBuilding>() ? Under0.Blocked
                    : n == "River" || n == "Riverbed" ? Under0.River
                    : n == "Ground base" || n == "Grass" || n == "Scrub" || n == "Parking lots" || n == "Far terrain" ? Under0.Ground
                    : Under0.Blocked;
            }
            return best;
        }

        static float GroundAt(Vector3 p, float fallback)
        {
            return groundY.TryGetValue((Mathf.RoundToInt(p.x / Cell), Mathf.RoundToInt(p.z / Cell)), out var y) ? y : fallback;
        }

        // ---------------------------------------------------------------- gravel and lot under the bridges
        static bool InBlock(float x, float z)
        {
            float v = x * AveV.x + z * AveV.y;
            return x < -560 && x > -730 && v > ThirdV && v < SecondV;
        }

        static void Ground(List<Chain> chains)
        {
            var cells = new Dictionary<(int, int), float>();       // cell -> lowest road height over it
            foreach (var c in chains)
                for (int k = 0; k < c.n - 1; k++)
                {
                    if (!c.segOk[k] || !SegBridge(c, k)) continue;
                    var e = Eval(c, (k + .5f) * c.step);
                    bool block = InBlock(e.p.x, e.p.z);
                    float margin = block ? 9f : 3f;                // in the lot, out to the middle of the gap between the bridges
                    float raw = Mathf.Min(c.raw[k], c.raw[k + 1]);
                    for (float lat = -(e.w / 2 + ShL + margin); lat <= e.w / 2 + ShR + margin; lat += .7f)
                        for (float along = -c.step / 2; along <= c.step / 2; along += .7f)
                        {
                            var p = e.p + e.r * lat + e.f * along;
                            var key = ((int)Mathf.Floor(p.x / Cell), (int)Mathf.Floor(p.z / Cell));
                            cells[key] = cells.TryGetValue(key, out var old) ? Mathf.Min(old, raw) : raw;
                        }
                }

            var verts = new Dictionary<(int, int), float>();
            foreach (var kv in cells)
                for (int dx = 0; dx <= 1; dx++)
                    for (int dz = 0; dz <= 1; dz++)
                    {
                        var v = (kv.Key.Item1 + dx, kv.Key.Item2 + dz);
                        verts[v] = verts.TryGetValue(v, out var old) ? Mathf.Min(old, kv.Value) : kv.Value;
                    }
            var probes = new Dictionary<(int, int), Hit0>();
            foreach (var kv in verts)
            {
                var h = Probe(kv.Key.Item1 * Cell, kv.Key.Item2 * Cell, kv.Value + 1f, kv.Value - .8f);
                probes[kv.Key] = h;
                if (h.kind == Under0.Ground || h.kind == Under0.Blocked && h.y < kv.Value - .8f) groundY[kv.Key] = h.y;
            }
            // holes in the city's ground: fill inwards from the edges
            var gaps = probes.Where(p => p.Value.kind == Under0.Gap).Select(p => p.Key).ToList();
            for (int pass = 0; pass < 40 && gaps.Count > 0; pass++)
            {
                var found = new List<((int, int) key, float y)>();
                foreach (var (x, z) in gaps)
                {
                    float sum = 0; int n = 0;
                    foreach (var nb in new[] { (x + 1, z), (x - 1, z), (x, z + 1), (x, z - 1) })
                        if (groundY.TryGetValue(nb, out var y)) { sum += y; n++; }
                    if (n > 0) found.Add(((x, z), sum / n));
                }
                if (found.Count == 0) break;
                foreach (var (key, y) in found) groundY[key] = y;
                gaps.RemoveAll(groundY.ContainsKey);
            }

            // roads lying on the ground: the fill must not cover them
            var low = new Dictionary<(int, int), float>();
            foreach (var c in chains)
                for (int k = 0; k < c.n - 1; k++)
                {
                    if (!c.segOk[k] || SegBridge(c, k)) continue;
                    var e = Eval(c, (k + .5f) * c.step);
                    for (float lat = -(e.w / 2 + ShL); lat <= e.w / 2 + ShR; lat += .7f)
                        for (float along = -c.step / 2; along <= c.step / 2; along += .7f)
                        {
                            var p = e.p + e.r * lat + e.f * along;
                            var key = ((int)Mathf.Floor(p.x / Cell), (int)Mathf.Floor(p.z / Cell));
                            low[key] = low.TryGetValue(key, out var old) ? Mathf.Min(old, e.p.y) : e.p.y;
                        }
                }

            foreach (var kv in cells)
            {
                var (ix, iz) = kv.Key;
                var keys = new[] { (ix, iz), (ix, iz + 1), (ix + 1, iz + 1), (ix + 1, iz) };
                if (!keys.All(groundY.ContainsKey)) continue;
                var mid = Probe((ix + .5f) * Cell, (iz + .5f) * Cell, kv.Value + 1f, kv.Value - .8f);
                bool gap = mid.kind == Under0.Gap;
                if (!gap && (mid.kind != Under0.Ground || keys.Any(v => probes[v].kind != Under0.Ground && probes[v].kind != Under0.Gap))) continue;
                var y = keys.Select(v => groundY[v]).ToArray();
                if (y.Max() - y.Min() > .6f || kv.Value - y.Max() < .8f) continue;
                if (low.TryGetValue(kv.Key, out var road) && y.Max() > road) continue;
                bool lot = InBlock((ix + .5f) * Cell, (iz + .5f) * Cell);
                var p = new Vector3[4]; var uv = new Vector2[4];
                for (int i = 0; i < 4; i++)
                {
                    p[i] = new Vector3(keys[i].Item1 * Cell, y[i] + .025f, keys[i].Item2 * Cell);
                    uv[i] = new Vector2(p[i].x / 6, p[i].z / 6);
                }
                if (!lot) KeepUnderRoads(p);
                Q(Region(p[0], lot ? M.LotAsphalt : M.Gravel), p[0], p[1], p[2], p[3], Vector3.up, uv);
                if (lot) lotCells[kv.Key] = (y[0] + y[1] + y[2] + y[3]) / 4 + .025f;
                if (gap) statFill++;
                statGroundM2 += Cell * Cell;
            }
        }

        // gravel never lies on a street: where a street is at or just under it, the fill goes 4 cm below the street
        static void KeepUnderRoads(Vector3[] p)
        {
            float Road(Vector3 q)
            {
                float y = float.MaxValue;
                foreach (var h in Physics.RaycastAll(q + Vector3.up * .6f, Vector3.down, 1.2f))
                    if (h.collider.name == "Roads") y = Mathf.Min(y, h.point.y);
                return y;
            }
            float mid = Road((p[0] + p[1] + p[2] + p[3]) / 4) - .04f;
            for (int i = 0; i < 4; i++) p[i].y = Mathf.Min(p[i].y, mid, Road(p[i]) - .04f);
        }

        // stall lines, islands round the columns and wheel stops. No static car model in the project, so no cars.
        static void Lot()
        {
            if (lotCells.Count == 0) return;
            float u0 = float.MaxValue, u1 = float.MinValue;
            foreach (var (x, z) in lotCells.Keys)
            {
                float u = x * Cell * AveU.x + z * Cell * AveU.y;
                u0 = Mathf.Min(u0, u); u1 = Mathf.Max(u1, u);
            }
            var lotColumns = columns.Where(c => InBlock(c.p.x, c.p.z)).ToList();
            bool Free(Vector2 q, out float y)
            {
                y = 0;
                if (!lotCells.TryGetValue(((int)Mathf.Floor(q.x / Cell), (int)Mathf.Floor(q.y / Cell)), out y)) return false;
                return !lotColumns.Any(c => (new Vector2(c.p.x, c.p.z) - q).sqrMagnitude < 2.2f * 2.2f);
            }
            void Line(Vector2 from, Vector2 to)
            {
                float len = (to - from).magnitude;
                var along = (to - from) / len;
                var side = new Vector2(-along.y, along.x) * .05f;
                for (float d = 0; d < len - .01f; d += .5f)
                {
                    Vector2 a = from + along * d, b = from + along * Mathf.Min(len, d + .5f);
                    if (!Free(a, out float ya) || !Free(b, out float yb)) continue;
                    Vector3 V(Vector2 q, float y) => new Vector3(q.x, y + .012f, q.y);
                    Q(Region(V(a, ya), M.White), V(a - side, ya), V(b - side, yb), V(b + side, yb), V(a + side, ya), Vector3.up);
                }
            }
            for (float v = ThirdV + 12f; v + 10f < SecondV - 6f; v += 17f)          // double rows of 5 m stalls, 7 m aisles
            {
                Line(AveU * u0 + AveV * (v + 5f), AveU * u1 + AveV * (v + 5f));
                for (float u = u0; u <= u1; u += 2.7f) Line(AveU * u + AveV * v, AveU * u + AveV * (v + 10f));
            }
            foreach (var (p, f, r) in lotColumns)
            {
                Box(Region(p, M.Gravel), p + Vector3.up * .06f, r, Vector3.up, f, new Vector3(1.2f, .04f, 1.2f));
                foreach (float s in new[] { -1f, 1f })
                {
                    Box(Region(p, M.Pier), p + r * (s * 1.3f) + Vector3.up * .08f, r, Vector3.up, f, new Vector3(.1f, .09f, 1.4f));
                    Box(Region(p, M.Pier), p + f * (s * 1.3f) + Vector3.up * .08f, r, Vector3.up, f, new Vector3(1.2f, .09f, .1f));
                    Box(Region(p, M.Pier), p + f * (s * 2.1f) + Vector3.up * .09f, r, Vector3.up, f, new Vector3(.9f, .07f, .1f));      // wheel stop
                }
            }
        }

        // ---------------------------------------------------------------- slab and girders
        static float SoffitY(float y, float top) => y + top - DeckT;
        static float Nominal(Chain c) => c.mainline ? GirderDepth : RampGirderDepth;
        static float TopOf(Chain c) => (c.mainline ? .12f : .10f) - .05f;
        static float Soffit(Chain c, S e) => SoffitY(e.p.y, TopOf(c));

        // height of the real road (the drivable collider); P can ride a little above it
        static float RawAt(Chain c, float s) => c.raw[Mathf.Clamp(Mathf.RoundToInt(s / c.step), 0, c.n - 1)];

        // lateral positions of the girders: the outer two sit just inside the deck edges
        static float Offset(S e, int i, int count) => Mathf.Lerp(-(e.w / 2 + ShL) + .45f, e.w / 2 + ShR - .45f, count < 2 ? .5f : i / (float)(count - 1));
        static int GirderCount(Chain c, float s)
        {
            float width = Eval(c, s).w + ShL + ShR;
            return Mathf.Clamp(Mathf.RoundToInt((width - .9f) / 2.2f) + 1, c.mainline ? 6 : 3, c.mainline ? 8 : 5);
        }

        // girder depth at every sample: shallower over streets, walks, water and high ground; 0 = none
        static float[] Depths(Chain c)
        {
            var d = new float[c.n];
            for (int k = 0; k < c.n; k++)
            {
                if (!c.valid[k] || !(SegBridge(c, k) || k > 0 && SegBridge(c, k - 1))) continue;
                var e = Eval(c, k * c.step);
                float soffit = Soffit(c, e), depth = Nominal(c);
                int count = GirderCount(c, k * c.step);
                for (int i = 0; i < count; i++)
                {
                    var p = e.p + e.r * Offset(e, i, count);
                    var h = Probe(p.x, p.z, c.raw[k] + 1f, c.raw[k] - .8f);
                    if (h.kind == Under0.Gap) continue;
                    float free = h.name == "Roads" || h.name == "Railway" ? StreetClear
                        : h.name == "Sidewalks" || h.name == "Parking lots" || h.name == "Plazas" ? WalkClear
                        : h.kind == Under0.River ? 1f : .15f;
                    depth = Mathf.Min(depth, soffit - h.y - free);
                }
                d[k] = Mathf.Max(0, depth);
            }
            var low = (float[])d.Clone();
            for (int k = 0; k < c.n; k++)
                for (int j = Mathf.Max(0, k - 2); j <= Mathf.Min(c.n - 1, k + 2); j++)
                    if (c.valid[j] && (SegBridge(c, j) || j > 0 && SegBridge(c, j - 1))) low[k] = Mathf.Min(low[k], d[j]);
            float g = .2f * c.step;
            for (int k = 1; k < c.n; k++) low[k] = Mathf.Min(low[k], low[k - 1] + g);
            for (int k = c.n - 2; k >= 0; k--) low[k] = Mathf.Min(low[k], low[k + 1] + g);
            return low;
        }

        static float DepthAt(Chain c, float s)
        {
            float u = Mathf.Clamp(s / c.step, 0, c.n - 1f); int k = Mathf.Min((int)u, c.n - 2);
            float d = Mathf.Lerp(depths[c][k], depths[c][k + 1], u - k);
            return d < .25f ? 0 : d;
        }

        // one quad between two cross-section points at s0 and two at s1 (lateral, height)
        static void Face(M m, S a, S b, float la0, float ya0, float la1, float ya1, float lb0, float yb0, float lb1, float yb1, Vector3 outward, float sa, float sb)
        {
            Vector3 P(S e, float lat, float y) => new Vector3(e.p.x + e.r.x * lat, y, e.p.z + e.r.z * lat);
            var uv = new[] { new Vector2(sa / 4, ya0 / 2), new Vector2(sa / 4, ya1 / 2), new Vector2(sb / 4, yb1 / 2), new Vector2(sb / 4, yb0 / 2) };
            Q(Region(a.p, m), P(a, la0, ya0), P(a, la1, ya1), P(b, lb1, yb1), P(b, lb0, yb0), outward, uv);
        }

        // the concrete slab: light edges (chunk mesh), dark underside, closed ends
        static void Slab(Chain c, float sa, float sb, float top)
        {
            var sv = SVals(c, sa, sb);
            for (int i = 0; i + 1 < sv.Count; i++)
            {
                S a = Eval(c, sv[i]), b = Eval(c, sv[i + 1]);
                Vector3 P(S e, float lat, float y) => e.p + e.r * lat + Vector3.up * y;
                foreach (float side in new[] { -1f, 1f })
                {
                    float la = side < 0 ? -(a.w / 2 + ShL) : a.w / 2 + ShR, lb = side < 0 ? -(b.w / 2 + ShL) : b.w / 2 + ShR;
                    Q(B(c, sv[i], M.Deck), P(a, la, top), P(a, la, top - DeckT), P(b, lb, top - DeckT), P(b, lb, top), a.r * side);
                }
                Q(Region(a.p, M.Soffit), P(a, -(a.w / 2 + ShL), top - DeckT), P(a, a.w / 2 + ShR, top - DeckT),
                    P(b, b.w / 2 + ShR, top - DeckT), P(b, -(b.w / 2 + ShL), top - DeckT), Vector3.down);
            }
            foreach (bool end in new[] { false, true })
            {
                var e = Eval(c, end ? sb : sa);
                Vector3 l = e.p - e.r * (e.w / 2 + ShL), r = e.p + e.r * (e.w / 2 + ShR);
                Q(B(c, end ? Mathf.Max(0, sb - .1f) : sa, M.Deck), l + Vector3.up * top, r + Vector3.up * top,
                    r + Vector3.up * (top - DeckT), l + Vector3.up * (top - DeckT), end ? e.f : -e.f);
            }
        }

        // four faces, no end caps
        static void Brace(MB b, Vector3 a, Vector3 z, float half)
        {
            var ax = (z - a).normalized;
            var x = Vector3.Cross(ax, Vector3.up); if (x.sqrMagnitude < .01f) x = Vector3.right; x.Normalize();
            var y = Vector3.Cross(x, ax);
            x *= half; y *= half;
            Q(b, a + x - y, a + x + y, z + x + y, z + x - y, x); Q(b, a - x - y, a - x + y, z - x + y, z - x - y, -x);
            Q(b, a - x + y, a + x + y, z + x + y, z - x + y, y); Q(b, a - x - y, a + x - y, z + x - y, z - x - y, -y);
        }

        static void Girders(Chain c, float sa, float sb)
        {
            const float web = .04f, flange = .2f, plate = .06f;
            int count = GirderCount(c, (sa + sb) / 2);
            float step = (sb - sa) / Mathf.Max(1, Mathf.CeilToInt((sb - sa) / GStep));
            for (float s = sa; s < sb - .1f; s += step)
            {
                float s1 = Mathf.Min(sb, s + step);
                float d0 = DepthAt(c, s), d1 = DepthAt(c, s1);
                if (d0 <= 0 || d1 <= 0) continue;
                S a = Eval(c, s), b = Eval(c, s1);
                float ya = Soffit(c, a), yb = Soffit(c, b), za = ya - d0, zb = yb - d1;
                for (int i = 0; i < count; i++)
                {
                    float la = Offset(a, i, count), lb = Offset(b, i, count);
                    if (Covered(c, (a.p + a.r * la + b.p + b.r * lb) * .5f)) continue;
                    int edge = i == 0 ? -1 : i == count - 1 ? 1 : 0;
                    Face(edge < 0 ? M.Girder : M.GirderDark, a, b, la - web, ya, la - web, za, lb - web, yb, lb - web, zb, -a.r, s, s1);
                    Face(edge > 0 ? M.Girder : M.GirderDark, a, b, la + web, ya, la + web, za, lb + web, yb, lb + web, zb, a.r, s, s1);
                    var m = edge != 0 ? M.Girder : M.GirderDark;
                    Face(m, a, b, la - flange, za, la + flange, za, lb - flange, zb, lb + flange, zb, Vector3.down, s, s1);
                    Face(M.GirderDark, a, b, la - flange, za + plate, la + flange, za + plate, lb - flange, zb + plate, lb + flange, zb + plate, Vector3.up, s, s1);
                    foreach (float side in new[] { -1f, 1f })
                        Face(m, a, b, la + side * flange, za, la + side * flange, za + plate, lb + side * flange, zb, lb + side * flange, zb + plate, a.r * side, s, s1);
                    statGirderM += s1 - s;
                }
            }

            // stiffeners on the two outer faces
            for (float s = Mathf.Ceil(sa / 2f) * 2f; s < sb; s += 2f)
            {
                float d = DepthAt(c, s);
                if (d < .4f) continue;
                var e = Eval(c, s);
                foreach (int side in new[] { -1, 1 })
                {
                    float lat = Offset(e, side < 0 ? 0 : count - 1, count);
                    if (Covered(c, e.p + e.r * lat)) continue;
                    var at = e.p + e.r * (lat + side * .08f); at.y = Soffit(c, e) - d / 2;
                    Vector3 o = e.r * (side * .05f), f = e.f * .03f, h = Vector3.up * (d / 2 - .05f);
                    var mb = Region(e.p, M.Girder);
                    Q(mb, at + o - f - h, at + o + f - h, at + o + f + h, at + o - f + h, o);
                    Q(mb, at - o - f - h, at + o - f - h, at + o - f + h, at - o - f + h, -f);
                    Q(mb, at - o + f - h, at + o + f - h, at + o + f + h, at - o + f + h, f);
                }
            }

            // X bracing with a bottom chord between neighbours
            for (float s = sa + 2f; s < sb - 1f; s += 7f)
            {
                float d = DepthAt(c, s);
                if (d < .6f) continue;
                var e = Eval(c, s);
                float y = Soffit(c, e);
                var mb = Region(e.p, M.GirderDark);
                for (int i = 0; i + 1 < count; i++)
                {
                    Vector3 l = e.p + e.r * Offset(e, i, count), r = e.p + e.r * Offset(e, i + 1, count);
                    if (Covered(c, (l + r) * .5f)) continue;
                    l.y = r.y = 0;
                    Vector3 top = Vector3.up * (y - .1f), bot = Vector3.up * (y - d + .15f);
                    Brace(mb, l + top, r + bot, .045f); Brace(mb, l + bot, r + top, .045f); Brace(mb, l + bot, r + bot, .045f);
                    statFrames++;
                }
            }
        }

        // ---------------------------------------------------------------- bridge piers
        class Pick { public float s, capBot, score; public bool river; public List<(Vector3 at, float gy)> cols = new List<(Vector3, float)>(); }

        static Pick TryPier(Chain c, float s, int want)
        {
            var e = Eval(c, s);
            float width = e.w + ShL + ShR, mid = (ShR - ShL) / 2;
            float depth = DepthAt(c, s);
            float capTop = Mathf.Min(Soffit(c, e) - depth - (depth > 0 ? BearH : .05f), RawAt(c, s) - .6f);      // never up into the road
            var p = new Pick { s = s, capBot = capTop - CapH };

            // nothing under the cap may lose its clearance
            for (int i = 0; i <= 4; i++)
            {
                var q = e.p + e.r * (mid + (i / 4f - .5f) * (width - 1.2f));
                var h = Probe(q.x, q.z, capTop + 1f, capTop - .1f);
                if ((h.name == "Roads" || h.name == "Railway") && p.capBot - h.y < StreetClear) return null;
            }

            var centre = e.p + e.r * mid;
            var under = Probe(centre.x, centre.z, p.capBot - .05f);
            if (under.kind == Under0.River) { p.river = true; p.cols.Add((centre, under.y)); p.score = 1000; return p; }

            float[] offs = want == 3 ? new[] { mid - (width / 2 - 1.7f), mid, mid + (width / 2 - 1.7f) }
                : want == 2 ? new[] { mid - width * .27f, mid + width * .27f } : new[] { mid };
            bool walk = false;
            foreach (float o in offs)
            {
                var at = e.p + e.r * o;
                bool ok = true; float gy = float.MaxValue;
                foreach (var d in new[] { Vector3.zero, e.r * .8f, -e.r * .8f, e.f * .8f, -e.f * .8f })
                {
                    var h = Probe(at.x + d.x, at.z + d.z, p.capBot - .05f);
                    float y = h.kind == Under0.Gap ? GroundAt(at + d, float.MaxValue) : h.y;
                    if (h.name == "Sidewalks" || h.name == "Kerbs" || h.name == "Plazas") walk = true;
                    else if (h.kind == Under0.Blocked || h.kind == Under0.River) ok = false;
                    if (y == float.MaxValue) ok = false; else gy = Mathf.Min(gy, y);
                }
                if (ok && p.capBot - gy >= 1.8f && ClearColumn(c, at, gy - .3f - at.y, p.capBot - at.y, ColR + .3f))
                    p.cols.Add((at, gy));
            }
            if (p.cols.Count < (want == 3 ? 2 : 1)) return null;
            p.score = p.cols.Count * 100 + (walk ? 0 : 20);
            if (want == 3 && p.cols.Count == 2)
            {
                float x0 = Vector3.Dot(p.cols[0].at - centre, e.r);
                float x1 = Vector3.Dot(p.cols[1].at - centre, e.r);
                if ((x0 > -0.5f && x1 > -0.5f) || (x0 < 0.5f && x1 < 0.5f)) p.score -= 40f;
            }
            if (p.cols.Count == want && !walk) p.score = 1000;
            return p;
        }

        static void Piers(Chain c, float a, float b)
        {
            for (float s = Mathf.Ceil((a + 8 - 15) / PierStep) * PierStep + 15f; s <= b - 8; s += PierStep)
            {
                if (s < a + 8) continue;
                var e0 = Eval(c, s);
                if (!c.mainline && Covered(c, e0.p)) continue;
                int want = c.mainline && e0.w + ShL + ShR >= 10f ? 3 : 2;
                Pick best = null;
                for (int i = 0; i <= (int)(PierShift / 2) * 2 && (best == null || best.score < 1000); i++)
                {
                    float shift = (i + 1) / 2 * 2f * (i % 2 == 0 ? -1 : 1);
                    if (s + shift < a + 3 || s + shift > b - 3) continue;
                    var p = TryPier(c, s + shift, want);
                    if (p != null && (best == null || p.score - Mathf.Abs(shift) / 2 > best.score - Mathf.Abs(best.s - s) / 2)) best = p;
                }
                if (best == null && want == 2) best = TryPier(c, s, 1);
                if (best == null) { statPiersSkipped++; continue; }
                Pier(c, best);
                if (Mathf.Abs(best.s - s) > .1f) statMoved++;
            }
        }

        static void Pier(Chain c, Pick p)
        {
            var e = Eval(c, p.s);
            float width = e.w + ShL + ShR, mid = (ShR - ShL) / 2, half = width / 2 - .35f, capTop = p.capBot + CapH;
            var mb = Region(e.p, M.Pier);

            // hammerhead cap: flat top, trimmed to actual supporting columns so no cap cantilevers unsupported
            float capL = -half, capR = half;
            if (!p.river && p.cols.Count > 0)
            {
                Vector3 ctr = e.p + e.r * mid;
                float minX = float.MaxValue, maxX = float.MinValue;
                foreach (var (at, _) in p.cols)
                {
                    float x = Vector3.Dot(at - ctr, e.r);
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                }
                capL = Mathf.Max(-half, minX - 1.4f);
                capR = Mathf.Min(half, maxX + 1.4f);
                if (capR - capL < 2.2f)
                {
                    float cMid = 0.5f * (capL + capR);
                    capL = Mathf.Max(-half, cMid - 1.1f);
                    capR = Mathf.Min(half, cMid + 1.1f);
                }
            }
            float taper = Mathf.Min(0.85f, (capR - capL) * 0.25f);
            float innerL = capL + taper, innerR = capR - taper;
            var prof = new[] { new Vector2(capL, capTop), new Vector2(capR, capTop), new Vector2(capR, capTop - .45f),
                new Vector2(innerR, p.capBot), new Vector2(innerL, p.capBot), new Vector2(capL, capTop - .45f) };
            Vector3 At(Vector2 q, float along) { var v = e.p + e.r * (mid + q.x) + e.f * along; v.y = q.y; return v; }
            var cen = new Vector2(0.5f * (capL + capR), capTop - CapH / 2);
            for (int i = 0; i < prof.Length; i++)
            {
                Vector2 q0 = prof[i], q1 = prof[(i + 1) % prof.Length], out2 = (q0 + q1) / 2 - cen;
                if (i == 0) out2 = Vector2.up;
                Q(mb, At(q0, -.8f), At(q1, -.8f), At(q1, .8f), At(q0, .8f), e.r * out2.x + Vector3.up * out2.y);
                if (i > 0 && i + 1 < prof.Length)
                    foreach (float z in new[] { -.8f, .8f }) Tri(mb, At(prof[0], z), At(prof[i], z), At(prof[i + 1], z), e.f * z);
            }

            float lowest = p.capBot;
            if (p.river)
            {
                float bottom = p.cols[0].gy - 4f;
                var ctr = e.p + e.r * mid; ctr.y = (bottom + p.capBot) / 2;
                if (!Dec25Models.InCrossing(ctr))
                {
                    Box(mb, ctr, e.r, Vector3.up, e.f, new Vector3(half - 1.4f, (p.capBot - bottom) / 2 + .02f, .6f));
                    statWalls++;
                }
            }
            else
                foreach (var (at, gy) in p.cols)
                {
                    Cylinder(mb, new Vector3(at.x, gy - .3f, at.z), p.capBot - gy + .35f, ColR, 12);
                    columns.Add((new Vector3(at.x, gy, at.z), e.f, e.r));
                    lowest = Mathf.Min(lowest, gy);
                    statColumns++;
                }

            if (DepthAt(c, p.s) > 0)
            {
                int count = GirderCount(c, p.s);
                for (int i = 0; i < count; i++)
                    Box(Region(e.p, M.Soffit), new Vector3(e.p.x, capTop + BearH / 2, e.p.z) + e.r * Offset(e, i, count), e.r, Vector3.up, e.f, new Vector3(.25f, BearH / 2, .3f));
            }

            var m = new GameObject($"pier {c.name} s{p.s:F0} drop {p.capBot - lowest:F1}").transform;
            m.SetParent(markers, false); m.position = new Vector3(e.p.x, p.capBot, e.p.z);
            statPiers++;
        }

        // ---------------------------------------------------------------- abutments
        // the road carries on at ground level past this end of the bridge
        static bool RoadBeyond(Vector3 end)
        {
            var (cx, cz) = Square(end);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (near.TryGetValue((cx + dx, cz + dz), out var l))
                        foreach (var (c, k) in l)
                            if (!c.bridge[k] && c.valid[k] && (c.P[k] - end).sqrMagnitude < 4.5f * 4.5f) return true;
            return false;
        }

        static void Abutment(Chain c, float sa, float sb, bool start)
        {
            float s0 = start ? sa : sb, dir = start ? 1 : -1, length = sb - sa;
            var e = Eval(c, s0);
            if (length < 4 || !RoadBeyond(e.p) || !c.mainline && Covered(c, e.p)) return;
            float soffit = Soffit(c, e), yTop = soffit - Nominal(c) - 1f;
            float left = -(e.w / 2 + ShL), right = e.w / 2 + ShR;
            float raw = RawAt(c, s0);

            bool Below(float along, float lat, out float y, out Vector3 at)
            {
                var q = Eval(c, s0 + dir * along);
                at = q.p + q.r * lat;
                var h = Probe(at.x, at.z, raw + 1f, raw - .8f);
                y = h.kind == Under0.Gap ? GroundAt(at, float.MinValue) : h.y;
                return (h.kind == Under0.Gap || h.kind == Under0.Ground) && y > float.MinValue;
            }

            bool paved = false;
            if (Below(Mathf.Min(4f, length / 2), (left + right) / 2, out float gy, out _) && yTop - gy > .6f)
                foreach (float slope in new[] { 1.5f, 1.1f, .8f })
                {
                    float run = Mathf.Min((yTop - gy) * slope, length - 1f);
                    int cols = Mathf.Max(2, Mathf.CeilToInt((right - left + 1f) / 2f));
                    var foot = new Vector3[cols + 1]; var top = new Vector3[cols + 1]; var lats = new float[cols + 1];
                    bool clear = true;
                    for (int i = 0; i <= cols && clear; i++)
                    {
                        lats[i] = Mathf.Lerp(left - .5f, right + .5f, i / (float)cols);
                        for (float along = .3f; along < run + 1.8f && clear; along += 1.5f)
                            clear = Below(Mathf.Min(along, run + .3f), lats[i], out _, out _);
                        if (!clear || !Below(run + .3f, lats[i], out float fy, out var at)) { clear = false; break; }
                        foot[i] = new Vector3(at.x, Mathf.Min(fy + .03f, yTop), at.z);
                        var q = Eval(c, s0 + dir * .3f);
                        top[i] = q.p + q.r * lats[i]; top[i].y = yTop;
                    }
                    if (!clear) continue;
                    var mb = Region(e.p, M.Paving);
                    for (int i = 0; i < cols; i++)
                        Q(mb, foot[i], foot[i + 1], top[i + 1], top[i], Vector3.up,
                            new[] { new Vector2(lats[i] / 7.2f, 0), new Vector2(lats[i + 1] / 7.2f, 0), new Vector2(lats[i + 1] / 7.2f, 1), new Vector2(lats[i] / 7.2f, 1) });
                    foreach (int i in new[] { 0, cols })
                        Tri(Region(e.p, M.Pier), foot[i], top[i], new Vector3(top[i].x, foot[i].y - .1f, top[i].z), e.r * (i == 0 ? -1 : 1));
                    statPaving++; paved = true;
                    break;
                }

            // the seat wall that closes the end under the girders
            float bottom = yTop - .3f;
            if (!paved)
            {
                if (!Below(.3f, (left + right) / 2, out float under, out _) || soffit - under < .1f) return;
                bottom = under - .3f;
            }
            float wallTop = Mathf.Min(soffit, raw - .25f);                  // it is solid: stay under the drivable road
            if (wallTop - bottom < .1f) return;
            var wall = e.p + e.r * ((left + right) / 2) + e.f * (dir * .35f); wall.y = (wallTop + bottom) / 2;
            Box(Region(e.p, M.Pier), wall, e.r, Vector3.up, e.f, new Vector3((right - left) / 2 - .1f, (wallTop - bottom) / 2, .3f));
        }

        // ---------------------------------------------------------------- LOW CLEARANCE on the girders over 3rd Ave
        static void Signs(List<Chain> chains)
        {
            var street = new Vector3(-607, 0, -397);
            var mains = chains.Where(c => c.mainline).ToList();
            foreach (var c in mains)
            {
                int near0 = -1; float best = 30;
                for (int k = 0; k < c.n; k++)
                {
                    float d = new Vector2(c.P[k].x - street.x, c.P[k].z - street.z).magnitude;
                    if (d < best && c.bridge[k]) { best = d; near0 = k; }
                }
                if (near0 < 0) continue;
                // the outer side: away from the other carriageway
                var other = mains.Where(o => o != c).SelectMany(o => o.P).OrderBy(q => (q - c.P[near0]).sqrMagnitude).First();
                int side = Vector3.Dot(other - c.P[near0], c.R[near0]) > 0 ? -1 : 1;
                float s = -1, off = float.MaxValue;
                for (float t = near0 * c.step - 20; t <= near0 * c.step + 20; t += .5f)
                {
                    var q = Eval(c, t);
                    var p = q.p + q.r * (Offset(q, side < 0 ? 0 : 5, 6));
                    float d = Mathf.Abs(p.x * AveV.x + p.z * AveV.y - ThirdV);
                    if (d < off) { off = d; s = t; }
                }
                var e = Eval(c, s);
                float depth = DepthAt(c, s);
                var o = e.r * side;
                var at = e.p + e.r * Offset(e, side < 0 ? 0 : 5, 6) + o * .24f;
                at.y = Soffit(c, e) - Mathf.Max(.1f, depth - .38f);
                Box(Region(e.p, M.Yellow), at, e.r, Vector3.up, e.f, new Vector3(.04f, .35f, 1.9f));
                var g = new GameObject($"low clearance {c.name}").transform;
                g.SetParent(markers, false); g.position = at;
                Text(g, "LOW CLEARANCE", at + o * .07f, -o, .3f, Color.black);
                statSigns++;
            }
        }

        // ---------------------------------------------------------------- materials
        static void UnderMaterials()
        {
            var green = Blotch("girder", new Color(.27f, .51f, .39f), new Color(.24f, .33f, .24f), .7f, 23);
            var dark = Blotch("girder_dark", new Color(.17f, .30f, .24f), new Color(.34f, .20f, .12f), .8f, 29);
            var soffit = Blotch("soffit", new Color(.40f, .40f, .38f), new Color(.27f, .26f, .23f), .7f, 31);
            var pier = Blotch("pier", new Color(.73f, .70f, .63f), new Color(.52f, .48f, .40f), .5f, 37);
            var gravel = Blotch("gravel", new Color(.50f, .45f, .36f), new Color(.32f, .31f, .22f), 1f, 41, .16f);
            var lot = Blotch("lot", new Color(.27f, .27f, .28f), new Color(.19f, .19f, .20f), .6f, 43, .07f);
            var paving = Blotch("paving", new Color(.66f, .65f, .61f), new Color(.45f, .42f, .35f), .6f, 47, .05f, true);
            mats[(int)M.Girder] = Mat("I380Girder", Color.white, green, .1f, .25f);
            mats[(int)M.GirderDark] = Mat("I380GirderDark", Color.white, dark, .1f, .15f);
            mats[(int)M.Soffit] = Mat("I380Soffit", Color.white, soffit, 0f, .05f);
            mats[(int)M.Pier] = Mat("I380Pier", Color.white, pier, 0f, .08f);
            mats[(int)M.Barrel] = Mat("CrashBarrel", new Color(.95f, .72f, .08f), null, 0f, .3f);
            mats[(int)M.Gravel] = Mat("I380Gravel", Color.white, gravel, 0f, .03f);
            mats[(int)M.LotAsphalt] = Mat("I380Lot", Color.white, lot, 0f, .1f);
            mats[(int)M.Paving] = Mat("I380Paving", Color.white, paving, 0f, .08f);
        }

        // tiling colour noise with patches of dirt; `panels` adds a 4 x 4 joint grid and darkens towards v = 1
        static Texture2D Blotch(string name, Color body, Color dirt, float amount, int seed, float grain = .04f, bool panels = false)
        {
            string path = $"{OutDir}/{name}_noise.png";
            const int N = 256, C = 8;
            var rnd = new System.Random(seed);
            var coarse = new float[C * C];
            for (int i = 0; i < coarse.Length; i++) coarse[i] = (float)rnd.NextDouble();
            var t = new Texture2D(N, N, TextureFormat.RGB24, false);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float fx = x / (float)N * C, fy = y / (float)N * C;
                    int x0 = (int)fx, y0 = (int)fy; float tx = fx - x0, ty = fy - y0;
                    float v00 = coarse[y0 % C * C + x0 % C], v10 = coarse[y0 % C * C + (x0 + 1) % C];
                    float v01 = coarse[(y0 + 1) % C * C + x0 % C], v11 = coarse[(y0 + 1) % C * C + (x0 + 1) % C];
                    float low = Mathf.Lerp(Mathf.Lerp(v00, v10, tx), Mathf.Lerp(v01, v11, tx), ty);
                    var col = Color.Lerp(body, dirt, Mathf.Clamp01((low - .45f) * 2f) * amount) * (1 + ((float)rnd.NextDouble() - .5f) * grain * 2);
                    if (panels)
                    {
                        col *= 1 - .3f * Mathf.Clamp01((y / (float)N - .55f) / .45f);
                        if (x % (N / 4) < 2 || y % (N / 4) < 2) col *= .6f;
                    }
                    col.a = 1;
                    t.SetPixel(x, y, col);
                }
            File.WriteAllBytes(path, t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
