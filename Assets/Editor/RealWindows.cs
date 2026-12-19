using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower.EditorTools
{
    /// <summary>Puts rooms behind the windows of chosen downtown buildings, painted and modelled ones, and a street reflection in the glass.</summary>
    public static class RealWindows
    {
        public const string Folder = "Assets/Generated/Windows";
        const float ProbeCell = 200;

        static bool HasWindows(MeshRenderer r) => r && r.sharedMaterials.Any(m => m && (m.name.StartsWith("Facade_") || m.name.StartsWith("Detailed_Glass")));

        /// <summary>The downtown buildings. The outer tiles have no wall coordinates to line rooms up with.</summary>
        static BreakableBuilding[] Downtown() => Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Exclude)
            .Where(b => b.transform.root.name.StartsWith("downtown_cedar_rapids") && (HasWindows(b.GetComponent<MeshRenderer>()) || HasWindows(b.details))).ToArray();

        static WindowReflections Apply(BreakableBuilding[] chosen)
        {
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Generated", "Windows");
            var all = chosen;

            var glass = Asset(new Material(Shader.Find("CRBoom/Glass Windows")), "GlassWindows.mat");
            var painted = new Dictionary<Material, Material>();
            string meshes = Folder + "/WindowMeshes.asset";
            AssetDatabase.DeleteAsset(meshes);
            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.CreateAsset(store, meshes);

            int paneCount = 0;
            foreach (var b in chosen)
            {
                foreach (var r in new[] { b.GetComponent<MeshRenderer>(), b.details })
                {
                    if (!r) continue;
                    var mats = r.sharedMaterials;
                    for (int s = 0; s < mats.Length; s++)
                    {
                        if (mats[s].name.StartsWith("Facade_"))
                        {
                            if (!painted.TryGetValue(mats[s], out var m)) painted[mats[s]] = m = Painted(mats[s], all);
                            mats[s] = m;
                        }
                        else if (mats[s].name.StartsWith("Detailed_Glass"))
                        {
                            var f = r.GetComponent<MeshFilter>();
                            var mesh = Panes(f.sharedMesh, s, r.transform, Readable(mats[s].mainTexture), out int panes, out int rooms);
                            mesh.name = r.name + " windows";
                            AssetDatabase.AddObjectToAsset(mesh, store);
                            f.sharedMesh = mesh;
                            mats[s] = glass;
                            paneCount += panes;
                        }
                    }
                    r.sharedMaterials = mats;
                }
            }

            var root = new GameObject("Window reflections").AddComponent<WindowReflections>();
            root.probes = chosen.Select(b => b.GetComponent<MeshRenderer>().bounds.center)
                .GroupBy(c => new Vector2Int(Mathf.FloorToInt(c.x / ProbeCell), Mathf.FloorToInt(c.z / ProbeCell)))
                .Select(g => Probe(g.Key, root.transform)).Where(p => p).ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log($"Real windows: {chosen.Length} buildings, {paneCount} panes, {painted.Count} wall atlases, {root.probes.Length} reflection spots");
            return root;
        }

        // Over the street nearest the middle of this part of town
        static ReflectionProbe Probe(Vector2Int cell, Transform parent)
        {
            var mid = new Vector3((cell.x + .5f) * ProbeCell, 0, (cell.y + .5f) * ProbeCell);
            Vector3? street = null;
            float best = float.MaxValue;
            for (float x = -ProbeCell / 2; x <= ProbeCell / 2; x += 5)
                for (float z = -ProbeCell / 2; z <= ProbeCell / 2; z += 5)
                {
                    float d = x * x + z * z;
                    if (d >= best || !Physics.Raycast(mid + new Vector3(x, 250, z), Vector3.down, out var hit, 400)) continue;
                    if (hit.collider.name == "Roads") { best = d; street = hit.point + Vector3.up * 7; }
                }
            if (street == null) { Debug.LogWarning("No street for a reflection at " + mid); return null; }
            var go = new GameObject($"Reflection {cell.x} {cell.y}");
            go.transform.SetParent(parent);
            go.transform.position = street.Value;
            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = 256;
            probe.hdr = true;
            probe.boxProjection = true;
            probe.nearClipPlane = .3f; probe.farClipPlane = 1500;
            probe.shadowDistance = 80;
            probe.blendDistance = 40;
            probe.center = new Vector3(mid.x, street.Value.y + 45, mid.z) - street.Value;
            probe.size = new Vector3(ProbeCell + 100, 120, ProbeCell + 100);      // past the edge, for buildings that straddle it
            return probe;
        }

        /// <summary>Builds the game with real windows downtown. They go on a copy, so the saved scene keeps the old ones.</summary>
        public static bool Build(string exe, bool rooms = false, string sourceScene = DowntownSceneBuilder.ScenePath)
        {
            var scene = EditorSceneManager.OpenScene(sourceScene);
            Physics.SyncTransforms();
            var chosen = Downtown();
            var entries = Entries(chosen);
            var root = Apply(chosen);
            foreach (var e in entries) { e.newMesh = e.renderer.GetComponent<MeshFilter>().sharedMesh; e.newMaterials = e.renderer.sharedMaterials; }
            if (rooms) { RealRooms.Apply(entries, root.transform); RealRooms.ApplyTower(root.transform); }
            root.gameObject.AddComponent<WindowCompare>().entries = entries;
            // Same scene name, because some scripts look for it
            const string temp = Folder + "/DowntownWalk.unity";
            EditorSceneManager.SaveScene(scene, temp, true);
            try
            {
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { temp }, locationPathName = exe, target = BuildTarget.StandaloneWindows64, targetGroup = BuildTargetGroup.Standalone });
                Debug.Log($"Game build {report.summary.result}: {report.summary.totalErrors} errors, {report.summary.totalSize >> 20} MB, {report.summary.outputPath}");
                return report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
            }
            finally
            {
                AssetDatabase.DeleteAsset(temp);
                EditorSceneManager.OpenScene(sourceScene);                         // drops the changes
            }
        }

        [MenuItem("Alliant Tower/Build Window Test")]
        public static void BuildTest() => Build("Build/WindowTest/CRBoom.exe");

        [MenuItem("Alliant Tower/Build Real Rooms Test")]
        public static void BuildRoomsTest()
        {
            bool ok = Build("Build/RoomTest/CRBoom.exe", true);
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>Batch: makes the rooms and checks them without building the game.</summary>
        public static void CheckRooms()
        {
            EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            Physics.SyncTransforms();
            var chosen = Downtown();
            var entries = Entries(chosen);
            var before = entries.ToDictionary(e => (Renderer)e.renderer, e => e.oldMesh);
            foreach (var b in chosen) if (!before.ContainsKey(b.GetComponent<MeshRenderer>())) before[b.GetComponent<MeshRenderer>()] = b.GetComponent<MeshFilter>().sharedMesh;
            foreach (var b in chosen) if (b.details && !before.ContainsKey(b.details)) before[b.details] = b.details.GetComponent<MeshFilter>().sharedMesh;
            var root = Apply(chosen);
            foreach (var e in entries) { e.newMesh = e.renderer.GetComponent<MeshFilter>().sharedMesh; e.newMaterials = e.renderer.sharedMaterials; }
            RealRooms.Apply(entries, root.transform);
            RealRooms.ApplyTower(root.transform);
            RealRooms.Check(entries, before);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        static WindowCompare.Entry[] Entries(BreakableBuilding[] chosen) => chosen.SelectMany(b => new[] { b.GetComponent<MeshRenderer>(), b.details }.Where(HasWindows).Select(r => new WindowCompare.Entry
            { building = b, renderer = r, oldMesh = r.GetComponent<MeshFilter>().sharedMesh, oldMaterials = r.sharedMaterials })).ToArray();

        static T Asset<T>(T o, string name) where T : Object
        {
            AssetDatabase.DeleteAsset(Folder + "/" + name);
            AssetDatabase.CreateAsset(o, Folder + "/" + name);
            return o;
        }

        // ---- painted windows: one texture per atlas saying which room each texel looks into
        static float[][] wallRows;

        static Material Painted(Material from, BreakableBuilding[] all)
        {
            wallRows ??= File.ReadLines("Assets/DowntownWalk/walls.csv").Skip(1).Select(l => l.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToArray();
            const int N = 2048;
            var px = new Color32[N * N];
            int walls = 0;
            foreach (var b in all)
            {
                var r = b.GetComponent<MeshRenderer>();
                var mesh = b.GetComponent<MeshFilter>().sharedMesh;
                List<Vector2> atlas = null, metres = null, id = null;
                for (int s = 0; s < r.sharedMaterials.Length; s++)
                {
                    if (r.sharedMaterials[s] != from) continue;
                    if (atlas == null)
                    {
                        mesh.GetUVs(0, atlas = new List<Vector2>()); mesh.GetUVs(2, metres = new List<Vector2>()); mesh.GetUVs(3, id = new List<Vector2>());
                        if (metres.Count == 0 || id.Count == 0) break;
                    }
                    var t = mesh.GetTriangles(s);
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        var row = wallRows[Mathf.RoundToInt(id[t[i]].x)];
                        Fill(px, N, atlas[t[i]], atlas[t[i + 1]], atlas[t[i + 2]], metres[t[i]], metres[t[i + 1]], metres[t[i + 2]], row);
                        walls++;
                    }
                }
            }
            var map = new Texture2D(N, N, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            map.SetPixels32(px);
            map.Apply(false, true);
            Asset(map, from.name + "_Rooms.asset");
            var m = new Material(Shader.Find("CRBoom/Facade Windows"));
            foreach (string p in new[] { "_MainTex", "_DetailAlbedoMap", "_MetallicGlossMap" })
            {
                m.SetTexture(p, from.GetTexture(p));
                m.SetTextureScale(p, from.GetTextureScale(p)); m.SetTextureOffset(p, from.GetTextureOffset(p));
            }
            m.SetColor("_Color", from.color);
            m.SetTexture("_RoomMap", map);
            return Asset(m, from.name + "_Windows.mat");
        }

        static void Fill(Color32[] px, int n, Vector2 a, Vector2 b, Vector2 c, Vector2 ma, Vector2 mb, Vector2 mc, float[] row)
        {
            Vector2 e = (b - a) * n, f = (c - a) * n;
            float det = e.x * f.y - e.y * f.x;
            if (Mathf.Abs(det) < .5f) return;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x, c.x) * n)), x1 = Mathf.Min(n - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x, c.x) * n));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y, c.y) * n)), y1 = Mathf.Min(n - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y, c.y) * n));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 d = new Vector2(x + .5f, y + .5f) - a * n;
                    float u = (d.x * f.y - d.y * f.x) / det, v = (e.x * d.y - e.y * d.x) / det;
                    if (u < -.02f || v < -.02f || u + v > 1.02f) continue;
                    px[y * n + x] = Texel(ma + (mb - ma) * u + (mc - ma) * v, row);
                }
        }

        // wall,x0,pitch_x,win_w,count_x,y0,pitch_y,win_h,count_y,shop_base,shop_top,shop_type,skin,seed,blinds,bay,open
        static Color32 Texel(Vector2 p, float[] w)
        {
            float left, width, bottom, height;
            int cellX, cellY, shop = 0;
            if (w[11] > .5f && w[11] < 1.5f && p.y < w[10])
            {
                width = w[15] * Mathf.Max(1, Mathf.Round(7f / w[15]));            // two shopfront bays to a shop
                cellX = Mathf.FloorToInt(p.x / width); cellY = 0;
                left = cellX * width; bottom = w[9]; height = w[10] - w[9] - .3f;
                shop = 128;
            }
            else if (w[4] > .5f && w[8] > .5f && w[16] < 2.5f)                    // 3 = open parking deck
            {
                int join = w[2] < 2.6f ? 2 : 1;                                   // narrow windows share a room in pairs
                width = w[2] * join;
                cellX = Mathf.FloorToInt((p.x - w[1]) / width);
                cellY = Mathf.Clamp(Mathf.FloorToInt((p.y - w[5] + (w[6] - w[7]) / 2) / w[6]), 0, (int)w[8] - 1);
                left = w[1] + cellX * width;
                height = Mathf.Clamp(w[6] - .3f, 2.4f, 5.2f);
                bottom = w[5] + cellY * w[6] - Mathf.Clamp(height - w[7] - .4f, .1f, 1);
            }
            else return default;
            int wk = Mathf.Clamp(Mathf.RoundToInt((width - 1.5f) / .25f), 1, 31), hk = Mathf.Clamp(Mathf.RoundToInt((height - 2.4f) / .4f), 0, 7);
            int seed = Mathf.Abs((cellX * 73 + cellY * 179 + (int)(w[0] * 37)) % 127);
            return new Color32((byte)(Mathf.Clamp01((p.x - left) / width) * 255), (byte)(Mathf.Clamp01((p.y - bottom) / (2.4f + hk * .4f)) * 255), (byte)(wk + hk * 32), (byte)(seed + shop));
        }

        static Texture2D Readable(Texture t)
        {
            var copy = new Texture2D(2, 2);
            copy.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(t)));
            return copy;
        }

        // ---- modelled panes
        class Pane { public List<int> tris = new List<int>(); public Vector3 n, t; public float off, x0 = 1e9f, x1 = -1e9f, y0 = 1e9f, y1 = -1e9f; }

        static int Root(int[] p, int i) { while (p[i] != i) i = p[i] = p[p[i]]; return i; }

        static Mesh Panes(Mesh src, int sub, Transform at, Texture2D palette, out int count, out int rooms)
        {
            var mesh = Object.Instantiate(src);
            mesh.indexFormat = IndexFormat.UInt32;
            var verts = src.vertices.ToList(); var normals = src.normals.ToList();
            var uv0 = new List<Vector2>(); src.GetUVs(0, uv0);
            var uv1 = new List<Vector2>(); src.GetUVs(1, uv1);
            while (uv1.Count < verts.Count) uv1.Add(Vector2.zero);
            var subs = Enumerable.Range(0, src.subMeshCount).Select(i => src.GetTriangles(i)).ToArray();
            var tri = subs[sub];
            var w = verts.Select(at.TransformPoint).ToArray();

            // Triangles that share corners and face the same way make a pane
            int n = tri.Length / 3;
            var link = Enumerable.Range(0, n).ToArray();
            var seen = new Dictionary<(Vector3Int, Vector3Int), int>();
            var face = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                face[i] = Vector3.Cross(w[tri[i * 3 + 1]] - w[tri[i * 3]], w[tri[i * 3 + 2]] - w[tri[i * 3]]).normalized;
                for (int k = 0; k < 3; k++)
                {
                    var key = (Vector3Int.RoundToInt(w[tri[i * 3 + k]] * 100), Vector3Int.RoundToInt(face[i] * 10));
                    if (seen.TryGetValue(key, out int j)) link[Root(link, i)] = Root(link, j); else seen[key] = i;
                }
            }
            var panes = new Dictionary<int, Pane>();
            for (int i = 0; i < n; i++)
            {
                if (!panes.TryGetValue(Root(link, i), out var p))
                {
                    panes[Root(link, i)] = p = new Pane { n = face[i] };
                    p.t = Vector3.Cross(Vector3.up, p.n).normalized;
                    p.off = Vector3.Dot(p.n, w[tri[i * 3]]);
                }
                for (int k = 0; k < 3; k++)
                {
                    int v = tri[i * 3 + k];
                    float x = Vector3.Dot(w[v], p.t);
                    p.tris.Add(v);
                    p.x0 = Mathf.Min(p.x0, x); p.x1 = Mathf.Max(p.x1, x); p.y0 = Mathf.Min(p.y0, w[v].y); p.y1 = Mathf.Max(p.y1, w[v].y);
                }
            }

            // Panes side by side with only a mullion between them look into the same room
            var list = panes.Values.ToArray();
            var same = Enumerable.Range(0, list.Length).ToArray();
            for (int i = 0; i < list.Length; i++)
                for (int j = 0; j < i; j++)
                {
                    Pane a = list[i], b = list[j];
                    if (Vector3.Dot(a.n, b.n) < .995f || Mathf.Abs(a.off - b.off) > .2f) continue;
                    float gx = Mathf.Max(a.x0, b.x0) - Mathf.Min(a.x1, b.x1), gy = Mathf.Max(a.y0, b.y0) - Mathf.Min(a.y1, b.y1);
                    if (gx < .35f && gy < .35f && (gx < -.1f || gy < -.1f)) same[Root(same, i)] = Root(same, j);
                }
            count = list.Length; rooms = 0;
            var made = new List<int>();
            foreach (var g in Enumerable.Range(0, list.Length).GroupBy(i => Root(same, i)))
            {
                rooms++;
                float x0 = g.Min(i => list[i].x0), x1 = g.Max(i => list[i].x1), y0 = g.Min(i => list[i].y0), y1 = g.Max(i => list[i].y1);
                float gw = x1 - x0, gh = y1 - y0, rw, rh;
                if (gw < 2.5f) { rw = Mathf.Max(gw + 1.2f, 2.6f); x0 -= (rw - gw) / 2; } else rw = gw / Mathf.Max(1, Mathf.Round(gw / 4.5f));
                if (gh > 4.5f) rh = gh / Mathf.Max(1, Mathf.Round(gh / 3.7f)); else { float sill = Mathf.Clamp(2.7f - gh - .3f, .1f, .9f); rh = gh + sill + .3f; y0 -= sill; }
                rw = Mathf.Ceil(rw * 10 - .01f) / 10; rh = Mathf.Ceil(rh * 10 - .01f) / 10;   // what the shader gets
                int seed = Mathf.Abs(Mathf.RoundToInt(x0 * 13 + y0 * 29 + list[g.Key].off * 7)) % 64;
                foreach (int i in g)
                {
                    var p = list[i];
                    Color c = palette.GetPixelBilinear(uv0[p.tris[0]].x, uv0[p.tris[0]].y);
                    int tint = Mathf.RoundToInt(c.r * 15) * 256 + Mathf.RoundToInt(c.g * 15) * 16 + Mathf.RoundToInt(c.b * 15);
                    bool room = Mathf.Abs(p.n.y) < .3f && p.x1 - p.x0 > .15f && p.y1 - p.y0 > .15f;
                    foreach (int v in p.tris)
                    {
                        made.Add(verts.Count);
                        verts.Add(verts[v]); normals.Add(normals[v]);
                        uv0.Add(new Vector2(seed + 64 * tint, room ? Mathf.Round(rw * 10) * 1000 + Mathf.Round(rh * 10) : 0));
                        uv1.Add(new Vector2(Vector3.Dot(w[v], p.t) - x0, w[v].y - y0));
                    }
                }
            }
            subs[sub] = made.ToArray();
            mesh.Clear();
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts); mesh.SetNormals(normals); mesh.SetUVs(0, uv0); mesh.SetUVs(1, uv1);
            mesh.subMeshCount = subs.Length;
            for (int i = 0; i < subs.Length; i++) mesh.SetTriangles(subs[i], i);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
