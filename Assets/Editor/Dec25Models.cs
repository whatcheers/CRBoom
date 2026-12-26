using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AlliantTower;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// The models of Dec 25, from downtown-walk/fixes_staging/marks_dec25: Building 178, the 5-in-1 bridge with its whitewater, the block
    /// between 8th and 9th Avenues SE, the C Street SW houses, skatepark and playground, and the 8th Avenue roundabout with its walls and ramp; and from
    /// fixes_staging/dec26 McKinley School and the Linn County Recorder. Put into the scene without touching the city or tile FBXs; the full build and the tile refresh call
    /// Install again. Batch: StreetMarkingFix.Reimport, then Dec25Models.InSavedScene.
    /// </summary>
    public static class Dec25Models
    {
        const string Folder = "Assets/Landmarks/Dec25", Store = Folder + "/Meshes.asset";
        const string Source = "../../../downtown-walk/fixes_staging/marks_dec25/";                 // from Assets; a clone without it keeps the copies
        const string Dec26 = "../../../downtown-walk/fixes_staging/dec26/";
        public const string FiveName = "Landscape Five-in-One Bridge", FoamName = "Five-in-One whitewater", BlockName = "Landscape 8th Avenue block";
        public const string IslandName = "Landscape Roundabout", WallsName = "Landscape Roundabout walls";
        static readonly string[] Buildings = new[] { "Building 178", "Building_746163379", "Gastroenterologists PC", "Building_746163378", "Building_184789820", "Linn County Recorder", Warehouse815.Target }
            .Concat(new[] { 793332658, 793332656, 793332655, 793332520, 793249682, 793332654, 793249683, 793332659, 793332657, 793332406 }.Select(i => "Building_" + i)).ToArray();
        static readonly string[] Parks = { "Landscape C Street skatepark", "Landscape C Street playground" };
        // under here the 5-in-1 model brings its own pier columns, up to the girders of I-380
        static readonly Vector2[] Crossing = { new(-495.9f, 142.3f), new(-288.4f, 239.1f), new(-305.7f, 276.3f), new(-513.2f, 179.4f) };   // with the west approaches

        static readonly string Colours =
            "B178_Brick 7d6650 B178_Infill 7d5a4a B178_Base b9b2a0 B178_Stone cbc3ad B178_Roof 8b8b84 B178_RoofPatch 808079 B178_Dark 22201d B178_Door 6d7a6b B178_Vent dcdcd6 B178_Pipe 4c4c48 " +
            "BLK_Brick 7c574a BLK_BrickTan 87695a BLK_RoofWhite c9c9c3 BLK_RoofDark 55565a BLK_Monitor 464740 BLK_Stone bfb8a5 BLK_Shingle 4d4f4e BLK_Trim cbc4b3 BLK_Glass 26333c BLK_Coping 3f3c3a " +
            "BLK_Concrete b6b2a5 BLK_Path c0bbac BLK_Metal 8f969b BLK_ShedWall 96806d BLK_White d6d4ce BLK_Rail 2f2e2c BLK_Shrub 3e4a2f BLK_Mulch 51453a BLK_Unit 8f918e BLK_Blue 4b7ea8 " +
            "CST_Concrete aaa28c CST_ConcreteLight bdb59d CST_Stripe 8d8b86 CST_Steel 5d6166 CST_Path b4afa0 CST_Mulch 8b8072 CST_PlayYellow d8c238 CST_PlayBlue 6f9fc4 CST_PlayGreen 5d7a48 " +
            "CST_Wood 8a6a4a CST_Pole 4d5154 CST_SidingWhite dddbd0 CST_SidingCream cfc7ae CST_SidingGrey a7aba3 CST_SidingSage aeab98 CST_SidingTan bdb39b CST_RoofGrey 6e6f6c CST_RoofDark 50524f " +
            "CST_RoofBrown 86684f CST_RoofTan 96765a CST_RoofGreen 3e5c4c CST_RoofLight 8d9090 CST_Trim efeee8 CST_Glass 2d3a44 CST_Door 6b4a38 CST_DoorLine 9b978c CST_Skirt 8f8a7e " +
            "FIO_Concrete c3bcaa FIO_Parapet b0aa9b FIO_Under 8b877b FIO_Asphalt 46474a FIO_Walk 66675f FIO_Line d6d5cc FIO_Foam 7f8468 FIO_FoamWhite b3b69f " +
            "RB_Concrete c8c4b8 RB_White e8e8e2 RB_Yellow dfb238 RB_Brick a85c4a RB_Kerb ccc8bc RB_Gravel b2ada0 RB_Block a99f8b RB_BlockCap beb5a2 RB_Mulch 54473b RB_Prairie 6a7840 " +
            "RB_PrairieTip 9e9552 RB_PlantGreen 4a6134 RB_PlantAmber 9c6b32 RB_Grass 687446 RB_Sidewalk ccc9be RB_Rail 252628 RB_SignWhite ebebea RB_SignRed cc242b " +
            "RB_SignSilver d0d2ce RB_SignDark 242628 RB_Shrub 3e4f2d " +
            "MCK_Brick 8b5242 MCK_BrickDark 6e4034 MCK_Stone d8d1c2 MCK_StoneShade bdb5a5 MCK_Glass 243536 MCK_Mullion 4b4e49 MCK_Roof 3e4144 MCK_RoofLight b8b5aa MCK_Unit 8e9396 MCK_Door 3d4347 MCK_Canopy 4a4e52 " +
            "LCR_Stone c7bca3 LCR_StoneOld b8aa8d LCR_StoneLight dbd4c3 LCR_BandDark 3e403f LCR_Glass 243536 LCR_Mullion 4b4e4c LCR_Roof 9c9a90 LCR_RoofDark 78766d LCR_Unit a5a8aa LCR_FanDark 343739 LCR_Door 2d3133 " +
            Warehouse815.Colours;

        public static bool InCrossing(Vector3 p)
        {
            for (int i = 0; i < Crossing.Length; i++)
            {
                Vector2 a = Crossing[i], e = Crossing[(i + 1) % Crossing.Length] - a;
                if (e.x * (p.z - a.y) - e.y * (p.x - a.x) < 0) return false;
            }
            return true;
        }

        // The staged FBX, copied here and painted, standing where it was authored (x east, z north)
        static GameObject Place(Scene scene, string from, string staging = Source)
        {
            Directory.CreateDirectory(Folder);
            string fbx = $"{Folder}/{Path.GetFileName(from)}", source = Path.GetFullPath(Path.Combine(Application.dataPath, staging + from));
            if (File.Exists(source) && (!File.Exists(fbx) || !File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(fbx)))) File.Copy(source, fbx, true);
            AssetDatabase.Refresh();
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            var used = AssetDatabase.LoadAssetAtPath<GameObject>(fbx).GetComponentsInChildren<MeshRenderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m).Select(m => m.name).ToHashSet();
            used.UnionWith(importer.GetExternalObjectMap().Keys.Select(k => k.name));
            foreach (var name in used)
            {
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), Paint(name));
            }
            importer.isReadable = true;
            AssetDatabase.SaveAssets();
            importer.SaveAndReimport();
            var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbx), scene);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.transform.rotation = Quaternion.Euler(0, 180, 0) * go.transform.rotation;      // as the city model: the FBX comes in facing south
            return go;
        }

        internal static Material Paint(string name)
        {
            var all = Colours.Split(' ');
            int at = Array.IndexOf(all, name);
            if (at < 0) throw new InvalidOperationException($"No colour for {name}");
            string path = $"{Folder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) AssetDatabase.CreateAsset(m = new Material(Shader.Find("Standard")), path);
            ColorUtility.TryParseHtmlString("#" + all[at + 1], out var colour);
            m.color = colour;
            m.SetFloat("_Glossiness", name is "BLK_Glass" or "CST_Glass" or "MCK_Glass" or "LCR_Glass" or "W815_Glass" ? .7f : name.StartsWith("FIO_Foam") ? .4f : name == "RB_Rail" || name.StartsWith("RB_Sign") ? .45f : .08f);
            EditorUtility.SetDirty(m);
            return m;
        }

        internal static void Keep(Mesh mesh) { AssetDatabase.AddObjectToAsset(mesh, Store); }

        static void Solid(GameObject go)
        {
            var solid = go.GetComponent<MeshCollider>();
            if (!solid) solid = go.AddComponent<MeshCollider>();
            solid.sharedMesh = null;
            solid.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
        }

        internal static void Install(Scene scene)
        {
            foreach (var old in scene.GetRootGameObjects().Where(g => g.name == FiveApproaches.Root || g.name == FiveName || g.name == FoamName || g.name == BlockName || g.name == IslandName || g.name == WallsName || Parks.Contains(g.name))) Object.DestroyImmediate(old);
            // the tile's old mound is switched off, not removed: it is a child of the tile's prefab
            foreach (var t in scene.GetRootGameObjects().Where(g => g.name.EndsWith("tile_east", StringComparison.Ordinal)).SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Where(t => t.name == IslandName))
                t.gameObject.SetActive(false);
            Directory.CreateDirectory(Folder);
            AssetDatabase.DeleteAsset(Store);
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<MeshStore>(), Store);
            var targets = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<BreakableBuilding>(true)).Where(b => Buildings.Contains(b.name)).ToArray();

            var b178 = Place(scene, "b178/b178_final.fbx");
            var block = Place(scene, "block_8th9th/block_final.fbx");
            var cstreet = Place(scene, "cstreet/cstreet_final.fbx");
            var roundabout = Place(scene, "roundabout/roundabout_final.fbx");
            var rings = roundabout.GetComponentsInChildren<MeshFilter>();
            var ring = new[] { IslandName, WallsName }.Select(n => rings.Single(f => f.name == n)).ToArray();
            var parts = b178.GetComponentsInChildren<MeshFilter>().Concat(block.GetComponentsInChildren<MeshFilter>()).Concat(cstreet.GetComponentsInChildren<MeshFilter>()).ToArray();
            var scenery = parts.Single(f => f.name == BlockName);
            // one building to a file, so Unity names it after the file; share: how small a body still goes into the shell,
            // box: the same for a plain 12-triangle box standing on the ground, which is a wall to walk into
            var alone = new Dictionary<string, (GameObject go, float share, float box)>
            {
                ["Building_184789820"] = (Place(scene, "n4_mckinley/mckinley_final.fbx", Dec26), .007f, .0065f),     // gym, auditorium, annex; plinths and entrance centrepiece
                ["Linn County Recorder"] = (Place(scene, "n4_linn_recorder/linn_recorder_final.fbx", Dec26), .03f, .002f),       // portico, vestibule, stair glass
                [Warehouse815.Target] = (Warehouse815.Make(scene), .05f, .002f),   // the two halls and the link between them
            };
            foreach (var name in Buildings)
            {
                var target = targets.Single(b => b.name == name);
                if (alone.TryGetValue(name, out var own)) Replace(target, own.go.GetComponentsInChildren<MeshFilter>().Single(), own.share, own.box);
                else Replace(target, parts.Single(f => f.name == name || name == "Building 178" && f.transform.IsChildOf(b178.transform)));
            }
            var parks = Parks.Select(n => parts.Single(f => f.name == n)).ToArray();
            foreach (var f in ring) BothSides(f);
            foreach (var f in parks.Append(scenery).Concat(ring))
            {
                f.transform.SetParent(null, true);
                SceneManager.MoveGameObjectToScene(f.gameObject, scene);
                Solid(f.gameObject);
            }
            foreach (var a in alone.Values) Object.DestroyImmediate(a.go);
            Object.DestroyImmediate(block);
            Object.DestroyImmediate(cstreet);
            Object.DestroyImmediate(b178);
            if (ring.All(f => f.gameObject != roundabout)) Object.DestroyImmediate(roundabout);
            Physics.SyncTransforms();
            foreach (var b in targets)
            {
                DowntownSceneBuilder.SampleGround(b, b.GetComponent<Renderer>().bounds);
                EditorUtility.SetDirty(b);
                Debug.Log($"DEC25 {b.name}: {b.GetComponent<Renderer>().bounds}, street {b.streetY:F2}, {b.ground.Length} ground points");
            }

            var five = Place(scene, "five_in_one/five_in_one_final.fbx");
            var two = five.GetComponentsInChildren<MeshFilter>();
            var bridge = two.Single(f => f.name == FiveName);
            var foam = two.Single(f => f.name == FoamName);
            foreach (var f in new[] { bridge, foam }) { f.transform.SetParent(null, true); SceneManager.MoveGameObjectToScene(f.gameObject, scene); }
            if (five != bridge.gameObject && five != foam.gameObject) Object.DestroyImmediate(five);
            Solid(bridge.gameObject);
            Float(scene, foam);
            FiveApproaches.Build(scene);
            foreach (var f in new[] { bridge, foam, scenery }.Concat(parks).Concat(ring)) Debug.Log($"DEC25 {f.name}: {f.GetComponent<Renderer>().bounds}");
            AssetDatabase.SaveAssets();
        }

        // The roundabout's file has its faces turned at random: half of the paving was not drawn, and wheels fell through it.
        // Every face is given both sides, each with its own flat normal
        static void BothSides(MeshFilter f)
        {
            var from = f.sharedMesh;
            var at = from.vertices;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var subs = new List<List<int>>();
            for (int s = 0; s < from.subMeshCount; s++)
            {
                var list = new List<int>();
                var t = from.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 a = at[t[i]], b = at[t[i + 1]], c = at[t[i + 2]], up = Vector3.Cross(b - a, c - a).normalized;
                    foreach (var p in new[] { a, b, c }) { list.Add(v.Count); v.Add(p); n.Add(up); }
                    foreach (var p in new[] { a, c, b }) { list.Add(v.Count); v.Add(p); n.Add(-up); }
                }
                subs.Add(list);
            }
            var made = new Mesh { name = from.name, indexFormat = IndexFormat.UInt32 };
            made.SetVertices(v); made.SetNormals(n);
            made.SetUVs(0, v.Select(p => new Vector2(p.x, p.z)).ToList());
            made.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) made.SetTriangles(subs[s], s);
            made.RecalculateBounds();
            Keep(made);
            f.sharedMesh = made;
        }

        // The building keeps its object, name and settings; only its shape is new. The big solid bodies are what gets cut up, the
        // panels, copings, sills and roof furniture hang on them like the trim of the other landmarks. share, box: of the largest body's box volume
        static void Replace(BreakableBuilding target, MeshFilter from, float share = .2f, float box = 1)
        {
            var mesh = from.sharedMesh;
            var at = mesh.vertices;
            var materials = from.GetComponent<MeshRenderer>().sharedMaterials;
            var parent = new Dictionary<Vector3Int, Vector3Int>();
            Vector3Int Key(int i) => Vector3Int.RoundToInt(at[i] * 1000);
            Vector3Int Find(Vector3Int k)
            {
                if (!parent.TryGetValue(k, out var p)) { parent[k] = k; return k; }
                while (p != k) { k = p; p = parent[k]; }
                return k;
            }
            var tris = Enumerable.Range(0, mesh.subMeshCount).Select(mesh.GetTriangles).ToArray();
            foreach (var t in tris)
                for (int i = 0; i < t.Length; i += 3)
                    for (int k = 1; k < 3; k++)
                    {
                        Vector3Int a = Find(Key(t[i])), b = Find(Key(t[i + k]));
                        if (a != b) parent[b] = a;
                    }
            var size = new Dictionary<Vector3Int, (Bounds box, int count)>();
            foreach (var t in tris)
                for (int i = 0; i < t.Length; i += 3)
                {
                    var root = Find(Key(t[i]));
                    var s = size.TryGetValue(root, out var v) ? v : (box: new Bounds(at[t[i]], Vector3.zero), count: 0);
                    for (int k = 0; k < 3; k++) s.box.Encapsulate(at[t[i + k]]);
                    size[root] = (s.box, s.count + 1);
                }
            float Volume(Bounds b) => b.size.x * b.size.y * b.size.z;
            float most = size.Values.Max(s => Volume(s.box));
            float Bottom(Bounds b) => Mathf.Min(from.transform.TransformPoint(b.min).y, from.transform.TransformPoint(b.max).y);   // the turns are all quarter or half ones
            float lowest = size.Values.Min(s => Bottom(s.box));
            var core = size.Where(s => Volume(s.Value.box) == most || s.Value.count > 12 && Volume(s.Value.box) > most * share
                || s.Value.count == 12 && Volume(s.Value.box) > most * box && Bottom(s.Value.box) < lowest + 2).Select(s => s.Key).ToHashSet();

            var move = target.transform.worldToLocalMatrix * from.transform.localToWorldMatrix;
            var normals = mesh.normals;
            (Mesh mesh, Material[] materials) Part(bool body, string name)
            {
                var v = new List<Vector3>(); var n = new List<Vector3>(); var subs = new List<List<int>>(); var mats = new List<Material>();
                for (int s = 0; s < tris.Length; s++)
                {
                    var list = new List<int>();
                    for (int i = 0; i < tris[s].Length; i += 3)
                    {
                        if (core.Contains(Find(Key(tris[s][i]))) != body) continue;
                        for (int k = 0; k < 3; k++) { int q = tris[s][i + k]; list.Add(v.Count); v.Add(move.MultiplyPoint3x4(at[q])); n.Add(move.MultiplyVector(normals[q]).normalized); }
                    }
                    if (list.Count > 0) { subs.Add(list); mats.Add(materials[s]); }
                }
                var made = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                made.SetVertices(v); made.SetNormals(n);
                // along the wall, in metres, whichever way the wall turns; from above on a roof
                made.SetUVs(0, v.Select((p, q) => target.name != Warehouse815.Target ? new Vector2(p.x + p.z, p.y)
                    : Mathf.Abs(n[q].y) > .5f ? new Vector2(p.x, p.z) : new Vector2(Vector3.Dot(p, Vector3.Cross(Vector3.up, new Vector3(n[q].x, 0, n[q].z).normalized)), p.y)).ToList());
                made.subMeshCount = subs.Count;
                for (int s = 0; s < subs.Count; s++) made.SetTriangles(subs[s], s);
                made.RecalculateBounds();
                if (subs.Count > 0) Keep(made);
                return (made, mats.ToArray());
            }
            var shell = Part(true, target.name);
            var trim = Part(false, target.name + " details");
            target.GetComponent<MeshFilter>().sharedMesh = shell.mesh;
            target.GetComponent<MeshRenderer>().sharedMaterials = shell.materials;
            Solid(target.gameObject);
            if (target.details) Object.DestroyImmediate(target.details.gameObject);
            target.details = null;
            if (trim.materials.Length > 0)
            {
                var go = new GameObject(target.name + " details");
                go.transform.SetParent(target.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = trim.mesh;
                target.details = go.AddComponent<MeshRenderer>();
                target.details.sharedMaterials = trim.materials;
            }
            Debug.Log($"DEC25 {target.name}: {size.Count} parts, {core.Count} in the shell, {shell.mesh.triangles.Length / 3} + {trim.mesh.triangles.Length / 3} triangles");
        }

        // The foam lies on the water the game draws at that spot, not on the surveyed level
        static void Float(Scene scene, MeshFilter foam)
        {
            var water = new List<MeshCollider>();
            foreach (var f in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshFilter>(true)))
                if (f.name == "River" && f.sharedMesh) { var c = f.gameObject.AddComponent<MeshCollider>(); c.sharedMesh = f.sharedMesh; water.Add(c); }
            Physics.SyncTransforms();
            var mesh = Object.Instantiate(foam.sharedMesh);
            mesh.name = FoamName;
            var v = mesh.vertices;
            float low = float.MaxValue, high = float.MinValue; int missed = 0;
            for (int i = 0; i < v.Length; i++)
            {
                var w = foam.transform.TransformPoint(v[i]);
                float y = float.MinValue;
                foreach (var c in water) if (c.Raycast(new Ray(new Vector3(w.x, 20, w.z), Vector3.down), out var hit, 40)) y = Mathf.Max(y, hit.point.y);
                if (y == float.MinValue) { missed++; continue; }
                low = Mathf.Min(low, y); high = Mathf.Max(high, y);
                w.y = y + .05f + Mathf.Max(0, w.y + 3.97f);
                v[i] = foam.transform.InverseTransformPoint(w);
            }
            foreach (var c in water) Object.DestroyImmediate(c);
            mesh.vertices = v;
            mesh.RecalculateBounds();
            Keep(mesh);
            foam.sharedMesh = mesh;
            Debug.Log($"DEC25 foam on river y {low:F2}..{high:F2}, {missed} of {v.Length} corners over no water");
        }

        /// <summary>Batch: puts the models into the saved scene, without building the scene again.</summary>
        public static void InSavedScene()
        {
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            I380Builder.Build(scene);                                                             // its river piers give way to the 5-in-1's columns
            Install(scene);
            UnionPacificBridge.CutCopies(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"DEC25 saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }

    /// <summary>
    /// E and F Avenue where they reach the 5-in-1: the city's streets ran down the banks into the river there, so a slab graded from the
    /// street at the far edge to the model's deck takes their place (BridgeGround cuts them out), with walls down its sides.
    /// s: metres along the E Ave line from the west bank, t: metres to the north-west of it.
    /// </summary>
    static class FiveApproaches
    {
        public const string Root = "Landscape Five-in-One approaches";
        static readonly Vector2 Start = new(-481.46f, 163.37f), Along = new(.9063f, .4227f), Across = new(-.4227f, .9063f);
        class Slab { public float farS, nearS, far0, far1, near0, near1; public float[] farY, nearY; }
        static float[] Flat(float y) => new[] { y, y };
        // farY: the street's own height across its far edge; nearY: the deck of the model
        static readonly Slab[] Slabs =
        {
            new() { farS = -20, nearS = .05f, far0 = -6.5f, far1 = 6.5f, near0 = -3.6f, near1 = 3.6f, nearY = Flat(2.98f),
                farY = new[] { 2.31f, 2.31f, 2.36f, 2.41f, 2.47f, 2.47f, 2.47f, 2.63f, 2.63f, 2.63f, 2.63f, 2.63f, 2.63f, 2.63f } },
            new() { farS = -20, nearS = .05f, far0 = 15.5f, far1 = 27.5f, near0 = 16.6f, near1 = 26,
                farY = new[] { 2.48f, 2.48f, 2.48f, 2.46f, 2.45f, 2.45f, 2.44f, 2.43f, 2.43f, 2.44f, 2.48f, 2.5f, 2.5f, 2.5f },
                nearY = new[] { 2.96f, 2.96f, 2.96f, 2.96f, 2.96f, 2.96f, 2.96f, 2.96f, 2.96f, 3.03f, 3.03f, 3.03f, 3.03f, 3.03f } },
            new() { farS = 230, nearS = 203.9f, far0 = -7, far1 = 6, near0 = -3.6f, near1 = 3.8f, nearY = Flat(3.27f),
                farY = new[] { 3.13f, 3.15f, 3.17f, 3.16f, 3.16f, 3.16f, 3.16f, 3.16f, 3.16f, 3.16f, 3.16f, 3.16f, 3.16f, 3.16f } },
            new() { farS = 230, nearS = 203.9f, far0 = 20, far1 = 33, near0 = 21, near1 = 32,
                farY = new[] { 3.11f, 3.09f, 3.09f, 3.09f, 3.1f, 3.1f, 3.1f, 3.1f, 3.09f, 3.09f, 3.08f, 3.08f, 3.07f, 3.06f },
                nearY = new[] { 3.22f, 3.22f, 3.22f, 3.22f, 3.22f, 3.22f, 3.22f, 3.22f, 3.22f, 3.22f, 3.3f, 3.29f, 3.29f, 3.28f } },
        };

        static float Sample(float[] y, float v)
        {
            float u = v * (y.Length - 1); int i = Mathf.Min((int)u, y.Length - 2);
            return Mathf.Lerp(y[i], y[i + 1], u - i);
        }

        // f: 0 at the far edge, 1 at the model; v: across
        static Vector3 At(Slab a, float f, float v)
        {
            float s = Mathf.Lerp(a.farS, a.nearS, f), t = Mathf.Lerp(Mathf.Lerp(a.far0, a.near0, f), Mathf.Lerp(a.far1, a.near1, f), v);
            var p = Start + Along * s + Across * t;
            return new Vector3(p.x, Mathf.Lerp(Sample(a.farY, v), Sample(a.nearY, v), f), p.y);
        }

        /// <summary>Painted lines inside a slab's outline go up (or down) onto it. to: from the mesh to model space, which the scene turns.</summary>
        internal static void Regrade(Mesh mesh, Matrix4x4 to)
        {
            var at = mesh.vertices; var back = to.inverse; int moved = 0;
            for (int i = 0; i < at.Length; i++)
            {
                var p = to.MultiplyPoint3x4(at[i]);
                var d = new Vector2(-p.x, -p.z) - Start;
                float s = Vector2.Dot(d, Along), t = Vector2.Dot(d, Across);
                foreach (var a in Slabs)
                {
                    float f = (s - a.farS) / (a.nearS - a.farS);
                    if (f < 0 || f > 1) continue;
                    float v = Mathf.InverseLerp(Mathf.Lerp(a.far0, a.near0, f), Mathf.Lerp(a.far1, a.near1, f), t);
                    if (v <= 0 || v >= 1) continue;
                    p.y = At(a, f, v).y + .012f; at[i] = back.MultiplyPoint3x4(p); moved++;
                }
            }
            if (moved == 0) return;
            mesh.vertices = at; mesh.RecalculateBounds();
            Debug.Log($"DEC25 {mesh.name}: {moved} painted corners laid on the approaches");
        }

        internal static void Build(Scene scene)
        {
            var root = new GameObject(Root);
            SceneManager.MoveGameObjectToScene(root, scene);
            var roads = AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Roads.mat");
            var concrete = AssetDatabase.LoadAssetAtPath<Material>("Assets/Generated/I380/I380Concrete.mat");
            var top = new List<Vector3>(); var wall = new List<Vector3>();
            const int Long = 26, Wide = 13;
            foreach (var a in Slabs)
            {
                for (int i = 0; i < Long; i++)
                    for (int j = 0; j < Wide; j++)
                    {
                        Vector3 p = At(a, i / (float)Long, j / (float)Wide), q = At(a, (i + 1f) / Long, j / (float)Wide),
                            r = At(a, (i + 1f) / Long, (j + 1f) / Wide), o = At(a, i / (float)Long, (j + 1f) / Wide);
                        foreach (var (x, y, z) in new[] { (p, q, r), (p, r, o) })
                        {
                            bool up = Vector3.Cross(y - x, z - x).y > 0;
                            top.Add(x); top.Add(up ? y : z); top.Add(up ? z : y);
                        }
                    }
                for (int i = 0; i < Long; i++)
                    foreach (float v in new[] { 0f, 1f })
                    {
                        Vector3 p = At(a, i / (float)Long, v), q = At(a, (i + 1f) / Long, v), low = new(p.x, -4.4f, p.z), far = new(q.x, -4.4f, q.z);
                        wall.AddRange(new[] { p, q, far, p, far, low, p, far, q, p, low, far });
                    }
            }
            Add("Roads", top, roads, 8);
            Add("Bridge walls", wall, concrete, 3);

            void Add(string name, List<Vector3> v, Material material, float tile)
            {
                var mesh = new Mesh { name = $"{Root} {name}", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(v);
                mesh.SetUVs(0, v.Select(p => name == "Roads" ? new Vector2(p.x, p.z) / tile : new Vector2(p.x + p.z, p.y) / tile).ToList());
                mesh.triangles = Enumerable.Range(0, v.Count).ToArray();
                mesh.RecalculateNormals(); mesh.RecalculateBounds();
                Dec25Models.Keep(mesh);
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = material;
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
        }
    }
}
