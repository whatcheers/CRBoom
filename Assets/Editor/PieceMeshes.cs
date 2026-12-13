using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>Builds the visible mesh for a piece out of coloured boxes. Local +z is the outside face.</summary>
    public class PieceMeshes
    {
        // alpha is smoothness
        static readonly Color White = new Color(.88f, .87f, .84f, .35f), Brick = new Color(.82f, .80f, .75f, .15f), CoreBrick = new Color(.80f, .77f, .72f, .15f),
            Glass = new Color(.10f, .13f, .16f, .92f), Bar = new Color(.45f, .46f, .47f, .5f), Granite = new Color(.36f, .36f, .37f, .4f),
            Dark = new Color(.16f, .16f, .15f, .2f), Concrete = new Color(.55f, .54f, .51f, .1f), Red = new Color(.70f, .10f, .08f, .4f);

        public readonly List<Vector3> verts = new List<Vector3>(), normals = new List<Vector3>();
        public readonly List<Color> colors = new List<Color>();
        public readonly List<int> tris = new List<int>();
        readonly float w, h, d;

        public static string Key(PieceSpec p) => $"{p.style} {p.size.x:0.00}x{p.size.y:0.00}x{p.size.z:0.00}";

        public static Mesh Build(PieceSpec p)
        {
            var b = new PieceMeshes(p.style, p.size);
            var m = new Mesh { name = Key(p) };
            m.SetVertices(b.verts);
            m.SetNormals(b.normals);
            m.SetColors(b.colors);
            m.SetTriangles(b.tris, 0);
            m.RecalculateBounds();
            return m;
        }

        public PieceMeshes(PieceStyle style, Vector3 size)
        {
            w = size.x; h = size.y; d = size.z;
            switch (style)
            {
                case PieceStyle.Fins: Fins(h); break;
                case PieceStyle.FinsTop: Fins(1.65f); break;                      // windows stop at 79 m, blank band above
                case PieceStyle.Collar: Framed(1.6f, .45f, d * .4f); break;
                case PieceStyle.Storefront: Framed(.7f, .5f, d * .3f); break;
                case PieceStyle.Brick:
                case PieceStyle.BrickSlits:
                    Box(0, w, 0, h, 0, d * .6f, Dark);
                    Box(.2f, w - .2f, 0, h, d * .5f, d - .03f, Brick);
                    if (style == PieceStyle.BrickSlits)
                        for (int i = 1; i <= 3; i++) Box(w * i / 4 - .22f, w * i / 4 + .22f, .8f, 3.3f, d * .6f, d, Dark);
                    break;
                case PieceStyle.Mast:
                    for (int i = 0; i < 10; i++) Box(0, w, h * i / 10, h * (i + 1) / 10, 0, d, i % 2 == 0 ? Red : White);
                    break;
                default:
                    Box(0, w, 0, h, 0, d, style == PieceStyle.Core ? CoreBrick : style == PieceStyle.Penthouse ? Brick : Concrete);
                    break;
            }
        }

        // Recessed glass with a granite band on top and half a pier at each end
        void Framed(float band, float pier, float glassDepth)
        {
            Box(0, w, 0, h - band, 0, glassDepth, Glass);
            Box(0, w, h - band, h, 0, d, Granite);
            Box(0, pier, 0, h - band, 0, d, Granite);
            Box(w - pier, w, 0, h - band, 0, d, Granite);
        }

        // Dark window strips between white fins, about 2.5 m apart like the real face
        void Fins(float windowTop)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(w / 2.487f));
            float pitch = w / n, glassHalf = .5f;
            Box(0, w, 0, windowTop, 0, d * .5f, Glass);
            if (windowTop < h) Box(0, w, windowTop, h, 0, d * .62f, White);
            for (int i = 0; i <= n; i++)                                          // solid strip between windows, half width at the panel edges
            {
                float x0 = i == 0 ? 0 : (i - .5f) * pitch + glassHalf, x1 = i == n ? w : (i + .5f) * pitch - glassHalf;
                Box(x0, x1, 0, h, d * .4f, d * .68f, White);
                if (i > 0) Box(x0, x0 + .13f, 0, h, d * .6f, d, White);
                if (i < n) Box(x1 - .13f, x1, 0, h, d * .6f, d, White);
            }
            for (int i = 0; i < n; i++)
                for (float y = .9f; y < windowTop; y += 1.825f)
                    Box((i + .5f) * pitch - glassHalf, (i + .5f) * pitch + glassHalf, y - .035f, y + .035f, d * .45f, d * .58f, Bar);
        }

        // Corner coordinates run from 0 to w, h, d; the mesh comes out centred
        void Box(float x0, float x1, float y0, float y1, float z0, float z1, Color c)
        {
            Vector3 mid = new Vector3(x0 + x1 - w, y0 + y1 - h, z0 + z1 - d) / 2, half = new Vector3(x1 - x0, y1 - y0, z1 - z0) / 2;
            for (int axis = 0; axis < 3; axis++)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 n = Vector3.zero, u = Vector3.zero, v = Vector3.zero;
                    int a = (axis + 1) % 3, b = (axis + 2) % 3;
                    n[axis] = sign;
                    if (sign > 0) { u[a] = half[a]; v[b] = half[b]; }             // u x v points along n, so triangles face outward
                    else { u[b] = half[b]; v[a] = half[a]; }
                    Vector3 face = mid + n * half[axis];
                    int i = verts.Count;
                    verts.Add(face - u - v); verts.Add(face + u - v); verts.Add(face + u + v); verts.Add(face - u + v);
                    for (int k = 0; k < 4; k++) { normals.Add(n); colors.Add(c.linear); }
                    tris.Add(i); tris.Add(i + 1); tris.Add(i + 2); tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
                }
        }
    }
}
