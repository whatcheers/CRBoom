using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Removes faulty road paint (and repaints doubled crosswalks as one), and lifts it all a little, while the ground models import: only the two "Lane markings" meshes change, the FBX
    /// files stay as they are. The cuts come from StreetMarkingFix.json, written by downtown-walk/scripts/street_audit.py.
    /// Batch: -executeMethod AlliantTower.EditorTools.StreetMarkingFix.Reimport, then GameBuilder.BatchRefreshAndBuild.
    /// </summary>
    public sealed class StreetMarkingFix : AssetPostprocessor
    {
        const string Data = "Assets/Editor/StreetMarkingFix.json";

        [Serializable] class Model { public string model, mesh; public float lift; public float[] cuts, add, bounds; }
        [Serializable] class Fix { public Model[] models; }

        public override uint GetVersion() => 1;

        static Fix Load() => System.IO.File.Exists(Data) ? JsonUtility.FromJson<Fix>(System.IO.File.ReadAllText(Data)) : null;

        /// <summary>Imports the listed models again, for when the importer did not pick the change up by itself.</summary>
        [MenuItem("Alliant Tower/Reimport Road Markings Fix")]
        public static void Reimport()
        {
            AssetDatabase.ImportAsset(Data);
            var done = new HashSet<string>();
            foreach (var m in Load().models)
                if (done.Add(m.model)) AssetDatabase.ImportAsset(m.model, ImportAssetOptions.ForceUpdate);
        }

        void OnPostprocessModel(GameObject root)
        {
            if (!assetPath.StartsWith("Assets/DowntownWalk/", StringComparison.Ordinal)) return;
            context.DependsOnSourceAsset(Data);
            var fix = Load();
            if (fix == null) return;
            foreach (var model in fix.models)
            {
                if (model.model != assetPath) continue;
                var filter = Array.Find(root.GetComponentsInChildren<MeshFilter>(true), f => f.name == model.mesh);
                if (!filter || !filter.sharedMesh) { Debug.LogError($"STREETFIX {assetPath}: no mesh '{model.mesh}'"); continue; }
                Apply(filter.sharedMesh, root.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix, model);
            }
        }

        void Apply(Mesh mesh, Matrix4x4 toRoot, Model model)
        {
            var positions = mesh.vertices;
            var map = new Vector2[positions.Length];
            var height = new float[positions.Length];
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            for (int i = 0; i < positions.Length; i++)
            {
                var p = toRoot.MultiplyPoint3x4(positions[i]);
                map[i] = new Vector2(-p.x, -p.z);                 // the scene turns the model 180 degrees: +x east, +z north
                height[i] = p.y;
                min = Vector2.Min(min, map[i]); max = Vector2.Max(max, map[i]);
            }
            var b = model.bounds;
            if (Mathf.Abs(min.x - b[0]) > 1 || Mathf.Abs(min.y - b[1]) > 1 || Mathf.Abs(max.x - b[2]) > 1 || Mathf.Abs(max.y - b[3]) > 1)
            {
                Debug.LogError($"STREETFIX {assetPath} '{model.mesh}': lies at {min} to {max}, not as audited; left as it is");
                return;
            }

            var normals = mesh.normals;
            var tangents = mesh.tangents;
            var colours = mesh.colors;
            var uv = new List<Vector2>[4];
            for (int c = 0; c < 4; c++) { uv[c] = new List<Vector2>(); mesh.GetUVs(c, uv[c]); }
            var outPositions = new List<Vector3>(positions);
            var outNormals = new List<Vector3>(normals);
            var outTangents = new List<Vector4>(tangents);
            var outColours = new List<Color>(colours);
            var outUv = new List<Vector2>[4];
            for (int c = 0; c < 4; c++) outUv[c] = new List<Vector2>(uv[c]);

            var cutter = new StreetMarkingCut(model.cuts);
            var triangles = new List<int>[mesh.subMeshCount];
            var left = new List<Vector3>();
            int touched = 0;
            for (int s = 0; s < triangles.Length; s++)
            {
                var input = mesh.GetTriangles(s);
                var output = triangles[s] = new List<int>(input.Length);
                for (int i = 0; i < input.Length; i += 3)
                {
                    int a = input[i], e = input[i + 1], f = input[i + 2];
                    left.Clear();
                    if (!cutter.Cut(map[a], map[e], map[f], (height[a] + height[e] + height[f]) / 3, left))
                    {
                        output.Add(a); output.Add(e); output.Add(f);
                        continue;
                    }
                    touched++;
                    foreach (var w in left)
                    {
                        output.Add(outPositions.Count);
                        outPositions.Add(positions[a] * w.x + positions[e] * w.y + positions[f] * w.z);
                        if (normals.Length > 0) outNormals.Add((normals[a] * w.x + normals[e] * w.y + normals[f] * w.z).normalized);
                        if (tangents.Length > 0) outTangents.Add(tangents[a]);
                        if (colours.Length > 0) outColours.Add(colours[a] * w.x + colours[e] * w.y + colours[f] * w.z);
                        for (int c = 0; c < 4; c++)
                            if (uv[c].Count > 0) outUv[c].Add(uv[c][a] * w.x + uv[c][e] * w.y + uv[c][f] * w.z);
                    }
                }
            }

            // new paint (a clean crosswalk where two lay over each other): x east, y north, z up per corner
            var add = model.add ?? Array.Empty<float>();
            var first = triangles[0].Count >= 3 ? mesh.GetTriangles(0) : null;
            if (add.Length > 0 && first != null)
            {
                // wind them the same way round as the paint that is already there
                // (all of it together: single triangles can be slanted slivers that face anywhere)
                Vector2 u, v;
                float all = 0, flattest = -1;
                int like = first[0];
                for (int i = 0; i < first.Length; i += 3)
                {
                    u = map[first[i + 1]] - map[first[i]]; v = map[first[i + 2]] - map[first[i]];
                    all += u.x * v.y - u.y * v.x;
                    float up1 = normals.Length > 0 ? toRoot.MultiplyVector(normals[first[i]]).normalized.y : 0;
                    if (up1 > flattest) { flattest = up1; like = first[i]; }
                }
                float facing = Mathf.Sign(all);
                var back = toRoot.inverse;
                for (int i = 0; i + 9 <= add.Length; i += 9)
                {
                    u = new Vector2(add[i + 3] - add[i], add[i + 4] - add[i + 1]);
                    v = new Vector2(add[i + 6] - add[i], add[i + 7] - add[i + 1]);
                    bool flip = Mathf.Sign(u.x * v.y - u.y * v.x) != facing;
                    for (int k = 0; k < 3; k++)
                    {
                        int c0 = i + 3 * (flip && k > 0 ? 3 - k : k);
                        triangles[0].Add(outPositions.Count);
                        outPositions.Add(back.MultiplyPoint3x4(new Vector3(-add[c0], add[c0 + 2], -add[c0 + 1])));
                        if (normals.Length > 0) outNormals.Add(normals[like]);
                        if (tangents.Length > 0) outTangents.Add(tangents[like]);
                        if (colours.Length > 0) outColours.Add(colours[like]);
                        for (int c = 0; c < 4; c++) if (uv[c].Count > 0) outUv[c].Add(uv[c][like]);
                    }
                }
            }

            // drop the vertices nothing uses any more, so the bounds and the memory follow the paint that is left
            var slot = new int[outPositions.Count];
            var keep = new List<int>();
            for (int i = 0; i < slot.Length; i++) slot[i] = -1;
            foreach (var list in triangles)
                for (int i = 0; i < list.Count; i++)
                {
                    int v = list[i];
                    if (slot[v] < 0) { slot[v] = keep.Count; keep.Add(v); }
                    list[i] = slot[v];
                }
            T[] Pick<T>(List<T> all) => keep.ConvertAll(v => all[v]).ToArray();

            var up = toRoot.inverse.MultiplyVector(Vector3.up * model.lift);      // so it does not sink into the road
            var lifted = Pick(outPositions);
            for (int i = 0; i < lifted.Length; i++) lifted[i] += up;

            mesh.Clear();
            mesh.indexFormat = keep.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = lifted;
            if (normals.Length > 0) mesh.normals = Pick(outNormals);
            if (tangents.Length > 0) mesh.tangents = Pick(outTangents);
            if (colours.Length > 0) mesh.colors = Pick(outColours);
            for (int c = 0; c < 4; c++) if (uv[c].Count > 0) mesh.SetUVs(c, Pick(outUv[c]));
            mesh.subMeshCount = triangles.Length;
            for (int s = 0; s < triangles.Length; s++) mesh.SetTriangles(triangles[s], s);
            mesh.RecalculateBounds();
            Debug.Log($"STREETFIX {assetPath} '{model.mesh}': {model.cuts.Length / 8} cutters, {touched} triangles changed, {positions.Length} -> {keep.Count} vertices, lifted {model.lift} m, {add.Length / 9} triangles painted");
        }
    }
}
