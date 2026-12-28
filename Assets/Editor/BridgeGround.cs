using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// The ground under the bridges, which the map models leave out: banks and beds up to the ends of the decks, caps over the narrow slots
    /// in the tops, walls beside the climb to the A Avenue NE bridge, and
    /// new joints at the shore ends of the 12th and 16th Avenue bridges, whose crumpled ones are cut out at import. Also lifts the pits in the crossing of 1st Avenue and 4th Street while the ground imports.
    /// Everything comes from BridgeGround.json, written by downtown-walk/scripts/bridge_ground.py.
    /// Batch: StreetMarkingFix.Reimport, then GameBuilder.BatchRefreshAndBuild.
    /// </summary>
    public sealed class BridgeGround : AssetPostprocessor
    {
        const string Data = "Assets/Editor/BridgeGround.json", Store = "Assets/Generated/Downtown/BridgeGround.asset", Root = "Ground under bridges";
        static readonly string[] Names = { "Ground base", "Bridge walls", "Sidewalks", "Grass", "Lane markings white", "Lane markings yellow", "Roads" };   // the names the game looks for underfoot
        static readonly string[] Materials = { "Assets/Generated/I380/I380Gravel.mat", "Assets/Generated/I380/I380Concrete.mat", "Assets/Generated/I380/I380Concrete.mat", "Assets/DowntownWalk/Materials/Ground_Grass.mat",
            "Assets/DowntownWalk/Materials/Ground_Lane_markings_white.mat", "Assets/DowntownWalk/Materials/Ground_Lane_markings_yellow.mat",
            "Assets/DowntownWalk/Materials/Ground_Roads.mat" };
        static readonly float[] Tile = { 8, 3, 3, 8, 3, 3, 8 };                               // m the picture covers

        [Serializable] class Part { public int kind; public string name; public float[] v; }
        [Serializable] class Lift { public float x, z, step; public int w, h; public float[] dy; }
        // paint: out of the painted lines only. rail: the old railway slab, out of its deck and parapets only; with ballast out of what runs on to the banks
        // (Railway strip and the road sheets laid on the slab); with pad out of the road sheets only, over the stone back wall
        [Serializable] class Drop { public float[] v; public bool paint, rail, ballast, pad, low, road, kerb; public string model; }
        [Serializable] class Ground { public Part[] parts; public Lift[] lifts; public Drop[] drops; }

        static Ground Load() => System.IO.File.Exists(Data) ? JsonUtility.FromJson<Ground>(System.IO.File.ReadAllText(Data)) : null;

        /// <summary>Lays it under this root of the open scene. I380Builder makes that root afresh each time.</summary>
        internal static void Lay(Transform parent)
        {
            var data = Load();
            if (data == null) return;
            AssetDatabase.DeleteAsset(Store);
            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.CreateAsset(store, Store);
            var root = new GameObject(Root).transform;
            root.SetParent(parent, false);
            int count = 0;
            foreach (var p in data.parts)
            {
                int n = p.v.Length / 3;
                var at = new Vector3[n];
                var uv = new Vector2[n];
                var order = new int[n];
                for (int i = 0; i < n; i++) { at[i] = new Vector3(p.v[i * 3], p.v[i * 3 + 1], p.v[i * 3 + 2]); order[i] = i; }
                for (int i = 0; i < n; i += 3)
                {
                    Vector3 face = Vector3.Cross(at[i + 1] - at[i], at[i + 2] - at[i]);
                    if (p.kind != 1 && face.y < 0) { (at[i + 1], at[i + 2]) = (at[i + 2], at[i + 1]); }
                    var along = Mathf.Abs(face.x) > Mathf.Abs(face.z) ? Vector3.forward : Vector3.right;
                    for (int k = i; k < i + 3; k++)
                        uv[k] = (p.kind == 1 ? new Vector2(Vector3.Dot(at[k], along), at[k].y) : new Vector2(at[k].x, at[k].z)) / Tile[p.kind];
                }
                var mesh = new Mesh { name = $"{Root} {p.name}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = at, uv = uv, triangles = order };
                if (p.kind is 0 or 3 or 6) Smooth(mesh); else mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                AssetDatabase.AddObjectToAsset(mesh, store);
                var go = new GameObject(Names[p.kind]);
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(Materials[p.kind]);
                if (p.kind is < 4 or 6) go.AddComponent<MeshCollider>().sharedMesh = mesh;
                count += n / 3;
            }
            EditorUtility.SetDirty(store);
            Debug.Log($"BRIDGEGROUND {data.parts.Length} parts, {count} triangles");
        }

        static void Smooth(Mesh mesh)
        {
            var at = mesh.vertices;
            var sum = new Dictionary<Vector3, Vector3>();
            for (int i = 0; i < at.Length; i += 3)
            {
                Vector3 n = Vector3.Cross(at[i + 1] - at[i], at[i + 2] - at[i]);
                for (int k = i; k < i + 3; k++) sum[at[k]] = sum.TryGetValue(at[k], out var s) ? s + n : n;
            }
            mesh.normals = Array.ConvertAll(at, p => sum[p].normalized);
        }

        public override uint GetVersion() => 7;
        public override int GetPostprocessOrder() => 10;                          // after the paint is cut

        void OnPostprocessModel(GameObject model)
        {
            if (!assetPath.StartsWith("Assets/DowntownWalk/", StringComparison.Ordinal)) return;
            context.DependsOnSourceAsset(Data);
            var data = Load();
            if (data?.lifts == null) return;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh || filter.name.StartsWith("Building", StringComparison.Ordinal)) continue;
                if (filter.name is "Landscape Roundabout" or "Landscape Roundabout walls") continue;      // authored in final heights
                var to = model.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                var back = to.inverse;
                if (data.drops != null && (Array.IndexOf(Cut, filter.name) >= 0 || filter.name == "Railway")) Remove(filter.sharedMesh, to, For(Array.FindAll(data.drops, d => string.IsNullOrEmpty(d.model) || assetPath.EndsWith(d.model, StringComparison.Ordinal)), filter.name));
                if (filter.name.StartsWith("Lane", StringComparison.Ordinal) && assetPath.EndsWith("downtown_cedar_rapids.fbx", StringComparison.Ordinal)) FiveApproaches.Regrade(filter.sharedMesh, to);
                var at = filter.sharedMesh.vertices;
                int moved = 0;
                for (int i = 0; i < at.Length; i++)
                {
                    var p = to.MultiplyPoint3x4(at[i]);
                    float dy = 0;
                    foreach (var l in data.lifts) dy += At(l, -p.x, -p.z);        // the scene turns the model 180 degrees
                    if (Mathf.Abs(dy) < .005f) continue;
                    at[i] = back.MultiplyPoint3x4(p + Vector3.up * dy);
                    moved++;
                }
                if (moved == 0) continue;
                filter.sharedMesh.vertices = at;
                filter.sharedMesh.RecalculateBounds();
                Debug.Log($"BRIDGEGROUND {filter.name}: {moved} corners lifted");
            }
        }

        static readonly string[] Cut = { "Roads", "Sidewalks", "Grass", "Kerbs", "Bridge decks", "Bridge parapets", "Lane markings white", "Lane markings yellow" };

        static bool Sheet(string name) => name is "Roads" or "Sidewalks" or "Kerbs" || name.StartsWith("Lane markings", StringComparison.Ordinal);

        /// <summary>Whether the railway bridge's outlines take anything out of meshes of this name.</summary>
        internal static bool RailCuts(string name) => name is "Bridge decks" or "Bridge parapets" or "Railway" or "Grass" || Sheet(name);

        static Drop[] For(Drop[] drops, string name) => Array.FindAll(drops, d =>
            // low: the flat lower deck of the old 5-in-1, under I-380, whose own deck stays
            // road: the approaches of the 5-in-1, where a graded slab takes the place of the streets that ran down the banks
            d.kerb ? name == "Kerbs" :
            d.road ? name is "Roads" or "Sidewalks" or "Kerbs" or "Grass" :
            !string.IsNullOrEmpty(d.model) ? name == "Sidewalks" :
            d.low ? name is "Bridge decks" or "Bridge parapets" :
            d.rail ? (d.pad ? Sheet(name) : d.ballast ? name == "Railway" || Sheet(name) : name is "Bridge decks" or "Bridge parapets")
                   : name != "Railway" && (!d.paint || name.StartsWith("Lane", StringComparison.Ordinal)));

        /// <summary>The outlines of the bridges with models of their own (railway, 5-in-1) alone, out of a mesh the scene holds. to: from the mesh to model space.</summary>
        internal static void CutRail(Mesh mesh, Matrix4x4 to, string name)
        {
            var drops = Load()?.drops;
            if (drops != null) Remove(mesh, to, Array.FindAll(For(drops, name), d => d.rail || d.low || d.road));
            if (name.StartsWith("Lane", StringComparison.Ordinal)) FiveApproaches.Regrade(mesh, to);
        }

        // Takes everything inside the outlines away, seen from above. Upright faces are cut the same way
        static void Remove(Mesh mesh, Matrix4x4 to, Drop[] drops)
        {
            var at = mesh.vertices;
            var map = Array.ConvertAll(at, p => { var q = to.MultiplyPoint3x4(p); return new Vector2(-q.x, -q.z); });
            var normals = mesh.normals; var tangents = mesh.tangents; var colours = mesh.colors; var uv = mesh.uv; var uv2 = mesh.uv2;
            List<Vector3> outAt = new(at), outNormals = new(normals); List<Vector4> outTangents = new(tangents);
            List<Color> outColours = new(colours); List<Vector2> outUv = new(uv), outUv2 = new(uv2);
            int touched = 0;
            var all = new List<int>[mesh.subMeshCount];
            for (int s = 0; s < all.Length; s++)
            {
                var input = mesh.GetTriangles(s);
                var output = all[s] = new List<int>(input.Length);
                for (int i = 0; i < input.Length; i += 3)
                {
                    int a = input[i], b = input[i + 1], c = input[i + 2];
                    Vector2 low = Vector2.Min(map[a], Vector2.Min(map[b], map[c])), high = Vector2.Max(map[a], Vector2.Max(map[b], map[c]));
                    List<List<Vector3>> left = null;
                    foreach (var d in drops)
                    {
                        Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
                        for (int k = 0; k < d.v.Length; k += 2) { var p = new Vector2(d.v[k], d.v[k + 1]); min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
                        if (high.x < min.x || high.y < min.y || low.x > max.x || low.y > max.y) continue;
                        if (d.low && (to.MultiplyPoint3x4(at[a]).y > 6 || to.MultiplyPoint3x4(at[b]).y > 6 || to.MultiplyPoint3x4(at[c]).y > 6)) continue;
                        left ??= new List<List<Vector3>> { new() { Vector3.right, Vector3.up, Vector3.forward } };
                        var next = new List<List<Vector3>>();
                        foreach (var piece in left) Outside(piece, d.v, w => map[a] * w.x + map[b] * w.y + map[c] * w.z, next);
                        left = next;
                    }
                    if (left == null) { output.Add(a); output.Add(b); output.Add(c); continue; }
                    touched++;
                    foreach (var piece in left)
                        for (int k = 2; k < piece.Count; k++)
                            foreach (var w in new[] { piece[0], piece[k - 1], piece[k] })
                            {
                                output.Add(outAt.Count);
                                outAt.Add(at[a] * w.x + at[b] * w.y + at[c] * w.z);
                                if (normals.Length > 0) outNormals.Add((normals[a] * w.x + normals[b] * w.y + normals[c] * w.z).normalized);
                                if (tangents.Length > 0) outTangents.Add(tangents[a]);
                                if (colours.Length > 0) outColours.Add(colours[a] * w.x + colours[b] * w.y + colours[c] * w.z);
                                if (uv.Length > 0) outUv.Add(uv[a] * w.x + uv[b] * w.y + uv[c] * w.z);
                                if (uv2.Length > 0) outUv2.Add(uv2[a] * w.x + uv2[b] * w.y + uv2[c] * w.z);
                            }
                }
            }
            if (touched == 0) return;
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(outAt);
            if (normals.Length > 0) mesh.SetNormals(outNormals);
            if (tangents.Length > 0) mesh.SetTangents(outTangents);
            if (colours.Length > 0) mesh.SetColors(outColours);
            if (uv.Length > 0) mesh.SetUVs(0, outUv);
            if (uv2.Length > 0) mesh.SetUVs(1, outUv2);
            for (int s = 0; s < all.Length; s++) mesh.SetTriangles(all[s], s);
            mesh.RecalculateBounds();
            Debug.Log($"BRIDGEGROUND cut {mesh.name}: {touched} triangles");
        }

        // What is left of a piece outside a convex outline that runs counterclockwise
        static void Outside(List<Vector3> piece, float[] ring, Func<Vector3, Vector2> map, List<List<Vector3>> into)
        {
            int n = ring.Length / 2;
            var whole = piece;
            var parts = new List<List<Vector3>>();
            for (int k = 0; k < n && piece.Count >= 3; k++)
            {
                Vector2 a = new(ring[k * 2], ring[k * 2 + 1]), e = new Vector2(ring[(k + 1) % n * 2], ring[(k + 1) % n * 2 + 1]) - a;
                List<Vector3> inner = new(), outer = new();
                for (int i = 0; i < piece.Count; i++)
                {
                    Vector3 p = piece[i], q = piece[(i + 1) % piece.Count];
                    Vector2 u = map(p) - a, v = map(q) - a;
                    float dp = e.x * u.y - e.y * u.x, dq = e.x * v.y - e.y * v.x;
                    if (dp >= 0) inner.Add(p); else outer.Add(p);
                    if (dp >= 0 != dq >= 0) { var x = Vector3.Lerp(p, q, dp / (dp - dq)); inner.Add(x); outer.Add(x); }
                }
                if (outer.Count >= 3) parts.Add(outer);
                piece = inner;
            }
            if (piece.Count < 3) into.Add(whole); else into.AddRange(parts);       // nothing of it was inside: keep it as it was
        }

        static float At(Lift l, float x, float z)
        {
            float u = (x - l.x) / l.step - .5f, v = (z - l.z) / l.step - .5f;
            int i = Mathf.FloorToInt(u), k = Mathf.FloorToInt(v);
            if (i < 0 || k < 0 || i >= l.w - 1 || k >= l.h - 1) return 0;
            u -= i; v -= k;
            return Mathf.Lerp(Mathf.Lerp(l.dy[k * l.w + i], l.dy[k * l.w + i + 1], u), Mathf.Lerp(l.dy[(k + 1) * l.w + i], l.dy[(k + 1) * l.w + i + 1], u), v);
        }
    }
}
