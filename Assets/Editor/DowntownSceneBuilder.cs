using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Menu: Alliant Tower / Build Downtown Scene. Puts the downtown model and the breakable tower in one scene.
    /// The tower, camera and debris objects are copied out of the demo scene, which is left as it is.
    /// </summary>
    public static class DowntownSceneBuilder
    {
        const string City = "Assets/DowntownWalk/downtown_cedar_rapids.fbx";
        const string TilesRoot = "Assets/DowntownWalk/Tiles";
        internal const string TilePrefix = "CityTile_";
        const string DemoScene = "Assets/Generated/AlliantTowerDemo.unity";
        const string MeshPath = "Assets/Generated/Downtown/Meshes.asset";
        const string LandmarkPath = "Assets/DowntownWalk/landmarks.json";         // outlines of the detailed buildings, from downtown-walk/data/world.bin
        const string CorePath = "Assets/DowntownWalk/landmark_cores.json";        // the solids inside them, from Tools~/landmark_cores.py
        const string BridgePath = "Assets/DowntownWalk/landmark_bridges.json";    // Quaker Oats conveyors, from Tools~/landmark_bridges.py
        const string RawPath = "Library/LandmarkGeometry.bin";
        const string InnerPath = "Assets/Generated/BrokenWall.mat";
        const string SkywalkMatPath = "Assets/Generated/SkywalkGlass.mat";
        const string SkywalkTexPath = "Assets/Generated/SkywalkGlass.png";
        public const string ScenePath = "Assets/DowntownWalk/DowntownWalk.unity";

        // The breakable tower's origin is the middle of its slab; the model's is the podium corner it was measured from
        static readonly Vector3 TowerOffset = new Vector3(38.35f, 0, 10.2f);
        static readonly string[] NoCollider = { "Lane markings", "Trees", "Street", "Sign poles", "Traffic signals", "Benches", "Bollards", "Casino plants" };
        static readonly string[] Duplicates = { "River View Condos" };            // also modelled as part of the Ground Transportation Center
        static readonly string[] Ground = { "Ground base", "Sidewalks", "Roads", "Parking lots", "Plazas", "Grass", "Kerbs", "Scrub", "Railway", "Riverbed" };
        static readonly string[] NonBuildingExact = { "River", "Far terrain", "Skywalks", "Bridge decks", "Bridge parapets", "Detailed", "Alliant Tower", "McGrath Amphitheatre" };

        static bool IsNonBuilding(string name) =>
            Ground.Contains(name) ||
            NonBuildingExact.Contains(name) ||
            Duplicates.Contains(name) ||
            NoCollider.Any(n => name.StartsWith(n, System.StringComparison.OrdinalIgnoreCase)) ||
            name.StartsWith("Skywalk ", System.StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(TrimSuffix, System.StringComparison.Ordinal) ||       // handed to its building by AttachTrim
            name.EndsWith(InteriorSuffix, System.StringComparison.Ordinal) ||   // rooms you can walk through, set up by AttachCourthouse
            name.StartsWith("Landscape ", System.StringComparison.Ordinal);      // solid scenery, not a breakable building (e.g. the East roundabout island)

        [MenuItem("Alliant Tower/Build Downtown Scene")]
        public static void Build()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("Leave play mode first."); return; }
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var importer = (ModelImporter)AssetImporter.GetAtPath(City);
            if (!importer.isReadable) { importer.isReadable = true; importer.SaveAndReimport(); }   // buildings are cut up during play

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var city = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(City), scene);
            city.transform.rotation = Quaternion.Euler(0, 180, 0);                // the FBX comes in facing south; this makes +Z north
            foreach (var r in city.GetComponentsInChildren<MeshRenderer>())
            {
                if (r.name.StartsWith("Trees")) { r.gameObject.SetActive(false); continue; }
                if (r.name != "River" && !NoCollider.Any(n => r.name.StartsWith(n))) r.gameObject.AddComponent<MeshCollider>();
            }
            var extraTiles = InstantiateTiles(scene);
            CasinoSite.CutOldGround(extraTiles.Prepend(city));
            Physics.SyncTransforms();
            var store = MakeBreakable(city.transform);
            SetupExtraTiles(extraTiles, city.transform, store);

            var spot = city.transform.Find("Alliant Tower");
            foreach (Transform part in spot) part.gameObject.SetActive(false);    // the unbreakable version
            var demo = EditorSceneManager.OpenScene(DemoScene, OpenSceneMode.Additive);
            foreach (var root in demo.GetRootGameObjects())
            {
                if (root.name == "Ground" || root.name == "Sun") continue;
                SceneManager.MoveGameObjectToScene(root, scene);
            }
            SceneManager.SetActiveScene(scene);
            EditorSceneManager.CloseScene(demo, true);                            // closed without saving

            var tower = Object.FindAnyObjectByType<StructureGraph>().transform;
            tower.name = "Alliant Tower (breakable)";
            // Blender FBX exports with bake_space_transform=False leave the Empty pitched -90 deg on X;
            // normalize to an upright Y-yaw frame matching the original baked export.
            Quaternion spotRot = Vector3.Dot(spot.up, Vector3.up) < 0.5f
                ? spot.rotation * Quaternion.Euler(90f, 0f, 0f) * Quaternion.Euler(0f, 180f, 0f)
                : spot.rotation;
            Vector3 SpotPoint(Vector3 local) => spot.position + spotRot * local;
            tower.SetPositionAndRotation(SpotPoint(TowerOffset), spotRot);
            foreach (var w in Object.FindObjectsByType<Skywalk>(FindObjectsInactive.Exclude)) w.towers = new[] { tower.GetComponent<StructureGraph>() };
            AddFloor(tower);
            MakeLikeTheOthers(tower.GetComponent<StructureGraph>());

            // Start where the web page does: on the sidewalk off the 3rd Ave corner, looking up at the tower
            var player = Object.FindAnyObjectByType<FlyCamera>().transform;
            Physics.SyncTransforms();
            Vector3 start = SpotPoint(new Vector3(118, 60, -16));
            if (Physics.Raycast(start, Vector3.down, out var ground, 100)) start = ground.point + Vector3.up * 1.7f;
            player.position = start;
            player.rotation = Quaternion.LookRotation(SpotPoint(new Vector3(40, 34, 8)) - start);
            var cam = player.GetComponentInChildren<Camera>();
            cam.fieldOfView = 72;
            cam.farClipPlane = 9000;
            Light(cam);

            I380Builder.Build(scene);                                             // interstate dressing, see I380Builder.cs
            UnionPacificBridge.Add(scene);
            Dec25Models.Install(scene);
            ParkingRamp3.Install(Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include).Single(b => b.name == ParkingRamp3.Target));
            EditorSceneManager.SaveScene(scene, ScenePath);
            var others = EditorBuildSettings.scenes.Where(s => s.path != ScenePath && s.path != DemoScene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true), new EditorBuildSettingsScene(DemoScene, true) }.Concat(others).ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("Downtown scene saved to " + ScenePath);
        }

        // ---- breakable buildings
        [System.Serializable] class Landmark { public string name; public float height; public float[] x, z; }
        [System.Serializable] class Landmarks { public Landmark[] landmarks; }

        static MeshStore MakeBreakable(Transform city)
        {
            var pad = AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Sidewalks.mat")
                   ?? AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Ground_base.mat");
            var inner = LoadOrCreateInnerMaterial();
            AssetDatabase.DeleteAsset(MeshPath);
            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.CreateAsset(store, MeshPath);

            foreach (string name in Duplicates) city.Find(name).gameObject.SetActive(false);

            // Plain buildings are the ones with a facade material; the detailed ones are lumped together and get sorted out below
            var buildings = city.GetComponentsInChildren<MeshRenderer>()
                .Where(r => r.gameObject.activeInHierarchy &&
                            !IsNonBuilding(r.name) &&
                            (r.transform.parent == null || r.transform.parent.name != "Alliant Tower") &&
                            (r.sharedMaterials.Any(m => m && m.name.StartsWith("Facade_")) ||
                             r.sharedMaterials.Any(m => m && m.name.StartsWith("Hero_")) ||
                             r.sharedMaterials.Any(m => m && m.name.StartsWith("Roofs"))))
                .Select(r =>
            {
                var b = r.gameObject.AddComponent<BreakableBuilding>();
                SampleGround(b, r.bounds);
                BuildingTypeSetup.Sort(b);
                return b;
            }).ToArray();
            var conveyors = new List<Skywalk>();
            var all = buildings.Concat(SplitDetails(city, buildings, store, pad, inner, conveyors)).ToArray();
            AttachTrim(city, buildings, store);
            if (buildings.FirstOrDefault(x => x.name == Courthouse) is { } court && city.Find(Courthouse + InteriorSuffix)) AttachCourthouse(city, court, store);
            SplitSkywalks(city, all, inner, store);
            foreach (var c in conveyors) FindEnds(c, all);
            var canopy = city.Find("McGrath Amphitheatre").gameObject.AddComponent<Skywalk>();   // a tent: no walls or floors, so it falls in sections too
            canopy.innerMaterial = inner;
            AssetDatabase.SaveAssets();
            return store;
        }

        static Material LoadOrCreateInnerMaterial()
        {
            var inner = AssetDatabase.LoadAssetAtPath<Material>(InnerPath);
            if (!inner)
            {
                inner = new Material(Shader.Find("Standard")) { color = new Color(.52f, .49f, .45f) };
                inner.SetFloat("_Glossiness", .08f);
                AssetDatabase.CreateAsset(inner, InnerPath);
            }
            return inner;
        }

        // downtown-walk/data/world_manifest.json: the one list of world areas (see downtown-walk/SYNC.md)
        [System.Serializable] class ManifestArea { public string name; public string status; public string unity_fbx; public int tx, ty; }
        [System.Serializable] class Manifest { public ManifestArea[] areas; }
        static readonly string ManifestPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(
            Application.dataPath, "..", "..", "..", "downtown-walk", "data", "world_manifest.json"));

        /// <summary>The built tiles in the manifest beside downtown: the model of each and its place in the grid.</summary>
        internal static IEnumerable<(string fbx, Vector2Int tile)> ManifestTiles()
        {
            if (!System.IO.File.Exists(ManifestPath)) yield break;
            foreach (var a in JsonUtility.FromJson<Manifest>(System.IO.File.ReadAllText(ManifestPath)).areas ?? System.Array.Empty<ManifestArea>())
                if (a.status == "built" && !string.IsNullOrEmpty(a.unity_fbx)) yield return (a.unity_fbx, new Vector2Int(a.tx, a.ty));
        }

        static string[] FindTileFbxs()
        {
            if (System.IO.File.Exists(ManifestPath))
            {
                var m = JsonUtility.FromJson<Manifest>(System.IO.File.ReadAllText(ManifestPath));
                var listed = new List<string>();
                foreach (var a in m.areas ?? System.Array.Empty<ManifestArea>())
                {
                    if (a.status != "built" || string.IsNullOrEmpty(a.unity_fbx)) continue;
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(a.unity_fbx) == null) { Debug.LogWarning($"World manifest lists {a.name} at {a.unity_fbx}, but there is no model there."); continue; }
                    listed.Add(a.unity_fbx);
                }
                return listed.OrderBy(p => p).ToArray();
            }
            Debug.LogWarning($"No world manifest at {ManifestPath}: importing every model under {TilesRoot}.");
            if (!AssetDatabase.IsValidFolder(TilesRoot)) return System.Array.Empty<string>();
            return AssetDatabase.FindAssets("t:Model", new[] { TilesRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p)
                .ToArray();
        }

        /// <summary>
        /// Batch and menu: brings in the built tiles that are not in DowntownWalk.unity yet and dresses the interstate again.
        /// Everything already in the scene stays as it is, unlike Build and RefreshTilesInOpenScene, which make it anew.
        /// </summary>
        [MenuItem("Alliant Tower/Add Missing City Tiles")]
        public static void AddMissingTiles()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("Leave play mode first."); return; }
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            DowntownWalkSetup.SetupNew();
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var city = roots.First(r => r.name.StartsWith("downtown_cedar_rapids")).transform;
            var store = AssetDatabase.LoadAssetAtPath<MeshStore>(MeshPath);
            if (!store) throw new System.InvalidOperationException("No mesh store at " + MeshPath + ": build the downtown scene first.");
            var there = new HashSet<string>(roots.Select(r => r.name));
            var tiles = InstantiateTiles(scene, fbx => !there.Contains(TilePrefix + System.IO.Path.GetFileNameWithoutExtension(fbx)));
            if (tiles.Count > 0)
            {
                Physics.SyncTransforms();
                SetupExtraTiles(tiles, city, store);
            }
            I380Builder.Build(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new System.InvalidOperationException("Could not save " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"Downtown Walk: added {tiles.Count} tile(s): {string.Join(", ", tiles.Select(t => t.name))}");
        }

        /// <summary>Batch, with -swapTile name: puts a tile that was built again into the saved scene in place of the old one, and leaves every other tile as it is.</summary>
        public static void SwapTile()
        {
            var args = System.Environment.GetCommandLineArgs();
            string name = args[System.Array.IndexOf(args, "-swapTile") + 1], dir = "Assets/DowntownWalk/Tiles/" + char.ToUpperInvariant(name[0]) + name.Substring(1);
            AssetDatabase.Refresh();
            foreach (string prefix in new[] { "Facade_", "Detailed_", "Roofs_", "Street_signs_" }) DowntownWalkSetup.SetupNamed(dir, prefix);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var city = roots.First(r => r.name.StartsWith("downtown_cedar_rapids")).transform;
            var store = AssetDatabase.LoadAssetAtPath<MeshStore>(MeshPath);
            if (!store) throw new System.InvalidOperationException("No mesh store at " + MeshPath);
            var old = roots.Single(r => r.name == TilePrefix + "tile_" + name);
            int before = old.GetComponentsInChildren<BreakableBuilding>(true).Length;
            Object.DestroyImmediate(old);
            var tiles = InstantiateTiles(scene, fbx => System.IO.Path.GetFileNameWithoutExtension(fbx) == "tile_" + name);
            if (tiles.Count != 1) throw new System.InvalidOperationException($"{tiles.Count} models for {name}");
            var bare = tiles[0].GetComponentsInChildren<MeshRenderer>(true).SelectMany(r => r.sharedMaterials.Select(m => (r.name, m))).Where(x => !x.m || !AssetDatabase.GetAssetPath(x.m).EndsWith(".mat")).Select(x => x.name).Distinct().ToArray();
            if (bare.Length > 0) throw new System.InvalidOperationException($"{bare.Length} objects without a proper material: {string.Join(", ", bare.Take(8))}");
            Physics.SyncTransforms();
            SetupExtraTiles(tiles, city, store);
            I380Builder.Build(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new System.InvalidOperationException("Could not save " + ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"Tile swap: {name}, {before} buildings before, {tiles[0].GetComponentsInChildren<BreakableBuilding>(true).Length} after");
        }

        static List<GameObject> InstantiateTiles(Scene scene, System.Func<string, bool> wanted = null)
        {
            var list = new List<GameObject>();
            foreach (var fbx in FindTileFbxs())
            {
                if (wanted != null && !wanted(fbx)) continue;
                var imp = (ModelImporter)AssetImporter.GetAtPath(fbx);
                if (imp && !imp.isReadable) { imp.isReadable = true; imp.SaveAndReimport(); }
                var tile = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbx), scene);
                tile.name = TilePrefix + System.IO.Path.GetFileNameWithoutExtension(fbx);
                tile.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0, 180, 0));
                foreach (var r in tile.GetComponentsInChildren<MeshRenderer>())
                {
                    if (r.name.StartsWith("Trees")) { r.gameObject.SetActive(false); continue; }
                    if (r.name != "River" && !NoCollider.Any(n => r.name.StartsWith(n))) r.gameObject.AddComponent<MeshCollider>();
                }
                list.Add(tile);
            }
            return list;
        }

        static void SetupExtraTiles(List<GameObject> tiles, Transform city, MeshStore store)
        {
            if (tiles.Count == 0) return;
            var pad = AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Sidewalks.mat")
                   ?? AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Ground_base.mat");
            var inner = LoadOrCreateInnerMaterial();
            var bounds = new List<Bounds>();
            int totalBld = 0;
            foreach (var tile in tiles)
            {
                var tileBounds = new Bounds();
                bool hasBounds = false;
                foreach (var r in tile.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!Ground.Contains(r.name)) continue;
                    if (!hasBounds) { tileBounds = r.bounds; hasBounds = true; }
                    else tileBounds.Encapsulate(r.bounds);
                }
                if (hasBounds) bounds.Add(tileBounds);

                var blds = tile.GetComponentsInChildren<MeshRenderer>()
                    .Where(r => r.gameObject.activeInHierarchy &&
                                !IsNonBuilding(r.name) &&
                                !r.GetComponent<BreakableBuilding>() &&
                                !r.GetComponent<Skywalk>() &&
                                r.GetComponent<MeshCollider>() != null)
                    .Select(r =>
                    {
                        var b = r.gameObject.AddComponent<BreakableBuilding>();
                        SampleGround(b, r.bounds);
                        BuildingTypeSetup.Sort(b);
                        return b;
                    }).ToArray();
                totalBld += blds.Length;
                if (tile.transform.Find("Skywalks")) SplitSkywalks(tile.transform, blds, inner, store);
            }
            CutFarTerrain(city, bounds, store);
            AssetDatabase.SaveAssets();
            Debug.Log($"Downtown Walk: loaded {tiles.Count} extra tile(s) with {totalBld} breakable buildings.");
        }

        // Removes Far terrain triangles overlapping any loaded extra tile so the coarse 40 m grid never pokes through streets or edges
        static void CutFarTerrain(Transform city, List<Bounds> tileBounds, MeshStore store)
        {
            if (!city || tileBounds.Count == 0) return;
            var farTr = city.Find("Far terrain");
            if (!farTr) return;
            var mf = farTr.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh) return;
            var src = mf.sharedMesh;
            var mesh = Object.Instantiate(src);
            var verts = mesh.vertices;
            var worldVerts = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++) worldVerts[i] = farTr.TransformPoint(verts[i]);

            bool Inside(Vector3 wp, float inset)
            {
                foreach (var b in tileBounds)
                    if (wp.x >= b.min.x + inset && wp.x <= b.max.x - inset && wp.z >= b.min.z + inset && wp.z <= b.max.z - inset)
                        return true;
                return false;
            }

            int removed = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var tris = mesh.GetTriangles(s);
                var kept = new List<int>(tris.Length);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = worldVerts[tris[i]], b = worldVerts[tris[i + 1]], c = worldVerts[tris[i + 2]];
                    Vector3 mid = (a + b + c) * (1f / 3f);
                    if (Inside(mid, 0f) || Inside(a, 1f) || Inside(b, 1f) || Inside(c, 1f))
                    {
                        removed++;
                        continue;
                    }
                    kept.Add(tris[i]);
                    kept.Add(tris[i + 1]);
                    kept.Add(tris[i + 2]);
                }
                mesh.SetTriangles(kept, s);
            }
            mesh.RecalculateBounds();
            mf.sharedMesh = store ? Save(mesh, "Far terrain (cut)", store) : mesh;
            var mc = farTr.GetComponent<MeshCollider>();
            if (mc) mc.sharedMesh = mf.sharedMesh;
            Debug.Log($"CutFarTerrain: removed {removed} Far terrain triangles under {tileBounds.Count} extra tile(s).");
        }

        [MenuItem("Alliant Tower/Refresh City Tiles In Open Scene")]
        public static void RefreshTilesInOpenScene()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("Leave play mode first."); return; }
            var scene = SceneManager.GetActiveScene();
            Transform city = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(TilePrefix)) Object.DestroyImmediate(root);
                else if (root.name.StartsWith("downtown_cedar_rapids")) city = root.transform;
            }
            var store = AssetDatabase.LoadAssetAtPath<MeshStore>(MeshPath);
            if (city)
            {
                foreach (var mf in city.GetComponentsInChildren<MeshFilter>())
                {
                    var mc = mf.GetComponent<MeshCollider>();
                    if (mc && mf.sharedMesh) mc.sharedMesh = mf.sharedMesh;
                }
            }
            var extraTiles = InstantiateTiles(scene);
            if (city) CasinoSite.CutOldGround(extraTiles.Prepend(city.gameObject));
            Physics.SyncTransforms();
            SetupExtraTiles(extraTiles, city, store);
            I380Builder.Build(scene);                                             // the new tiles' decks are whole again, so cut and dress once more
            UnionPacificBridge.Add(scene);
            Dec25Models.Install(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        internal static void SampleGround(BreakableBuilding b, Bounds bounds)
        {
            var points = new List<Vector3>();
            var corners = b.GetComponent<MeshFilter>().sharedMesh.vertices.Select(b.transform.TransformPoint).GroupBy(p => Vector3Int.RoundToInt(new Vector3(p.x, 0, p.z) * 4)).Select(g => g.First());
            foreach (var p in corners)
            {
                Vector3 outward = p - bounds.center;
                outward.y = 0;
                outward.Normalize();
                foreach (float off in new[] { 1.5f, .5f, 3f })
                    if (GroundBelow(p + outward * off, out float y)) { points.Add(new Vector3(p.x, y, p.z)); break; }
            }
            SetGround(b, bounds, points);
        }

        static void SetGround(BreakableBuilding b, Bounds bounds, List<Vector3> points)
        {
            if (points.Count == 0) points.Add(new Vector3(bounds.center.x, bounds.min.y + 1, bounds.center.z));
            b.ground = points.ToArray();
            b.streetY = points.Min(p => p.y);
            const int n = 12;
            for (int i = 0; i <= n; i++)
                for (int k = 0; k <= n; k++)
                {
                    float m = BreakableBuilding.FloorMargin * 1.2f;
                    var at = new Vector3(Mathf.Lerp(bounds.min.x - m, bounds.max.x + m, i / (float)n), 0, Mathf.Lerp(bounds.min.z - m, bounds.max.z + m, k / (float)n));
                    if (GroundBelow(at, out float y)) b.streetY = Mathf.Min(b.streetY, y);
                }
        }

        static bool GroundBelow(Vector3 p, out float y)
        {
            y = float.MinValue;
            p.y = 200;
            foreach (var hit in Physics.RaycastAll(p, Vector3.down, 400))
                if (Ground.Contains(hit.collider.name) || hit.collider.name == CasinoGrounds) y = Mathf.Max(y, hit.point.y);
            return y > float.MinValue;
        }

        // The windows of plain buildings are lumped into the detailed buildings' meshes. This gives each building its
        // own, and leaves the lumps with the rest.
        static List<BreakableBuilding> SplitDetails(Transform city, BreakableBuilding[] buildings, MeshStore store, Material pad, Material inner, List<Skywalk> conveyors)
        {
            var marks = JsonUtility.FromJson<Landmarks>(AssetDatabase.LoadAssetAtPath<TextAsset>(LandmarkPath).text).landmarks;
            var walls = buildings.Select(b => new BuildingCutter(new CutSource(b.GetComponent<MeshFilter>().sharedMesh, b.transform.localToWorldMatrix))).ToArray();
            var near = buildings.Select(b => { var x = b.GetComponent<Renderer>().bounds; x.Expand(3); return x; }).ToArray();
            var parts = buildings.Select(_ => new List<(Mesh mesh, bool[][] taken, MeshRenderer lump)>()).ToArray();
            var doubles = Duplicates.Select(n => city.Find(n)).Select(d => new BuildingCutter(new CutSource(d.GetComponent<MeshFilter>().sharedMesh, d.localToWorldMatrix))).ToArray();
            Material[] skin = null;
            var ofMark = marks.Select(_ => new List<BuildingCutter.DetailUnit>()).ToArray();
            var plan = JsonUtility.FromJson<Bridges>(AssetDatabase.LoadAssetAtPath<TextAsset>(BridgePath).text);
            var ofBridge = plan.bridges.Select(_ => new List<BuildingCutter.DetailUnit>()).ToArray();
            int orphans = 0, total = 0;
            foreach (var lump in city.GetComponentsInChildren<MeshRenderer>().Where(r => r.transform.parent == city && r.sharedMaterials[0].name.StartsWith("Detailed_")).ToArray())
            {
                skin ??= lump.sharedMaterials;
                var filter = lump.GetComponent<MeshFilter>();
                var mesh = filter.sharedMesh;
                bool[][] None() => Enumerable.Range(0, mesh.subMeshCount).Select(s => new bool[mesh.GetTriangles(s).Length / 3]).ToArray();
                var taken = new Dictionary<int, bool[][]>();
                foreach (var unit in BuildingCutter.Units(new CutSource(mesh, lump.transform.localToWorldMatrix, true)))
                {
                    total++;
                    foreach (var (s, _, p) in unit.parts) p.material = System.Array.IndexOf(skin, lump.sharedMaterials[s]);
                    int bridge = plan.Find(unit);
                    if (bridge >= 0) { ofBridge[bridge].Add(unit); continue; }
                    int mark = System.Array.FindIndex(marks, m => OnLandmark(m, unit.mid));
                    if (mark >= 0) { ofMark[mark].Add(unit); continue; }
                    int best = -1;
                    float fit = float.PositiveInfinity;
                    for (int i = 0; i < buildings.Length; i++)
                    {
                        if (!near[i].Contains(unit.mid)) continue;
                        float f = walls[i].Fit(unit);
                        if (f < fit) { fit = f; best = i; }
                    }
                    if (best < 0) best = System.Array.FindIndex(walls, w => near[System.Array.IndexOf(walls, w)].Contains(unit.mid) && w.Over(unit));
                    if (best < 0 && doubles.Any(d => !float.IsInfinity(d.Fit(unit)))) continue;   // belongs to a duplicate: dropped with it
                    if (best < 0) { orphans++; ofMark[Nearest(marks, unit.mid)].Add(unit); continue; }
                    if (!taken.TryGetValue(best, out var mine)) taken[best] = mine = None();
                    foreach (var (s, t, _) in unit.parts) mine[s][t] = true;
                }
                foreach (var t in taken) parts[t.Key].Add((mesh, t.Value, lump));
                lump.gameObject.SetActive(false);                                 // everything in it now belongs to some building
            }
            for (int i = 0; i < buildings.Length; i++)
            {
                if (parts[i].Count == 0) continue;
                // All lumps share the same two materials and the same placement, so a building's parts join into one mesh
                var first = parts[i][0].lump;
                var bySub = Enumerable.Range(0, first.sharedMaterials.Length).Select(s =>
                {
                    var m = new Mesh { indexFormat = IndexFormat.UInt32 };
                    m.CombineMeshes(parts[i].Select(p =>
                    {
                        int at = System.Array.IndexOf(p.lump.sharedMaterials, first.sharedMaterials[s]);
                        return new CombineInstance { mesh = Part(p.mesh, p.taken, true), subMeshIndex = at, transform = first.transform.worldToLocalMatrix * p.lump.transform.localToWorldMatrix };
                    }).ToArray(), true, true);
                    return m;
                }).ToArray();
                var joined = new Mesh { indexFormat = IndexFormat.UInt32 };
                joined.CombineMeshes(bySub.Select(m => new CombineInstance { mesh = m }).ToArray(), false, false);
                buildings[i].details = Child(first, buildings[i].transform, Save(joined, buildings[i].name + " details", store));
            }
            for (int i = 0; i < ofBridge.Length; i++)
            {
                if (ofBridge[i].Count == 0) { Debug.LogWarning("No geometry for conveyor " + plan.bridges[i].name); continue; }
                var go = SurfaceObject("Conveyor " + plan.bridges[i].name, city, ofBridge[i].SelectMany(u => u.parts.Select(p => p.polygon)), skin, store);
                var c = go.AddComponent<Skywalk>();
                c.innerMaterial = inner;
                conveyors.Add(c);
            }
            for (int i = 0; i < plan.bridges.Length; i++)
            {
                int under = plan.Carrier(i);
                if (under >= 0) conveyors.Find(c => c.name == "Conveyor " + plan.bridges[i].name).carriedBy = conveyors.Find(c => c.name == "Conveyor " + plan.bridges[under].name);
            }
            ExportLandmarks(ofMark);
            Debug.Log($"Windows and trim: {total} units, {buildings.Count(b => b.details)} of {buildings.Length} buildings got some, {orphans} given to the nearest landmark");
            return MakeLandmarks(city, marks, ofMark, skin, store, pad, inner);
        }

        // ---- landmarks
        [System.Serializable] class Bridge { public string name; public float width, height; public float[] path; }
        [System.Serializable]
        class Bridges
        {
            public Bridge[] bridges;
            public float[] legs;

            // The conveyor a unit is part of, or whose leg it is; -1 if neither
            public int Find(BuildingCutter.DetailUnit u)
            {
                var corners = u.parts.SelectMany(p => p.polygon.v).Select(v => v.p).ToList();
                for (int i = 0; i < bridges.Length; i++) if (corners.All(p => Off(bridges[i], p, out float down) < bridges[i].width / 2 + .4f && down > -.8f && down < bridges[i].height + .8f)) return i;
                for (int i = 0; i < legs.Length; i += 3)
                    if (corners.All(p => new Vector2(p.x - legs[i], p.z - legs[i + 2]).magnitude < 4.5f && p.y < legs[i + 1] + 1))
                        return Enumerable.Range(0, bridges.Length).OrderBy(b => Off(bridges[b], new Vector3(legs[i], legs[i + 1], legs[i + 2]), out _)).First();
                return -1;
            }

            // The conveyor this one starts from, or -1 if it starts at a building
            public int Carrier(int i)
            {
                var start = new Vector3(bridges[i].path[0], bridges[i].path[1], bridges[i].path[2]);
                return System.Array.FindIndex(bridges, b => b != bridges[i] && Off(b, start, out float down) < b.width / 2 && Mathf.Abs(down) < b.height);
            }

            static float Off(Bridge b, Vector3 p, out float down)
            {
                float best = float.MaxValue;
                down = 0;
                for (int i = 0; i + 5 < b.path.Length; i += 3)
                {
                    Vector2 a = new Vector2(b.path[i], b.path[i + 2]), ab = new Vector2(b.path[i + 3], b.path[i + 5]) - a, at = new Vector2(p.x, p.z);
                    float t = Mathf.Clamp01(Vector2.Dot(at - a, ab) / ab.sqrMagnitude), d = (a + ab * t - at).magnitude;
                    if (d < best) { best = d; down = Mathf.Lerp(b.path[i + 1], b.path[i + 4], t) - p.y; }
                }
                return best;
            }
        }

        static GameObject SurfaceObject(string name, Transform parent, IEnumerable<CutPolygon> surface, Material[] skin, MeshStore store)
        {
            var mesh = new CutMesh();
            for (int m = 0; m < skin.Length; m++) mesh.tris[m] = new List<int>();
            foreach (var p in surface) { if (p.normal.sqrMagnitude > 0) mesh.Face(p.v, p.normal.normalized, p.material); }
            var go = new GameObject(name);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.AddComponent<MeshFilter>().sharedMesh = Save(mesh.ToMesh(name), name, store);
            go.AddComponent<MeshRenderer>().sharedMaterials = skin;
            go.AddComponent<MeshCollider>();
            return go;
        }

        static void FindEnds(Skywalk w, BreakableBuilding[] buildings)
        {
            var b = w.GetComponent<Renderer>().bounds;
            b.Expand(3);
            w.ends = buildings.Where(x => b.Intersects(x.GetComponent<Renderer>().bounds)).ToArray();   // it works out which ones hold it
        }

        [System.Serializable] class CoreLevel { public float bottom, top; public float[] roof, walls; }
        [System.Serializable] class CorePart { public string name; public int landmark; public bool tiled; public float[] tile, pad; public CoreLevel[] levels; public float DistanceTo(Vector3 p) => new Vector2((tile[0] + tile[4]) / 2 - p.x, (tile[1] + tile[5]) / 2 - p.z).magnitude; }
        [System.Serializable] class Cores { public CorePart[] parts; }

        const string LimestoneBuilding = "Veterans Memorial Building";

        // The detailed buildings share one facade material with a brick pattern. This one is smooth stone, so it gets its own copy.
        static void Limestone(MeshRenderer r)
        {
            const string path = "Assets/DowntownWalk/Materials/Detailed_Facade_Limestone.mat", pattern = "Assets/DowntownWalk/textures/Detail_Limestone.png";
            var brick = AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Detailed_Facade.mat");
            var stone = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!stone) AssetDatabase.CreateAsset(stone = new Material(brick), path);
            stone.SetTexture("_DetailAlbedoMap", AssetDatabase.LoadAssetAtPath<Texture2D>(pattern));
            stone.SetTextureScale("_DetailAlbedoMap", new Vector2(2.2f / 4.8f, 1.52f / 2.4f));   // metres covered by one brick tile over one stone tile
            EditorUtility.SetDirty(stone);
            r.sharedMaterials = r.sharedMaterials.Select(m => m == brick ? stone : m).ToArray();
        }

        /// <summary>Batch: gives the stone to the building in the saved scene, without building the scene again.</summary>
        public static void LimestoneInSavedScene()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var b = Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include).Single(x => x.name == LimestoneBuilding);
            Limestone(b.GetComponent<MeshRenderer>());
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Limestone: {string.Join(", ", b.GetComponent<MeshRenderer>().sharedMaterials.Select(m => m.name))}, saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        // ---- buildings modelled in two parts: "X" (walls and roofs, which get cut up) and "X trim" (glass, signs, panels)
        const string TrimSuffix = " trim", CasinoBuilding = "Cedar Crossing Casino", CasinoGrounds = "Landscape Casino";

        static void AttachTrim(Transform city, BreakableBuilding[] buildings, MeshStore store)
        {
            foreach (var r in city.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.transform.parent == city && r.name.EndsWith(TrimSuffix, System.StringComparison.Ordinal)).ToArray())
            {
                string name = r.name.Substring(0, r.name.Length - TrimSuffix.Length);
                var b = buildings.FirstOrDefault(x => x.name == name);
                if (!b) { Debug.LogWarning("No building for " + r.name); continue; }
                if (b.details) Object.DestroyImmediate(b.details.gameObject);
                b.details = Child(r, b.transform, r.GetComponent<MeshFilter>().sharedMesh);
                r.gameObject.SetActive(false);
            }
        }

        const string InteriorSuffix = " interior", Courthouse = "U.S. District Court Northern District of Iowa";
        [System.Serializable] class CourtDoor { public float hx, hy, fx, fy, z, h; public string look; }
        [System.Serializable] class CourtPlan { public CourtDoor[] doors; public float[] floors; public float[] up, down; }

        /// <summary>Gives the Federal Courthouse its solid windows and its rooms, doors and lifts. The files come from build_fedcourt_blender.py.</summary>
        static void AttachCourthouse(Transform city, BreakableBuilding b, MeshStore store)
        {
            Material Get(string name) => AssetDatabase.LoadAssetAtPath<Material>($"Assets/DowntownWalk/Materials/{name}.mat");
            Material Own(string name, Material from, float glow)
            {
                string path = $"Assets/DowntownWalk/Materials/{name}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m) AssetDatabase.CreateAsset(m = new Material(from), path);
                m.shader = from.shader;
                m.CopyPropertiesFromMaterial(from);
                if (glow > 0)                                                     // the light inside, without lamps
                {
                    m.SetTexture("_EmissionMap", from.mainTexture);
                    m.SetColor("_EmissionColor", Color.white * glow);
                    m.EnableKeyword("_EMISSION");
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
                EditorUtility.SetDirty(m);
                return m;
            }
            var clear = Get("Hero_FedCourt_Clear");
            clear.shader = Shader.Find("CRBoom/Room Glass");
            clear.SetColor("_Tint", new Color(.05f, .08f, .08f, .16f));
            clear.renderQueue = -1;
            EditorUtility.SetDirty(clear);

            // Windows are part of the trim, which has no collider: add their panes to the walls' collision shape
            var walls = b.GetComponent<MeshFilter>().sharedMesh;
            var glass = b.details.GetComponent<MeshFilter>().sharedMesh;
            var panes = b.details.sharedMaterials;
            var points = walls.vertices.ToList();
            var tris = walls.triangles.ToList();
            var from = glass.vertices;
            var toWall = b.transform.worldToLocalMatrix * b.details.transform.localToWorldMatrix;
            for (int i = 0; i < panes.Length; i++)
                if (panes[i] == clear || panes[i].name == "Detailed_Glass" || panes[i].name == "Hero_FedCourt_Mirror")
                    foreach (int k in glass.GetTriangles(i)) { tris.Add(points.Count); points.Add(toWall.MultiplyPoint3x4(from[k])); }
            string solidName = b.name + " solid";
            foreach (var old in AssetDatabase.LoadAllAssetsAtPath(MeshPath).Where(o => o is Mesh && o.name == solidName).ToArray()) Object.DestroyImmediate(old, true);
            var solid = new Mesh { name = solidName, indexFormat = IndexFormat.UInt32 };
            solid.SetVertices(points);
            solid.SetTriangles(tris, 0);
            solid.RecalculateBounds();
            AssetDatabase.AddObjectToAsset(solid, store);
            b.GetComponent<MeshCollider>().sharedMesh = solid;

            var rooms = city.Find(b.name + InteriorSuffix).GetComponent<MeshRenderer>();
            foreach (var wrong in new System.Type[] { typeof(BreakableBuilding) }) if (rooms.TryGetComponent(wrong, out var c)) Object.DestroyImmediate(c);
            GameObjectUtility.SetStaticEditorFlags(rooms.gameObject, 0);
            rooms.shadowCastingMode = ShadowCastingMode.Off;                       // the walls and roof around them already do
            var shape = rooms.GetComponent<MeshCollider>();
            if (!shape) shape = rooms.gameObject.AddComponent<MeshCollider>();
            shape.sharedMesh = rooms.GetComponent<MeshFilter>().sharedMesh;
            rooms.sharedMaterials = PrefabUtility.GetCorrespondingObjectFromSource(rooms).sharedMaterials.Select(m => m == clear ? m : Own(m.name + " Inside", m, m.name.EndsWith("_Light") ? 1.1f : .42f)).ToArray();

            var plan = JsonUtility.FromJson<CourtPlan>(System.IO.File.ReadAllText("Assets/DowntownWalk/fedcourt_doors.json"));
            var court = rooms.GetComponent<FederalCourthouse>();
            if (!court) court = rooms.gameObject.AddComponent<FederalCourthouse>();
            Vector3 At(float x, float y, float z) => new Vector3(x, z, y);         // Blender is z up; the city stands at the origin
            court.building = b;
            court.leaves = plan.doors.Select(d => new FederalCourthouse.Leaf { hinge = At(d.hx, d.hy, d.z), edge = At(d.fx, d.fy, d.z), height = d.h, glass = d.look == "glass", office = d.look == "office" }).ToArray();
            court.up = At(plan.up[0], plan.up[1], 0); court.upOut = At(plan.up[2], plan.up[3], 0);
            court.down = At(plan.down[0], plan.down[1], 0); court.downOut = At(plan.down[2], plan.down[3], 0);
            court.floors = plan.floors;
            court.wood = rooms.sharedMaterials.First(m => m.name == "Hero_FedCourt_Wood Inside");
            court.metal = Own("Hero_FedCourt_Metal Inside", Get("Hero_FedCourt_Black"), 0);
            court.metal.mainTexture = null;
            court.metal.color = new Color(.72f, .73f, .72f);
            court.glass = clear;
            court.farGlass = panes.First(m => m.name == "Detailed_Glass");
            EditorUtility.SetDirty(court.metal);
            EditorUtility.SetDirty(court);
            foreach (var l in court.leaves)
                if (!rooms.bounds.Contains(l.hinge + Vector3.up)) throw new System.InvalidOperationException($"Courthouse door at {l.hinge} is outside {rooms.bounds}");
            Debug.Log($"Courthouse rooms: {rooms.bounds}, {court.leaves.Length} doors, {tris.Count / 3} solid wall triangles, {string.Join(", ", rooms.sharedMaterials.Select(m => m.name))}");
        }

        /// <summary>Batch: puts the rebuilt Federal Courthouse, inside and out, into the saved scene, without building the scene again. Run after build_fedcourt_blender.py.</summary>
        public static void CourthouseInSavedScene()
        {
            if (!AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Hero_FedCourt_Mirror.mat")) DowntownWalkSetup.SetupNamed("Assets/DowntownWalk", "Hero_FedCourt_");   // makes the materials that are missing
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var b = Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include).Single(x => x.name == Courthouse);
            var city = b.transform.parent;
            var store = AssetDatabase.LoadAssetAtPath<MeshStore>(MeshPath);
            AttachTrim(city, new[] { b }, store);
            AttachCourthouse(city, b, store);
            var grounds = city.Find("Landscape Federal Courthouse").gameObject;
            var solid = grounds.GetComponent<MeshCollider>();
            if (!solid) solid = grounds.AddComponent<MeshCollider>();
            solid.sharedMesh = grounds.GetComponent<MeshFilter>().sharedMesh;
            var rooms = city.Find(Courthouse + InteriorSuffix).GetComponent<MeshCollider>();
            rooms.enabled = false;                                                // the street is sampled, not the floors inside
            Physics.SyncTransforms();
            SampleGround(b, b.GetComponent<Renderer>().bounds);
            rooms.enabled = true;
            EditorUtility.SetDirty(b);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Courthouse: bounds {b.GetComponent<Renderer>().bounds}, materials {string.Join(", ", b.GetComponent<MeshRenderer>().sharedMaterials.Select(m => m ? m.name : "none"))}; trim {string.Join(", ", b.details.sharedMaterials.Select(m => m ? m.name : "none"))}; street {b.streetY:F2}, {b.ground.Length} ground points; saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        /// <summary>Batch: gives the Czech museum its roof textures in the saved scene. Run after build_czech_museum_roof_blender.py.</summary>
        public static void MuseumInSavedScene()
        {
            const string dir = "Assets/DowntownWalk/Tiles/South", name = "National Czech & Slovak Museum & Library";
            AssetDatabase.Refresh();
            DowntownWalkSetup.SetupNamed(dir, "Hero_NCSML_");
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "/tile_south.fbx").GetComponentsInChildren<MeshRenderer>(true).Single(r => r.name == name);
            var b = scene.GetRootGameObjects().Single(g => g.name == TilePrefix + "tile_south").GetComponentsInChildren<BreakableBuilding>(true).Single(x => x.name == name);
            var look = b.GetComponent<MeshRenderer>();
            look.sharedMaterials = model.sharedMaterials;                         // the scene keeps a list of its own
            b.GetComponent<MeshFilter>().sharedMesh = b.GetComponent<MeshCollider>().sharedMesh = model.GetComponent<MeshFilter>().sharedMesh;
            if (look.sharedMaterials.Count(m => m && m.name.StartsWith("Hero_NCSML_") && m.mainTexture) != 2) throw new System.InvalidOperationException("The roof has no textures");
            EditorUtility.SetDirty(b.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Museum: {look.bounds}, {string.Join(", ", look.sharedMaterials.Select(m => m ? m.name : "none"))}; saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        /// <summary>Batch: puts the rebuilt casino and its grounds into the saved scene, without building the scene again. Run after build_casino_blender.py.</summary>
        public static void CasinoInSavedScene()
        {
            DowntownWalkSetup.Setup();                                            // makes the Hero_Casino_* materials
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var b = Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include).Single(x => x.name == CasinoBuilding);
            var city = b.transform.parent;
            b.GetComponent<MeshCollider>().sharedMesh = b.GetComponent<MeshFilter>().sharedMesh;
            AttachTrim(city, new[] { b }, AssetDatabase.LoadAssetAtPath<MeshStore>(MeshPath));
            var grounds = city.Find(CasinoGrounds).gameObject;
            var solid = grounds.GetComponent<MeshCollider>();
            if (!solid) solid = grounds.AddComponent<MeshCollider>();
            solid.sharedMesh = grounds.GetComponent<MeshFilter>().sharedMesh;
            CasinoSite.CutOldGround(scene.GetRootGameObjects().Where(g => g == city.gameObject || g.name.StartsWith(TilePrefix, System.StringComparison.Ordinal)));
            Physics.SyncTransforms();
            SampleGround(b, b.GetComponent<Renderer>().bounds);
            EditorUtility.SetDirty(b);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Casino: bounds {b.GetComponent<Renderer>().bounds}, materials {string.Join(", ", b.GetComponent<MeshRenderer>().sharedMaterials.Select(m => m ? m.name : "none"))}; trim {string.Join(", ", b.details.sharedMaterials.Select(m => m ? m.name : "none"))}; street {b.streetY:F2}, {b.ground.Length} ground points; saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        /// <summary>Batch: puts the two rebuilt churches into the saved scene, without building the scene again. Run after build_churches_blender.py.</summary>
        public static void ChurchesInSavedScene()
        {
            DowntownWalkSetup.Setup();                                            // makes the Hero_Church_* materials
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var churches = Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include).Where(x => x.name == "First Presbyterian Church" || x.name == "Grace Episcopal Church").ToArray();
            if (churches.Length != 2) throw new System.InvalidOperationException($"Found {churches.Length} churches, not 2");
            var city = churches[0].transform.parent;
            foreach (var b in churches) b.GetComponent<MeshCollider>().sharedMesh = b.GetComponent<MeshFilter>().sharedMesh;
            AttachTrim(city, churches, AssetDatabase.LoadAssetAtPath<MeshStore>(MeshPath));
            var grounds = city.Find("Landscape Churches").gameObject;
            var solid = grounds.GetComponent<MeshCollider>();
            if (!solid) solid = grounds.AddComponent<MeshCollider>();
            solid.sharedMesh = grounds.GetComponent<MeshFilter>().sharedMesh;
            Physics.SyncTransforms();
            foreach (var b in churches)
            {
                SampleGround(b, b.GetComponent<Renderer>().bounds);
                EditorUtility.SetDirty(b);
                Debug.Log($"Church {b.name}: bounds {b.GetComponent<Renderer>().bounds}, materials {string.Join(", ", b.GetComponent<MeshRenderer>().sharedMaterials.Select(m => m ? m.name : "none"))}; trim {string.Join(", ", b.details.sharedMaterials.Select(m => m ? m.name : "none"))}; street {b.streetY:F2}, {b.ground.Length} ground points");
            }
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Churches saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        /// <summary>Batch: puts the rebuilt Mercy Medical Center into the saved scene, without building the scene again. Run after build_mercy_blender.py.</summary>
        public static void MercyInSavedScene()
        {
            DowntownWalkSetup.Setup();                                            // makes the Hero_MercyMC_* materials
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var tile = scene.GetRootGameObjects().Single(g => g.name == TilePrefix + "tile_east").transform;
            var old = tile.Find("Building_162767986").GetComponent<BreakableBuilding>();
            var parts = tile.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.sharedMaterials.Any(m => m && m.name.StartsWith("Hero_MercyMC_"))).ToArray();
            if (parts.Length != 13) throw new System.InvalidOperationException($"Found {parts.Length} Mercy objects, not 13");
            foreach (var r in parts)
            {
                var solid = r.GetComponent<MeshCollider>();
                if (!solid) solid = r.gameObject.AddComponent<MeshCollider>();
                solid.sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
            }
            Physics.SyncTransforms();
            foreach (var r in parts.Where(r => !IsNonBuilding(r.name)))
            {
                var b = r.GetComponent<BreakableBuilding>();
                if (!b) b = r.gameObject.AddComponent<BreakableBuilding>();
                SampleGround(b, r.bounds);
                BuildingTypeSetup.Sort(b);
                EditorUtility.SetDirty(b);
                Debug.Log($"Mercy {b.name}: {r.bounds}, street {b.streetY:F2}, {b.ground.Length} ground points, {string.Join(", ", r.sharedMaterials.Select(m => m ? m.name : "none"))}");
            }
            var buildings = tile.GetComponentsInChildren<BreakableBuilding>();
            foreach (var r in parts.Where(r => r.name.StartsWith("Skywalk ")))
            {
                var w = r.GetComponent<Skywalk>();
                if (!w) w = r.gameObject.AddComponent<Skywalk>();
                w.innerMaterial = old.innerMaterial;
                FindEnds(w, buildings);
                EditorUtility.SetDirty(w);
                Debug.Log($"Mercy {r.name}: near {string.Join(", ", w.ends.Select(e => e.name))}");
            }
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Mercy saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        /// <summary>Batch: puts the rebuilt McGrath Amphitheatre into the saved scene, without building the scene again. Run after build_amph_blender.py --install.</summary>
        public static void AmphitheatreInSavedScene()
        {
            const string fbx = "Assets/DowntownWalk/downtown_cedar_rapids.fbx";
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            void Paint(string name, byte r, byte g, byte b, float smooth, float metal)
            {
                string path = $"Assets/DowntownWalk/Materials/{name}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m) AssetDatabase.CreateAsset(m = new Material(Shader.Find("Standard")), path);
                m.color = new Color32(r, g, b, 255);
                m.SetFloat("_Glossiness", smooth);
                m.SetFloat("_Metallic", metal);
                EditorUtility.SetDirty(m);
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), m);
            }
            Paint("Amph_Fabric", 236, 236, 230, 0.15f, 0f);
            Paint("Amph_Steel_Red", 168, 78, 70, 0.55f, 0.35f);
            Paint("Amph_Concrete", 198, 190, 168, 0.1f, 0f);
            Paint("Amph_Gravel", 160, 144, 116, 0.04f, 0f);
            Paint("Amph_Stone", 204, 186, 146, 0.12f, 0f);
            Paint("Amph_Gold", 196, 186, 84, 0.6f, 0.55f);
            Paint("Amph_Flower_Red", 150, 40, 48, 0.35f, 0f);
            AssetDatabase.SaveAssets();
            importer.SaveAndReimport();

            var scene = EditorSceneManager.OpenScene(ScenePath);
            var canopy = Object.FindObjectsByType<Skywalk>(FindObjectsInactive.Include).Single(x => x.name == "McGrath Amphitheatre");
            var grounds = canopy.transform.parent.Find("Landscape McGrath Amphitheatre").gameObject;
            foreach (var go in new[] { canopy.gameObject, grounds })
            {
                var solid = go.GetComponent<MeshCollider>();
                if (!solid) solid = go.AddComponent<MeshCollider>();
                solid.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
                Debug.Log($"Amphitheatre {go.name}: {go.GetComponent<Renderer>().bounds}, {solid.sharedMesh.vertexCount} vertices, {string.Join(", ", go.GetComponent<MeshRenderer>().sharedMaterials.Select(m => m ? m.name : "none"))}");
            }
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Amphitheatre saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        static List<BreakableBuilding> MakeLandmarks(Transform city, Landmark[] marks, List<BuildingCutter.DetailUnit>[] ofMark, Material[] skin, MeshStore store, Material pad, Material inner)
        {
            var made = new List<BreakableBuilding>();
            var root = new GameObject("Landmarks").transform;
            root.SetParent(city, true);
            root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(CorePath);
            if (!asset) { Debug.LogError("No " + CorePath + ": run Tools~/landmark_cores.py, then build again"); return made; }
            foreach (var group in JsonUtility.FromJson<Cores>(asset.text).parts.GroupBy(p => p.landmark))
            {
                var all = ofMark[group.Key].SelectMany(u => u.parts.Select(p => p.polygon)).ToList();
                foreach (var t in all) t.normal.Normalize();
                var shares = group.Select(part => (part, skin: all.Select(t => part.tiled ? InTile(t, part.tile) : t).Where(p => p != null).ToList())).ToList();
                var real = shares.Where(s => s.part.levels.Length > 0).ToList();
                foreach (var empty in shares.Where(s => s.part.levels.Length == 0))
                    foreach (var p in empty.skin) real.OrderBy(s => s.part.DistanceTo(p.v[0].p)).First().skin.Add(p);
                foreach (var (part, surface) in real)
                {
                    var go = SurfaceObject(part.name, root, surface, skin, store);
                    if (part.name == LimestoneBuilding) Limestone(go.GetComponent<MeshRenderer>());
                    var b = go.AddComponent<BreakableBuilding>();
                    b.core = Save(CoreMesh(part), part.name + " core", store);
                    b.coreBottom = part.levels[0].bottom;
                    b.footprint = Save(Flat(part.pad, 0), part.name + " footprint", store);
                    if (part.tiled) b.type = BuildingType.Mill;                            // Quaker Oats: 27 sections, coarser pieces
                    made.Add(b);
                }
                SampleOutline(marks[group.Key], made.Skip(made.Count - real.Count).ToArray());
            }
            return made;
        }

        // A bit that reaches past the edge of a section by less than this stays whole, so no window is cut in two
        static CutPolygon InTile(CutPolygon t, float[] tile)
        {
            const float whole = 5f;
            Vector3 mid = Vector3.zero, lo = t.v[0].p, hi = lo;
            foreach (var c in t.v) { mid += c.p / t.v.Count; lo = Vector3.Min(lo, c.p); hi = Vector3.Max(hi, c.p); }
            bool small = Mathf.Max(hi.x - lo.x, hi.z - lo.z) < whole;
            float turn = 0;
            for (int i = 0, j = 3; i < 4; j = i++) turn += tile[j * 2] * tile[i * 2 + 1] - tile[i * 2] * tile[j * 2 + 1];
            for (int i = 0, j = 3; i < 4 && t != null; j = i++)
            {
                var outward = new Vector3(tile[i * 2 + 1] - tile[j * 2 + 1], 0, tile[j * 2] - tile[i * 2]).normalized * Mathf.Sign(turn);
                float limit = outward.x * tile[i * 2] + outward.z * tile[i * 2 + 1];
                if (small) { if (Vector3.Dot(mid, outward) > limit) return null; }
                else t = t.Clip(outward, limit, true);
            }
            return t;
        }

        static Mesh Flat(float[] xz, float y)
        {
            var m = new CutMesh();
            AddFlat(m, xz, y);
            return m.ToMesh("flat");
        }

        static void AddFlat(CutMesh m, float[] xz, float y)
        {
            CutVertex V(int i) => new CutVertex { p = new Vector3(xz[i], y, xz[i + 1]) };
            for (int i = 0; i + 5 < xz.Length; i += 6) m.Face(new[] { V(i), V(i + 2), V(i + 4) }, Vector3.up, 0);
        }

        static Mesh CoreMesh(CorePart part)
        {
            var m = new CutMesh();
            foreach (var l in part.levels)
            {
                AddFlat(m, l.roof, l.top);
                for (int i = 0; i < l.walls.Length; i += 4)
                {
                    Vector3 a = new Vector3(l.walls[i], l.bottom, l.walls[i + 1]), b = new Vector3(l.walls[i + 2], l.bottom, l.walls[i + 3]), up = Vector3.up * (l.top - l.bottom);
                    var n = new Vector3(b.z - a.z, 0, a.x - b.x);
                    if (n.magnitude < .02f) continue;
                    m.Face(new[] { new CutVertex { p = a }, new CutVertex { p = b }, new CutVertex { p = b + up }, new CutVertex { p = a + up } }, n.normalized, 0);
                }
            }
            return m.ToMesh("core");
        }

        static void SampleOutline(Landmark mark, BreakableBuilding[] parts)
        {
            var points = new List<Vector3>();
            float area = 0;
            for (int i = 0, j = mark.x.Length - 1; i < mark.x.Length; j = i++) area += mark.x[j] * mark.z[i] - mark.x[i] * mark.z[j];
            for (int i = 0, j = mark.x.Length - 1; i < mark.x.Length; j = i++)
            {
                Vector3 a = new Vector3(mark.x[j], 0, mark.z[j]), b = new Vector3(mark.x[i], 0, mark.z[i]), outward = new Vector3(b.z - a.z, 0, a.x - b.x).normalized * Mathf.Sign(area);
                int n = Mathf.Max(1, Mathf.RoundToInt((b - a).magnitude / 6));
                for (int k = 0; k < n; k++)
                {
                    var p = Vector3.Lerp(a, b, (k + .5f) / n);
                    if (points.Any(q => new Vector2(q.x - p.x, q.z - p.z).sqrMagnitude < 9)) continue;
                    foreach (float off in new[] { 1.5f, .5f, 3f })
                        if (GroundBelow(p + outward * off, out float y)) { points.Add(new Vector3(p.x, y, p.z)); break; }
                }
            }
            foreach (var b in parts)
            {
                var bounds = b.GetComponent<Renderer>().bounds;
                var near = points.OrderBy(p => bounds.SqrDistance(new Vector3(p.x, bounds.center.y, p.z))).ToList();
                var close = near.Where(p => bounds.SqrDistance(new Vector3(p.x, bounds.center.y, p.z)) < 25).ToList();
                SetGround(b, bounds, close.Count >= 4 ? close : near.Take(8).ToList());
            }
        }

        static int Nearest(Landmark[] marks, Vector3 p) =>
            Enumerable.Range(0, marks.Length).OrderBy(i => Enumerable.Range(0, marks[i].x.Length).Min(k => (new Vector2(marks[i].x[k], marks[i].z[k]) - new Vector2(p.x, p.z)).sqrMagnitude)).First();

        // Input for Tools~/landmark_cores.py: per landmark a triangle count, then nine floats a triangle
        static void ExportLandmarks(List<BuildingCutter.DetailUnit>[] ofMark)
        {
            using var w = new System.IO.BinaryWriter(System.IO.File.Create(RawPath));
            foreach (var units in ofMark)
            {
                w.Write(units.Sum(u => u.parts.Count));
                foreach (var u in units)
                    foreach (var (_, _, t) in u.parts)
                        foreach (var c in t.v) { w.Write(c.p.x); w.Write(c.p.y); w.Write(c.p.z); }
            }
        }

        static MeshRenderer Child(MeshRenderer from, Transform parent, Mesh mesh)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(from.transform, false);
            go.transform.SetParent(parent, true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = from.sharedMaterials;
            return r;
        }

        static bool OnLandmark(Landmark l, Vector3 p)
        {
            const float margin = 1f;
            if (p.y > l.height + 15) return false;
            bool inside = false;
            for (int i = 0, j = l.x.Length - 1; i < l.x.Length; j = i++)
            {
                var a = new Vector2(l.x[i], l.z[i]);
                var b = new Vector2(l.x[j], l.z[j]);
                var q = new Vector2(p.x, p.z);
                if (a.y > q.y != b.y > q.y && q.x < (b.x - a.x) * (q.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
                Vector2 ab = b - a;
                float t = ab.sqrMagnitude < 1e-6f ? 0 : Mathf.Clamp01(Vector2.Dot(q - a, ab) / ab.sqrMagnitude);
                if ((a + ab * t - q).sqrMagnitude < margin * margin) return true;
            }
            return inside;
        }

        static void SplitSkywalks(Transform city, BreakableBuilding[] buildings, Material inner, MeshStore store)
        {
            var lump = city.Find("Skywalks").GetComponent<MeshRenderer>();
            var mesh = lump.GetComponent<MeshFilter>().sharedMesh;
            var skyMat = LoadOrCreateSkywalkMaterial();
            var units = BuildingCutter.Units(new CutSource(mesh, lump.transform.localToWorldMatrix));
            foreach (var unit in units)
            {
                var taken = Enumerable.Range(0, mesh.subMeshCount).Select(s => new bool[mesh.GetTriangles(s).Length / 3]).ToArray();
                foreach (var (s, t, _) in unit.parts) taken[s][t] = true;
                var partMesh = Part(mesh, taken, true);
                ApplySkywalkUVs(partMesh, lump.transform);
                var r = Child(lump, lump.transform, Save(partMesh, "Skywalk " + units.IndexOf(unit), store));
                if (skyMat) r.sharedMaterials = Enumerable.Repeat(skyMat, Mathf.Max(1, partMesh.subMeshCount)).ToArray();
                r.gameObject.AddComponent<MeshCollider>();
                var w = r.gameObject.AddComponent<Skywalk>();
                w.innerMaterial = inner;
                FindEnds(w, buildings);
                Debug.Log($"{r.name} {r.bounds} near {w.ends.Length}");
            }
            lump.enabled = false;
            Object.DestroyImmediate(lump.GetComponent<MeshCollider>());
        }

        // Unwelds skywalk triangles to assign crisp horizontal window-band UVs on side faces and concrete soffit/roof UVs on top/bottom
        static void ApplySkywalkUVs(Mesh m, Transform xform)
        {
            var srcV = m.vertices;
            if (srcV == null || srcV.Length == 0) return;
            float minY = float.MaxValue, maxY = float.MinValue;
            foreach (var v in srcV)
            {
                float wy = xform.TransformPoint(v).y;
                if (wy < minY) minY = wy;
                if (wy > maxY) maxY = wy;
            }
            float spanY = Mathf.Max(0.5f, maxY - minY);

            var outV = new List<Vector3>();
            var outN = new List<Vector3>();
            var outUV = new List<Vector2>();
            var outSubs = new List<int>[m.subMeshCount];

            for (int s = 0; s < m.subMeshCount; s++)
            {
                var tris = m.GetTriangles(s);
                var sub = new List<int>(tris.Length);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = srcV[tris[i]], b = srcV[tris[i + 1]], c = srcV[tris[i + 2]];
                    Vector3 wa = xform.TransformPoint(a), wb = xform.TransformPoint(b), wc = xform.TransformPoint(c);
                    Vector3 wn = Vector3.Cross(wb - wa, wc - wa);
                    float len = wn.magnitude;
                    wn = len > 1e-6f ? wn / len : Vector3.up;
                    Vector3 ln = Vector3.Cross(b - a, c - a).normalized;

                    bool side = Mathf.Abs(wn.y) < 0.55f;
                    Vector3 horiz = side ? new Vector3(-wn.z, 0f, wn.x).normalized : Vector3.right;
                    Vector3[] pts = { a, b, c };
                    Vector3[] wpts = { wa, wb, wc };
                    for (int k = 0; k < 3; k++)
                    {
                        int idx = outV.Count;
                        outV.Add(pts[k]);
                        outN.Add(ln);
                        if (side)
                        {
                            float u = Vector3.Dot(wpts[k], horiz) / 2.2f; // ~2.2m per glass bay
                            float v = Mathf.Clamp01((wpts[k].y - minY) / spanY);
                            outUV.Add(new Vector2(u, v));
                        }
                        else
                        {
                            outUV.Add(new Vector2(0.5f, 0.06f)); // solid precast fascia/roof strip
                        }
                        sub.Add(idx);
                    }
                }
                outSubs[s] = sub;
            }

            m.Clear();
            m.indexFormat = outV.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.SetVertices(outV);
            m.SetNormals(outN);
            m.SetUVs(0, outUV);
            m.subMeshCount = outSubs.Length;
            for (int s = 0; s < outSubs.Length; s++) m.SetTriangles(outSubs[s], s);
            m.RecalculateBounds();
        }

        static Material LoadOrCreateSkywalkMaterial()
        {
            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true);
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
            {
                float v = y / (float)(S - 1);
                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)(S - 1);
                    bool inGlass = v >= 0.22f && v <= 0.80f;
                    Color col;
                    if (!inGlass)
                    {
                        // Light precast concrete fascia & parapet with subtle seam
                        float seam = (Mathf.Abs(v - 0.22f) < 0.025f || Mathf.Abs(v - 0.80f) < 0.025f) ? 0.72f : 1f;
                        float grain = (((x * 19 + y * 37) & 15) / 15f - 0.5f) * 0.025f;
                        col = new Color((0.68f + grain) * seam, (0.69f + grain) * seam, (0.70f + grain) * seam, 0.12f);
                    }
                    else
                    {
                        // Aluminum vertical mullions at bay edges + center divider, plus lower transom bar
                        bool vMullion = u < 0.045f || u > 0.955f || Mathf.Abs(u - 0.50f) < 0.022f;
                        bool hMullion = Mathf.Abs(v - 0.34f) < 0.022f;
                        if (vMullion || hMullion)
                        {
                            col = new Color(0.32f, 0.35f, 0.38f, 0.45f);
                        }
                        else
                        {
                            // Tinted architectural blue-gray glass with subtle sky reflection gradient
                            float g = Mathf.InverseLerp(0.22f, 0.80f, v);
                            float r = Mathf.Lerp(0.11f, 0.23f, g);
                            float gr = Mathf.Lerp(0.16f, 0.31f, g);
                            float b = Mathf.Lerp(0.21f, 0.39f, g);
                            col = new Color(r, gr, b, 0.82f);
                        }
                    }
                    px[y * S + x] = col;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SkywalkTexPath));
            System.IO.File.WriteAllBytes(SkywalkTexPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(SkywalkTexPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(SkywalkTexPath) as TextureImporter;
            if (ti)
            {
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.sRGBTexture = true;
                ti.SaveAndReimport();
            }
            var savedTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SkywalkTexPath);

            var mat = AssetDatabase.LoadAssetAtPath<Material>(SkywalkMatPath);
            if (!mat)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, SkywalkMatPath);
            }
            mat.mainTexture = savedTex;
            mat.color = Color.white;
            mat.SetFloat("_Metallic", 0.20f);
            mat.SetFloat("_Glossiness", 0.62f);
            mat.SetFloat("_SmoothnessTextureChannel", 1f); // Albedo alpha drives smoothness (matte concrete, glossy glass!)
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // The triangles that were (or were not) taken, with only the vertices they use
        static Mesh Part(Mesh mesh, bool[][] taken, bool want)
        {
            var map = new Dictionary<int, int>();
            var used = new List<int>();
            var subs = taken.Select((h, s) => mesh.GetTriangles(s).Where((_, i) => h[i / 3] == want).Select(v =>
            {
                if (!map.TryGetValue(v, out int n)) { map[v] = n = used.Count; used.Add(v); }
                return n;
            }).ToArray()).ToArray();
            T[] Pick<T>(T[] all) => all.Length == 0 ? all : used.Select(v => all[v]).ToArray();
            var m = new Mesh { indexFormat = used.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16, vertices = Pick(mesh.vertices), normals = Pick(mesh.normals), uv = Pick(mesh.uv), uv2 = Pick(mesh.uv2), tangents = Pick(mesh.tangents), colors32 = Pick(mesh.colors32), subMeshCount = subs.Length };
            for (int s = 0; s < subs.Length; s++) m.SetTriangles(subs[s], s);
            m.RecalculateBounds();
            return m;
        }

        static Mesh Save(Mesh m, string name, MeshStore store)
        {
            m.name = name;
            AssetDatabase.AddObjectToAsset(m, store);
            return m;
        }

        // In the city the tower follows the same rules as its neighbours: panels chip, debris crushes. The demo scene keeps the old ones.
        static void MakeLikeTheOthers(StructureGraph tower)
        {
            tower.crushing = true;
            tower.crushResistance = 8;                                            // its floor slabs weigh about four times a normal building's
            tower.leanPerMetre = .2f;
            foreach (var p in tower.pieces)
            {
                if (p.kind != PieceKind.Facade) continue;
                p.maxHealth = BreakableWall.FragmentHealth;
                p.gameObject.AddComponent<BreakableWall>();
            }
        }

        // The city has a hole where the tower stands, and its streets are a thin surface that fast debris could pass
        // through. The pad fills the hole; the wider hidden block backs up the streets around it.
        static void AddFloor(Transform tower)
        {
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pad.name = "Tower pad";
            pad.transform.SetParent(tower, false);
            pad.transform.localPosition = new Vector3(-.45f, -10f, 9.65f);
            pad.transform.localScale = new Vector3(76.2f, 20, 43.5f);
            pad.GetComponent<MeshRenderer>().sharedMaterial =
                AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Sidewalks.mat")
                ?? AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Ground_base.mat");

            var under = new GameObject("Debris floor");
            under.transform.SetParent(tower, false);
            under.transform.localPosition = new Vector3(0, -10.5f, 10);
            under.AddComponent<BoxCollider>().size = new Vector3(110, 20, 80);
            TowerApron.Lay(tower);
        }

        // Same values as the web page. Its light strengths are divided by pi, which Unity's Standard shader leaves out.
        static void Light(Camera cam)
        {
            var haze = new Color(.80f, .86f, .91f);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, .95f, .86f);
            sun.intensity = 1.05f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.LookRotation(new Vector3(.52f, -.86f, .62f));

            RenderSettings.sun = sun;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = haze;
            RenderSettings.fogStartDistance = 350;
            RenderSettings.fogEndDistance = 3800;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.63f, .70f, .80f);
            RenderSettings.ambientEquatorColor = new Color(.57f, .59f, .62f);
            RenderSettings.ambientGroundColor = new Color(.49f, .46f, .40f);
            RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
            cam.clearFlags = CameraClearFlags.Skybox;
        }
    }
}
