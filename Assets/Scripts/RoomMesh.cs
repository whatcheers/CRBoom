using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower
{
    /// <summary>Room and furniture meshes in 28 bytes a vertex instead of 44: small normals and half precision room coordinates.</summary>
    public static class RoomMesh
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Vertex { public Vector3 p; public sbyte nx, ny, nz, nw; public Color32 c; public ushort x, y, z, w; }

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float16, 4),
        };

        static sbyte Small(float f) => (sbyte)Mathf.RoundToInt(Mathf.Clamp(f, -1, 1) * 127);

        public static Mesh Build(string name, List<Vector3> v, List<Vector3> n, List<Color32> c, List<Vector4> u, List<int> t)
        {
            var data = new Vertex[v.Count];
            for (int i = 0; i < data.Length; i++)
                data[i] = new Vertex
                {
                    p = v[i], nx = Small(n[i].x), ny = Small(n[i].y), nz = Small(n[i].z), c = c[i],
                    x = Mathf.FloatToHalf(u[i].x), y = Mathf.FloatToHalf(u[i].y), z = Mathf.FloatToHalf(u[i].z), w = Mathf.FloatToHalf(u[i].w)
                };
            var m = new Mesh { name = name, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertexBufferParams(data.Length, Layout);
            m.SetVertexBufferData(data, 0, 0, data.Length);
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }
    }
}
