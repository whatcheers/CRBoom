using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower.EditorTools
{
    // Where the I-380 ramps meet the interstate and the streets: matched heights, edge lines that open for the ramp,
    // striped gores with crash barrels, sloped barrier ends, and the old road paint under the new surface cut away.
    // A ramp's centre line comes in at the middle of the interstate, so everything painted on it has to be clipped there.
    public static partial class I380Builder
    {
        const float GoreWidth = 3.8f;              // m between the edge lines; the two shoulders still cover this
        const float StreetTrim = 9f;               // m of the ramp's end left to the street it meets
        const float EndSlope = 4f;                 // m over which a barrier's end comes down

        static bool Wins(Chain a, Chain b) => a.mainline != b.mainline ? a.mainline : a.index < b.index;

        // nearest sample of each other carriageway at this spot -> its chain, sample and the lateral position on it
        static IEnumerable<(Chain c, int k, float lat)> Others(Chain self, Vector3 pt, float dyMax, bool all = false)
        {
            var (cx, cz) = Square(pt);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (near.TryGetValue((cx + dx, cz + dz), out var l))
                        foreach (var (oc, ok) in l)
                        {
                            if (oc == self || !(all || oc.valid[ok])) continue;
                            var d = pt - oc.P[ok];
                            if (Mathf.Abs(d.y) > dyMax) continue;
                            d.y = 0;
                            if (Mathf.Abs(Vector3.Dot(d, oc.F[ok])) > oc.step * .75f) continue;
                            yield return (oc, ok, Vector3.Dot(d, oc.R[ok]));
                        }
        }

        // is the point on another carriageway? who(other, self) picks which ones count; null = all
        static bool Over(Chain self, Vector3 pt, float grow, bool lanesOnly, Func<Chain, Chain, bool> who, bool all = false)
        {
            foreach (var (oc, ok, lat) in Others(self, pt, 2.5f, all))
            {
                if (who != null && !who(oc, self)) continue;
                float l = oc.W[ok] / 2 + (lanesOnly ? 0 : ShL) + grow, r = oc.W[ok] / 2 + (lanesOnly ? 0 : ShR) + grow;
                if (lat > -l && lat < r) return true;
            }
            return false;
        }

        // a barrier here would stand on another carriageway, or double that one's own barrier
        static bool InTheWay(Chain self, Vector3 pt)
        {
            foreach (var (oc, ok, lat) in Others(self, pt, 3f))
            {
                var d = pt - oc.P[ok]; d.y = 0;
                float along = Vector3.Dot(d, oc.F[ok]);
                if (along < 0 && (ok == 0 || !oc.valid[ok - 1])) continue;
                if (along > 0 && (ok == oc.n - 1 || !oc.valid[ok + 1])) continue;
                float l = oc.W[ok] / 2 + ShL, r = oc.W[ok] / 2 + ShR;
                // The loser keeps its barrier further in, so the two overlap past the winner's sloped end; on the right
                // there is a 3 m shoulder to do it in, on the left only 1.2 m
                bool loser = Wins(oc, self);
                if (lat > -l + (loser ? 1.1f : .65f) && lat < r - (loser ? 2.2f : .65f)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- joining ramps to what they meet
        static void Junctions(List<Chain> chains)
        {
            near = new Dictionary<(int, int), List<(Chain, int)>>();
            foreach (var c in chains)
                for (int k = 0; k < c.n; k++)
                {
                    var key = Square(c.P[k]);
                    if (!near.TryGetValue(key, out var l)) near[key] = l = new List<(Chain, int)>();
                    l.Add((c, k));
                }
            foreach (var c in chains) { c.gap = Enumerable.Repeat(float.NaN, c.n).ToArray(); c.merge = new bool[c.n]; c.tied = new bool[c.n]; c.street = new bool[c.n]; }
            foreach (var c in chains.Where(c => !c.mainline))      // in index order, so a branch meets a finished ramp
                foreach (bool end in new[] { false, true })
                {
                    int at = end ? c.n - 1 : 0, dir = end ? -1 : 1;
                    if (!c.valid[at])
                    {
                        int edge = end ? Array.FindLastIndex(c.valid, v => v) : Array.FindIndex(c.valid, v => v);
                        if (edge >= 0 && Host(c, edge, out var h0, out _) && Vector3.Dot(h0.c.F[h0.k], c.F[edge]) > .5f
                            && Mathf.Abs(h0.lat) - h0.c.W[h0.k] / 2 - c.W[edge] / 2 <= ShL + ShR)
                            Join(c, edge, dir, h0.c);
                    }
                    else if (Host(c, at, out var h0, out _) && Mathf.Abs(h0.lat) < 4f) Join(c, at, dir, h0.c);
                    else StreetEnd(c, at, dir);
                    if (end) FillDips(c);
                }
            foreach (var c in chains) for (int k = 0; k < c.n - 1; k++) c.segOk[k] = c.valid[k] && c.valid[k + 1];
        }

        static bool Host(Chain c, int k, out (Chain c, int k, float lat) host, out float y, Chain only = null)
        {
            host = default; y = 0; float best = float.MaxValue;
            foreach (var o in Others(c, c.P[k], 4f))
            {
                if (only != null ? o.c != only : !Wins(o.c, c)) continue;
                float score = Mathf.Abs(o.lat) + Mathf.Abs(Vector3.Dot(c.P[k] - o.c.P[o.k], o.c.F[o.k])) * .1f;
                if (score < best) { best = score; host = o; y = HeightAt(o.c, o.k, c.P[k]); }
            }
            return best < float.MaxValue;
        }

        // the height of a chain's centre line beside pt, between its samples
        static float HeightAt(Chain c, int k, Vector3 pt)
        {
            float along = Vector3.Dot(pt - c.P[k], c.F[k]);
            int j = Mathf.Clamp(k + (along >= 0 ? 1 : -1), 0, c.n - 1);
            return j == k ? c.P[k].y : Mathf.Lerp(c.P[k].y, c.P[j].y, Mathf.Abs(along) / c.step);
        }

        static void Join(Chain c, int at, int dir, Chain target)
        {
            float w = 1; bool open = true;
            for (int k = at; k >= 0 && k < c.n && w > 0; k += dir)
            {
                if (!Host(c, k, out var h, out float hy, target)) break;
                float gap = Mathf.Abs(h.lat) - h.c.W[h.k] / 2 - c.W[k] / 2;
                if (gap > ShL + ShR) w -= c.step / 30f;            // clear of each other's shoulders first, then 30 m from the interstate's height to its own
                if (open && gap < GoreWidth) { c.merge[k] = true; if (h.lat > 0) c.gap[k] = gap; } else open = false;
                // where the two pavements overlap the ramp IS the interstate's height: the old road gives way (SinkOldGround)
                if (gap <= ShL + ShR) { c.P[k].y = hy; c.tied[k] = true; continue; }
                float t = Mathf.Clamp01(w); t = t * t * (3 - 2 * t);
                if (t > 0) c.P[k].y = Mathf.Lerp(c.P[k].y, hy, t);
            }
        }

        // the last metres belong to the street; before them the surface comes down onto it
        static void StreetEnd(Chain c, int at, int dir)
        {
            int trim = Mathf.Min(Mathf.CeilToInt(StreetTrim / c.step), c.n / 4);
            for (int i = 0; i < trim; i++) c.valid[at + i * dir] = false;
            int fade = Mathf.CeilToInt(12f / c.step);
            for (int i = 0; i < fade; i++)
            {
                int k = at + (trim + i) * dir; if (k < 0 || k >= c.n) break;
                c.street[k] = true;
                c.P[k].y = Mathf.Lerp(c.raw[k] - .07f, c.P[k].y, Mathf.SmoothStep(0, 1, i / (float)fade));      // 3 cm over the street
            }
        }

        // bumps in the old road: raise (never lower) until no 2 m step is over 19 cm
        static void FillDips(Chain c)
        {
            float g = .095f * c.step;
            for (int k = 1; k < c.n; k++) if (!c.tied[k]) c.P[k].y = Mathf.Max(c.P[k].y, c.P[k - 1].y - g);
            for (int k = c.n - 2; k >= 0; k--) if (!c.tied[k]) c.P[k].y = Mathf.Max(c.P[k].y, c.P[k + 1].y - g);
        }

        // ---------------------------------------------------------------- paint
        static Vector3 MidAt(Chain c, int k, float side, float off)
        {
            var e = Eval(c, (k + .5f) * c.step);
            return e.p + e.r * (side * (e.w / 2 + off));
        }

        static void EdgeLines(Chain c, float my)
        {
            bool Hidden(int k, float side) => Over(c, MidAt(c, k, side, -.1f), 0, true, Wins);
            bool Entry(int k, float side) => Over(c, MidAt(c, k, side, -.1f), -.1f, true, (o, s) => Wins(s, o));
            // right
            foreach (var (a, b) in Runs(c, k => !Hidden(k, 1) && !Entry(k, 1)))
                Strip(c, a, b, e => e.w / 2 - .15f, e => e.w / 2, my, M.White);
            foreach (var (a, b) in Runs(c, k => !Hidden(k, 1) && Entry(k, 1)))
                Dots(c, a, b, e => e.w / 2 - .25f, e => e.w / 2, my);
            // left: white along the gore, yellow after it
            foreach (var (a, b) in Runs(c, k => !Hidden(k, -1) && !Entry(k, -1) && !(c.merge[k] || c.merge[k + 1])))
                Strip(c, a, b, e => -e.w / 2, e => -e.w / 2 + .15f, my, M.Yellow);
            foreach (var (a, b) in Runs(c, k => !Hidden(k, -1) && !Entry(k, -1) && (c.merge[k] || c.merge[k + 1])))
                Strip(c, a, b, e => -e.w / 2, e => -e.w / 2 + .2f, my, M.White);
            foreach (var (a, b) in Runs(c, k => !Hidden(k, -1) && Entry(k, -1)))
                Dots(c, a, b, e => -e.w / 2, e => -e.w / 2 + .25f, my);
            // stop line where an off-ramp reaches its street
            if (c.mainline || c.valid[c.n - 1] || !Inside(c.P[c.n - 1])) return;
            int last = Array.FindLastIndex(c.valid, v => v);
            float s = last * c.step;
            if (last > 10) Strip(c, s - 1.6f, s - 1f, e => -e.w / 2 + .15f, e => e.w / 2 - .15f, my, M.White);
        }

        static void Dots(Chain c, float a, float b, Func<S, float> la, Func<S, float> lb, float my)
        {
            for (float d = a; d < b; d += 3.6f) Strip(c, d, Mathf.Min(b, d + .9f), la, lb, my, M.White);
        }

        static void Gore(Chain c, float up)
        {
            float y = up + MarkUp + .015f;
            int step = Mathf.Max(1, Mathf.RoundToInt(4f / c.step));
            var white = M.White;
            for (int k = 1; k < c.n - 1; k++)
            {
                if (!c.merge[k] || !c.segOk[k] || !(c.gap[k] > .9f) || k % step != 0) continue;
                float point = c.gap[k + 1] > c.gap[k - 1] ? -1 : 1;           // the chevrons point to where the lines meet
                Vector3 r = c.R[k], f = c.F[k] * point, thick = f * .5f;
                var ramp = c.P[k] - r * (c.W[k] / 2 + .1f) + Vector3.up * y;
                var road = c.P[k] - r * (c.W[k] / 2 + c.gap[k] - .1f) + Vector3.up * y;
                var tip = (ramp + road) / 2 + f * Mathf.Min(1.6f, c.gap[k] * .6f);
                var mb = B(c, k * c.step, white);
                Q(mb, ramp, tip, tip + thick, ramp + thick, Vector3.up);
                Q(mb, road, tip, tip + thick, road + thick, Vector3.up);
            }
            // barrels in front of the first barrier in the gore
            foreach (var (a, b) in Runs(c, k => SegBridge(c, k) && !c.supL[k] && !c.supL[k + 1]))
                foreach (bool end in new[] { false, true })
                {
                    float s = end ? b : a, dir = end ? 1 : -1;
                    int k = Mathf.Clamp(Mathf.RoundToInt(s / c.step), 0, c.n - 1), beyond = k + (int)dir;
                    if (beyond < 0 || beyond >= c.n || !c.supL[beyond]) continue;
                    if (!Host(c, k, out var h, out _) || h.lat < 0 || h.lat - h.c.W[h.k] / 2 - c.W[k] / 2 > GoreWidth + 3f) continue;
                    for (int i = 0; i < 5; i++)
                    {
                        var e = Eval(c, s + dir * (1.2f + i * 1.15f));
                        var p = e.p - e.r * (e.w / 2 + ShL - .3f) + Vector3.up * up;
                        if (Over(c, p, .5f, true, null)) break;               // never in a lane
                        Cylinder(B(c, s, M.Barrel), p, .95f, .45f, 12);
                    }
                }
        }

        // closes the edge of the raised surface down to the ground
        static void Skirts(Chain c, float up)
        {
            foreach (var (a, b) in Runs(c, k => !SegBridge(c, k)))
                foreach (float side in new[] { -1f, 1f })
                {
                    float off = side < 0 ? ShL : ShR;
                    var sv = SVals(c, a, b);
                    for (int i = 0; i + 1 < sv.Count; i++)
                    {
                        var e0 = Eval(c, sv[i]); var e1 = Eval(c, sv[i + 1]);
                        var p0 = e0.p + e0.r * (side * (e0.w / 2 + off)) + Vector3.up * up;
                        var p1 = e1.p + e1.r * (side * (e1.w / 2 + off)) + Vector3.up * up;
                        if (Over(c, (p0 + p1) / 2, 0, false, null)) continue;
                        Vector3 low = Vector3.down * .5f + e0.r * side * .6f;
                        Q(B(c, sv[i], M.Asphalt), p0, p1, p1 + low, p0 + low, e0.r * side + Vector3.up);
                    }
                }
        }

        // ends that stop at an opening or at the end of the road slope down instead of standing there as a block
        static Func<S, float> Sloped(Chain c, float a, float b, bool[] sup, bool[] fall = null)
        {
            int ka = Mathf.RoundToInt(a / c.step), kb = Mathf.RoundToInt(b / c.step);
            bool Open(int k) => k < 0 || k >= c.n || !c.valid[k] || sup[k];
            float len = Mathf.Min(EndSlope, (b - a) / 2.5f);
            bool openA = Open(ka - 1) && !(fall != null && fall[Mathf.Clamp(ka, 0, c.n - 1)]);
            bool openB = Open(kb + 1) && !(fall != null && fall[Mathf.Clamp(kb, 0, c.n - 1)]);
            return e =>
            {
                float t = 1;
                if (openA) t = Mathf.Min(t, (e.s - a) / len);
                if (openB) t = Mathf.Min(t, (b - e.s) / len);
                return Mathf.Lerp(.2f, 1, Mathf.Clamp01(t));
            };
        }

        // A pole can start below a flyover and pass through its lanes. Test its entire
        // vertical extent against the other roads, including vehicle clearance above them.
        static bool ClearColumn(Chain c, Vector3 at, float bottom, float top, float margin)
        {
            foreach (var (other, k, lat) in Others(c, at, Mathf.Max(-bottom + StreetClear, top) + 1f))
            {
                if (lat < -other.W[k] / 2 - ShL - margin || lat > other.W[k] / 2 + ShR + margin) continue;
                float y = HeightAt(other, k, at) + (other.mainline ? .12f : .10f) - at.y;
                if (bottom < y + StreetClear && top > y - DeckT) return false;
            }
            return true;
        }

        static bool PostsClear(Chain c, float s)
        {
            var e = Eval(c, s);
            return ClearColumn(c, e.p - e.r * (e.w / 2 + ShL + .45f), -.8f, 9.6f, .6f)
                && ClearColumn(c, e.p + e.r * (e.w / 2 + ShR + .6f), -.8f, 9.6f, .6f);
        }

        // where a ramp's pavement lies over a carriageway that wins there, it is 1 cm under it at every point, not
        // only along its centre line. p is the ribbon's vertex, yOff its height over the ramp's centre line
        static Vector3 Snap(Chain c, Vector3 p, float yOff)
        {
            float mine = p.y - yOff + .10f, best = .3f, y2 = 0;
            var (cx, cz) = Square(p);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (near.TryGetValue((cx + dx, cz + dz), out var l))
                        foreach (var (oc, ok) in l)
                        {
                            if (oc == c || !Wins(oc, c) || !Covers(oc, ok, p, .05f, out float y)) continue;
                            if (Mathf.Abs(y - mine) < best) { best = Mathf.Abs(y - mine); y2 = y; }
                        }
            if (best < .3f) p.y += y2 - .01f - mine;
            return p;
        }

        // ---------------------------------------------------------------- edges with nothing under them
        static void MarkFalls(List<Chain> chains)
        {
            foreach (var c in chains)
            {
                c.fallL = new bool[c.n]; c.fallR = new bool[c.n];
                for (int k = 0; k < c.n; k++)
                {
                    if (!c.valid[k]) continue;
                    c.fallL[k] = Falls(c, k, -1); c.fallR[k] = Falls(c, k, 1);
                }
            }
        }

        // more than 1.5 m down within 2 m of the pavement, and no other carriageway there
        static bool Falls(Chain c, int k, int side)
        {
            float edge = c.W[k] / 2 + (side < 0 ? ShL : ShR), top = c.P[k].y + .1f;
            foreach (float d in new[] { .6f, 1.5f, 2f })
            {
                var p = c.P[k] + c.R[k] * (side * (edge + d));
                if (Others(c, p, 1.5f).Any(o => o.lat >= -o.c.W[o.k] / 2 - ShL && o.lat <= o.c.W[o.k] / 2 + ShR)) continue;
                if (!Physics.RaycastAll(new Vector3(p.x, top + 2.5f, p.z), Vector3.down, 4f)
                    .Any(h => !Mine(h.collider) && h.normal.y > .3f)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- the old road gives way to the new one
        const string SinkSuffix = " (i380 sunk)";
        // one pair of files per tile: in one file they pass GitHub's 100 MB
        static string BeforePath(string root) => $"{OutDir}/Before-{root}.asset";
        static string SunkPath(string root) => $"{OutDir}/Sunk-{root}.asset";
        static readonly string[] OldGround = { "Roads", "Grass", "Ground base", "Scrub", "Kerbs", "Sidewalks", "Parking lots" };
        const float SinkEdge = 1.2f;          // old triangles near the pavement are split down to this

        static IEnumerable<MeshFilter> OldGroundFilters(Scene scene) => scene.GetRootGameObjects().Where(g => g.name != RootName)
            .SelectMany(g => g.GetComponentsInChildren<MeshFilter>(true)).Where(f => f.sharedMesh && OldGround.Contains(f.name));

        static string BeforeKey(MeshFilter f) => f.transform.root.name + "|" + f.sharedMesh.name.Replace(SinkSuffix, "");

        static Dictionary<string, Mesh> BeforeMeshes(Scene scene)
        {
            var all = new Dictionary<string, Mesh>();
            foreach (var go in scene.GetRootGameObjects())
                foreach (var m in AssetDatabase.LoadAllAssetsAtPath(BeforePath(go.name)).OfType<Mesh>()) all[go.name + "|" + m.name] = m;
            return all;
        }

        // puts the untouched meshes back, so that heights are read from the same ground on every run. Not from the
        // prefab: other sites have cut some of these meshes too, and the copies keep that
        static void RestoreOldGround(Scene scene)
        {
            var before = BeforeMeshes(scene);
            foreach (var f in OldGroundFilters(scene))
            {
                if (!f.sharedMesh.name.Contains(SinkSuffix)) continue;
                if (!before.TryGetValue(BeforeKey(f), out var orig)) throw new Exception($"I-380: no copy of {BeforeKey(f)} in {BeforePath(f.transform.root.name)}");
                Swap(f, orig);
            }
        }

        // the lowest new surface over p that the old ground at this height would show through
        static bool Sunk(Vector3 p, float below, float above, out float surface)
        {
            surface = float.MaxValue;
            var (cx, cz) = Square(p);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (near.TryGetValue((cx + dx, cz + dz), out var l))
                        foreach (var (c, k) in l)
                        {
                            if (!Covers(c, k, p, .5f, out float y)) continue;
                            // where a ramp meets its street it lies 3 cm over the road: leave that road, or it gets a ledge
                            float low = c.street[k] || c.street[k + 1] ? Mathf.Min(below, .02f) : below;
                            if (p.y >= y - low && p.y <= y + above && y < surface) surface = y;
                        }
            return surface < float.MaxValue;
        }

        // is p (in plan) on the pavement of segment k..k+1, and how high is the new surface there
        static bool Covers(Chain c, int k, Vector3 p, float grow, out float y)
        {
            y = 0;
            if (k + 1 >= c.n || !c.segOk[k]) return false;
            Vector3 a = c.P[k], ab = c.P[k + 1] - a, d = p - a; ab.y = 0; d.y = 0;
            float t = Vector3.Dot(d, ab) / Mathf.Max(.01f, ab.sqrMagnitude);
            // a little past the ends where the pavement goes on, for the wedges on the outside of bends
            if (t < (k > 0 && c.segOk[k - 1] ? -.2f : 0) || t > (k + 2 < c.n && c.segOk[k + 1] ? 1.2f : 1)) return false;
            t = Mathf.Clamp01(t);
            float lat = Vector3.Dot(d - ab * t, Vector3.Lerp(c.R[k], c.R[k + 1], t).normalized), w = Mathf.Lerp(c.W[k], c.W[k + 1], t);
            if (lat < -(w / 2 + ShL + grow) || lat > w / 2 + ShR + grow) return false;
            y = Mathf.Lerp(a.y, c.P[k + 1].y, t) + (c.mainline ? .12f : .10f);
            return true;
        }

        static void SinkOldGround(Scene scene)
        {
            var before = BeforeMeshes(scene);
            var sunk = new Dictionary<string, MeshStore>();
            MeshStore Store(string path)
            {
                var store = AssetDatabase.LoadAssetAtPath<MeshStore>(path);
                if (!store) { store = ScriptableObject.CreateInstance<MeshStore>(); AssetDatabase.CreateAsset(store, path); }
                return store;
            }
            var squares = new HashSet<(int, int)>();
            foreach (var kv in near)
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++) squares.Add((kv.Key.Item1 + dx, kv.Key.Item2 + dz));
            var seen = new HashSet<string>();
            int total = 0, moved = 0, added = 0;
            foreach (var f in OldGroundFilters(scene).ToList())
            {
                var mesh = f.sharedMesh;
                string key = BeforeKey(f);
                var made = Sink(mesh, f.transform, squares, out int m, out int more);
                if (!made) continue;
                if (!seen.Add(key)) throw new Exception("I-380: two sunk meshes called " + key);
                if (!before.TryGetValue(key, out var kept) || kept != mesh)       // a new or re-exported original
                {
                    var copy = UnityEngine.Object.Instantiate(mesh); copy.name = mesh.name;
                    if (kept) UnityEngine.Object.DestroyImmediate(kept, true);
                    var keep = Store(BeforePath(f.transform.root.name));
                    AssetDatabase.AddObjectToAsset(copy, keep); EditorUtility.SetDirty(keep);
                }
                made.name = mesh.name + SinkSuffix;
                var root2 = f.transform.root.name;
                if (!sunk.TryGetValue(root2, out var into))
                {
                    AssetDatabase.DeleteAsset(SunkPath(root2));         // the scene still points at the originals
                    sunk[root2] = into = Store(SunkPath(root2));
                }
                AssetDatabase.AddObjectToAsset(made, into); EditorUtility.SetDirty(into);
                Swap(f, made);
                total++; moved += m; added += more;
                Debug.Log($"I-380 sunk {f.transform.root.name}/{f.name}: {m} vertices moved, {more} triangles added");
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"I-380 sunk in all: {total} meshes, {moved} vertices, {added} triangles added");
        }

        // a copy of the mesh with what shows through the pavement pushed 15 cm under it, or null if nothing does
        static Mesh Sink(Mesh mesh, Transform at, HashSet<(int, int)> squares, out int moved, out int added)
        {
            moved = added = 0;
            var v = new List<Vector3>(mesh.vertices);
            var w = v.Select(at.TransformPoint).ToList();
            var subs = Enumerable.Range(0, mesh.subMeshCount).Select(s => new List<int>(mesh.GetTriangles(s))).ToArray();
            var normals = new List<Vector3>(mesh.normals); var tangents = new List<Vector4>(mesh.tangents); var colors = new List<Color32>(mesh.colors32);
            var uvs = new List<Vector4>[8];
            for (int ch = 0; ch < 8; ch++) { var l = new List<Vector4>(); mesh.GetUVs(ch, l); if (l.Count > 0) uvs[ch] = l; }

            bool Near(Vector3 a, Vector3 b, Vector3 c)
            {
                int x0 = Mathf.FloorToInt(Mathf.Min(a.x, b.x, c.x) / 16), x1 = Mathf.FloorToInt(Mathf.Max(a.x, b.x, c.x) / 16);
                int z0 = Mathf.FloorToInt(Mathf.Min(a.z, b.z, c.z) / 16), z1 = Mathf.FloorToInt(Mathf.Max(a.z, b.z, c.z) / 16);
                for (int x = x0; x <= x1; x++) for (int z = z0; z <= z1; z++) if (squares.Contains((x, z))) return true;
                return false;
            }
            bool Touches(Vector3 a, Vector3 b, Vector3 c, float longest)
            {
                if (!Near(a, b, c)) return false;
                int n = Mathf.Clamp(Mathf.CeilToInt(longest / .8f), 2, 400);
                for (int i = 0; i <= n; i++)
                    for (int j = 0; j <= n - i; j++)
                        if (Sunk(a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n), .4f, 1.7f, out _)) return true;
                return false;
            }
            bool Under(Vector3 p) => Sunk(p, .12f, 1.5f, out _);
            float Flat(int i, int j) { float x = w[i].x - w[j].x, z = w[i].z - w[j].z; return Mathf.Sqrt(x * x + z * z); }
            Vector3Int Q3(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 500), Mathf.RoundToInt(p.y * 500), Mathf.RoundToInt(p.z * 500));
            (Vector3Int, Vector3Int) Edge(int i, int j)
            {
                Vector3Int a = Q3(w[i]), b = Q3(w[j]);
                bool first = a.x != b.x ? a.x < b.x : a.y != b.y ? a.y < b.y : a.z < b.z;
                return first ? (a, b) : (b, a);
            }

            var whole = new HashSet<(int, int, int)>();       // found clear of the pavement: not looked at again
            for (int pass = 0; pass < 14; pass++)
            {
                // long edges of triangles that reach the pavement; the neighbour across each one is split with it, so no cracks
                var mark = new HashSet<(Vector3Int, Vector3Int)>();
                foreach (var t in subs)
                    for (int i = 0; i < t.Count; i += 3)
                    {
                        int a = t[i], b = t[i + 1], c = t[i + 2];
                        float ab = Flat(a, b), bc = Flat(b, c), ca = Flat(c, a), longest = Mathf.Max(ab, bc, ca);
                        if (longest <= SinkEdge || whole.Contains((a, b, c))) continue;
                        // wholly under the pavement, all of it goes down as it is: only its edge needs small triangles
                        if (longest <= 4 && Under(w[a]) && Under(w[b]) && Under(w[c]) && Under((w[a] + w[b]) / 2) && Under((w[b] + w[c]) / 2)
                            && Under((w[c] + w[a]) / 2) && Under((w[a] + w[b] + w[c]) / 3)) { whole.Add((a, b, c)); continue; }
                        if (!Touches(w[a], w[b], w[c], longest)) { whole.Add((a, b, c)); continue; }
                        if (ab > SinkEdge) mark.Add(Edge(a, b));
                        if (bc > SinkEdge) mark.Add(Edge(b, c));
                        if (ca > SinkEdge) mark.Add(Edge(c, a));
                    }
                if (mark.Count == 0) break;
                var mids = new Dictionary<(int, int), int>();
                int Mid(int i, int j)
                {
                    var k = i < j ? (i, j) : (j, i);
                    if (mids.TryGetValue(k, out int m)) return m;
                    m = v.Count; mids[k] = m;
                    v.Add((v[k.Item1] + v[k.Item2]) / 2); w.Add((w[k.Item1] + w[k.Item2]) / 2);
                    if (normals.Count > 0) normals.Add((normals[k.Item1] + normals[k.Item2]).normalized);
                    if (tangents.Count > 0) tangents.Add((tangents[k.Item1] + tangents[k.Item2]) / 2);
                    if (colors.Count > 0) colors.Add(Color32.Lerp(colors[k.Item1], colors[k.Item2], .5f));
                    foreach (var u in uvs) u?.Add((u[k.Item1] + u[k.Item2]) / 2);
                    return m;
                }
                for (int s = 0; s < subs.Length; s++)
                {
                    var t = subs[s]; var o = new List<int>(t.Count);
                    void Add(int a, int b, int c) { o.Add(a); o.Add(b); o.Add(c); }
                    for (int i = 0; i < t.Count; i += 3)
                    {
                        var p = new[] { t[i], t[i + 1], t[i + 2] };
                        var m = new[] { mark.Contains(Edge(p[0], p[1])), mark.Contains(Edge(p[1], p[2])), mark.Contains(Edge(p[2], p[0])) };
                        int count = m.Count(x => x);
                        if (count == 0) { Add(p[0], p[1], p[2]); continue; }
                        if (count == 3)
                        {
                            int a = Mid(p[0], p[1]), b = Mid(p[1], p[2]), c = Mid(p[2], p[0]);
                            Add(p[0], a, c); Add(a, p[1], b); Add(c, b, p[2]); Add(a, b, c); added += 3; continue;
                        }
                        // turn the triangle so that edge 0-1 is split, and 1-2 as well when there are two
                        int r = 0;
                        while (!(m[r] && (count == 1 || m[(r + 1) % 3]))) r++;
                        int q0 = p[r], q1 = p[(r + 1) % 3], q2 = p[(r + 2) % 3], m01 = Mid(q0, q1);
                        if (count == 1) { Add(q0, m01, q2); Add(m01, q1, q2); added++; continue; }
                        int m12 = Mid(q1, q2);
                        Add(m01, q1, m12); Add(q0, m01, m12); Add(q0, m12, q2); added += 2;
                    }
                    subs[s] = o;
                }
            }

            for (int i = 0; i < v.Count; i++)
            {
                if (!Sunk(w[i], .12f, 1.5f, out float y)) continue;
                v[i] = at.InverseTransformPoint(new Vector3(w[i].x, y - .15f, w[i].z));
                moved++;
            }
            if (moved == 0) { added = 0; return null; }
            var made = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, subMeshCount = subs.Length };
            made.SetVertices(v);
            if (normals.Count > 0) made.SetNormals(normals);
            if (tangents.Count > 0) made.SetTangents(tangents);
            if (colors.Count > 0) made.SetColors(colors);
            for (int ch = 0; ch < 8; ch++)
            {
                if (uvs[ch] == null) continue;
                int dim = mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0 + ch);
                if (dim == 2) made.SetUVs(ch, uvs[ch].Select(u => (Vector2)u).ToList());
                else if (dim == 3) made.SetUVs(ch, uvs[ch].Select(u => (Vector3)u).ToList());
                else made.SetUVs(ch, uvs[ch]);
            }
            for (int s = 0; s < subs.Length; s++) made.SetTriangles(subs[s], s);
            made.RecalculateBounds();
            return made;
        }

        // ---------------------------------------------------------------- what the old road still shows through the new one
        static void CutOldPaint(Scene scene)
        {
            var old = scene.GetRootGameObjects().Where(g => g.name != RootName).SelectMany(g => g.GetComponentsInChildren<MeshFilter>(true))
                .Where(f => f.sharedMesh && (f.name.StartsWith("Lane markings") || f.name == "Bridge parapets")).ToList();
            foreach (var f in old)
            {
                bool wall = f.name == "Bridge parapets";
                var mesh = f.sharedMesh;
                bool again = mesh.name.EndsWith(CutSuffix);        // not restored first: other sites have cut these meshes too
                var world = Array.ConvertAll(mesh.vertices, f.transform.TransformPoint);
                var made = UnityEngine.Object.Instantiate(mesh);
                made.name = again ? mesh.name : mesh.name + CutSuffix;
                int cut = 0;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var input = mesh.GetTriangles(s);
                    var output = new List<int>(input.Length);
                    for (int i = 0; i < input.Length; i += 3)
                    {
                        var mid = (world[input[i]] + world[input[i + 1]] + world[input[i + 2]]) / 3;
                        if (OnI380(mid, wall)) { cut++; continue; }
                        output.Add(input[i]); output.Add(input[i + 1]); output.Add(input[i + 2]);
                    }
                    made.SetTriangles(output, s);
                }
                if (cut == 0 && !again) { UnityEngine.Object.DestroyImmediate(made); continue; }
                cutMeshes.Add(made);
                Swap(f, made);
                Debug.Log($"I-380 old {f.transform.root.name}/{f.name}: {cut} triangles cut");
            }
        }

        static bool OnI380(Vector3 p, bool wall)
        {
            foreach (var (c, k, lat) in Others(null, p, wall ? 2.5f : 1f))
            {
                float grow = wall ? 1f : .3f;
                if (lat > -(c.W[k] / 2 + ShL + grow) && lat < c.W[k] / 2 + ShR + grow) return true;
            }
            return false;
        }
    }
}
