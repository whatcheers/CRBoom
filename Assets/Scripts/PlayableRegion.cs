using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// A playable shape made of upright rectangles on the ground (x east, y = world z north), such as the downtown core with the southeast tiles.
    /// Overlapping or touching input is fine: it is cut into disjoint rectangles, and only the true outside edges are kept.
    /// </summary>
    public sealed class PlayableRegion
    {
        const float Snap = .01f;                                                  // m: sides this close are the same line

        /// <summary>One straight piece of the outside. Side: 0 west, 1 east, 2 south, 3 north, as in PerimeterMeshClip.</summary>
        public readonly struct Edge
        {
            public readonly int Side;
            public readonly float Plane, Start, End;
            public readonly bool OuterStart, OuterEnd;                            // the corner there points outward, so a wall may run past it
            public Edge(int side, float plane, float start, float end, bool outerStart, bool outerEnd)
            { Side = side; Plane = plane; Start = start; End = end; OuterStart = outerStart; OuterEnd = outerEnd; }
            public float Length => End - Start;
            public float Middle => (Start + End) * .5f;
            /// <summary>+1 if the inside lies towards larger coordinates.</summary>
            public float Inward => Side % 2 == 0 ? 1f : -1f;
            public Vector3 InwardWay => Side < 2 ? new Vector3(Inward, 0, 0) : new Vector3(0, 0, Inward);
            public Vector3 Point(float along, float inset = 0, float y = 0) => Side < 2
                ? new Vector3(Plane + Inward * inset, y, along) : new Vector3(along, y, Plane + Inward * inset);
            public string Name => Side switch { 0 => "West", 1 => "East", 2 => "South", _ => "North" };
        }

        /// <summary>Disjoint rectangles that together are the region.</summary>
        public readonly Rect[] Rects;
        /// <summary>Every largest rectangle that fits. They overlap. A square inside the region always lies inside one of them.</summary>
        public readonly Rect[] Spans;
        public readonly Edge[] Edges;
        /// <summary>The rectangle around it all, including any notch that is not playable.</summary>
        public readonly Rect Bounds;

        public PlayableRegion(IEnumerable<Rect> parts)
        {
            var source = parts.Where(r => r.width > Snap && r.height > Snap).ToArray();
            if (source.Length == 0) throw new ArgumentException("A playable region needs at least one rectangle.");
            var xs = Lines(source.SelectMany(r => new[] { r.xMin, r.xMax }));
            var zs = Lines(source.SelectMany(r => new[] { r.yMin, r.yMax }));
            int w = xs.Length - 1, h = zs.Length - 1;
            var full = new bool[w, h];
            for (int i = 0; i < w; i++)
            for (int k = 0; k < h; k++)
            {
                var middle = new Vector2((xs[i] + xs[i + 1]) * .5f, (zs[k] + zs[k + 1]) * .5f);
                full[i, k] = source.Any(r => r.Contains(middle));
            }
            bool In(int i, int k) => i >= 0 && k >= 0 && i < w && k < h && full[i, k];
            bool AllIn(int i0, int i1, int k0, int k1)
            {
                for (int i = i0; i < i1; i++) for (int k = k0; k < k1; k++) if (!full[i, k]) return false;
                return true;
            }
            Rect Of(int i0, int i1, int k0, int k1) => Rect.MinMaxRect(xs[i0], zs[k0], xs[i1], zs[k1]);

            // Disjoint: grow each unused cell east, then north
            var rects = new List<Rect>();
            var used = new bool[w, h];
            for (int k = 0; k < h; k++)
            for (int i = 0; i < w; i++)
            {
                if (!full[i, k] || used[i, k]) continue;
                int i1 = i + 1, k1 = k + 1;
                while (i1 < w && full[i1, k] && !used[i1, k]) i1++;
                bool Free(int row) { for (int c = i; c < i1; c++) if (!full[c, row] || used[c, row]) return false; return true; }
                while (k1 < h && Free(k1)) k1++;
                for (int c = i; c < i1; c++) for (int r = k; r < k1; r++) used[c, r] = true;
                rects.Add(Of(i, i1, k, k1));
            }
            Rects = rects.ToArray();

            // Largest: full, and not able to grow one step any way
            var spans = new List<Rect>();
            for (int i0 = 0; i0 < w; i0++) for (int i1 = i0 + 1; i1 <= w; i1++)
            for (int k0 = 0; k0 < h; k0++) for (int k1 = k0 + 1; k1 <= h; k1++)
            {
                if (!AllIn(i0, i1, k0, k1)) continue;
                if (i0 > 0 && AllIn(i0 - 1, i0, k0, k1) || i1 < w && AllIn(i1, i1 + 1, k0, k1) ||
                    k0 > 0 && AllIn(i0, i1, k0 - 1, k0) || k1 < h && AllIn(i0, i1, k1, k1 + 1)) continue;
                spans.Add(Of(i0, i1, k0, k1));
            }
            Spans = spans.ToArray();

            var edges = new List<Edge>();
            for (int side = 0; side < 4; side++)
            {
                bool upright = side < 2;
                int step = side % 2 == 0 ? -1 : 1;                                // towards the outside
                int lines = upright ? w : h, cells = upright ? h : w;
                var along = upright ? zs : xs;
                bool Cell(int line, int cell) => upright ? In(line, cell) : In(cell, line);
                bool Open(int line, int cell) => Cell(line, cell) && !Cell(line + step, cell);
                for (int line = 0; line < lines; line++)
                for (int c = 0; c < cells; c++)
                {
                    if (!Open(line, c)) continue;
                    int e = c + 1;
                    while (e < cells && Open(line, e)) e++;
                    float plane = (upright ? xs : zs)[side % 2 == 0 ? line : line + 1];
                    edges.Add(new Edge(side, plane, along[c], along[e], !Cell(line + step, c - 1), !Cell(line + step, e)));
                    c = e - 1;
                }
            }
            Edges = edges.ToArray();
            Bounds = Rect.MinMaxRect(xs[0], zs[0], xs[w], zs[h]);
        }

        static float[] Lines(IEnumerable<float> values)
        {
            var lines = new List<float>();
            foreach (float v in values.OrderBy(v => v))
                if (lines.Count == 0 || v - lines[lines.Count - 1] > Snap) lines.Add(v);
            return lines.ToArray();
        }

        /// <summary>Half-open like Rect.Contains, so neighbouring rectangles never both claim a point or both miss it.</summary>
        public bool Contains(float x, float z)
        {
            var p = new Vector2(x, z);
            foreach (var r in Rects) if (r.Contains(p)) return true;
            return false;
        }

        /// <summary>As Contains, but the outside line itself counts as in.</summary>
        public bool Covers(Vector3 p)
        {
            foreach (var r in Rects) if (Holds(r, p)) return true;
            return false;
        }

        public bool Overlaps(Bounds b)
        {
            foreach (var r in Rects) if (Touches(r, b)) return true;
            return false;
        }

        public bool Encloses(Bounds b)
        {
            foreach (var r in Spans) if (Holds(r, b.min) && Holds(r, b.max)) return true;
            return false;
        }

        /// <summary>The nearest point at least this far inside the edges. A point already there comes back unchanged.</summary>
        public Vector3 Clamp(Vector3 position, float clearance)
        {
            Vector3 best = position;
            float least = float.PositiveInfinity;
            foreach (var r in Spans)
            {
                if (r.width < 2 * clearance || r.height < 2 * clearance) continue;
                var to = position;
                to.x = Mathf.Clamp(position.x, r.xMin + clearance, r.xMax - clearance);
                to.z = Mathf.Clamp(position.z, r.yMin + clearance, r.yMax - clearance);
                float dx = to.x - position.x, dz = to.z - position.z, far = dx * dx + dz * dz;
                if (far >= least) continue;
                least = far;
                best = to;
            }
            return best;
        }

        /// <summary>How far outside the region a point is, 0 if in it.</summary>
        public float Outside(Vector3 p)
        {
            var to = Clamp(p, 0) - p;
            return Mathf.Max(Mathf.Abs(to.x), Mathf.Abs(to.z));
        }

        static bool Holds(Rect r, Vector3 p) => p.x >= r.xMin && p.x <= r.xMax && p.z >= r.yMin && p.z <= r.yMax;
        static bool Touches(Rect r, Bounds b) => b.max.x >= r.xMin && b.min.x <= r.xMax && b.max.z >= r.yMin && b.min.z <= r.yMax;
    }
}
