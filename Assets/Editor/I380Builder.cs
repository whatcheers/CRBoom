using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower.EditorTools
{
    // Lays a clean, dressed interstate over the existing I-380 road surface: carriageways, markings, barriers,
    // bridge decks and piers, lights and overhead signs. Everything hangs under one root, "Landscape I-380",
    // so it is solid scenery (never breakable). Source data: Assets/DowntownWalk/i380_ways.json
    // (made by Assets/DowntownWalk/Tools~/extract_i380.py from the OSM snapshots). US 30 is dressed the same way where it
    // is a freeway and lies on built tiles, with the ramps between the two.
    // The space under the bridges (girders, piers, abutments, ground) is in I380Under.cs.
    public static partial class I380Builder
    {
        const string WaysPath = "Assets/DowntownWalk/i380_ways.json";
        const string OutDir = "Assets/Generated/I380";
        public const string RootName = "Landscape I-380";

        const float Step = 2f, LaneW = 3.66f, ShR = 3f, ShL = 1.2f;
        const float Up = .04f, MarkUp = .025f, ChunkLen = 200f, DeckT = .35f, MaxGrade = .06f;

        [Serializable] class JWay { public string id, hw, road_ref, oneway, bridge, layer, lanes, n0, n1; public float[] pts; }
        [Serializable] class JWays { public JWay[] ways; public string[] street_nodes; }

        enum M { Asphalt, Deck, Concrete, White, Yellow, Steel, SignGreen, SignWhite, Lamp,
            Girder, GirderDark, Soffit, Pier, Paving, Gravel, LotAsphalt, Barrel, Count }
        static readonly bool[] Collides = { true, false, true, false, false, true, false, false, false,
            false, false, false, true, true, true, true, true };     // asphalt: the road seen is the road driven on. Ground collides: it also closes the gaps the city mesh has under the decks

        class Chain
        {
            public int index; public string name, road; public bool mainline, north;
            public int n; public float length, step;
            public Vector3[] P, R, F;
            public float[] W, raw;
            public int[] lanes;
            public bool[] bridge, valid, barL, supL, supR;
            public float[] gap; public bool[] merge, tied, street, fallL, fallR;      // see I380Ramps.cs
            public bool[] segOk;
        }
        struct S { public Vector3 p, r, f; public float w, s; public int lanes; }
        class MB { public List<Vector3> v = new List<Vector3>(), n = new List<Vector3>(); public List<Vector2> uv = new List<Vector2>(); public List<int> t = new List<int>(); }

        // ---- state for one build
        static Dictionary<(int, int, int), MB> builders;
        static Transform root, markers;
        static List<Bounds> foot = new List<Bounds>(); static bool hasTerrain;
        static Material[] mats;
        static HashSet<string> streetNodes = new HashSet<string>();
        static int statBarrierM, statGuardM, statPiers, statPiersSkipped, statGantries, statLights, statMisses, statSamples;

        [MenuItem("Alliant Tower/Build I-380 Dressing")]
        public static void Run()
        {
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            Build(scene);
            EditorSceneManager.SaveScene(scene, DowntownSceneBuilder.ScenePath);
        }

        public static void Build(Scene scene)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            builders = new Dictionary<(int, int, int), MB>();
            statBarrierM = statGuardM = statPiers = statPiersSkipped = statGantries = statLights = statMisses = statSamples = 0;
            ResetUnder();
            foreach (var go in scene.GetRootGameObjects()) if (go.name == RootName) UnityEngine.Object.DestroyImmediate(go);
            Physics.SyncTransforms();

            var rootGo = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            root = rootGo.transform;
            markers = new GameObject("Markers").transform; markers.SetParent(root, false);

            MakeMaterials();
            FindFootprint();
            var jways = JsonUtility.FromJson<JWays>(File.ReadAllText(WaysPath));
            var ways = jways.ways;
            streetNodes = new HashSet<string>(jways.street_nodes ?? Array.Empty<string>());
            var chains = MakeChains(ways);
            RestoreOldDecks(scene);
            RestoreOldGround(scene);
            Physics.SyncTransforms();
            foreach (var c in chains) Heights(c);
            Junctions(chains);
            MarkBarriers(chains);
            Suppress(chains);
            // Measure the ground that will remain after replacing the old decks.
            CutOldDecks(scene);
            Physics.SyncTransforms();
            MarkFalls(chains);
            DumpHeights(chains);
            foreach (var c in chains) { Dress(c); statSamples += c.n; }
            Under(scene, chains);
            SinkOldGround(scene);       // last: everything above reads the old ground as it was

            Flush();
            BridgeGround.Lay(root);
            AssetDatabase.SaveAssets();
            float km = chains.Sum(c => c.length) / 1000f;
            Debug.Log($"I-380: {ways.Length} ways -> {chains.Count} chains, {km:F1} km, barrier {statBarrierM} m, guardrail {statGuardM} m, piers {statPiers} (skipped {statPiersSkipped}), gantries {statGantries}, lights {statLights}, raycast misses {statMisses} of {statSamples} samples, {UnderStats()}, {sw.Elapsed.TotalSeconds:F1} s, footprint {(hasTerrain ? string.Join(" | ", foot.Select(b => $"x {b.min.x:F0}..{b.max.x:F0} z {b.min.z:F0}..{b.max.z:F0}")) : "none")}");
        }

        // a fingerprint of every height, to show that two builds agree
        static void DumpHeights(List<Chain> chains)
        {
            var text = string.Join("\n", chains.SelectMany(c => Enumerable.Range(0, c.n).Select(k => $"{c.name} {k} {c.raw[k]:F3} {c.P[k].y:F3}")));
            var path = Environment.GetEnvironmentVariable("I380_HEIGHTS");
            if (!string.IsNullOrEmpty(path)) File.WriteAllText(path, text);
        }

        // ---------------------------------------------------------------- chains
        static List<Chain> MakeChains(JWay[] ways)
        {
            var list = new List<Chain>();
            var used = new HashSet<string>();
            var main = ways.Where(w => w.hw == "motorway").ToList();
            var byStart = main.ToLookup(w => w.n0);
            var hasPred = new HashSet<string>(main.Select(w => w.n1));
            foreach (var w0 in main)
            {
                if (hasPred.Contains(w0.n0)) continue;       // not the start of a chain
                BuildChain(list, FollowMain(w0, byStart, used), true);
            }
            foreach (var w in main) if (!used.Contains(w.id)) BuildChain(list, FollowMain(w, byStart, used), true);    // loops
            var links = ways.Where(w => w.hw != "motorway").ToList();
            var linkStart = links.ToLookup(w => w.n0);
            var linkPred = new HashSet<string>(links.Select(w => w.n1));
            foreach (var w in links) if ((!linkPred.Contains(w.n0) || streetNodes.Contains(w.n0)) && !used.Contains(w.id)) BuildChain(list, FollowMain(w, linkStart, used), false);
            foreach (var w in links) if (!used.Contains(w.id)) BuildChain(list, FollowMain(w, linkStart, used), false);    // branches
            return list;
        }

        static List<JWay> FollowMain(JWay w0, ILookup<string, JWay> byStart, HashSet<string> used)
        {
            var seq = new List<JWay>();
            var w = w0;
            while (w != null && used.Add(w.id))
            {
                seq.Add(w);
                // An off-ramp and the opposite on-ramp can share a node on a cross street.
                // Stop chaining at any cross-street node so StreetEnd() trims both sides cleanly.
                if (w.hw != "motorway" && streetNodes.Contains(w.n1))
                    break;
                var incoming = w.pts;
                int n = incoming.Length;
                var tangent = new Vector2(incoming[n - 2] - incoming[n - 4], incoming[n - 1] - incoming[n - 3]).normalized;
                float Alignment(JWay next) => Vector2.Dot(tangent,
                    new Vector2(next.pts[2] - next.pts[0], next.pts[3] - next.pts[1]).normalized);
                w = byStart[w.n1].Where(x => !used.Contains(x.id) && (x.hw == "motorway" || Alignment(x) > 0))
                    .OrderByDescending(Alignment).FirstOrDefault();
            }
            return seq;
        }

        static void BuildChain(List<Chain> outList, List<JWay> seq, bool mainline)
        {
            var pts = new List<Vector2>(); var segBridge = new List<bool>(); var segLanes = new List<int>();
            foreach (var w in seq)
            {
                bool br = w.bridge == "yes";
                int lanes; if (!int.TryParse(w.lanes, out lanes) || lanes < 1) lanes = mainline ? 2 : 1;
                for (int i = 0; i + 1 < w.pts.Length / 2; i++)
                {
                    var a = new Vector2(w.pts[i * 2], w.pts[i * 2 + 1]);
                    if (pts.Count == 0) pts.Add(a);
                    var b = new Vector2(w.pts[i * 2 + 2], w.pts[i * 2 + 3]);
                    if ((b - pts[pts.Count - 1]).sqrMagnitude < .01f) continue;
                    pts.Add(b); segBridge.Add(br); segLanes.Add(lanes);
                }
            }
            if (pts.Count < 2) return;
            var cum = new float[pts.Count];
            for (int i = 1; i < pts.Count; i++) cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            float len = cum[pts.Count - 1];
            if (len < 6) return;
            var c = new Chain { index = outList.Count, mainline = mainline, road = mainline && !seq[0].road_ref.Contains("380") ? "US30" : "I380" };
            c.n = Mathf.Max(3, Mathf.CeilToInt(len / Step) + 1);
            c.step = len / (c.n - 1); c.length = len;
            c.P = new Vector3[c.n]; c.R = new Vector3[c.n]; c.F = new Vector3[c.n];
            c.W = new float[c.n]; c.raw = new float[c.n]; c.lanes = new int[c.n];
            c.bridge = new bool[c.n]; c.valid = new bool[c.n]; c.barL = new bool[c.n]; c.supL = new bool[c.n]; c.supR = new bool[c.n]; c.segOk = new bool[c.n];
            int seg = 0;
            for (int k = 0; k < c.n; k++)
            {
                float d = k * c.step;
                while (seg < pts.Count - 2 && cum[seg + 1] < d) seg++;
                float t = Mathf.InverseLerp(cum[seg], cum[seg + 1], d);
                var q = Vector2.Lerp(pts[seg], pts[seg + 1], t);
                c.P[k] = new Vector3(q.x, 0, q.y);
                c.bridge[k] = segBridge[seg]; c.lanes[k] = segLanes[seg];
            }
            // smooth the plan a little; the ends stay put so neighbouring ways still meet
            var sm = new Vector3[c.n];
            for (int k = 0; k < c.n; k++)
            {
                int h = Mathf.Min(3, Mathf.Min(k, c.n - 1 - k));
                Vector3 acc = Vector3.zero;
                for (int j = -h; j <= h; j++) acc += c.P[k + j];
                sm[k] = acc / (2 * h + 1);
            }
            c.P = sm;
            // bridge flags: grow by one sample so deck and asphalt meet
            c.W = new float[c.n];
            for (int k = 0; k < c.n; k++) c.W[k] = c.lanes[k] * LaneW;
            var ws = new float[c.n];
            for (int k = 0; k < c.n; k++)
            {
                int h = Mathf.Min(12, Mathf.Min(k, c.n - 1 - k)); float a = 0;
                for (int j = -h; j <= h; j++) a += c.W[k + j];
                ws[k] = a / (2 * h + 1);
            }
            c.W = ws;
            c.north = c.P[c.n - 1].z > c.P[0].z;
            c.name = (!mainline ? "ramp" : c.road == "US30" ? (East(c) ? "EB" : "WB") : c.north ? "NB" : "SB") + "-" + outList.Count;
            for (int k = 0; k < c.n; k++)
            {
                var f = (c.P[Mathf.Min(k + 1, c.n - 1)] - c.P[Mathf.Max(k - 1, 0)]); f.y = 0; f.Normalize();
                c.F[k] = f; c.R[k] = Vector3.Cross(Vector3.up, f);
            }
            outList.Add(c);
        }

        static bool East(Chain c) => c.P[c.n - 1].x > c.P[0].x;

        // How far along this chain the northbound I-380 of the six first tiles began, 0 for every other chain. Lights and
        // signs are spaced from there, so that a longer interstate leaves the ones downtown where they were
        static float Origin(Chain c)
        {
            var old = new Vector3(-197.32f, 0, -3524.96f);
            int at = 0; float best = 9;
            for (int k = 0; k < c.n && c.mainline && c.road == "I380" && c.north; k++)
            {
                float d = new Vector2(c.P[k].x - old.x, c.P[k].z - old.z).sqrMagnitude;
                if (d < best) { best = d; at = k; }
            }
            return at * c.step;
        }

        // ---------------------------------------------------------------- heights
        static bool IsRoadish(string n) => n.StartsWith("Roads") || n.StartsWith("Bridge decks") || n.StartsWith("Bridge");
        static bool Mine(Component c) => c.transform.IsChildOf(root);

        static void Heights(Chain c)
        {
            float prev = float.NaN;
            int gapStart = -1;
            for (int k = 0; k < c.n; k++)
            {
                var p = c.P[k];
                c.valid[k] = Inside(p);
                if (k > 0 && c.valid[k] && !c.valid[k - 1]) prev = float.NaN;
                float y = float.NaN;
                if (float.IsNaN(prev))
                {
                    var hits = Physics.RaycastAll(new Vector3(p.x, 250, p.z), Vector3.down, 600).Where(h => !Mine(h.collider) && h.normal.y > .3f).OrderByDescending(h => h.point.y).ToList();
                    var road = hits.Where(h => IsRoadish(h.collider.name)).ToList();
                    bool elevated = c.bridge[k];
                    if (road.Count > 0) y = elevated ? road.First().point.y : road.Last().point.y;
                    else if (hits.Count > 0) y = hits.Last().point.y;
                }
                else
                {
                    var hits = Physics.RaycastAll(new Vector3(p.x, prev + 3f, p.z), Vector3.down, 60).Where(h => !Mine(h.collider) && h.normal.y > .3f).OrderBy(h => h.distance).ToList();
                    var road = hits.FirstOrDefault(h => IsRoadish(h.collider.name));
                    if (road.collider) y = road.point.y;
                    else if (hits.Count > 0) y = hits[0].point.y;
                    // The old road has deliberate cutouts over the Five-in-One. A street,
                    // the lower deck or the riverbed is not a continuation of the freeway.
                    if (c.bridge[k] && c.valid[k])
                    {
                        float tolerance = gapStart < 0 ? .6f : Mathf.Min(3, .6f + (k - gapStart) * c.step * MaxGrade);
                        var deck = hits.FirstOrDefault(h => h.collider.name.StartsWith("Roads") &&
                            Mathf.Abs(h.point.y - prev) <= tolerance);
                        y = deck.collider ? deck.point.y : float.NaN;
                    }
                }
                if (float.IsNaN(y) && c.bridge[k] && c.valid[k] && !float.IsNaN(prev))
                {
                    if (gapStart < 0) gapStart = k;
                }
                else if (gapStart >= 0)
                {
                    if (c.valid[k] && !float.IsNaN(y) && Mathf.Abs(y - prev) <= 3f)
                        for (int j = gapStart; j < k; j++)
                            c.raw[j] = Mathf.Lerp(prev, y, (j - gapStart + 1f) / (k - gapStart + 1f));
                    gapStart = -1;
                }
                if (float.IsNaN(y)) { if (c.valid[k]) statMisses++; y = prev; }
                c.raw[k] = y; if (!float.IsNaN(y)) prev = y;
            }
            // a road that starts under or beside a deck first lands on it, then "drops" off its edge: no road does
            // that within 2 m, so walk back from below the edge
            for (int k = 1; k < c.n; k++)
            {
                if (!c.valid[k] || !c.valid[k - 1] || !(c.raw[k - 1] - c.raw[k] > 2f)) continue;
                for (int j = k - 1; j >= 0 && c.valid[j]; j--)
                {
                    if (c.raw[j] - c.raw[j + 1] <= 1.5f) break;
                    var p = c.P[j];
                    var hits = Physics.RaycastAll(new Vector3(p.x, c.raw[j + 1] + 1.5f, p.z), Vector3.down, 60).Where(h => !Mine(h.collider) && h.normal.y > .3f).OrderBy(h => h.distance).ToList();
                    var road = hits.FirstOrDefault(h => IsRoadish(h.collider.name));
                    c.raw[j] = road.collider ? road.point.y : hits.Count > 0 ? hits[0].point.y : c.raw[j + 1];
                }
            }
            int first = Array.FindIndex(c.raw, v => !float.IsNaN(v));
            if (first < 0) { for (int k = 0; k < c.n; k++) { c.raw[k] = 0; c.valid[k] = false; } first = 0; }
            for (int k = 0; k < first; k++) c.raw[k] = c.raw[first];
            // 20 m moving average, then clamp the grade, but never sink under the real road (it would poke through)
            var y2 = new float[c.n];
            for (int k = 0; k < c.n; k++)
            {
                int h = Mathf.Min(5, Mathf.Min(k, c.n - 1 - k)); float a = 0;
                for (int j = 1; j <= h; j++)
                    if (!c.valid[k - j] || !c.valid[k + j]) { h = j - 1; break; }
                for (int j = -h; j <= h; j++) a += c.raw[k + j];
                y2[k] = a / (2 * h + 1);
            }
            float g = MaxGrade * c.step;
            for (int k = 0; k < c.n; k++) y2[k] = Mathf.Max(y2[k], c.raw[k]);
            for (int k = 1; k < c.n; k++) if (c.valid[k-1] && c.valid[k]) y2[k] = Mathf.Max(y2[k], y2[k-1] - g);
            for (int k = c.n - 2; k >= 0; k--) if (c.valid[k+1] && c.valid[k]) y2[k] = Mathf.Max(y2[k], y2[k+1] - g);
            for (int k = 0; k < c.n; k++) c.P[k].y = y2[k];
            for (int k = 0; k < c.n - 1; k++) c.segOk[k] = c.valid[k] && c.valid[k + 1];
            // a bridge segment is any segment touching a bridge sample
        }

        static bool Inside(Vector3 p)
        {
            if (!hasTerrain) return true;
            int near = 0;
            foreach (var b in foot)
            {
                if (p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z) return true;
                if (p.x > b.min.x - 20 && p.x < b.max.x + 20 && p.z > b.min.z - 20 && p.z < b.max.z + 20) near++;
            }
            return near > 1;          // the seam between two tiles, where both insets would leave the road bare
        }

        // built city footprint: the downtown model and each built tile (their ground/road/building renderers, not the far terrain), inset 20 m
        static void FindFootprint()
        {
            foot.Clear(); hasTerrain = false;
            foreach (var go in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (go.name == RootName) continue;
                var rs = go.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.name != "Far terrain" && r.name != "River" && !r.name.StartsWith("Trees")).ToArray();
                if (!rs.Any(r => r.name == "Roads" || r.name == "Ground base")) continue;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                b.Expand(new Vector3(-40, 0, -40));      // inset 20 m each side
                foot.Add(b); hasTerrain = true;
                Debug.Log($"I-380 footprint {go.name}: x {b.min.x:F0}..{b.max.x:F0} z {b.min.z:F0}..{b.max.z:F0}");
            }
        }

        // ---------------------------------------------------------------- where the opposite carriageway is close
        static void MarkBarriers(List<Chain> chains)
        {
            const float cell = 18f;
            var grid = new Dictionary<(int, int), List<(Chain, int)>>();
            foreach (var c in chains.Where(c => c.mainline))
                for (int k = 0; k < c.n; k++)
                {
                    var key = ((int)Mathf.Floor(c.P[k].x / cell), (int)Mathf.Floor(c.P[k].z / cell));
                    if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<(Chain, int)>();
                    l.Add((c, k));
                }
            foreach (var c in chains.Where(c => c.mainline))
            {
                for (int k = 0; k < c.n; k++)
                {
                    var le = c.P[k] - c.R[k] * (c.W[k] / 2 + ShL);
                    int cx = (int)Mathf.Floor(le.x / cell), cz = (int)Mathf.Floor(le.z / cell);
                    bool near = false;
                    for (int dx = -1; dx <= 1 && !near; dx++)
                        for (int dz = -1; dz <= 1 && !near; dz++)
                            if (grid.TryGetValue((cx + dx, cz + dz), out var l))
                                foreach (var (oc, ok) in l)
                                {
                                    if (Vector3.Dot(oc.F[ok], c.F[k]) > -.5f) continue;        // only traffic the other way
                                    var q = oc.P[ok];
                                    if (Mathf.Abs(q.y - c.P[k].y) < 4f && new Vector2(q.x - le.x, q.z - le.z).magnitude < cell) { near = true; break; }
                                }
                    c.barL[k] = near;
                }
                // close small gaps, drop tiny runs
                for (int k = 0; k < c.n; k++)
                {
                    if (c.barL[k]) continue;
                    int j = k; while (j < c.n && !c.barL[j]) j++;
                    if (k > 0 && j < c.n && j - k <= 10) for (int m = k; m < j; m++) c.barL[m] = true;
                    k = j;
                }
                for (int k = 0; k < c.n; k++)
                {
                    if (!c.barL[k]) continue;
                    int j = k; while (j < c.n && c.barL[j]) j++;
                    if (j - k < 6) for (int m = k; m < j; m++) c.barL[m] = false;
                    k = j;
                }
            }
        }


        // no barrier or guardrail where another carriageway (a ramp merging or diverging) runs across the edge line
        static void Suppress(List<Chain> chains)
        {
            foreach (var c in chains)
            {
                for (int k = 0; k < c.n; k++)
                {
                    c.supL[k] = InTheWay(c, c.P[k] - c.R[k] * (c.W[k] / 2 + ShL - .3f));
                    c.supR[k] = InTheWay(c, c.P[k] + c.R[k] * (c.W[k] / 2 + ShR - .3f));
                }
                if (c.mainline) foreach (var arr in new[] { c.supL, c.supR })      // a ramp keeps its barrier to the last sample
                {
                    var src = (bool[])arr.Clone();
                    for (int k = 0; k < c.n; k++)
                        if (src[k]) for (int j = Mathf.Max(0, k - 1); j <= Mathf.Min(c.n - 1, k + 1); j++) arr[j] = true;
                }
            }
        }

        // ---------------------------------------------------------------- geometry helpers
        static S Eval(Chain c, float s)
        {
            float u = Mathf.Clamp(s / c.step, 0, c.n - 1f);
            int k = Mathf.Min((int)u, c.n - 2); float t = u - k;
            return new S
            {
                p = Vector3.Lerp(c.P[k], c.P[k + 1], t),
                r = Vector3.Lerp(c.R[k], c.R[k + 1], t).normalized,
                f = Vector3.Lerp(c.F[k], c.F[k + 1], t).normalized,
                w = Mathf.Lerp(c.W[k], c.W[k + 1], t), s = s,
                lanes = c.lanes[t < .5f ? k : k + 1]
            };
        }

        static MB B(Chain c, float s, M m)
        {
            var key = (c.index, Mathf.Max(0, (int)(s / ChunkLen)), (int)m);
            if (!builders.TryGetValue(key, out var b)) builders[key] = b = new MB();
            return b;
        }

        static List<float> SVals(Chain c, float sa, float sb)
        {
            var l = new List<float> { sa };
            for (int k = Mathf.CeilToInt(sa / c.step + 1e-3f); k * c.step < sb - .01f; k++)
                if (k * c.step > sa + .01f) l.Add(k * c.step);
            l.Add(sb);
            return l;
        }

        // runs of consecutive OK segments -> (start s, end s)
        static List<(float, float)> Runs(Chain c, Func<int, bool> ok)
        {
            var l = new List<(float, float)>();
            for (int k = 0; k < c.n - 1; k++)
            {
                if (!(c.segOk[k] && ok(k))) continue;
                int j = k; while (j < c.n - 1 && c.segOk[j] && ok(j)) j++;
                l.Add((k * c.step, j * c.step));
                k = j;
            }
            return l;
        }

        static bool SegBridge(Chain c, int k) => c.bridge[k] || c.bridge[Mathf.Min(k + 1, c.n - 1)];

        static void Q(MB b, Vector3 a, Vector3 b2, Vector3 c2, Vector3 d, Vector3 outward, Vector2[] uv = null)
        {
            var n = Vector3.Cross(b2 - a, c2 - a);
            if (n.sqrMagnitude < 1e-10f) n = Vector3.Cross(c2 - a, d - a);
            if (Vector3.Dot(n, outward) < 0) { var t = b2; b2 = d; d = t; if (uv != null) { var u = uv[1]; uv = new[] { uv[0], uv[3], uv[2], u }; } }
            n = Vector3.Cross(b2 - a, c2 - a).normalized;
            if (n.sqrMagnitude < .5f) n = outward.normalized;
            int i = b.v.Count;
            b.v.Add(a); b.v.Add(b2); b.v.Add(c2); b.v.Add(d);
            for (int j = 0; j < 4; j++) b.n.Add(n);
            if (uv == null) uv = new[] { Vector2.zero, new Vector2((b2 - a).magnitude / 3, 0), new Vector2((c2 - a).magnitude / 3, (d - a).magnitude / 3), new Vector2(0, (d - a).magnitude / 3) };
            b.uv.AddRange(uv);
            b.t.Add(i); b.t.Add(i + 1); b.t.Add(i + 2); b.t.Add(i); b.t.Add(i + 2); b.t.Add(i + 3);
        }

        static void Tri(MB b, Vector3 a, Vector3 b2, Vector3 c2, Vector3 outward)
        {
            var n = Vector3.Cross(b2 - a, c2 - a);
            if (Vector3.Dot(n, outward) < 0) { var t = b2; b2 = c2; c2 = t; n = -n; }
            n.Normalize();
            int i = b.v.Count;
            b.v.Add(a); b.v.Add(b2); b.v.Add(c2);
            b.n.Add(n); b.n.Add(n); b.n.Add(n);
            b.uv.Add(Vector2.zero); b.uv.Add(Vector2.right); b.uv.Add(Vector2.up);
            b.t.Add(i); b.t.Add(i + 1); b.t.Add(i + 2);
        }

        // flat strip between two lateral offsets, facing up
        static void Strip(Chain c, float sa, float sb, Func<S, float> la, Func<S, float> lb, float yOff, M m)
        {
            if (sb - sa < .05f) return;
            var sv = SVals(c, sa, sb);
            Vector3 aL = default, aR = default; float aS = 0; bool first = true;
            foreach (float s in sv)
            {
                var e = Eval(c, s);
                float l0 = la(e), l1 = lb(e);
                var pl = e.p + e.r * l0 + Vector3.up * yOff; var pr = e.p + e.r * l1 + Vector3.up * yOff;
                if (!c.mainline) { pl = Snap(c, pl, yOff); pr = Snap(c, pr, yOff); }
                if (!first)
                {
                    var uv = new[] { new Vector2(aL.x / 8, aL.z / 8), new Vector2(aR.x / 8, aR.z / 8), new Vector2(pr.x / 8, pr.z / 8), new Vector2(pl.x / 8, pl.z / 8) };
                    Q(B(c, aS, m), aL, aR, pr, pl, Vector3.up, uv);
                }
                aL = pl; aR = pr; aS = s; first = false;
            }
        }

        // closed convex profile (lateral, up) swept along the chain; centre/scale are functions of the section
        static void Sweep(Chain c, float sa, float sb, Vector2[] prof, Func<S, float> centre, Func<S, float> scale, float yOff, M m, bool caps = true, Func<S, float> tall = null)
        {
            if (sb - sa < .05f) return;
            var sv = SVals(c, sa, sb);
            var cen = Vector2.zero; foreach (var p in prof) cen += p; cen /= prof.Length;
            var cum = new float[prof.Length + 1];
            for (int i = 1; i <= prof.Length; i++) cum[i] = cum[i - 1] + (prof[i % prof.Length] - prof[i - 1]).magnitude;
            Vector3 Pt(S e, Vector2 q) => e.p + e.r * (centre(e) + q.x * (scale != null ? scale(e) : 1f)) + Vector3.up * (q.y * (tall != null ? tall(e) : 1f) + yOff);
            S prev = default; float ps = 0; bool first = true;
            foreach (float s in sv)
            {
                var e = Eval(c, s);
                if (!first)
                {
                    var mb = B(c, ps, m);
                    var mid = (Pt(prev, cen) + Pt(e, cen)) * .5f;
                    for (int i = 0; i < prof.Length; i++)
                    {
                        var p0 = prof[i]; var p1 = prof[(i + 1) % prof.Length];
                        var a = Pt(prev, p0); var b2 = Pt(prev, p1); var c2 = Pt(e, p1); var d = Pt(e, p0);
                        var uv = new[] { new Vector2(cum[i] / 3, ps / 3), new Vector2(cum[i + 1] / 3, ps / 3), new Vector2(cum[i + 1] / 3, s / 3), new Vector2(cum[i] / 3, s / 3) };
                        Q(mb, a, b2, c2, d, (a + b2 + c2 + d) * .25f - mid, uv);
                    }
                }
                prev = e; ps = s; first = false;
            }
            if (!caps) return;
            foreach (bool end in new[] { false, true })
            {
                var e = Eval(c, end ? sb : sa);
                var mb = B(c, end ? Mathf.Max(0, sb - .1f) : sa, m);
                var ctr = Pt(e, cen); var outw = end ? e.f : -e.f;
                for (int i = 1; i + 1 < prof.Length; i++) Tri(mb, Pt(e, prof[0]), Pt(e, prof[i]), Pt(e, prof[i + 1]), outw);
            }
        }

        static void Box(MB b, Vector3 ctr, Vector3 ex, Vector3 ey, Vector3 ez, Vector3 half)
        {
            Vector3 X = ex * half.x, Y = ey * half.y, Z = ez * half.z;
            Vector3[] v = new Vector3[8];
            for (int i = 0; i < 8; i++) v[i] = ctr + ((i & 1) == 0 ? -X : X) + ((i & 2) == 0 ? -Y : Y) + ((i & 4) == 0 ? -Z : Z);
            // faces: +X, -X, +Y, -Y, +Z, -Z
            Q(b, v[1], v[3], v[7], v[5], ex); Q(b, v[0], v[2], v[6], v[4], -ex);
            Q(b, v[2], v[3], v[7], v[6], ey); Q(b, v[0], v[1], v[5], v[4], -ey);
            Q(b, v[4], v[5], v[7], v[6], ez); Q(b, v[0], v[1], v[3], v[2], -ez);
        }

        static void Beam(MB b, Vector3 a, Vector3 z, float thick)
        {
            var ax = z - a; float len = ax.magnitude; if (len < .01f) return;
            ax /= len;
            var ex = Vector3.Cross(ax, Vector3.up); if (ex.sqrMagnitude < .01f) ex = Vector3.right; ex.Normalize();
            var ey = Vector3.Cross(ex, ax).normalized;
            Box(b, (a + z) * .5f, ex, ey, ax, new Vector3(thick / 2, thick / 2, len / 2));
        }

        static void Cylinder(MB b, Vector3 bottom, float height, float radius, int seg = 10)
        {
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.PI * 2 / seg, a1 = (i + 1) * Mathf.PI * 2 / seg;
                var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)); var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                Vector3 p0 = bottom + d0 * radius, p1 = bottom + d1 * radius, h = Vector3.up * height;
                Q(b, p0, p1, p1 + h, p0 + h, d0 + d1);
                Tri(b, bottom + h, p0 + h, p1 + h, Vector3.up);
                Tri(b, bottom, p0, p1, Vector3.down);
            }
        }

        // ---------------------------------------------------------------- dressing one chain
        static readonly Vector2[] NJ = {
            new Vector2(-.30f,0), new Vector2(.30f,0), new Vector2(.30f,.08f), new Vector2(.255f,.33f), new Vector2(.075f,.81f),
            new Vector2(-.075f,.81f), new Vector2(-.255f,.33f), new Vector2(-.30f,.08f) };
        static readonly Vector2[] Rail = { new Vector2(-.05f,.55f), new Vector2(.05f,.55f), new Vector2(.05f,.85f), new Vector2(-.05f,.85f) };

        static void Dress(Chain c)
        {
            float Up = c.mainline ? .12f : .10f;      // ramps sit 2 cm lower so the mainline wins where they overlap
            // surface: the same asphalt everywhere (planar UVs, so overlaps match); bridges add a concrete slab just under it
            foreach (var (a, b) in Runs(c, k => true))
            {
                // a ramp in narrow strips, so that it can lie under what it overlaps at every point (Snap)
                int across = c.mainline ? 1 : 8;
                for (int i = 0; i < across; i++)
                {
                    float t0 = i / (float)across, t1 = (i + 1) / (float)across;
                    Strip(c, a, b, e => Mathf.Lerp(-(e.w / 2 + ShL), e.w / 2 + ShR, t0), e => Mathf.Lerp(-(e.w / 2 + ShL), e.w / 2 + ShR, t1), Up, M.Asphalt);
                }
            }
            foreach (var (a, b) in Runs(c, k => SegBridge(c, k))) Slab(c, a, b, Up - .05f);

            // markings
            foreach (var (a, b) in Runs(c, k => true))
            {
                float my = Up + MarkUp;
                for (float d = Mathf.Ceil(a / 12f) * 12f - 12f; d < b; d += 12f)
                {
                    float da = Mathf.Max(a, d), db = Mathf.Min(b, d + 3f);
                    if (db - da < .5f) continue;
                    var e0 = Eval(c, (da + db) / 2);
                    for (int ln = 1; ln < e0.lanes; ln++)
                    {
                        if (Over(c, e0.p + e0.r * (-e0.w / 2 + ln * e0.w / e0.lanes), 0, true, Wins)) continue;
                        int li = ln;
                        Strip(c, da, db, e => -e.w / 2 + li * e.w / Mathf.Max(1, e0.lanes) - .075f, e => -e.w / 2 + li * e.w / Mathf.Max(1, e0.lanes) + .075f, my, M.White);
                    }
                }
            }

            EdgeLines(c, Up + MarkUp);
            if (!c.mainline) { Gore(c, Up); Skirts(c, Up); }

            // left side: centre barrier where the other carriageway is near; parapet on bridges
            foreach (var (a, b) in Runs(c, k => (c.barL[k] || SegBridge(c, k)) && !c.supL[k] && !c.supL[k + 1]))
            {
                var (a2, b2) = Reach(c, a, b, c.fallL);
                Sweep(c, a2, b2, NJ, e => -(e.w / 2 + ShL) + .3f, null, Up, M.Concrete, true, Sloped(c, a, b, c.supL, c.fallL));
                statBarrierM += Mathf.RoundToInt(b - a);
            }
            // right side: parapet on bridges, steel guardrail elsewhere
            foreach (var (a, b) in Runs(c, k => SegBridge(c, k) && !c.supR[k] && !c.supR[k + 1]))
            {
                var (a2, b2) = Reach(c, a, b, c.fallR);
                Sweep(c, a2, b2, NJ, e => e.w / 2 + ShR - .3f, null, Up, M.Concrete, true, Sloped(c, a, b, c.supR, c.fallR));
                statBarrierM += Mathf.RoundToInt(b - a);
            }
            foreach (var (a, b) in Runs(c, k => !SegBridge(c, k) && !c.supR[k] && !c.supR[k + 1]))
                Guardrail(c, a, b, 1, c.supR, c.fallR, Up);
            // left side off the bridges: a rail only where the ground falls away and no barrier stands already
            foreach (var (a, b) in Runs(c, k => !SegBridge(c, k) && !c.barL[k] && !c.supL[k] && !c.supL[k + 1] && AnyNear(c.fallL, k)))
                Guardrail(c, a, b, -1, c.supL, c.fallL, Up);

            if (c.mainline) { Lights(c); Gantries(c); }
        }

        static bool AnyNear(bool[] flags, int k)
        {
            for (int j = Mathf.Max(0, k - 1); j <= Mathf.Min(flags.Length - 1, k + 2); j++) if (flags[j]) return true;
            return false;
        }

        // half a metre further at an end that stops beside a drop
        static (float, float) Reach(Chain c, float a, float b, bool[] fall) =>
            (fall[Mathf.Clamp(Mathf.RoundToInt(a / c.step), 0, c.n - 1)] ? Mathf.Max(0, a - .5f) : a,
             fall[Mathf.Clamp(Mathf.RoundToInt(b / c.step), 0, c.n - 1)] ? Mathf.Min(c.length, b + .5f) : b);

        static void Guardrail(Chain c, float a, float b, int side, bool[] sup, bool[] fall, float up)
        {
            float off = side > 0 ? ShR : ShL;
            var (a2, b2) = Reach(c, a, b, fall);
            // Use the same alignment as Suppress and the adjoining concrete parapet.
            Sweep(c, a2, b2, Rail, e => side * (e.w / 2 + off - .30f), null, up, M.Steel, true, Sloped(c, a, b, sup, fall));
            statGuardM += Mathf.RoundToInt(b - a);
            for (float s = Mathf.Ceil(a / 2f) * 2f; s <= b; s += 2f)
            {
                var e = Eval(c, s);
                var ctr = e.p + e.r * (side * (e.w / 2 + off - .20f)) + Vector3.up * (up + .04f);
                Box(B(c, s, M.Steel), ctr, e.r, Vector3.up, e.f, new Vector3(.06f, .5f, .06f));
            }
        }

        // ---------------------------------------------------------------- highway lights
        static void Lights(Chain c)
        {
            float first = c.north ? 30f : 60f;
            for (float s = Mathf.Repeat(first + Origin(c), 60f); s < c.length - 10; s += 60f)
            {
                int k = Mathf.Clamp(Mathf.RoundToInt(s / c.step), 0, c.n - 1);
                if (!c.valid[k]) continue;
                var e = Eval(c, s);
                bool centre = c.barL[k];
                float lat = centre ? -(e.w / 2 + ShL) + .3f : e.w / 2 + ShR + .9f;
                float dir = centre ? 1 : -1;
                if (!ClearColumn(c, e.p + e.r * lat, centre ? -.2f : -2.5f, 12.2f, .4f)) continue;
                var b = B(c, s, M.Steel); var lamp = B(c, s, M.Lamp);
                float sink = centre ? .2f : 2.5f;
                var bottom = e.p + e.r * lat + Vector3.up * (Up - sink);
                Cylinder(b, bottom, 12.2f - .2f + sink, .11f, 8);
                var armA = bottom + Vector3.up * 11.6f;
                var armB = armA + e.r * (dir * 4.2f) + Vector3.up * .5f;
                Beam(b, armA, armB, .12f);
                Box(lamp, armB + e.r * (dir * -.5f) + Vector3.down * .12f, e.r, Vector3.up, e.f, new Vector3(.55f, .12f, .22f));
                statLights++;
            }
        }

        // ---------------------------------------------------------------- overhead sign gantries
        static void Gantries(Chain c)
        {
            string l1 = c.north ? "380 NORTH" : "380 SOUTH", l2 = c.north ? "WATERLOO" : "IOWA CITY";
            if (c.road == "US30") (l1, l2) = East(c) ? ("US 30 EAST", "US 151 NORTH") : ("US 30 WEST", "US 151 SOUTH");
            float phase = Mathf.Repeat(350f + Origin(c), 700f);
            for (float s = phase < 60 ? phase + 700f : phase; s < c.length - 120; s += 700f)
            {
                float sp = FreeSpot(c, s); if (sp < 0) continue;
                Gantry(c, sp, l1, l2, "sign");
            }
            // DOWNTOWN / NEXT RIGHT before the river bridge (the elevated crossing near the first-street ramps)
            var river = new Vector3(-118, 0, 338);
            int bk = -1; float bd = 60;
            for (int k = 0; k < c.n; k++)
            {
                float d = new Vector2(c.P[k].x - river.x, c.P[k].z - river.z).magnitude;
                if (d < bd) { bd = d; bk = k; }
            }
            if (bk >= 0)
            {
                float sp = FreeSpot(c, Mathf.Max(60f, bk * c.step - 520f));
                if (sp >= 0) Gantry(c, sp, "DOWNTOWN", "NEXT RIGHT", "downtown");
            }
        }

        static float FreeSpot(Chain c, float s)
        {
            for (float d = 0; d <= 150; d += 10)
                foreach (float sg in new[] { s + d, s - d })
                {
                    int k = Mathf.Clamp(Mathf.RoundToInt(sg / c.step), 2, c.n - 3);
                    bool ok = true;
                    for (int j = k - 2; j <= k + 2; j++) if (!c.valid[j] || c.bridge[j]) ok = false;
                    var p = Eval(c, sg).p;
                    foreach (var side in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back }) ok &= Inside(p + side * 25f);
                    if (ok && sg > 30 && sg < c.length - 30 && PostsClear(c, sg)) return sg;
                }
            return -1;
        }

        static void Gantry(Chain c, float s, string line1, string line2, string kind)
        {
            var e = Eval(c, s);
            float left = -(e.w / 2 + ShL) - .45f, right = e.w / 2 + ShR + .6f;
            float baseY = -.8f, yLow = 8.6f, yHigh = 9.6f;
            var st = B(c, s, M.Steel);
            Vector3 At(float lat, float y, float along = 0) => e.p + e.r * lat + Vector3.up * y + e.f * along;
            foreach (float lat in new[] { left, right })
                Box(st, At(lat, (baseY + yHigh) / 2), e.r, Vector3.up, e.f, new Vector3(.3f, (yHigh - baseY) / 2, .3f));
            Beam(st, At(left, yLow), At(right, yLow), .26f);
            Beam(st, At(left, yHigh), At(right, yHigh), .26f);
            int bays = Mathf.Max(2, Mathf.RoundToInt((right - left) / 2.2f));
            for (int i = 0; i <= bays; i++)
            {
                float l0 = Mathf.Lerp(left, right, i / (float)bays), l1 = Mathf.Lerp(left, right, (i + 1) / (float)bays);
                Beam(st, At(l0, yLow), At(l0, yHigh), .16f);
                if (i < bays) Beam(st, i % 2 == 0 ? At(l0, yLow) : At(l0, yHigh), i % 2 == 0 ? At(l1, yHigh) : At(l1, yLow), .14f);
            }
            // green panel, 3 m tall, hung under the truss and facing oncoming traffic
            float pw = Mathf.Min(10f, right - left - 2f), ph = 3f, pTop = yLow - .2f;
            float pLat = (left + right) / 2;
            var pc = At(pLat, pTop - ph / 2, -.35f);
            Box(B(c, s, M.SignGreen), pc, e.r, Vector3.up, e.f, new Vector3(pw / 2, ph / 2, .06f));
            var wh = B(c, s, M.SignWhite);
            Vector3 front = pc - e.f * .08f;
            float bw = .12f;
            Box(wh, front + Vector3.up * (ph / 2 - .18f), e.r, Vector3.up, e.f, new Vector3(pw / 2 - .12f, bw / 2, .02f));
            Box(wh, front - Vector3.up * (ph / 2 - .18f), e.r, Vector3.up, e.f, new Vector3(pw / 2 - .12f, bw / 2, .02f));
            Box(wh, front - e.r * (pw / 2 - .18f), e.r, Vector3.up, e.f, new Vector3(bw / 2, ph / 2 - .12f, .02f));
            Box(wh, front + e.r * (pw / 2 - .18f), e.r, Vector3.up, e.f, new Vector3(bw / 2, ph / 2 - .12f, .02f));
            Beam(st, At(pLat - pw / 3, yLow, -.2f), At(pLat - pw / 3, pTop, -.3f), .12f);
            Beam(st, At(pLat + pw / 3, yLow, -.2f), At(pLat + pw / 3, pTop, -.3f), .12f);

            var g = new GameObject($"gantry {c.name} s{s:F0} {kind}").transform;
            g.SetParent(markers, false); g.position = e.p; g.rotation = Quaternion.LookRotation(e.f);
            var textPos = pc - e.f * .13f;
            Text(g, line1, textPos + Vector3.up * .55f, e.f, 1.15f);
            Text(g, line2, textPos - Vector3.up * .8f, e.f, .9f);
            statGantries++;
        }

        static Font font;
        static void Text(Transform parent, string text, Vector3 pos, Vector3 f, float capHeight, Color? colour = null)
        {
            if (!font) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var go = new GameObject($"{RootName} text {text}");
            go.transform.SetParent(parent, true);
            go.transform.position = pos; go.transform.rotation = Quaternion.LookRotation(f);
            var tm = go.AddComponent<TextMesh>();
            tm.font = font; tm.text = text; tm.fontSize = 64; tm.fontStyle = FontStyle.Bold;
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = colour ?? Color.white;
            tm.characterSize = capHeight / TextCapPerChar;
            go.GetComponent<MeshRenderer>().sharedMaterial = TextMaterial();
            go.AddComponent<WorldText>();
        }
        // Its own material: the font's draws over everything, so a sign read mirrored through its own back
        static Material TextMaterial()
        {
            const string path = OutDir + "/WorldText.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m) return m;
            m = new Material(Shader.Find("CedarRally/WorldText"));
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
        const float TextCapPerChar = 4.6f;      // cap height = characterSize * 64 * .1 * .72 (calibrated in the render check)

        // ---------------------------------------------------------------- output
        static void Flush()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Generated")) AssetDatabase.CreateFolder("Assets", "Generated");
            if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder("Assets/Generated", "I380");
            string storePath = OutDir + "/Meshes.asset";
            AssetDatabase.DeleteAsset(storePath);
            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.CreateAsset(store, storePath);
            var holders = new Dictionary<(int, int), Transform>();
            foreach (var kv in builders.OrderBy(k => k.Key))
            {
                var (ci, chunk, mi) = kv.Key; var b = kv.Value;
                if (b.t.Count == 0) continue;
                if (!holders.TryGetValue((ci, chunk), out var h))
                {
                    h = new GameObject(ci < 0 ? $"{RootName} under {-1 - ci}" : $"{RootName} chunk {ci}-{chunk}").transform; h.SetParent(root, false);
                    holders[(ci, chunk)] = h;
                }
                var mesh = new Mesh { name = $"I380 {ci}-{chunk} {(M)mi}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(b.v); mesh.SetNormals(b.n); mesh.SetUVs(0, b.uv); mesh.SetTriangles(b.t, 0);
                mesh.RecalculateBounds();
                AssetDatabase.AddObjectToAsset(mesh, store);
                var go = new GameObject($"{RootName} {(M)mi}");
                go.transform.SetParent(h, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mats[mi];
                if (Collides[mi]) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            foreach (var mesh in cutMeshes) AssetDatabase.AddObjectToAsset(mesh, store);
            EditorUtility.SetDirty(store);
        }

        // ---------------------------------------------------------------- materials
        static void MakeMaterials()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Generated")) AssetDatabase.CreateFolder("Assets", "Generated");
            if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder("Assets/Generated", "I380");
            var asphalt = Noise("asphalt", .5f, .10f, 7);
            var concrete = Noise("concrete", .78f, .05f, 11);
            mats = new Material[(int)M.Count];
            mats[(int)M.Asphalt] = Mat("Asphalt", new Color(.62f, .62f, .64f), asphalt, 0f, .12f);
            mats[(int)M.Deck] = Mat("BridgeDeck", new Color(.74f, .74f, .72f), concrete, 0f, .1f);
            mats[(int)M.Concrete] = Mat("I380Concrete", new Color(.85f, .85f, .84f), concrete, 0f, .1f);
            mats[(int)M.White] = Mat("MarkWhite", new Color(.92f, .92f, .9f), null, 0f, .2f);
            mats[(int)M.Yellow] = Mat("MarkYellow", new Color(.95f, .75f, .1f), null, 0f, .2f);
            mats[(int)M.Steel] = Mat("I380Steel", new Color(.55f, .57f, .6f), null, .6f, .5f);
            mats[(int)M.SignGreen] = Mat("SignGreen", new Color(0f, .42f, .247f), null, 0f, .35f);       // #006B3F
            mats[(int)M.SignWhite] = Mat("SignWhite", new Color(.95f, .95f, .95f), null, 0f, .35f);
            mats[(int)M.Lamp] = Mat("HighwayLamp", new Color(.8f, .8f, .75f), null, 0f, .4f);
            UnderMaterials();
        }

        static Material Mat(string name, Color col, Texture2D tex, float metal, float smooth)
        {
            string path = $"{OutDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("Standard");
            m.color = col; m.mainTexture = tex;
            m.SetFloat("_Metallic", metal); m.SetFloat("_Glossiness", smooth);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Texture2D Noise(string name, float mean, float amp, int seed)
        {
            string path = $"{OutDir}/{name}_noise.png";
            const int N = 128;
            var rnd = new System.Random(seed);
            var coarse = new float[16 * 16];
            for (int i = 0; i < coarse.Length; i++) coarse[i] = (float)rnd.NextDouble();
            var t = new Texture2D(N, N, TextureFormat.RGB24, false);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float fx = x / (float)N * 16, fy = y / (float)N * 16;
                    int x0 = (int)fx, y0 = (int)fy; float tx = fx - x0, ty = fy - y0;
                    tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
                    float v00 = coarse[(y0 % 16) * 16 + x0 % 16], v10 = coarse[(y0 % 16) * 16 + (x0 + 1) % 16];
                    float v01 = coarse[((y0 + 1) % 16) * 16 + x0 % 16], v11 = coarse[((y0 + 1) % 16) * 16 + (x0 + 1) % 16];
                    float low = Mathf.Lerp(Mathf.Lerp(v00, v10, tx), Mathf.Lerp(v01, v11, tx), ty);
                    float px = (float)rnd.NextDouble();
                    float v = mean + (low - .5f) * amp * 1.2f + (px - .5f) * amp * 1.6f;
                    t.SetPixel(x, y, new Color(v, v, v));
                }
            File.WriteAllBytes(path, t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
