using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Takes convex cutters (triangles on the map, x east, y north, with a height range) out of flat paint triangles.
    /// Plain maths only, so it can be checked without Unity. Used by StreetMarkingFix.
    /// </summary>
    public sealed class StreetMarkingCut
    {
        const float Cell = 8f;          // metres, lookup grid
        const float Scrap = 1e-4f;      // square metres, smaller pieces are dropped

        struct V { public Vector2 at; public Vector3 w; }
        readonly float[] cuts;          // x0 y0 x1 y1 x2 y2 (counter-clockwise) zmin zmax, per cutter
        readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();

        public StreetMarkingCut(float[] cutters)
        {
            cuts = cutters;
            for (int c = 0; c + 8 <= cuts.Length; c += 8)
            {
                float x0 = Mathf.Min(cuts[c], cuts[c + 2], cuts[c + 4]), x1 = Mathf.Max(cuts[c], cuts[c + 2], cuts[c + 4]);
                float y0 = Mathf.Min(cuts[c + 1], cuts[c + 3], cuts[c + 5]), y1 = Mathf.Max(cuts[c + 1], cuts[c + 3], cuts[c + 5]);
                for (int i = At(x0); i <= At(x1); i++)
                    for (int j = At(y0); j <= At(y1); j++)
                    {
                        if (!grid.TryGetValue(Key(i, j), out var list)) grid[Key(i, j)] = list = new List<int>();
                        list.Add(c);
                    }
            }
        }

        static int At(float v) => Mathf.FloorToInt(v / Cell);
        static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        /// <summary>
        /// What is left of the triangle a b c (map positions) at height z. False if no cutter touches it. Otherwise
        /// "left" gets three weights per corner triangle, three corners per triangle, keeping the winding.
        /// </summary>
        public bool Cut(Vector2 a, Vector2 b, Vector2 c, float z, List<Vector3> left)
        {
            Vector2 min = Vector2.Min(a, Vector2.Min(b, c)), max = Vector2.Max(a, Vector2.Max(b, c));
            List<List<V>> pieces = null;
            HashSet<int> seen = null;
            bool hit = false;
            for (int i = At(min.x); i <= At(max.x); i++)
                for (int j = At(min.y); j <= At(max.y); j++)
                {
                    if (!grid.TryGetValue(Key(i, j), out var list)) continue;
                    foreach (int k in list)
                    {
                        if (z < cuts[k + 6] || z > cuts[k + 7]) continue;
                        if (seen == null)
                        {
                            seen = new HashSet<int>();
                            pieces = new List<List<V>> { new List<V> { new V { at = a, w = Vector3.right }, new V { at = b, w = Vector3.up }, new V { at = c, w = Vector3.forward } } };
                        }
                        if (!seen.Add(k)) continue;
                        var next = new List<List<V>>();
                        foreach (var p in pieces) hit |= Take(p, k, next);
                        pieces = next;
                    }
                }
            if (!hit) return false;
            foreach (var p in pieces)
                for (int i = 2; i < p.Count; i++)
                {
                    Vector2 u = p[i - 1].at - p[0].at, v = p[i].at - p[0].at;
                    if (Mathf.Abs(u.x * v.y - u.y * v.x) * .5f < Scrap) continue;
                    left.Add(p[0].w); left.Add(p[i - 1].w); left.Add(p[i].w);
                }
            return true;
        }

        // Adds to "outside" the parts of a convex piece that lie outside cutter k; true if some of it lay inside
        bool Take(List<V> piece, int k, List<List<V>> outside)
        {
            var rest = piece;
            var parts = new List<List<V>>();
            for (int e = 0; e < 3; e++)
            {
                var p = new Vector2(cuts[k + e * 2], cuts[k + e * 2 + 1]);
                var q = new Vector2(cuts[k + (e + 1) % 3 * 2], cuts[k + (e + 1) % 3 * 2 + 1]);
                var n = new Vector2(-(q.y - p.y), q.x - p.x).normalized;      // points into a counter-clockwise triangle
                var inner = new List<V>();
                var outer = new List<V>();
                for (int i = 0; i < rest.Count; i++)
                {
                    V s = rest[i], t = rest[(i + 1) % rest.Count];
                    float ds = Vector2.Dot(s.at - p, n), dt = Vector2.Dot(t.at - p, n);
                    if (ds >= 0) inner.Add(s); else outer.Add(s);
                    if (ds >= 0 != dt >= 0)
                    {
                        float f = ds / (ds - dt);
                        var m = new V { at = Vector2.Lerp(s.at, t.at, f), w = Vector3.Lerp(s.w, t.w, f) };
                        inner.Add(m); outer.Add(m);
                    }
                }
                if (outer.Count > 2) parts.Add(outer);
                rest = inner;
                if (rest.Count < 3) { outside.Add(piece); return false; }     // wholly outside: keep the piece in one
            }
            outside.AddRange(parts);
            return true;
        }
    }
}
