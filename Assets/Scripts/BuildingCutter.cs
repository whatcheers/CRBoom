using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AlliantTower
{
    [Serializable]
    public struct CutVertex
    {
        public Vector3 p;
        public Vector2 a, b;                                                      // UV0 and UV1
        public Vector3 n;                                                         // own normal on rounded surfaces, or zero
        public static CutVertex Lerp(CutVertex x, CutVertex y, float t) =>
            new CutVertex { p = Vector3.LerpUnclamped(x.p, y.p, t), a = Vector2.LerpUnclamped(x.a, y.a, t), b = Vector2.LerpUnclamped(x.b, y.b, t), n = Vector3.LerpUnclamped(x.n, y.n, t) };
    }

    /// <summary>A flat convex patch of the building's original surface, with the material it had.</summary>
    [Serializable]
    public class CutPolygon
    {
        public List<CutVertex> v = new List<CutVertex>();
        public Vector3 normal;
        public int material;

        public float Area()
        {
            Vector3 s = Vector3.zero;
            for (int i = 2; i < v.Count; i++) s += Vector3.Cross(v[i - 1].p - v[0].p, v[i].p - v[0].p);
            return s.magnitude / 2;
        }

        /// <summary>The part where dot(p, axis) is below (or above) limit, or null.</summary>
        public CutPolygon Clip(Vector3 axis, float limit, bool below)
        {
            float sign = below ? 1 : -1;
            int inside = 0;
            for (int i = 0; i < v.Count; i++) if ((Vector3.Dot(v[i].p, axis) - limit) * sign <= 0) inside++;
            if (inside == 0) return null;                                         // most are: nothing to cut, nothing to allocate
            if (inside == v.Count) return inside >= 3 && Area() > 1e-4f ? this : null;
            var r = new CutPolygon { normal = normal, material = material };
            for (int i = 0; i < v.Count; i++)
            {
                CutVertex p = v[i], q = v[(i + 1) % v.Count];
                float dp = (Vector3.Dot(p.p, axis) - limit) * sign, dq = (Vector3.Dot(q.p, axis) - limit) * sign;
                if (dp <= 0) r.v.Add(p);
                if (dp < 0 && dq > 0 || dp > 0 && dq < 0) r.v.Add(CutVertex.Lerp(p, q, dp / (dp - dq)));
            }
            return r.v.Count >= 3 && r.Area() > 1e-4f ? r : null;
        }
    }

    /// <summary>Plain mesh arrays, so they can be filled on a background thread.</summary>
    public class CutMesh
    {
        public const int Inner = -1;                                              // material number of broken faces
        public readonly List<Vector3> verts = new List<Vector3>(), normals = new List<Vector3>();
        public readonly List<Vector2> uv0 = new List<Vector2>(), uv1 = new List<Vector2>();
        public bool coloured;                                                     // the two UV sets hold a vertex colour instead
        public readonly SortedDictionary<int, List<int>> tris = new SortedDictionary<int, List<int>>();

        public void Face(IReadOnlyList<CutVertex> poly, Vector3 normal, int material)
        {
            if (!tris.TryGetValue(material, out var t)) tris[material] = t = new List<int>();
            int first = verts.Count;
            Vector3 turn = Vector3.zero;
            for (int i = 2; i < poly.Count; i++) turn += Vector3.Cross(poly[i - 1].p - poly[0].p, poly[i].p - poly[0].p);
            bool flip = Vector3.Dot(turn, normal) < 0;
            foreach (var c in poly) { verts.Add(c.p); normals.Add(c.n == Vector3.zero ? normal : c.n.normalized); uv0.Add(c.a); uv1.Add(c.b); }
            for (int i = 2; i < poly.Count; i++)
            {
                t.Add(first); t.Add(first + (flip ? i : i - 1)); t.Add(first + (flip ? i - 1 : i));
            }
        }

        /// <summary>
        /// Gives a surface patch thickness. The back is a hair smaller than the front, so the sides lean inward
        /// and never lie in the same plane as a neighbouring wall or roof.
        /// </summary>
        public void Prism(CutPolygon front, Vector3 depth, int backMaterial = Inner)
        {
            Face(front.v, front.normal, front.material);
            Vector3 mid = Vector3.zero;
            foreach (var c in front.v) mid += c.p;
            mid /= front.v.Count;
            var back = front.v.Select(c =>
            {
                Vector3 inward = mid - c.p;
                c.p += depth + inward.normalized * Mathf.Min(.02f, inward.magnitude * .2f);
                return Plain(c);
            }).ToList();
            Face(back, depth.normalized, backMaterial);
            for (int i = 0; i < back.Count; i++)
            {
                int j = (i + 1) % back.Count;
                var side = new[] { Plain(front.v[i]), Plain(front.v[j]), back[j], back[i] };
                Vector3 n = Vector3.Cross(side[1].p - side[0].p, side[2].p - side[0].p);
                if (n.sqrMagnitude < 1e-10f) continue;
                n.Normalize();
                if (Vector3.Dot(n, (side[0].p + side[2].p) / 2 - mid) < 0) n = -n;
                Face(side, n, Inner);
            }
        }

        static CutVertex Plain(CutVertex c) { c.a = c.b = Vector2.zero; c.n = Vector3.zero; return c; }

        public void Box(Vector3 half)
        {
            for (int axis = 0; axis < 3; axis++)
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 n = Vector3.zero, u = Vector3.zero, w = Vector3.zero;
                    n[axis] = s; u[(axis + 1) % 3] = half[(axis + 1) % 3]; w[(axis + 2) % 3] = half[(axis + 2) % 3];
                    Vector3 c = n * half[axis];
                    Face(new[] { new CutVertex { p = c - u - w }, new CutVertex { p = c + u - w }, new CutVertex { p = c + u + w }, new CutVertex { p = c - u + w } }, n, Inner);
                }
        }

        public Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name, indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.SetVertices(verts); m.SetNormals(normals);
            if (coloured) m.SetColors(uv0.Zip(uv1, (a, b) => new Color(a.x, a.y, b.x, b.y)).ToList());
            else { m.SetUVs(0, uv0); m.SetUVs(1, uv1); }
            m.subMeshCount = tris.Count;
            int i = 0;
            foreach (var t in tris.Values) m.SetTriangles(t, i++);
            m.RecalculateBounds();
            if (!coloured) m.RecalculateUVDistributionMetric(0);                  // texture streaming needs to know how large the texture is on the wall
            return m;
        }
    }

    /// <summary>A model's triangles in world space, copied out of Unity so a background thread can use them.</summary>
    public class CutSource
    {
        public Vector3[] verts, normals;                                          // normals only if asked for
        public Vector2[] uv0, uv1;
        public int[][] submeshes;

        public CutSource(Mesh m, Matrix4x4 toWorld, bool smooth = false)
        {
            normals = smooth ? m.normals : new Vector3[0];
            for (int i = 0; i < normals.Length; i++) normals[i] = toWorld.MultiplyVector(normals[i]).normalized;
            verts = m.vertices;
            for (int i = 0; i < verts.Length; i++) verts[i] = toWorld.MultiplyPoint3x4(verts[i]);
            uv0 = m.uv; uv1 = m.uv2;
            submeshes = Enumerable.Range(0, m.subMeshCount).Select(i => m.GetTriangles(i)).ToArray();
        }

        public CutPolygon Triangle(int submesh, int first)
        {
            var p = new CutPolygon { material = submesh };
            for (int k = 0; k < 3; k++)
            {
                int j = submeshes[submesh][first + k];
                p.v.Add(new CutVertex { p = verts[j], a = uv0.Length > 0 ? uv0[j] : Vector2.zero, b = uv1.Length > 0 ? uv1[j] : Vector2.zero, n = normals.Length > 0 ? normals[j] : Vector3.zero });
            }
            p.normal = Vector3.Cross(p.v[1].p - p.v[0].p, p.v[2].p - p.v[0].p);
            return p;
        }
    }

    public class CutPiece
    {
        public PieceKind kind;
        public int floor;                                                         // storey, from 1
        public Vector3 center, size;                                              // size in the piece's own frame
        public float yaw;                                                         // walls: local +z faces out
        public CutMesh mesh = new CutMesh();                                      // relative to center and yaw
        public List<CutPolygon> outer;                                            // walls only, same frame: what fragments are cut from
        public List<CutPolygon> detail = new List<CutPolygon>();                  // windows and trim on the wall, or what else hangs on it
        public List<int> restsOn = new List<int>();
        public int minSupport = 1;
        public bool anchored;
        public bool opened;                                                       // walls only: glass was cut out of it, so its fragments must keep that glass
        // Only walls that actually break need a fragment mesh. Most never do.
        ShatteredWall fragments;
        public ShatteredWall shattered => fragments ??= new ShatteredWall(this);
        public Bounds? solid;                                                     // slabs only: the part that is really there, inner floors stop short of the walls

        /// <summary>The box that stands for this piece: its solid part, out to where most of the surface hung on it is.</summary>
        /// <param name="ragged">So much of what you see lies outside the box that it needs a collider of its own shape as well.</param>
        public Bounds Box(out bool ragged)
        {
            var box = solid ?? new Bounds(Vector3.zero, size);
            if (kind == PieceKind.Facade) box = Reach(box, detail, 2);
            else if (kind == PieceKind.Slab) box = Reach(box, detail, 1);
            float bare = 0;
            foreach (var p in detail)
            {
                Vector3 mid = Vector3.zero;
                foreach (var c in p.v) mid += c.p / p.v.Count;
                if (Vector3.Max(Vector3.Max(box.min - mid, mid - box.max), Vector3.zero).sqrMagnitude > .2f * .2f) bare += p.Area();
            }
            ragged = bare > 1;
            return box;
        }

        /// <summary>Moves the far side of the box out to the hung surface, if at least half of that side is covered there.</summary>
        public static Bounds Reach(Bounds box, List<CutPolygon> hung, int axis)
        {
            float need = box.size[(axis + 1) % 3] * box.size[(axis + 2) % 3] / 2, area = 0;
            foreach (var (at, part) in hung.Where(p => p.normal[axis] > .7f).Select(p => (p.v.Average(c => c.p[axis]), p.Area())).OrderByDescending(p => p.Item1))
            {
                if (at <= box.max[axis]) break;
                area += part;
                if (area < need) continue;
                Vector3 max = box.max;
                max[axis] = at;
                box.SetMinMax(box.min, max);
                break;
            }
            return box;
        }
    }

    /// <summary>A wall in fragments, all in one mesh. Each vertex follows the bone of its fragment.</summary>
    public class ShatteredWall
    {
        public List<BuildingCutter.Fragment> parts;
        public int rows;
        public CutMesh mesh = new CutMesh();
        public List<BoneWeight> bones = new List<BoneWeight>();

        /// <summary>For the tower's panels, which are made of coloured boxes, 24 corners each.</summary>
        public ShatteredWall(Mesh boxes, int seed)
        {
            Vector3 size = boxes.bounds.size;
            CutVertex Corner(float x, float y) => new CutVertex { p = new Vector3(x * size.x / 2, y * size.y / 2, 0) };
            var sheet = new CutPolygon { normal = Vector3.forward, v = new List<CutVertex> { Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1) } };
            parts = BuildingCutter.Shatter(new CutPiece { size = size, outer = new List<CutPolygon> { sheet } }, seed, out _, out rows);
            var verts = boxes.vertices;
            var colors = boxes.colors;
            mesh.coloured = true;
            mesh.tris[0] = new List<int>();
            int glassFrom = int.MaxValue;                                         // panels with open windows: opaque boxes first, then the glass as the second submesh
            if (boxes.subMeshCount > 1) { glassFrom = (int)boxes.GetSubMesh(1).firstVertex; mesh.tris[1] = new List<int>(); }
            for (int i = 0; i < parts.Count; i++)
            {
                parts[i].size.z = size.z;
                for (int b = 0; b < verts.Length; b += 24)
                {
                    Vector3 lo = verts[b], hi = lo;
                    for (int k = 1; k < 24; k++) { lo = Vector3.Min(lo, verts[b + k]); hi = Vector3.Max(hi, verts[b + k]); }
                    var cell = parts[i].outer[0].Clip(Vector3.right, lo.x, false)?.Clip(Vector3.right, hi.x, true)?.Clip(Vector3.up, lo.y, false)?.Clip(Vector3.up, hi.y, true);
                    if (cell == null) continue;
                    Color c = colors[b];
                    CutVertex At(CutVertex v, float z) => new CutVertex { p = new Vector3(v.p.x, v.p.y, z), a = new Vector2(c.r, c.g), b = new Vector2(c.b, c.a) };
                    var front = cell.v.Select(v => At(v, hi.z)).ToList();
                    var back = cell.v.Select(v => At(v, lo.z)).ToList();
                    int material = b >= glassFrom ? 1 : 0;
                    mesh.Face(front, Vector3.forward, material);
                    mesh.Face(back, Vector3.back, material);
                    Vector3 mid = Vector3.zero;
                    foreach (var v in front) mid += v.p / front.Count;
                    for (int k = 0; k < front.Count; k++)
                    {
                        int j = (k + 1) % front.Count;
                        Vector3 d = front[j].p - front[k].p, n = new Vector3(d.y, -d.x, 0);
                        if (n.sqrMagnitude < 1e-8f) continue;
                        if (Vector3.Dot(n, front[k].p - mid) < 0) n = -n;
                        mesh.Face(new[] { front[k], front[j], back[j], back[k] }, n.normalized, material);
                    }
                }
                while (bones.Count < mesh.verts.Count) bones.Add(new BoneWeight { boneIndex0 = i, weight0 = 1 });
            }
        }

        public ShatteredWall(CutPiece wall)
        {
            parts = BuildingCutter.Shatter(wall, wall.center.GetHashCode(), out _, out rows, wall.opened);
            foreach (int id in wall.mesh.tris.Keys) mesh.tris[id] = new List<int>();   // keep the submesh order the materials use
            for (int i = 0; i < parts.Count; i++)
            {
                foreach (var p in parts[i].outer) mesh.Prism(p, Vector3.back * BuildingCutter.WallThickness);
                foreach (var p in parts[i].detail) mesh.Face(p.v, p.normal, p.material);
                while (bones.Count < mesh.verts.Count) bones.Add(new BoneWeight { boneIndex0 = i, weight0 = 1 });
            }
        }
    }

    /// <summary>
    /// Splits a solid building model into walls, slabs and columns. No scene access: safe on a background thread.
    /// The models are built in layers, each roof level covering at least the area of the one above it,
    /// so the roofs themselves say what area every floor has.
    /// </summary>
    public class BuildingCutter
    {
        public const float WallThickness = .3f, SlabThickness = .3f;
        const float WallBay = 5f, StoreyHeight = 3.7f, FirstBay = 6.5f, ColumnWidth = .6f;
        const int MaxPieces = 1500;

        public readonly List<CutPiece> Pieces = new List<CutPiece>();
        public readonly CutMesh Pad = new CutMesh();                              // fills the hole in the ground, world space
        public float[] Levels { get; private set; }                               // Levels[0] = ground, then the top of each storey
        public float Yaw { get; private set; }
        public Rect Extent { get; private set; }                                  // footprint bounds in the building's own frame

        int glassMaterial = -1;
        readonly List<CutPolygon> walls = new List<CutPolygon>(), undersides = new List<CutPolygon>();
        readonly List<Tier> tiers = new List<Tier>();
        Vector3 ax, az;                                                           // the building's own horizontal axes
        float bay;

        class Tier { public float y; public List<CutPolygon> polys = new List<CutPolygon>(); }

        class Cell
        {
            public int slab = -1;
            public List<CutPolygon> polys = new List<CutPolygon>();
            public Rect rect;                                                     // covered part
            public float area;
        }

        /// <param name="detail">Windows and trim, which hang on the walls behind them. Their materials are numbered after the building's own.</param>
        /// <param name="ground">Points on the ground around the walls.</param>
        public BuildingCutter(CutSource model, CutSource detail, Vector3[] ground, int maxPieces = MaxPieces) : this(model)
        {
            if (detail != null) HangDetail(detail, model.submeshes.Length);
            FindAxes();
            FindLevels(ground.Min(g => g.y));
            CutWithin(maxPieces > 0 ? maxPieces : MaxPieces);
            // Under every roof, not only the lowest: a mill's towers stand beside its low halls, not on them
            var laid = new List<CutPolygon>();
            foreach (var p in tiers.SelectMany(t => t.polys))
            {
                // A lower roof can cover the middle of a triangle but leave a whole
                // corner of the lot exposed. Only discard fully covered triangles.
                if (laid.Any(q => Over(q, p.v[0].p) && Over(q, p.v[1].p) && Over(q, p.v[2].p))) continue;
                laid.Add(p);
                Pad.Prism(new CutPolygon { normal = Vector3.up, v = p.v.Select(c => { c.p.y = GroundAt(c.p, ground); return c; }).ToList() }, Vector3.down * 2);
            }
        }

        /// <summary>
        /// For a detailed landmark. The core is a plain solid a little inside the real surface; it is what gets cut.
        /// The real surface is diced up and hung on whatever piece is behind it.
        /// </summary>
        /// <param name="bottom">Where the core starts, which is in the air for a bridge on legs.</param>
        /// <param name="footprint">The hole in the ground to fill.</param>
        /// <param name="glass">Material number of the skin's glass (core materials come first), or -1. The wall pieces are open behind it.</param>
        public BuildingCutter(CutSource core, CutSource skin, Vector3[] ground, float bottom, CutSource footprint, int maxPieces, int glass = -1) : this(core)
        {
            glassMaterial = glass;
            FindAxes();
            FindLevels(ground.Min(g => g.y), bottom);
            HangSkin(skin, core.submeshes.Length);
            CutWithin(maxPieces);
            for (int i = 0; i < footprint.submeshes[0].Length; i += 3)
            {
                var p = footprint.Triangle(0, i);
                if (p.Area() < 1e-4f) continue;
                Pad.Prism(new CutPolygon { normal = Vector3.up, v = p.v.Select(c => { c.p.y = GroundAt(c.p, ground); return c; }).ToList() }, Vector3.down * 2);
            }
        }

        /// <summary>Only finds the walls, for asking which windows belong to this building.</summary>
        public BuildingCutter(CutSource model)
        {
            Sort(model);
            FindPlanes();
        }

        // Seen from above
        static bool Over(CutPolygon q, Vector3 at)
        {
            int side = 0;
            for (int i = 0; i < q.v.Count; i++)
            {
                Vector3 a = q.v[i].p, b = q.v[(i + 1) % q.v.Count].p;
                float cross = (b.x - a.x) * (at.z - a.z) - (b.z - a.z) * (at.x - a.x);
                if (Mathf.Abs(cross) < 1e-4f) continue;
                int s = cross > 0 ? 1 : -1;
                if (side == 0) side = s; else if (side != s) return false;
            }
            return side != 0;
        }

        static float GroundAt(Vector3 p, Vector3[] ground)
        {
            float best = float.MaxValue, y = 0;
            foreach (var g in ground)
            {
                float d = (g.x - p.x) * (g.x - p.x) + (g.z - p.z) * (g.z - p.z);
                if (d < best) { best = d; y = g.y; }
            }
            return y;
        }

        // ---- reading the model
        void Sort(CutSource model)
        {
            var roofs = new List<CutPolygon>();
            var pitched = new Tier { y = float.MaxValue };
            for (int m = 0; m < model.submeshes.Length; m++)
                for (int i = 0; i < model.submeshes[m].Length; i += 3)
                {
                    var p = model.Triangle(m, i);
                    if (p.normal.magnitude < 1e-5f) continue;
                    // Cutting windows leaves hairline slivers, too thin to tell which way they face
                    float edge = Mathf.Max((p.v[1].p - p.v[0].p).magnitude, (p.v[2].p - p.v[1].p).magnitude, (p.v[0].p - p.v[2].p).magnitude);
                    if (p.normal.magnitude / edge < .004f) continue;
                    p.normal.Normalize();
                    if (Mathf.Abs(p.normal.y) < .1f) walls.Add(p);
                    else if (p.normal.y < 0) undersides.Add(p);
                    else if (p.normal.y > .98f) roofs.Add(p);
                    else { pitched.polys.Add(p); pitched.y = Mathf.Min(pitched.y, p.v.Min(c => c.p.y)); }
                }
            foreach (var r in roofs.OrderBy(r => r.v[0].p.y))
            {
                if (tiers.Count == 0 || r.v[0].p.y > tiers[tiers.Count - 1].y + .3f) tiers.Add(new Tier { y = r.v[0].p.y });
                tiers[tiers.Count - 1].polys.Add(r);
            }
            if (pitched.polys.Count > 0)
            {
                var same = tiers.Find(t => Mathf.Abs(t.y - pitched.y) < .3f);
                if (same != null) same.polys.AddRange(pitched.polys); else tiers.Add(pitched);
                tiers.Sort((s, t) => s.y.CompareTo(t.y));
            }
            if (tiers.Count == 0) throw new InvalidOperationException("no roof");
        }

        // The direction most of the wall length runs in, folded into a quarter turn
        void FindAxes()
        {
            float c = 0, s = 0;
            foreach (var w in walls)
            {
                float t = Mathf.Atan2(w.normal.x, w.normal.z) * 4, a = w.Area();
                c += Mathf.Cos(t) * a; s += Mathf.Sin(t) * a;
            }
            float yaw = Mathf.Atan2(s, c) / 4;
            Yaw = yaw * Mathf.Rad2Deg;
            ax = new Vector3(Mathf.Cos(yaw), 0, -Mathf.Sin(yaw));
            az = new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
            Extent = Bounds(tiers.SelectMany(t => t.polys));
        }

        Rect Bounds(IEnumerable<CutPolygon> polys)
        {
            float x0 = float.MaxValue, z0 = x0, x1 = float.MinValue, z1 = x1;
            foreach (var p in polys)
                foreach (var c in p.v)
                {
                    float x = Vector3.Dot(c.p, ax), z = Vector3.Dot(c.p, az);
                    x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); z0 = Mathf.Min(z0, z); z1 = Mathf.Max(z1, z);
                }
            return Rect.MinMaxRect(x0, z0, x1, z1);
        }

        // Every roof level is a floor level; taller gaps between them are divided into storeys
        void FindLevels(float ground, float bottom = float.MinValue)
        {
            var l = new List<float> { Mathf.Min(ground, tiers[0].y - .8f) };
            if (bottom > l[0] + 2 && bottom < tiers[0].y - .5f) l.Add(bottom);    // nothing but legs below
            foreach (var t in tiers)
            {
                float from = l[l.Count - 1];
                int n = Mathf.Max(1, Mathf.RoundToInt((t.y - from) / StoreyHeight));
                for (int i = 1; i < n; i++) l.Add(from + (t.y - from) * i / n);
                l.Add(t.y);
            }
            Levels = l.ToArray();
        }

        // ---- cutting
        const float WideBay = 13;                                                 // m: past this a floor comes down as great sheets
        const float Gain = .9f;                                                   // and so has to save a tenth of the pieces to be worth it
        void CutWithin(int most)
        {
            int before = int.MaxValue;
            counting = true;                                                      // most sizes are only tried for their number of pieces
            for (bay = FirstBay; ; bay *= 1.2f)
            {
                Pieces.Clear();
                Cut();
                if (Pieces.Count <= most || bay > WideBay && Pieces.Count > before * Gain || bay > 60) break;
                before = Pieces.Count;
            }
            counting = false;
            Pieces.Clear();
            Cut();
        }

        bool counting;                                                            // no shapes, only the pieces themselves

        void Cut()
        {
            int nx = Mathf.Max(1, Mathf.RoundToInt(Extent.width / bay)), nz = Mathf.Max(1, Mathf.RoundToInt(Extent.height / bay));
            Cell[,] below = null;
            Tier last = null;
            for (int f = 1; f < Levels.Length; f++)
            {
                var tier = tiers.First(t => t.y > Levels[f] - .01f);
                bool roof = Mathf.Abs(tier.y - Levels[f]) < .01f;
                var cells = tier == last ? Again(below, nx, nz) : Grid(tier.polys, nx, nz);
                last = tier;
                var columns = Columns(f, cells, below, nx, nz);
                for (int i = 0; i < nx; i++)
                    for (int k = 0; k < nz; k++)
                        if (cells[i, k] != null) Slab(f, cells[i, k], columns, i, k, roof);
                below = cells;
                slabs[f] = cells;
            }
            strays.Clear();
            CutWalls();
            if (counting) return;
            foreach (var s in strays) AttachByBay(s, nx, nz);
            foreach (var u in undersides) Undersides(u, nx, nz);
            foreach (var s in loose) AttachByBay(s, nx, nz);
        }

        readonly Dictionary<int, Cell[,]> slabs = new Dictionary<int, Cell[,]>();

        Cell[,] Grid(List<CutPolygon> polys, int nx, int nz)
        {
            var cells = new Cell[nx, nz];
            float dx = Extent.width / nx, dz = Extent.height / nz;
            foreach (var p in polys)
            {
                var b = Bounds(new[] { p });
                int i0 = Index(b.xMin - Extent.xMin, dx, nx), i1 = Index(b.xMax - Extent.xMin, dx, nx);
                int k0 = Index(b.yMin - Extent.yMin, dz, nz), k1 = Index(b.yMax - Extent.yMin, dz, nz);
                for (int i = i0; i <= i1; i++)
                {
                    var strip = Between(p, ax, i == 0 ? float.MinValue : Extent.xMin + i * dx, i == nx - 1 ? float.MaxValue : Extent.xMin + (i + 1) * dx);
                    if (strip == null) continue;
                    for (int k = k0; k <= k1; k++)
                    {
                        var part = Between(strip, az, k == 0 ? float.MinValue : Extent.yMin + k * dz, k == nz - 1 ? float.MaxValue : Extent.yMin + (k + 1) * dz);
                        if (part == null) continue;
                        (cells[i, k] ??= new Cell()).polys.Add(part);
                    }
                }
            }
            foreach (var c in cells)
                if (c != null) { c.rect = Bounds(c.polys); c.area = c.polys.Sum(p => p.Area()); }
            return cells;
        }

        // The storeys under one roof all have the same grid
        static Cell[,] Again(Cell[,] from, int nx, int nz)
        {
            var cells = new Cell[nx, nz];
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                    if (from[i, k] != null) cells[i, k] = new Cell { polys = from[i, k].polys, rect = from[i, k].rect, area = from[i, k].area };
            return cells;
        }

        static int Index(float at, float step, int n) => Mathf.Clamp(Mathf.FloorToInt(at / step), 0, n - 1);

        static CutPolygon Between(CutPolygon p, Vector3 axis, float lo, float hi)
        {
            if (lo > float.MinValue) p = p.Clip(axis, lo, false);
            if (p != null && hi < float.MaxValue) p = p.Clip(axis, hi, true);
            return p;
        }

        static IEnumerable<(int i, int k)> Around(int i, int k, int nx, int nz)
        {
            for (int a = i - 1; a <= i; a++)
                for (int b = k - 1; b <= k; b++)
                    if (a >= 0 && b >= 0 && a < nx && b < nz) yield return (a, b);
        }

        // Columns stand where grid lines cross, pulled in from the walls at the edges
        int[,] Columns(int f, Cell[,] cells, Cell[,] below, int nx, int nz)
        {
            var ids = new int[nx + 1, nz + 1];
            for (int i = 0; i <= nx; i++)
                for (int k = 0; k <= nz; k++)
                {
                    ids[i, k] = -1;
                    var near = Around(i, k, nx, nz).Where(c => cells[c.i, c.k] != null && cells[c.i, c.k].area > 3).ToList();
                    if (near.Count == 0) continue;
                    var best = near.OrderByDescending(c => cells[c.i, c.k].area).First();
                    Rect r = cells[best.i, best.k].rect;
                    var at = new Vector2(best.i < i ? r.xMax : r.xMin, best.k < k ? r.yMax : r.yMin);
                    if (near.Count < 4)
                    {
                        const float inset = .85f;
                        at.x = r.width < 2 * inset ? r.center.x : Mathf.Clamp(at.x, r.xMin + inset, r.xMax - inset);
                        at.y = r.height < 2 * inset ? r.center.y : Mathf.Clamp(at.y, r.yMin + inset, r.yMax - inset);
                        if (!Covered(cells[best.i, best.k], at)) at = Middle(cells[best.i, best.k]);
                    }
                    ids[i, k] = Column(f, at, f == 1 ? null : near.Where(c => below[c.i, c.k] != null).Select(c => below[c.i, c.k].slab));
                }
            return ids;
        }

        int Column(int f, Vector2 at, IEnumerable<int> on)
        {
            float y0 = Levels[f - 1], y1 = Levels[f] - SlabThickness;
            var p = new CutPiece
            {
                kind = PieceKind.Column, floor = f, yaw = Yaw, anchored = f == 1,
                center = ax * at.x + az * at.y + Vector3.up * ((y0 + y1) / 2), size = new Vector3(ColumnWidth, y1 - y0, ColumnWidth)
            };
            p.mesh.Box(p.size / 2);
            if (f > 1)
            {
                p.restsOn.AddRange(on.Where(s => s >= 0).Distinct());
                if (p.restsOn.Count == 0)
                {
                    int near = NearestSlab(f - 1, p.center);
                    if (near >= 0 && new Vector2(Pieces[near].center.x - p.center.x, Pieces[near].center.z - p.center.z).magnitude <= 10f)
                        p.restsOn.Add(near);
                }
            }
            Pieces.Add(p);
            return Pieces.Count - 1;
        }

        bool Covered(Cell c, Vector2 at)
        {
            foreach (var p in c.polys)
            {
                bool left = false, right = false;
                for (int i = 0; i < p.v.Count; i++)
                {
                    Vector3 a = p.v[i].p, b = p.v[(i + 1) % p.v.Count].p;
                    float x0 = Vector3.Dot(a, ax), z0 = Vector3.Dot(a, az), x1 = Vector3.Dot(b, ax), z1 = Vector3.Dot(b, az);
                    float s = (x1 - x0) * (at.y - z0) - (z1 - z0) * (at.x - x0);
                    if (s > 1e-4f) left = true; else if (s < -1e-4f) right = true;
                }
                if (!(left && right)) return true;
            }
            return false;
        }

        Vector2 Middle(Cell c)
        {
            var p = c.polys.OrderByDescending(q => q.Area()).First();
            Vector3 m = Vector3.zero;
            foreach (var q in p.v) m += q.p;
            m /= p.v.Count;
            return new Vector2(Vector3.Dot(m, ax), Vector3.Dot(m, az));
        }

        void Slab(int f, Cell cell, int[,] columns, int i, int k, bool roof)
        {
            float top = Levels[f];
            var p = new CutPiece { kind = PieceKind.Slab, floor = f, yaw = Yaw };
            Vector3 flat = ax * cell.rect.center.x + az * cell.rect.center.y;
            float high = roof ? cell.polys.Max(q => q.v.Max(c => c.p.y)) : top;
            p.center = flat + Vector3.up * ((high + top - SlabThickness) / 2);
            p.size = new Vector3(Mathf.Max(.2f, cell.rect.width), high - top + SlabThickness, Mathf.Max(.2f, cell.rect.height));
            var toLocal = Quaternion.Euler(0, -Yaw, 0);
            if (!counting) foreach (var q in cell.polys)
            {
                var local = new CutPolygon { material = roof ? q.material : CutMesh.Inner, normal = roof ? toLocal * q.normal : Vector3.up };
                foreach (var c in q.v)
                {
                    var d = c;
                    if (!roof) { d.p = PullIn(d.p); d.p.y = top; }
                    d.p = toLocal * (d.p - p.center);
                    local.v.Add(d);
                }
                if (local.Area() > 1e-4f) p.mesh.Prism(local, Vector3.down * SlabThickness);
            }
            if (p.mesh.verts.Count > 0)
            {
                Vector3 lo = p.mesh.verts[0], hi = lo;
                foreach (var v in p.mesh.verts) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
                p.solid = new Bounds((lo + hi) / 2, hi - lo);
            }
            foreach (var (a, b) in new[] { (i, k), (i + 1, k), (i, k + 1), (i + 1, k + 1) })
                if (columns[a, b] >= 0) p.restsOn.Add(columns[a, b]);
            if (p.restsOn.Count == 0)
            {
                int near = Nearest(f, PieceKind.Column, p.center);
                if (near >= 0 && new Vector2(Pieces[near].center.x - p.center.x, Pieces[near].center.z - p.center.z).magnitude <= 10f)
                    p.restsOn.Add(near);
            }
            if (p.restsOn.Count == 0)
            {
                int below = f == 1 ? -1 : NearestSlab(f - 1, p.center);
                if (below >= 0 && new Vector2(Pieces[below].center.x - p.center.x, Pieces[below].center.z - p.center.z).magnitude > 10f) below = -1;
                p.restsOn.Add(Column(f, Middle(cell), below < 0 ? System.Array.Empty<int>() : new[] { below }));
            }
            p.minSupport = p.restsOn.Count >= 3 ? 2 : 1;                          // a full bay stays up on two of its four columns
            Pieces.Add(p);
            cell.slab = Pieces.Count - 1;
        }

        // Inner floors stop short of the outside walls so they never show through them
        Vector3 PullIn(Vector3 p)
        {
            if (pulled.TryGetValue(p, out var moved)) return moved;
            edges ??= planes.SelectMany(plane => plane.polys.Select(w =>
            {
                var along = new Vector3(w.normal.z, 0, -w.normal.x);
                return new Edge
                {
                    at = w.v[0].p, normal = w.normal, along = along, back = WallThickness + .01f + Mathf.Min(plane.recess, 1.5f),
                    lo = w.v.Min(c => Vector3.Dot(c.p, along)), hi = w.v.Max(c => Vector3.Dot(c.p, along))
                };
            })).ToArray();
            moved = p;
            for (int i = 0; i < edges.Length; i++)
            {
                ref var w = ref edges[i];
                if (Mathf.Abs(Vector3.Dot(p - w.at, w.normal)) > .03f || Vector3.Dot(moved - w.at, w.normal) < -.05f) continue;
                float s = Vector3.Dot(p, w.along);
                if (s > w.lo - .03f && s < w.hi + .03f) moved -= w.normal * w.back;
            }
            return pulled[p] = moved;
        }

        struct Edge { public Vector3 at, normal, along; public float lo, hi, back; }
        Edge[] edges;                                                             // every triangle of the walls, as PullIn needs it
        readonly Dictionary<Vector3, Vector3> pulled = new Dictionary<Vector3, Vector3>();   // the storeys share their corners

        class Plane { public float recess; public Rect[] spans; public Vector3 n, along; public float offset; public List<CutPolygon> polys = new List<CutPolygon>(), detail = new List<CutPolygon>(); }

        readonly List<Plane> planes = new List<Plane>();

        void FindPlanes()
        {
            foreach (var w in walls)
            {
                float offset = Vector3.Dot(w.v[0].p, w.normal);
                var plane = planes.Find(q => Vector3.Dot(q.n, w.normal) > .9998f && w.v.All(c => Mathf.Abs(Vector3.Dot(c.p, q.n) - q.offset) < .05f));
                if (plane == null) planes.Add(plane = new Plane { n = w.normal, offset = offset, along = new Vector3(w.normal.z, 0, -w.normal.x).normalized });
                plane.polys.Add(w);
            }
        }

        /// <summary>A window or a strip of trim: triangles that share corners.</summary>
        public class DetailUnit
        {
            public readonly List<(int submesh, int triangle, CutPolygon polygon)> parts = new List<(int, int, CutPolygon)>();
            public Vector3 front, mid;                                            // which way it faces (zero if closed all round) and its middle
        }

        public static List<DetailUnit> Units(CutSource s)
        {
            var parent = new List<int>();
            int Root(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            var corner = new Dictionary<Vector3Int, int>();
            var all = new List<(int, int, CutPolygon)>();
            for (int m = 0; m < s.submeshes.Length; m++)
                for (int i = 0; i < s.submeshes[m].Length / 3; i++)
                {
                    var t = s.Triangle(m, i * 3);
                    int me = all.Count;
                    all.Add((m, i, t));
                    parent.Add(me);
                    foreach (var c in t.v)
                    {
                        var key = Vector3Int.RoundToInt(c.p * 500);
                        if (corner.TryGetValue(key, out int other)) parent[Root(me)] = Root(other); else corner[key] = me;
                    }
                }
            var units = new Dictionary<int, DetailUnit>();
            for (int n = 0; n < all.Count; n++)
            {
                int root = Root(n);
                if (!units.TryGetValue(root, out var u)) units[root] = u = new DetailUnit();
                u.parts.Add(all[n]);
                var t = all[n].Item3;
                u.front += t.normal;
                u.mid += (t.v[0].p + t.v[1].p + t.v[2].p) / 3;
            }
            foreach (var u in units.Values)
            {
                u.mid /= u.parts.Count;
                u.front = u.front.magnitude > 1e-3f ? u.front.normalized : Vector3.zero;
            }
            return units.Values.ToList();
        }

        /// <summary>How badly a unit fits this building's walls: infinity if it is on none of them.</summary>
        public float Fit(DetailUnit u) { Match(u, out float fit); return fit; }

        // The closest wall it lies along without facing away from it. The model places some up to a metre off their wall.
        Plane Match(DetailUnit u, out float fit, float reach = 0)
        {
            Plane best = null;
            fit = float.PositiveInfinity;
            foreach (var plane in planes)
            {
                float facing = Vector3.Dot(u.front, plane.n), off = Mathf.Abs(Vector3.Dot(u.mid, plane.n) - plane.offset), d = off + (1 - facing) * .5f;
                if (facing < -.3f || off > 1.3f || d >= fit) continue;
                plane.spans ??= plane.polys.Select(p => Rect.MinMaxRect(
                    p.v.Min(c => Vector3.Dot(c.p, plane.along)) - .3f, p.v.Min(c => c.p.y) - .3f, p.v.Max(c => Vector3.Dot(c.p, plane.along)) + .3f, p.v.Max(c => c.p.y) + .3f)).ToArray();
                var at = new Vector2(Vector3.Dot(u.mid, plane.along), u.mid.y);
                if (plane.spans.Any(r => at.x > r.xMin - reach && at.x < r.xMax + reach && at.y > r.yMin - reach && at.y < r.yMax + reach)) { best = plane; fit = d; }
            }
            return best;
        }

        /// <summary>Whether a unit is above the footprint or within a step of its edge.</summary>
        public bool Over(DetailUnit u)
        {
            const float margin = 1.5f;
            var at = new Vector2(u.mid.x, u.mid.z);
            foreach (var p in tiers.SelectMany(t => t.polys))
            {
                bool left = false, right = false;
                for (int i = 0; i < p.v.Count; i++)
                {
                    Vector3 p0 = p.v[i].p, p1 = p.v[(i + 1) % p.v.Count].p;
                    Vector2 a = new Vector2(p0.x, p0.z), ab = new Vector2(p1.x, p1.z) - a;
                    float side = ab.x * (at.y - a.y) - ab.y * (at.x - a.x);
                    if (side > 0) left = true; else if (side < 0) right = true;
                    float t = ab.sqrMagnitude < 1e-6f ? 0 : Mathf.Clamp01(Vector2.Dot(at - a, ab) / ab.sqrMagnitude);
                    if ((a + ab * t - at).sqrMagnitude < margin * margin) return true;
                }
                if (!(left && right)) return true;
            }
            return false;
        }

        void HangDetail(CutSource detail, int firstMaterial)
        {
            foreach (var unit in Units(detail))
            {
                var plane = Match(unit, out _) ?? Match(unit, out _, 2.2f);       // glass in a wide opening is far from any wall
                foreach (var (m, _, t) in unit.parts)
                {
                    t.normal = t.normal.magnitude < 1e-7f ? Vector3.up : t.normal.normalized;
                    t.material = firstMaterial + m;
                    (plane != null ? plane.detail : undersides).Add(t);           // on no wall, such as a canopy and its columns: goes with the nearest floor or roof
                }
            }
        }

        // ---- the real surface of a landmark
        readonly List<CutPolygon> loose = new List<CutPolygon>();                 // what hangs on no wall: roofs, parapets, roof equipment

        void HangSkin(CutSource skin, int firstMaterial)
        {
            const float step = 6f;
            var panels = new Dictionary<(Vector3Int, int, int, int), List<CutPolygon>>();
            for (int m = 0; m < skin.submeshes.Length; m++)
                for (int i = 0; i < skin.submeshes[m].Length; i += 3)
                {
                    var t = skin.Triangle(m, i);
                    if (t.normal.magnitude < 1e-7f) continue;
                    t.normal.Normalize();
                    t.material = firstMaterial + m;
                    if (Mathf.Abs(t.normal.y) > .5f)
                    {
                        foreach (var strip in Dice(t, ax, Extent.xMin, step))
                            foreach (var part in Dice(strip, az, Extent.yMin, step))
                                if (part.Area() > 1.5f || !Hang(part)) loose.Add(part);   // sills go with the wall, roofs do not
                    }
                    else
                    {
                        var along = new Vector3(t.normal.z, 0, -t.normal.x).normalized;
                        foreach (var strip in Dice(t, along, 0, step))
                            for (int f = 1; f < Levels.Length; f++)
                            {
                                var part = Between(strip, Vector3.up, f == 1 ? float.MinValue : Levels[f - 1], f == Levels.Length - 1 ? float.MaxValue : Levels[f]);
                                if (part == null) continue;
                                var key = (Vector3Int.RoundToInt(t.normal * 50), Mathf.RoundToInt(Vector3.Dot(t.v[0].p, t.normal) * 10),
                                    Mathf.FloorToInt(part.v.Average(c => Vector3.Dot(c.p, along)) / step), f);
                                if (!panels.TryGetValue(key, out var panel)) panels[key] = panel = new List<CutPolygon>();
                                panel.Add(part);
                            }
                    }
                }
            // The triangles of one panel go together: one each on a wall and on a floor leaves half of it standing as a tooth
            foreach (var panel in panels.Values)
                if (!Hang(panel)) foreach (var part in panel) if (!Hang(part)) loose.Add(part);
        }

        static IEnumerable<CutPolygon> Dice(CutPolygon p, Vector3 axis, float from, float step)
        {
            float lo = p.v.Min(c => Vector3.Dot(c.p, axis)), hi = p.v.Max(c => Vector3.Dot(c.p, axis));
            int i0 = Mathf.FloorToInt((lo - from) / step), i1 = Mathf.FloorToInt((hi - from) / step);
            if (i0 == i1) { yield return p; yield break; }
            for (int i = i0; i <= i1; i++)
            {
                var part = Between(p, axis, i == i0 ? float.MinValue : from + i * step, i == i1 ? float.MaxValue : from + (i + 1) * step);
                if (part != null) yield return part;
            }
        }

        // How far a wall has to step back to stay behind this bit of surface, such as glass set deep in its opening
        const float Deepest = 3f, Clearance = .04f;
        static float Recess(CutPolygon t, Plane plane) => Mathf.Max(0, Clearance - t.v.Min(c => Vector3.Dot(c.p, plane.n) - plane.offset));

        // Hangs a bit of surface on the nearest wall behind it
        bool Hang(CutPolygon t) => Hang(new List<CutPolygon> { t });

        bool Hang(List<CutPolygon> panel)
        {
            Plane best = null;
            float bestD = float.PositiveInfinity, area = 0;
            var t = panel[0];
            Vector3 mid = Vector3.zero;
            foreach (var p in panel)
            {
                Vector3 m = Vector3.zero;
                foreach (var c in p.v) m += c.p;
                float a = p.Area();
                mid += m / p.v.Count * a;
                area += a;
            }
            mid /= area;
            foreach (var plane in planes)
            {
                float facing = Vector3.Dot(t.normal, plane.n), off = Vector3.Dot(mid, plane.n) - plane.offset, d = Mathf.Abs(off) + (1 - facing) * .7f;
                if (facing < -.3f || off < -Deepest || off > 2.2f || d >= bestD) continue;
                plane.spans ??= plane.polys.Select(p => Rect.MinMaxRect(
                    p.v.Min(c => Vector3.Dot(c.p, plane.along)) - 1.2f, p.v.Min(c => c.p.y) - .5f, p.v.Max(c => Vector3.Dot(c.p, plane.along)) + 1.2f, p.v.Max(c => c.p.y) + .3f)).ToArray();
                var at = new Vector2(Vector3.Dot(mid, plane.along), mid.y);
                if (plane.spans.Any(r => r.Contains(at))) { best = plane; bestD = d; }
            }
            if (best == null) return false;
            best.detail.AddRange(panel);
            if (Vector3.Dot(t.normal, best.n) > .7f) foreach (var p in panel) best.recess = Mathf.Max(best.recess, Recess(p, best));
            return true;
        }

        const float Overhang = 1.5f;                                              // m that trim may stick out past the wall piece it hangs on
        readonly List<CutPolygon> strays = new List<CutPolygon>();                // trim too far from every piece of its wall

        // Goes with the floor or roof that is nearest, sideways above all
        void AttachLoose(CutPolygon t)
        {
            Vector3 mid = Vector3.zero;
            foreach (var c in t.v) mid += c.p;
            mid /= t.v.Count;
            float x = Vector3.Dot(mid, ax), z = Vector3.Dot(mid, az), bestD = float.MaxValue;
            if (Mathf.Abs(t.normal.y) < .5f)
            {
                // Upright: all of a storey stands on the floor at its foot. By their own middles the two triangles of a panel would part, and one be left as a tooth.
                int f = 1;
                while (f < Levels.Length && Levels[f] <= mid.y) f++;
                mid.y = Levels[f - 1];
            }
            int best = -1;
            foreach (var level in slabs)
                foreach (var c in level.Value)
                {
                    if (c == null || c.slab < 0) continue;
                    float dx = Mathf.Max(0, Mathf.Max(c.rect.xMin - x, x - c.rect.xMax)), dz = Mathf.Max(0, Mathf.Max(c.rect.yMin - z, z - c.rect.yMax));
                    float d = Mathf.Sqrt(dx * dx + dz * dz) + Mathf.Abs(Levels[level.Key] - mid.y) * .4f;
                    if (d < bestD) { bestD = d; best = c.slab; }
                }
            if (best < 0) best = NearestAnyPiece(mid);
            if (best < 0) return;
            var p = Pieces[best];
            var toLocal = Quaternion.Euler(0, -p.yaw, 0);
            var hung = new CutPolygon { material = t.material, normal = toLocal * t.normal, v = t.v.Select(c => { c.p = toLocal * (c.p - p.center); c.n = toLocal * c.n; return c; }).ToList() };
            p.mesh.Face(hung.v, hung.normal, hung.material);
            if (p.kind == PieceKind.Slab) p.detail.Add(hung);                        // a wall's detail is cut up again for its fragments
        }

        void CutWalls()
        {
            foreach (var plane in planes)
            {
                var runs = Runs(plane);
                var byRun = counting ? null : plane.detail.ToLookup(d =>
                {
                    float at = d.v.Average(c => Vector3.Dot(c.p, plane.along));
                    return runs.OrderBy(r => Mathf.Max(r.x - at, at - r.y)).First();
                });
                foreach (var run in runs)
                {
                    int n = Mathf.Max(1, Mathf.RoundToInt((run.y - run.x) / Mathf.Max(WallBay, bay * .75f)));
                    float w = (run.y - run.x) / n;
                    for (int i = 0; i < n; i++)
                    {
                        float s0 = run.x + i * w, s1 = s0 + w;
                        var strip = plane.polys.Select(p => Between(p, plane.along, s0, s1)).Where(p => p != null).ToList();
                        var column = new List<CutPiece>();
                        for (int f = 1; f < Levels.Length; f++)
                        {
                            if (counting) { if (strip.Any(p => OnFloor(p, f) != null)) Wall(f, plane, strip); continue; }
                            var part = Wall(f, plane, strip.Select(p => OnFloor(p, f)).Where(p => p != null).ToList());
                            if (part != null) column.Add(part);
                        }
                        if (counting) continue;
                        float from = i == 0 ? s0 - Overhang : s0, to = i == n - 1 ? s1 + Overhang : s1;
                        var hung = byRun[run].Select(p => Between(p, plane.along, from, to)).Where(p => p != null).ToList();
                        if (i == 0) strays.AddRange(byRun[run].Select(p => p.Clip(plane.along, from, true)).Where(p => p != null));
                        if (i == n - 1) strays.AddRange(byRun[run].Select(p => p.Clip(plane.along, to, false)).Where(p => p != null));
                        var share = column.Select(_ => new List<CutPolygon>()).ToArray();
                        foreach (var p in hung)
                            for (int f = 1; f < Levels.Length; f++)
                            {
                                var band = Between(p, Vector3.up, f == 1 ? float.MinValue : Levels[f - 1], f == Levels.Length - 1 ? float.MaxValue : Levels[f]);
                                if (band == null) continue;
                                int on = column.FindIndex(c => c.floor == f);
                                float y = band.v.Average(c => c.p.y);
                                if (on < 0 && y < Levels[f - 1] + Overhang) on = column.FindIndex(c => c.floor == f - 1);
                                if (on < 0 && y > Levels[f] - Overhang) on = column.FindIndex(c => c.floor == f + 1);
                                if (on < 0) strays.Add(band); else share[on].Add(band);
                            }
                        for (int c = 0; c < column.Count; c++)
                        {
                            var part = column[c];
                            var turn = Quaternion.Euler(0, -part.yaw, 0);
                            var mine = share[c];
                            if (plane.recess > 0) part.center -= plane.n * mine.Where(p => Vector3.Dot(p.normal, plane.n) > .7f).Select(p => Recess(p, plane)).DefaultIfEmpty(0).Max();
                            foreach (var p in mine)
                            {
                                var d = p;
                                d = new CutPolygon { material = d.material, normal = turn * d.normal, v = d.v.Select(x => { x.p = turn * (x.p - part.center); x.n = turn * x.n; return x; }).ToList() };
                                part.detail.Add(d);
                                part.mesh.Face(d.v, d.normal, d.material);
                            }
                            if (glassMaterial >= 0) OpenGlass(part);
                        }
                    }
                }
            }
        }

        const float GlassBorder = .12f;

        /// <summary>
        /// Takes the glass hung on a wall piece out of the wall behind it, looking straight along the wall's normal.
        /// The piece keeps its size and place; a border of wall is always left all round so it stays in one piece.
        /// </summary>
        void OpenGlass(CutPiece part)
        {
            float hx = part.size.x / 2 - GlassBorder, hy = part.size.y / 2 - GlassBorder;
            if (hx <= 0 || hy <= 0) return;
            var outer = part.outer;
            bool changed = false;
            foreach (var g in part.detail)
            {
                if (g.material != glassMaterial || g.normal.z < .9f) continue;
                var shape = g.Clip(Vector3.right, -hx, false)?.Clip(Vector3.right, hx, true)?.Clip(Vector3.up, -hy, false)?.Clip(Vector3.up, hy, true);
                if (shape == null) continue;
                Vector2 mid = Vector2.zero, lo = new Vector2(shape.v[0].p.x, shape.v[0].p.y), hi = lo;
                foreach (var c in shape.v) { var q = new Vector2(c.p.x, c.p.y); mid += q / shape.v.Count; lo = Vector2.Min(lo, q); hi = Vector2.Max(hi, q); }
                var sides = new List<(Vector3, float, bool)>();
                for (int k = 0; k < shape.v.Count; k++)
                {
                    Vector2 a = new Vector2(shape.v[k].p.x, shape.v[k].p.y), e = new Vector2(shape.v[(k + 1) % shape.v.Count].p.x, shape.v[(k + 1) % shape.v.Count].p.y) - a;
                    if (e.magnitude < 1e-4f) continue;
                    var m = new Vector2(e.y, -e.x).normalized;
                    float limit = Vector2.Dot(m, a);
                    sides.Add((new Vector3(m.x, m.y, 0), limit, Vector2.Dot(m, mid) < limit));
                }
                if (sides.Count < 3) continue;
                var side = sides.ToArray();
                var next = new List<CutPolygon>(outer.Count + 4);
                foreach (var q in outer)
                {
                    float x0 = q.v.Min(c => c.p.x), x1 = q.v.Max(c => c.p.x), y0 = q.v.Min(c => c.p.y), y1 = q.v.Max(c => c.p.y);
                    if (x1 <= lo.x || x0 >= hi.x || y1 <= lo.y || y0 >= hi.y) { next.Add(q); continue; }
                    var left = new List<CutPolygon>();
                    Take(q, side, left);
                    if (left.Sum(p => p.Area()) > q.Area() - 1e-4f) { next.Add(q); continue; }   // the glass misses it
                    changed = true;
                    foreach (var p in left) if (!Hairline(p)) next.Add(p);
                }
                outer = next;
            }
            if (!changed || outer.Count == 0) return;
            part.outer = outer;
            part.opened = true;
            part.mesh = new CutMesh();
            foreach (var p in outer) part.mesh.Prism(p, Vector3.back * WallThickness);
            foreach (var d in part.detail) part.mesh.Face(d.v, d.normal, d.material);
        }

        // Cutting leaves slivers too thin to tell which way they face, as in Sort
        static bool Hairline(CutPolygon p)
        {
            float edge = 0;
            for (int i = 0; i < p.v.Count; i++) edge = Mathf.Max(edge, (p.v[(i + 1) % p.v.Count].p - p.v[i].p).magnitude);
            return p.Area() * 2 / Mathf.Max(edge, 1e-6f) < .004f;
        }

        /// <summary>Adds the parts of a polygon outside a convex shape, which is given by its sides.</summary>
        public static void Take(CutPolygon p, (Vector3 axis, float limit, bool below)[] sides, List<CutPolygon> outside)
        {
            foreach (var (axis, limit, below) in sides)
            {
                var o = p.Clip(axis, limit, !below);
                if (o != null) outside.Add(o);
                p = p.Clip(axis, limit, below);
                if (p == null) return;
            }
        }

        // Stretches of one wall plane without gaps
        static List<Vector2> Runs(Plane plane)
        {
            var runs = new List<Vector2>();
            foreach (var r in plane.polys.Select(p => new Vector2(p.v.Min(c => Vector3.Dot(c.p, plane.along)), p.v.Max(c => Vector3.Dot(c.p, plane.along)))).OrderBy(r => r.x))
            {
                if (runs.Count > 0 && r.x < runs[runs.Count - 1].y + .05f) runs[runs.Count - 1] = new Vector2(runs[runs.Count - 1].x, Mathf.Max(runs[runs.Count - 1].y, r.y));
                else runs.Add(r);
            }
            return runs;
        }

        // A wall that starts just under a floor level belongs to the storey above it; the sliver would otherwise hang there alone
        CutPolygon OnFloor(CutPolygon p, int f)
        {
            const float sliver = .4f;
            float foot = float.MaxValue;
            for (int i = 0; i < p.v.Count; i++) foot = Mathf.Min(foot, p.v[i].p.y);
            float lo = f == 1 ? float.MinValue : Levels[f - 1], hi = f == Levels.Length - 1 ? float.MaxValue : Levels[f];
            if (foot > hi - sliver) return null;
            if (foot > lo - sliver) lo = float.MinValue;
            return Between(p, Vector3.up, lo, hi);
        }

        CutPiece Wall(int f, Plane plane, List<CutPolygon> polys)
        {
            if (polys.Count == 0) return null;
            if (counting) { Pieces.Add(new CutPiece { kind = PieceKind.Facade, floor = f }); return Pieces[Pieces.Count - 1]; }
            float y0 = polys.Min(p => p.v.Min(c => c.p.y)), y1 = polys.Max(p => p.v.Max(c => c.p.y));
            float s0 = polys.Min(p => p.v.Min(c => Vector3.Dot(c.p, plane.along))), s1 = polys.Max(p => p.v.Max(c => Vector3.Dot(c.p, plane.along)));
            var piece = new CutPiece
            {
                kind = PieceKind.Facade, floor = f, yaw = Mathf.Atan2(plane.n.x, plane.n.z) * Mathf.Rad2Deg, anchored = f == 1 && y0 < Levels[0] + 1.5f,
                center = plane.n * (plane.offset - WallThickness / 2) + plane.along * ((s0 + s1) / 2) + Vector3.up * ((y0 + y1) / 2),
                size = new Vector3(s1 - s0, y1 - y0, WallThickness), outer = new List<CutPolygon>()
            };
            var toLocal = Quaternion.Euler(0, -piece.yaw, 0);
            foreach (var p in polys)
            {
                var local = new CutPolygon { material = p.material, normal = Vector3.forward };
                foreach (var c in p.v) { var d = c; d.p = toLocal * (c.p - piece.center); local.v.Add(d); }
                piece.outer.Add(local);
                piece.mesh.Prism(local, Vector3.back * WallThickness);
            }
            if (!piece.anchored)
            {
                Vector3 inside = piece.center - plane.n * .5f;
                int on = NearestSlab(Mathf.Max(1, f - 1), inside);
                if (on < 0) on = NearestSlabAnyFloor(inside);
                if (on < 0) piece.anchored = true; else piece.restsOn.Add(on);
            }
            Pieces.Add(piece);
            return piece;
        }

        // One bay at a time: a whole one would swing about in the sky on the single slab it hangs from
        void Undersides(CutPolygon u, int nx, int nz)
        {
            if (u.v.Max(c => c.p.y) < Levels[0] + .6f) return;                    // the bottom of the model, on the ground
            AttachByBay(u, nx, nz);
        }

        void AttachByBay(CutPolygon u, int nx, int nz)
        {
            foreach (var cell in Grid(new List<CutPolygon> { u }, nx, nz))
                if (cell != null) foreach (var part in cell.polys) AttachLoose(part);
        }

        int NearestSlabAnyFloor(Vector3 at)
        {
            int best = -1; float bestD = float.MaxValue;
            float x = Vector3.Dot(at, ax), z = Vector3.Dot(at, az);
            foreach (var kv in slabs)
            {
                if (kv.Value == null) continue;
                foreach (var c in kv.Value)
                {
                    if (c == null || c.slab < 0) continue;
                    float dx = Mathf.Max(0, Mathf.Max(c.rect.xMin - x, x - c.rect.xMax)), dz = Mathf.Max(0, Mathf.Max(c.rect.yMin - z, z - c.rect.yMax));
                    float d = dx * dx + dz * dz + Mathf.Abs(Levels[kv.Key] - at.y) * .25f;
                    if (d < bestD) { bestD = d; best = c.slab; }
                }
            }
            return best;
        }

        int NearestAnyPiece(Vector3 at)
        {
            int best = -1; float bestD = float.MaxValue;
            for (int i = 0; i < Pieces.Count; i++)
            {
                float d = (Pieces[i].center - at).sqrMagnitude;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        int NearestSlab(int f, Vector3 at)
        {
            if (!slabs.TryGetValue(f, out var grid) || grid == null) return -1;
            int best = -1; float bestD = float.MaxValue;
            float x = Vector3.Dot(at, ax), z = Vector3.Dot(at, az);
            foreach (var c in grid)
            {
                if (c == null || c.slab < 0) continue;
                float dx = Mathf.Max(0, Mathf.Max(c.rect.xMin - x, x - c.rect.xMax)), dz = Mathf.Max(0, Mathf.Max(c.rect.yMin - z, z - c.rect.yMax));
                float d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = c.slab; }
            }
            return best;
        }

        int Nearest(int f, PieceKind kind, Vector3 at)
        {
            int best = -1; float bestD = float.MaxValue;
            for (int i = 0; i < Pieces.Count; i++)
                if (Pieces[i].floor == f && Pieces[i].kind == kind && (Pieces[i].center - at).sqrMagnitude < bestD) { bestD = (Pieces[i].center - at).sqrMagnitude; best = i; }
            return best;
        }

        // ---- fragments
        public class Fragment { public int x, y; public Vector3 center, size; public List<CutPolygon> outer = new List<CutPolygon>(), detail; }

        /// <summary>Breaks a wall into about 20 uneven chunks. The grid lines wander, so the cracks are not straight.</summary>
        public static List<Fragment> Shatter(CutPiece wall, int seed, out int columns, out int rows, bool keepDetail = false)
        {
            var rnd = new System.Random(seed);
            float w = wall.size.x, h = wall.size.y;
            int nx = Mathf.Clamp(Mathf.RoundToInt(w / .85f), 1, 7), ny = Mathf.Clamp(Mathf.RoundToInt(h / .85f), 1, 6);
            while (nx * ny > 24) { if (w / nx < h / ny) nx--; else ny--; }
            var node = new Vector3[nx + 1, ny + 1];
            for (int i = 0; i <= nx; i++)
                for (int k = 0; k <= ny; k++)
                {
                    float jx = i == 0 || i == nx ? 0 : (float)rnd.NextDouble() * .5f - .25f, jy = k == 0 || k == ny ? 0 : (float)rnd.NextDouble() * .5f - .25f;
                    node[i, k] = new Vector3((i + jx) * w / nx - w / 2, (k + jy) * h / ny - h / 2, 0);
                }
            var list = new List<Fragment>();
            var stray = new List<CutPolygon>();                                   // detail over cells that have no wall
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < ny; k++)
                {
                    var q = new[] { node[i, k], node[i + 1, k], node[i + 1, k + 1], node[i, k + 1] };
                    var f = new Fragment { x = i, y = k };
                    CutPolygon Inside(CutPolygon part)
                    {
                        for (int e = 0; e < 4 && part != null; e++)
                        {
                            if (e == 0 && k == 0 || e == 1 && i == nx - 1 || e == 2 && k == ny - 1 || e == 3 && i == 0) continue;   // wall's own edge
                            Vector3 d = q[(e + 1) % 4] - q[e], outward = new Vector3(d.y, -d.x, 0).normalized;
                            part = part.Clip(outward, Vector3.Dot(q[e], outward), true);
                        }
                        return part;
                    }
                    f.outer = wall.outer.Select(Inside).Where(p => p != null).ToList();
                    if (f.outer.Count == 0) { if (keepDetail) stray.AddRange(wall.detail.Select(Inside).Where(p => p != null)); continue; }
                    f.detail = wall.detail.Select(Inside).Where(p => p != null).ToList();
                    Vector3 lo = f.outer[0].v[0].p, hi = lo;
                    foreach (var p in f.outer) foreach (var c in p.v) { lo = Vector3.Min(lo, c.p); hi = Vector3.Max(hi, c.p); }
                    f.center = new Vector3((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, 0);
                    f.size = new Vector3(hi.x - lo.x, hi.y - lo.y, WallThickness);
                    list.Add(f);
                }
            if (keepDetail && list.Count > 0)
            {
                // Glass over little or no wall goes with the nearest fragment that has wall
                const float little = .1f;
                var area = list.Select(f => f.outer.Sum(p => p.Area())).ToList();
                var solid = Enumerable.Range(0, list.Count).Where(i => area[i] >= little).DefaultIfEmpty(Enumerable.Range(0, list.Count).OrderByDescending(i => area[i]).First()).ToList();
                Fragment Nearest(Vector3 at) => list[solid.OrderBy(i => ((Vector2)(list[i].center - at)).sqrMagnitude).First()];
                for (int i = 0; i < list.Count; i++)
                    if (!solid.Contains(i) && list[i].detail.Count > 0) { stray.AddRange(list[i].detail); list[i].detail = new List<CutPolygon>(); }
                foreach (var d in stray)
                {
                    Vector3 mid = Vector3.zero;
                    foreach (var c in d.v) mid += c.p / d.v.Count;
                    Nearest(mid).detail.Add(d);
                }
            }
            columns = nx; rows = ny;
            return list;
        }
    }
}
