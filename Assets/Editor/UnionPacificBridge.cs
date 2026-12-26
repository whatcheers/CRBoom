using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// The Union Pacific railway bridge, modelled by downtown-walk/fixes_staging/marks_dec25/uprr_bridge/build_uprr_final.py, in place of
    /// the plain slab of the city model (cut away by the "rail" drops of BridgeGround.json). Solid scenery, never broken.
    /// Batch: StreetMarkingFix.Reimport, then UnionPacificBridge.InSavedScene.
    /// </summary>
    public static class UnionPacificBridge
    {
        public const string Name = "Landscape Union Pacific Bridge";
        const string Folder = "Assets/Landmarks/UnionPacific", Fbx = Folder + "/uprr_bridge.fbx";
        const string Source = "../../../downtown-walk/fixes_staging/marks_dec25/uprr_bridge/uprr_bridge.fbx";   // from Assets; a clone without it keeps the copy
        // name, colour, roughness, metal, as make_mat has them. Metal is held down: Unity turns bare metal near black here
        static readonly (string name, string colour, float rough, float metal)[] Paints =
        {
            ("UPRR_Steel", "6e543f", .8f, .1f), ("UPRR_Tie", "4a4138", .95f, 0), ("UPRR_Under", "26231f", 1, 0), ("UPRR_Plank", "a39880", .95f, 0),
            ("UPRR_Rail", "5b4a40", .5f, .35f), ("UPRR_White", "d9d8d0", .7f, 0), ("UPRR_Stone", "b3a689", .95f, 0), ("UPRR_Pile", "cfc8b4", .8f, 0)
        };
        static readonly Vector3 Low = new(-624, -5.8f, 633), High = new(-375.6f, 13.1f, 670);

        static void Import()
        {
            Directory.CreateDirectory(Folder);
            var source = Path.GetFullPath(Path.Combine(Application.dataPath, Source));
            if (File.Exists(source) && (!File.Exists(Fbx) || !File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(Fbx)))) File.Copy(source, Fbx, true);
            AssetDatabase.Refresh();
            var importer = (ModelImporter)AssetImporter.GetAtPath(Fbx);
            foreach (var p in Paints)
            {
                string path = $"{Folder}/{p.name}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m) AssetDatabase.CreateAsset(m = new Material(Shader.Find("Standard")), path);
                if (!ColorUtility.TryParseHtmlString("#" + p.colour, out var colour)) throw new InvalidOperationException(p.colour);
                m.color = colour;
                m.SetFloat("_Glossiness", 1 - p.rough);
                m.SetFloat("_Metallic", p.metal);
                EditorUtility.SetDirty(m);
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), p.name), m);
            }
            importer.isReadable = true;
            AssetDatabase.SaveAssets();
            importer.SaveAndReimport();
        }

        /// <summary>Puts the bridge in this scene, in place of any that is there. World coordinates are the authored ones.</summary>
        internal static GameObject Add(Scene scene)
        {
            foreach (var old in scene.GetRootGameObjects().Where(g => g.name == Name)) Object.DestroyImmediate(old);
            Import();
            var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Fbx), scene);
            go.name = Name;
            go.transform.rotation = Quaternion.Euler(0, 180, 0) * go.transform.rotation;      // as the city model: the FBX comes in facing south
            var renderers = go.GetComponentsInChildren<MeshRenderer>();
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            if (Vector3.Distance(bounds.min, Low) > 3 || Vector3.Distance(bounds.max, High) > 3)
                throw new InvalidOperationException($"{Name} stands at {bounds.min} .. {bounds.max}, not {Low} .. {High}");
            var deck = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)).FirstOrDefault(r => r.name == "Bridge decks");
            var flags = deck ? GameObjectUtility.GetStaticEditorFlags(deck.gameObject) : 0;
            foreach (var f in go.GetComponentsInChildren<MeshFilter>())
            {
                f.gameObject.AddComponent<MeshCollider>().sharedMesh = f.sharedMesh;
                GameObjectUtility.SetStaticEditorFlags(f.gameObject, flags);
            }
            Debug.Log($"UPRR placed: {bounds.min:F2} .. {bounds.max:F2}, static flags {(int)flags}, materials {string.Join(", ", renderers.SelectMany(r => r.sharedMaterials).Select(m => m ? AssetDatabase.GetAssetPath(m) : "none"))}");
            return go;
        }

        // The scene holds cut copies of some meshes (I380Under, I380Ramps), which a reimport leaves as they were: the old slab goes from those here
        internal static void CutCopies(Scene scene)
        {
            var turn = Matrix4x4.Scale(new Vector3(-1, 1, -1));                             // BridgeGround reads model space, which the scene turns
            foreach (var f in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshFilter>(true)))
            {
                var mesh = f.sharedMesh;
                if (!mesh || !BridgeGround.RailCuts(f.name)) continue;
                string path = AssetDatabase.GetAssetPath(mesh);
                Debug.Log($"UPRR mesh {f.transform.root.name}/{f.name}: {mesh.name} [{(path.Length > 0 ? path : "in the scene")}]");
                if (path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) continue;    // cut at import
                if (f.transform.root.name == FiveApproaches.Root) continue;                 // the slab that takes the cut streets' place
                BridgeGround.CutRail(mesh, turn * f.transform.localToWorldMatrix, f.name);
                EditorUtility.SetDirty(mesh);
                var solid = f.GetComponent<MeshCollider>();
                if (solid) { solid.sharedMesh = null; solid.sharedMesh = mesh; }
            }
        }

        /// <summary>Batch: puts the bridge into the saved scene, without building the scene again.</summary>
        public static void InSavedScene()
        {
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            Add(scene);
            CutCopies(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"UPRR saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}
