using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower.EditorTools
{
    /// <summary>Clips a static triangle mesh against the vertical sides of a playable region while preserving its local frame and attributes.</summary>
    internal sealed class PerimeterMeshClip
    {
        readonly Mesh source;
        readonly Vector3[] world;
        readonly Vector3[] local;
        readonly Vector3[] normals;
        readonly Vector4[] tangents;
        readonly Color[] colors;
        readonly List<Vector4>[] uv = new List<Vector4>[8];
        readonly List<Vector4>[] outputUv = new List<Vector4>[8];
        readonly List<Vector3> vertices = new();
        readonly List<Vector3> outputNormals = new();
        readonly List<Vector4> outputTangents = new();
        readonly List<Color> outputColors = new();
        readonly int[] remap;
        readonly Transform frame;
        readonly PlayableRegion region;

        struct Vertex
        {
            public Vector3 World, Weights;
            public int Original;
        }

        public PerimeterMeshClip(Mesh source, Transform frame, PlayableRegion region)
        {
            this.source = source;
            this.frame = frame;
            this.region = region;
            local = source.vertices;
            world = Array.ConvertAll(local, frame.TransformPoint);
            normals = source.normals;
            tangents = source.tangents;
            colors = source.colors;
            remap = new int[local.Length];
            Array.Fill(remap, -1);
            for (int i = 0; i < uv.Length; i++)
            {
                if (!source.HasVertexAttribute(VertexAttribute.TexCoord0 + i)) continue;
                uv[i] = new List<Vector4>();
                source.GetUVs(i, uv[i]);
                outputUv[i] = new List<Vector4>();
            }
        }

        public static float Axis(Vector3 p, int edge) => edge < 2 ? p.x : p.z;
        public static float Along(Vector3 p, int edge) => edge < 2 ? p.z : p.x;
        public static float Edge(Rect r, int edge) => edge switch { 0 => r.xMin, 1 => r.xMax, 2 => r.yMin, _ => r.yMax };
        public static float Sign(int edge) => edge % 2 == 0 ? 1f : -1f;

        public Mesh Build(Action<Vector3, Vector3, Vector3> roadTriangle)
        {
            var triangles = new List<int>[source.subMeshCount];
            var polygon = new Vertex[8];
            var scratch = new Vertex[8];
            int indexCount = 0;
            for (int s = 0; s < triangles.Length; s++)
            {
                if (source.GetTopology(s) != MeshTopology.Triangles)
                    throw new InvalidOperationException($"Cannot clip {source.name} with topology {source.GetTopology(s)}.");
                var input = source.GetTriangles(s);
                var output = triangles[s] = new List<int>();
                for (int i = 0; i < input.Length; i += 3)
                {
                    int a = input[i], b = input[i + 1], c = input[i + 2];
                    roadTriangle?.Invoke(world[a], world[b], world[c]);
                    var box = new Bounds(world[a], Vector3.zero);
                    box.Encapsulate(world[b]);
                    box.Encapsulate(world[c]);
                    // Wholly inside, seams or not: leave it in one piece. Otherwise one piece for each rectangle it reaches.
                    if (region.Encloses(box)) { Emit(null); continue; }
                    foreach (var rect in region.Rects)
                        if (box.max.x >= rect.xMin && box.min.x <= rect.xMax && box.max.z >= rect.yMin && box.min.z <= rect.yMax) Emit(rect);

                    void Emit(Rect? rect)
                    {
                        polygon[0] = new Vertex { World = world[a], Weights = Vector3.right, Original = a };
                        polygon[1] = new Vertex { World = world[b], Weights = Vector3.up, Original = b };
                        polygon[2] = new Vertex { World = world[c], Weights = Vector3.forward, Original = c };
                        int count = 3;
                        for (int edge = 0; rect.HasValue && edge < 4 && count != 0; edge++)
                        {
                            count = ClipPlane(polygon, scratch, count, edge, rect.Value);
                            (polygon, scratch) = (scratch, polygon);
                        }
                        for (int k = 1; k < count - 1; k++)
                        {
                            if (Vector3.Cross(polygon[k].World - polygon[0].World,
                                polygon[k + 1].World - polygon[0].World).sqrMagnitude < 1e-12f) continue;
                            output.Add(Add(polygon[0], a, b, c));
                            output.Add(Add(polygon[k], a, b, c));
                            output.Add(Add(polygon[k + 1], a, b, c));
                        }
                    }
                }
                indexCount += output.Count;
            }
            if (indexCount == 0) return null;
            var result = new Mesh { name = source.name + " (perimeter)", indexFormat = IndexFormat.UInt32 };
            result.SetVertices(vertices);
            if (normals.Length != 0) result.SetNormals(outputNormals);
            if (tangents.Length != 0) result.SetTangents(outputTangents);
            if (colors.Length != 0) result.SetColors(outputColors);
            for (int i = 0; i < outputUv.Length; i++)
            {
                if (outputUv[i] == null) continue;
                int dimension = source.GetVertexAttributeDimension(VertexAttribute.TexCoord0 + i);
                if (dimension == 2) result.SetUVs(i, outputUv[i].ConvertAll(v => (Vector2)v));
                else if (dimension == 3) result.SetUVs(i, outputUv[i].ConvertAll(v => (Vector3)v));
                else result.SetUVs(i, outputUv[i]);
            }
            result.subMeshCount = triangles.Length;
            for (int s = 0; s < triangles.Length; s++) result.SetTriangles(triangles[s], s, false);
            result.RecalculateBounds();
            result.RecalculateUVDistributionMetric(0);                            // for texture streaming
            return result;
        }

        static int ClipPlane(Vertex[] from, Vertex[] to, int count, int edge, Rect bounds)
        {
            int written = 0;
            float limit = Edge(bounds, edge);
            float sign = Sign(edge);
            var previous = from[count - 1];
            float before = (Axis(previous.World, edge) - limit) * sign;
            for (int i = 0; i < count; i++)
            {
                var current = from[i];
                float after = (Axis(current.World, edge) - limit) * sign;
                if ((before < 0f && after > 0f) || (before > 0f && after < 0f))
                {
                    float t = before / (before - after);
                    var point = Vector3.LerpUnclamped(previous.World, current.World, t);
                    if (edge < 2) point.x = limit;
                    else point.z = limit;
                    to[written++] = new Vertex
                    {
                        World = point, Weights = Vector3.LerpUnclamped(previous.Weights, current.Weights, t), Original = -1
                    };
                }
                if (after >= 0f) to[written++] = current;
                previous = current;
                before = after;
            }
            return written;
        }

        int Add(Vertex v, int a, int b, int c)
        {
            if (v.Original >= 0 && remap[v.Original] >= 0) return remap[v.Original];
            int index = vertices.Count;
            if (v.Original >= 0) remap[v.Original] = index;
            vertices.Add(v.Original >= 0 ? local[v.Original] : frame.InverseTransformPoint(v.World));
            var w = v.Weights;
            if (normals.Length != 0) outputNormals.Add(normals[a] * w.x + normals[b] * w.y + normals[c] * w.z);
            if (tangents.Length != 0) outputTangents.Add(tangents[a] * w.x + tangents[b] * w.y + tangents[c] * w.z);
            if (colors.Length != 0) outputColors.Add(colors[a] * w.x + colors[b] * w.y + colors[c] * w.z);
            for (int i = 0; i < uv.Length; i++)
                if (uv[i] != null) outputUv[i].Add(uv[i][a] * w.x + uv[i][b] * w.y + uv[i][c] * w.z);
            return index;
        }
    }
}
