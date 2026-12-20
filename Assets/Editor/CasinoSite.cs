using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Cuts the old streets out of the ground where the casino's own lots and drives are ("Landscape Casino", built by
    /// build_casino_blender.py). The outline comes from casino_site.py. Every run starts from the imported meshes, so it is safe to repeat.
    /// </summary>
    static class CasinoSite
    {
        const string OutlinePath = "Assets/DowntownWalk/casino_site_cut.json", MeshPath = "Assets/Generated/CasinoSite.asset";
        static readonly string[] Cut =
        {
            "Ground base", "Sidewalks", "Roads", "Parking lots", "Plazas", "Grass", "Kerbs", "Scrub",
            "Lane markings white", "Lane markings yellow", "Sign poles", "Street name signs", "Traffic signals"
        };

        [Serializable] class Site { public float[] outline, triangles; }
        struct V { public Vector3 at, weight; }

        public static void CutOldGround(IEnumerable<GameObject> roots)
        {
            var site = JsonUtility.FromJson<Site>(AssetDatabase.LoadAssetAtPath<TextAsset>(OutlinePath).text);
            var pieces = new List<Vector2[]>();
            for (int i = 0; i < site.triangles.Length; i += 6)
                pieces.Add(new[] { new Vector2(site.triangles[i], site.triangles[i + 1]), new Vector2(site.triangles[i + 2], site.triangles[i + 3]), new Vector2(site.triangles[i + 4], site.triangles[i + 5]) });

            AssetDatabase.DeleteAsset(MeshPath);
            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.CreateAsset(store, MeshPath);
            int made = 0;
            foreach (var root in roots)
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true).Where(f => f.transform.parent == root.transform && Cut.Contains(f.name)))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(filter);
                var mesh = source ? source.sharedMesh : null;
                if (!mesh) { Debug.LogError($"Casino site: {root.name}/{filter.name} has no imported mesh"); continue; }
                var result = Subtract(mesh, filter.transform, pieces, out float removed);
                if (result) { AssetDatabase.AddObjectToAsset(result, store); made++; Debug.Log($"Casino site: {root.name}/{filter.name} lost {removed:F0} m2"); }
                filter.sharedMesh = result ? result : mesh;
                var solid = filter.GetComponent<MeshCollider>();
                if (solid) solid.sharedMesh = filter.sharedMesh;
                EditorUtility.SetDirty(filter);
            }
            Debug.Log($"Casino site: cut {made} ground meshes");
        }

        // The mesh without everything above or below the pieces (triangles on the map, counter-clockwise); null if nothing was there
        static Mesh Subtract(Mesh mesh, Transform frame, List<Vector2[]> pieces, out float removed)
        {
            removed = 0;
            var local = mesh.vertices;
            var world = Array.ConvertAll(local, frame.TransformPoint);
            var boxes = pieces.Select(Box).ToArray();
            var all = boxes.Aggregate((a, b) => Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax)));
            var copies = new List<(int a, int b, int c, Vector3 w)>();
            var triangles = new List<int>[mesh.subMeshCount];
            bool changed = false;
            for (int s = 0; s < triangles.Length; s++)
            {
                var input = mesh.GetTriangles(s);
                var output = triangles[s] = new List<int>(input.Length);
                for (int i = 0; i < input.Length; i += 3)
                {
                    int a = input[i], b = input[i + 1], c = input[i + 2];
                    var rect = Box(new[] { Flat(world[a]), Flat(world[b]), Flat(world[c]) });
                    if (!Touch(rect, all)) { output.Add(a); output.Add(b); output.Add(c); continue; }
                    var left = new List<List<V>> { new() { new V { at = world[a], weight = Vector3.right }, new V { at = world[b], weight = Vector3.up }, new V { at = world[c], weight = Vector3.forward } } };
                    bool hit = false;
                    for (int p = 0; p < pieces.Count && left.Count > 0; p++)
                    {
                        if (!Touch(rect, boxes[p])) continue;
                        var next = new List<List<V>>();
                        foreach (var polygon in left)
                        {
                            var rest = polygon;
                            var outside = new List<List<V>>();
                            for (int e = 0; e < 3 && rest != null; e++)
                            {
                                Split(rest, pieces[p][e], pieces[p][(e + 1) % 3], out var inner, out var outer);
                                if (outer != null) outside.Add(outer);
                                rest = inner;
                            }
                            if (rest == null) next.Add(polygon);                  // never inside this piece: keep it whole
                            else { hit = true; next.AddRange(outside); removed += Area(rest); }
                        }
                        left = next;
                    }
                    if (!hit) { output.Add(a); output.Add(b); output.Add(c); continue; }
                    changed = true;
                    foreach (var polygon in left)
                        for (int k = 1; k < polygon.Count - 1; k++)
                            foreach (var v in new[] { polygon[0], polygon[k], polygon[k + 1] }) { output.Add(local.Length + copies.Count); copies.Add((a, b, c, v.weight)); }
                }
            }
            if (!changed) return null;

            var made = new Mesh { name = mesh.name + " (casino cut)", indexFormat = IndexFormat.UInt32 };
            T[] Mix<T>(T[] from, Func<T, T, T, Vector3, T> mix) => from.Concat(copies.Select(q => mix(from[q.a], from[q.b], from[q.c], q.w))).ToArray();
            made.vertices = Mix(local, (a, b, c, w) => a * w.x + b * w.y + c * w.z);
            if (mesh.normals.Length > 0) made.normals = Mix(mesh.normals, (a, b, c, w) => (a * w.x + b * w.y + c * w.z).normalized);
            if (mesh.tangents.Length > 0) made.tangents = Mix(mesh.tangents, (a, b, c, w) => a);
            if (mesh.colors.Length > 0) made.colors = Mix(mesh.colors, (a, b, c, w) => a * w.x + b * w.y + c * w.z);
            for (int channel = 0; channel < 8; channel++)
            {
                var uv = new List<Vector2>();
                mesh.GetUVs(channel, uv);
                if (uv.Count > 0) made.SetUVs(channel, Mix(uv.ToArray(), (a, b, c, w) => a * w.x + b * w.y + c * w.z));
            }
            made.subMeshCount = triangles.Length;
            for (int s = 0; s < triangles.Length; s++) made.SetTriangles(triangles[s], s);
            made.Optimize();
            made.RecalculateBounds();
            return made;
        }

        static Vector2 Flat(Vector3 p) => new(p.x, p.z);
        static Rect Box(Vector2[] p) => Rect.MinMaxRect(p.Min(v => v.x), p.Min(v => v.y), p.Max(v => v.x), p.Max(v => v.y));
        static bool Touch(Rect a, Rect b) => a.xMin <= b.xMax && b.xMin <= a.xMax && a.yMin <= b.yMax && b.yMin <= a.yMax;

        static float Area(List<V> p)
        {
            float twice = 0;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) twice += p[j].at.x * p[i].at.z - p[i].at.x * p[j].at.z;
            return Mathf.Abs(twice) / 2;
        }

        // Inner is left of the line from a to b
        static void Split(List<V> polygon, Vector2 a, Vector2 b, out List<V> inner, out List<V> outer)
        {
            const float touch = .0005f;
            var n = new Vector2(a.y - b.y, b.x - a.x).normalized;
            var d = polygon.Select(v => Vector2.Dot(Flat(v.at) - a, n)).ToArray();
            inner = outer = null;
            if (d.Max() <= touch) { outer = polygon; return; }
            if (d.Min() >= -touch) { inner = polygon; return; }
            inner = new List<V>();
            outer = new List<V>();
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                if ((d[j] > touch && d[i] < -touch) || (d[j] < -touch && d[i] > touch))
                {
                    float t = d[j] / (d[j] - d[i]);
                    var cut = new V { at = Vector3.Lerp(polygon[j].at, polygon[i].at, t), weight = Vector3.Lerp(polygon[j].weight, polygon[i].weight, t) };
                    inner.Add(cut);
                    outer.Add(cut);
                }
                if (d[i] >= -touch) inner.Add(polygon[i]);
                if (d[i] <= touch) outer.Add(polygon[i]);
            }
            if (inner.Count < 3) inner = null;
            if (outer.Count < 3) outer = null;
        }
    }
}
