using System;
using System.Collections.Generic;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Builds a machine's bodywork from plates, drums and bent plate girders, then welds each moving part into one mesh per paint.</summary>
    internal sealed class MachineParts : IDisposable
    {
        readonly Dictionary<Color, Material> paints = new(); readonly List<Mesh> made = new(); Mesh cube, drum;
        public Material Paint(Color c) { if (!paints.TryGetValue(c, out var m)) paints[c] = m = new Material(Resources.Load<Shader>("Dirt/D8Finish")) { color = c }; return m; }
        static Mesh Shape(PrimitiveType t) { var g = GameObject.CreatePrimitive(t); var m = g.GetComponent<MeshFilter>().sharedMesh; UnityEngine.Object.DestroyImmediate(g); return m; }
        public Transform Mesh(Transform parent, Mesh m, Vector3 at, Quaternion turn, Vector3 size, Color c)
        {
            var g = new GameObject("Part"); g.transform.SetParent(parent, false); g.transform.SetLocalPositionAndRotation(at, turn); g.transform.localScale = size; g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = Paint(c); return g.transform;
        }
        public Transform Box(Transform parent, Vector3 at, Vector3 size, Color c, Quaternion? turn = null) => Mesh(parent, cube ? cube : cube = Shape(PrimitiveType.Cube), at, turn ?? Quaternion.identity, size, c);
        /// <summary>Round bar between two points.</summary>
        public Transform Rod(Transform parent, Vector3 a, Vector3 b, float thick, Color c) { var t = Mesh(parent, drum ? drum : drum = Shape(PrimitiveType.Cylinder), default, Quaternion.identity, Vector3.one, c); Between(t, a, b, thick); return t; }
        public static void Between(Transform t, Vector3 a, Vector3 b, float thick) { t.localPosition = (a + b) / 2; t.localRotation = Quaternion.FromToRotation(Vector3.up, b - a); t.localScale = new Vector3(thick, (b - a).magnitude / 2, thick); }
        public void Pipe(Transform parent, float thick, Color c, params Vector3[] way) { for (int i = 1; i < way.Length; i++) { var d = (way[i] - way[i - 1]).normalized * thick * .2f; Rod(parent, way[i - 1] - d, way[i] + d, thick, c); } }

        readonly List<Vector3> p = new(), n = new(); readonly List<int> tri = new();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            var normal = Vector3.Cross(b - a, c - a); if (normal.sqrMagnitude < 1e-10f) normal = Vector3.Cross(c - a, d - a); if (normal.sqrMagnitude < 1e-10f) return; normal.Normalize(); if (Vector3.Dot(normal, outward) < 0) { (b, d) = (d, b); normal = -normal; }
            int i = p.Count; p.AddRange(new[] { a, b, c, d }); for (int k = 0; k < 4; k++) n.Add(normal); tri.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        Mesh Finish(string name) { var m = new Mesh { name = name }; m.SetVertices(p); m.SetNormals(n); m.SetTriangles(tri, 0); m.RecalculateBounds(); made.Add(m); p.Clear(); n.Clear(); tri.Clear(); return m; }
        /// <summary>A plate girder: at each station (z, lower y, upper y, half width).</summary>
        public Transform Girder(Transform parent, Color c, float x, params Vector4[] s)
        {
            Vector3 P(int i, int side, bool upper) => new(x + side * s[i].w, upper ? s[i].z : s[i].y, s[i].x);
            for (int i = 1; i < s.Length; i++)
            {
                int o = i - 1; foreach (int side in new[] { -1, 1 }) Quad(P(o, side, false), P(o, side, true), P(i, side, true), P(i, side, false), Vector3.right * side);
                Quad(P(o, -1, true), P(o, 1, true), P(i, 1, true), P(i, -1, true), Vector3.up); Quad(P(o, -1, false), P(o, 1, false), P(i, 1, false), P(i, -1, false), Vector3.down);
            }
            int e = s.Length - 1; Quad(P(0, -1, false), P(0, 1, false), P(0, 1, true), P(0, -1, true), Vector3.back); Quad(P(e, -1, false), P(e, 1, false), P(e, 1, true), P(e, -1, true), Vector3.forward);
            return Mesh(parent, Finish("Girder"), default, Quaternion.identity, Vector3.one, c);
        }
        /// <summary>A convex outline seen from above (x, z), between two heights.</summary>
        public Transform Slab(Transform parent, Color c, float low, float high, params Vector2[] o)
        {
            var mid = Vector2.zero; foreach (var v in o) mid += v / o.Length; Vector3 P(Vector2 v, float y) => new(v.x, y, v.y);
            for (int i = 0; i < o.Length; i++) { var a = o[i]; var b = o[(i + 1) % o.Length]; var w = (a + b) / 2 - mid; Quad(P(a, low), P(b, low), P(b, high), P(a, high), new Vector3(w.x, 0, w.y)); Quad(P(mid, high), P(a, high), P(b, high), P(b, high), Vector3.up); Quad(P(mid, low), P(a, low), P(b, low), P(b, low), Vector3.down); }
            return Mesh(parent, Finish("Slab"), default, Quaternion.identity, Vector3.one, c);
        }
        /// <summary>A flat plate with an outline in the side view (z, y), convex.</summary>
        public Transform Cheek(Transform parent, Color c, float x, float half, params Vector2[] o)
        {
            var mid = Vector2.zero; foreach (var v in o) mid += v / o.Length; Vector3 P(Vector2 v, int s) => new(x + s * half, v.y, v.x);
            for (int i = 0; i < o.Length; i++) { var a = o[i]; var b = o[(i + 1) % o.Length]; var w = (a + b) / 2 - mid; Quad(P(a, -1), P(b, -1), P(b, 1), P(a, 1), new Vector3(0, w.y, w.x)); foreach (int s in new[] { -1, 1 }) Quad(P(mid, s), P(a, s), P(b, s), P(b, s), Vector3.right * s); }
            return Mesh(parent, Finish("Cheek"), default, Quaternion.identity, Vector3.one, c);
        }

        static string Glyph(char c) => c switch { 'C' => "3E41414122", 'A' => "7E1111117E", 'T' => "01017F0101", '3' => "2241494936", '2' => "4261514946", '0' => "3E5149453E", 'D' => "7F4141413E", 'L' => "7F40404040", _ => "0000000000" };
        /// <summary>Raised letters on a side: read from the left (-1) or the right (1).</summary>
        public void Letters(Transform parent, Vector3 at, Quaternion turn, string text, float height, Color c)
        {
            float d = height / 7, wide = text.Length * 6 * d;
            for (int i = 0; i < text.Length; i++) for (int j = 0; j < 5; j++)
            {
                int bits = Convert.ToInt32(Glyph(text[i]).Substring(j * 2, 2), 16);
                for (int k = 0; k < 7; k++) { if ((bits & (1 << k)) == 0) continue; int top = k; while (k < 6 && (bits & (2 << k)) != 0) k++; Box(parent, at + turn * new Vector3(wide / 2 - (i * 6 + j + .5f) * d, (3 - (top + k) * .5f) * d, 0), new Vector3(d * 1.04f, (k - top + 1) * d, .008f), c, turn); }
            }
        }

        /// <summary>Everything under root that moves with it becomes one mesh per paint. Roots in apart keep their own.</summary>
        public void Weld(Transform root, params Transform[] apart)
        {
            var groups = new Dictionary<Material, List<CombineInstance>>(); var gone = new List<GameObject>();
            foreach (var f in root.GetComponentsInChildren<MeshFilter>())
            {
                bool other = false; foreach (var a in apart) other |= a && f.transform.IsChildOf(a) && a != root; if (other || !f.sharedMesh) continue;
                var mat = f.GetComponent<MeshRenderer>().sharedMaterial; if (!groups.TryGetValue(mat, out var list)) groups[mat] = list = new(); list.Add(new CombineInstance { mesh = f.sharedMesh, transform = root.worldToLocalMatrix * f.transform.localToWorldMatrix }); gone.Add(f.gameObject);
            }
            foreach (var (mat, list) in groups) { var m = new Mesh { name = "Machine part" }; if (list.Count > 800) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; int verts = 0; foreach (var c in list) verts += c.mesh.vertexCount; if (verts > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; m.CombineMeshes(list.ToArray(), true, true); made.Add(m); var g = new GameObject("Welded"); g.transform.SetParent(root, false); g.AddComponent<MeshFilter>().sharedMesh = m; g.AddComponent<MeshRenderer>().sharedMaterial = mat; }
            foreach (var g in gone) if (g) UnityEngine.Object.DestroyImmediate(g);
        }
        public void Dispose() { foreach (var m in paints.Values) UnityEngine.Object.Destroy(m); foreach (var m in made) UnityEngine.Object.Destroy(m); }
    }

    /// <summary>Two steel tracks as one mesh, bent again when they have moved.</summary>
    internal sealed class TrackBelt : IDisposable
    {
        readonly Mesh mesh; readonly Vector3[] shoeP, shoeN, p, n; readonly int count; readonly float gauge, contact, height, round, bend, radius; float seenL = float.NaN, seenR;
        public TrackBelt(Transform parent, Material paint, int count, float gauge, float contact, float height, float shoe)
        {
            this.count = count; this.gauge = gauge; this.contact = contact; this.height = height; radius = height / 2 - .05f; bend = Mathf.PI * radius; round = 2 * (contact + bend); float pitch = round / count;
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube); var cube = g.GetComponent<MeshFilter>().sharedMesh; UnityEngine.Object.DestroyImmediate(g); var cp = cube.vertices; var cn = cube.normals; var ct = cube.triangles;
            // A plate with three low grousers, two chain links and a pin
            var blocks = new[] { (new Vector3(0, 0, 0), new Vector3(shoe, .024f, pitch * .96f)), (new Vector3(0, .026f, -pitch * .36f), new Vector3(shoe, .034f, .02f)), (new Vector3(0, .026f, 0), new Vector3(shoe, .034f, .02f)), (new Vector3(0, .026f, pitch * .36f), new Vector3(shoe, .034f, .02f)), (new Vector3(-.1f, -.055f, 0), new Vector3(.045f, .085f, pitch * .94f)), (new Vector3(.1f, -.055f, 0), new Vector3(.045f, .085f, pitch * .94f)), (new Vector3(0, -.055f, pitch / 2), new Vector3(.27f, .045f, .045f)) };
            shoeP = new Vector3[cp.Length * blocks.Length]; shoeN = new Vector3[shoeP.Length]; for (int b = 0; b < blocks.Length; b++) for (int i = 0; i < cp.Length; i++) { shoeP[b * cp.Length + i] = blocks[b].Item1 + Vector3.Scale(cp[i], blocks[b].Item2); shoeN[b * cp.Length + i] = cn[i]; }
            p = new Vector3[shoeP.Length * count * 2]; n = new Vector3[p.Length]; var tri = new int[ct.Length * blocks.Length * count * 2]; for (int b = 0, t = 0; b < blocks.Length * count * 2; b++) foreach (int i in ct) tri[t++] = b * cp.Length + i;
            mesh = new Mesh { name = "Tracks" }; mesh.MarkDynamic(); mesh.vertices = p; mesh.normals = n; mesh.triangles = tri; mesh.bounds = new Bounds(new Vector3(0, height / 2, 0), new Vector3(gauge + shoe + .2f, height + .3f, contact + height + .3f));
            var o = new GameObject("Tracks"); o.transform.SetParent(parent, false); o.AddComponent<MeshFilter>().sharedMesh = mesh; o.AddComponent<MeshRenderer>().sharedMaterial = paint; Roll(0, 0);
        }
        public void Roll(float left, float right)
        {
            if (Mathf.Abs(left - seenL) < .002f && Mathf.Abs(right - seenR) < .002f) return; seenL = left; seenR = right;
            for (int k = 0; k < count * 2; k++)
            {
                int side = k < count ? -1 : 1; float w = Mathf.Repeat((k % count) * round / count - (side < 0 ? left : right), round), a; Vector3 q;
                if (w < contact) { q = new(0, -radius, w - contact / 2); a = 180; }
                else if (w < contact + bend) { float c = (w - contact) / radius; q = new(0, -Mathf.Cos(c) * radius, contact / 2 + Mathf.Sin(c) * radius); a = 180 - c * Mathf.Rad2Deg; }
                else if (w < 2 * contact + bend) { float z = contact / 2 - (w - contact - bend), u = Mathf.Repeat(z / contact * 3 + 1.5f, 1); q = new(0, radius - .1f * u * (1 - u), z); a = Mathf.Atan(.1f * (1 - 2 * u) * 3 / contact) * Mathf.Rad2Deg; }
                else { float c = (w - 2 * contact - bend) / radius; q = new(0, Mathf.Cos(c) * radius, -contact / 2 - Mathf.Sin(c) * radius); a = -c * Mathf.Rad2Deg; }
                var spot = new Vector3(side * gauge / 2, height / 2, 0) + q; var turned = Quaternion.Euler(a, 0, 0);
                for (int v = 0, to = k * shoeP.Length; v < shoeP.Length; v++, to++) { p[to] = spot + turned * shoeP[v]; n[to] = turned * shoeN[v]; }
            }
            mesh.SetVertices(p); mesh.SetNormals(n);
        }
        public void Dispose() { if (mesh) UnityEngine.Object.Destroy(mesh); }
    }
}
