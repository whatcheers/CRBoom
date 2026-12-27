using UnityEditor;
using UnityEngine;

namespace CedarRally.EditorTools
{
    /// <summary>Makes the launcher and rocket prefabs in Assets/Resources/Weapons from rpg7.fbx, and the C4 from c4.fbx. Settings already on the Rocket prefab are kept.</summary>
    public static class WeaponSetup
    {
        const string Dir = "Assets/Resources/Weapons/", Model = Dir + "rpg7.fbx", C4 = Dir + "c4.fbx";

        [MenuItem("Tools/Cedar Rally/Set Up Weapons")]
        public static void Build()
        {
            Import(Model);
            BuildCharge();

            var launcher = Part("launcher");
            var loaded = Part("rocket");
            loaded.name = "Rocket";
            loaded.transform.SetParent(launcher.transform, false);
            loaded.transform.localPosition = new Vector3(0, 0, .2475f);
            PrefabUtility.SaveAsPrefabAsset(launcher, Dir + "Launcher.prefab");
            Object.DestroyImmediate(launcher);

            var rocket = Part("rocket");
            var settings = rocket.AddComponent<Rocket>();
            var old = AssetDatabase.LoadAssetAtPath<Rocket>(Dir + "Rocket.prefab");
            if (old) EditorUtility.CopySerialized(old, settings);
            PrefabUtility.SaveAsPrefabAsset(rocket, Dir + "Rocket.prefab");
            Object.DestroyImmediate(rocket);
            AssetDatabase.SaveAssets();
        }

        /// <summary>The C4 alone, from c4.fbx, which `cr-destruction/c4_asset/make_c4.py` makes.</summary>
        public static void BuildCharge()
        {
            AssetDatabase.Refresh();
            Import(C4);
            var charge = Part("C4", C4);
            var m = charge.GetComponent<MeshRenderer>().sharedMaterial;
            m.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "c4_glow.png"));
            m.SetColor("_EmissionColor", Color.white);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            PrefabUtility.SaveAsPrefabAsset(charge, Dir + "Charge.prefab");
            Object.DestroyImmediate(charge);
            AssetDatabase.SaveAssets();
        }

        static void Import(string model)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(model);
            importer.importAnimation = importer.importCameras = importer.importLights = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.animationType = ModelImporterAnimationType.None;
            importer.SaveAndReimport();
        }

        static GameObject Part(string name, string from = Model)
        {
            Mesh mesh = null;
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(from)) if (asset is Mesh m && m.name == name) mesh = m;
            if (!mesh) throw new System.Exception($"No {name} in {from}");
            Debug.Log($"Weapon part {name}: {mesh.bounds.min:F3} to {mesh.bounds.max:F3}");
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Surface(name.ToLower());
            return go;
        }

        static Material Surface(string name)
        {
            string shine = $"{Dir}{name}_ms.png", path = $"{Dir}{name}.mat";
            var importer = (TextureImporter)AssetImporter.GetAtPath(shine);
            if (importer.sRGBTexture) { importer.sRGBTexture = false; importer.SaveAndReimport(); }
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
            m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Dir}{name}_color.png");
            m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(shine));
            m.EnableKeyword("_METALLICGLOSSMAP");
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
