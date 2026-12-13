// Downtown Cedar Rapids import helper.
// Put this file in any folder named "Editor". It does two things:
//  1. Sets sensible import settings for downtown_cedar_rapids.fbx and its textures/ folder
//     (4096 max size, linear smoothness maps, point-filtered colour palettes, no lightmap UVs).
//  2. Tools > Downtown Walk > Set Up Materials builds materials for your render pipeline
//     (Built-in Standard or URP) with the brick/siding/panel detail maps, and remaps the FBX to them.
#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public class DowntownWalkImport : AssetPostprocessor
{
    static bool InDowntownFolder(string path, out string root)
    {
        path = path.Replace('\\', '/');
        root = Path.GetDirectoryName(path).Replace('\\', '/');
        if (root.EndsWith("/textures")) root = root.Substring(0, root.Length - "/textures".Length);
        return File.Exists(root + "/unity_materials.json");
    }

    void OnPreprocessTexture()
    {
        if (!InDowntownFolder(assetPath, out _)) return;
        var ti = (TextureImporter)assetImporter;
        string n = Path.GetFileNameWithoutExtension(assetPath);
        ti.maxTextureSize = 4096;
        ti.npotScale = TextureImporterNPOTScale.None;
        if (n.EndsWith("_MetallicSmoothness")) ti.sRGBTexture = false;
        if (n.StartsWith("Palette_"))
        {
            ti.filterMode = FilterMode.Point;
            ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
        }
        if (n.StartsWith("Detail_")) { ti.wrapMode = TextureWrapMode.Repeat; ti.anisoLevel = 8; }
        if (n.StartsWith("Facade_") && !n.EndsWith("_MetallicSmoothness"))
        {
            ti.alphaSource = TextureImporterAlphaSource.FromInput;   // alpha = detail mask, not transparency
            ti.alphaIsTransparency = false;
            ti.anisoLevel = 4;
        }
    }

    void OnPreprocessModel()
    {
        if (!assetPath.EndsWith("downtown_cedar_rapids.fbx") || !InDowntownFolder(assetPath, out _)) return;
        var mi = (ModelImporter)assetImporter;
        mi.globalScale = 1f;
        mi.useFileScale = true;
        mi.importNormals = ModelImporterNormals.Import;
        mi.generateSecondaryUV = false;          // UV1 holds the detail coordinates; don't overwrite it
        mi.meshCompression = ModelImporterMeshCompression.Off;
        mi.indexFormat = ModelImporterIndexFormat.Auto;
        mi.importCameras = false;
        mi.importLights = false;
    }
}

public static class DowntownWalkSetup
{
    [System.Serializable] class Spec
    {
        public string name, albedo, msmap, detail, emission;
        public bool detail_mask;
        public float metallic, smoothness, emission_strength;
    }
    [System.Serializable] class SpecList { public Spec[] materials; }

    [MenuItem("Tools/Downtown Walk/Set Up Materials")]
    public static void Setup()
    {
        string fbx = null;
        foreach (var guid in AssetDatabase.FindAssets("downtown_cedar_rapids"))
        {
            var p = AssetDatabase.GUIDToAssetPath(guid);
            if (p.EndsWith(".fbx")) { fbx = p; break; }
        }
        if (fbx == null) { EditorUtility.DisplayDialog("Downtown Walk", "Couldn't find downtown_cedar_rapids.fbx in Assets.", "OK"); return; }
        string dir = Path.GetDirectoryName(fbx).Replace('\\', '/');
        var json = AssetDatabase.LoadAssetAtPath<TextAsset>(dir + "/unity_materials.json");
        if (json == null) { EditorUtility.DisplayDialog("Downtown Walk", "unity_materials.json must sit next to the FBX.", "OK"); return; }
        var list = JsonUtility.FromJson<SpecList>(json.text);

        var rp = GraphicsSettings.currentRenderPipeline;
        string pipe = rp == null ? "builtin" : rp.GetType().Name.Contains("Universal") ? "urp" : rp.GetType().Name.Contains("HD") ? "hdrp" : "builtin";
        string matDir = dir + "/Materials";
        if (!AssetDatabase.IsValidFolder(matDir)) AssetDatabase.CreateFolder(dir, "Materials");

        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        int n = 0;
        foreach (var s in list.materials)
        {
            var m = Build(s, dir, pipe, matDir + "/" + s.name + ".mat");
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), s.name), m);
            n++;
        }
        AssetDatabase.SaveAssets();
        importer.SaveAndReimport();
        Debug.Log($"Downtown Walk: built {n} materials for the {pipe} pipeline in {matDir}");
    }

    static Texture2D Tex(string dir, string name) =>
        string.IsNullOrEmpty(name) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/textures/" + name + ".png");

    static Material Build(Spec s, string dir, string pipe, string path)
    {
        Shader sh;
        bool facade = !string.IsNullOrEmpty(s.detail);
        if (pipe == "urp") sh = facade ? Shader.Find("DowntownWalk/Facade URP") : null;
        else sh = null;
        if (sh == null)
            sh = Shader.Find(pipe == "urp" ? "Universal Render Pipeline/Lit" : pipe == "hdrp" ? "HDRP/Lit" : "Standard");
        if (pipe == "urp" && facade && sh.name != "DowntownWalk/Facade URP")
            Debug.LogWarning("Downtown Walk: DowntownWalkFacadeURP.shader not found, facades will have no brick detail.");

        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        else m.shader = sh;

        var albedo = Tex(dir, s.albedo); var ms = Tex(dir, s.msmap); var det = Tex(dir, s.detail); var em = Tex(dir, s.emission);
        if (sh.name == "DowntownWalk/Facade URP")
        {
            m.SetTexture("_BaseMap", albedo);
            m.SetTexture("_MetallicGlossMap", ms);
            m.SetFloat("_UseMetallicMap", ms != null ? 1f : 0f);
            m.SetFloat("_Metallic", s.metallic);
            m.SetFloat("_Smoothness", s.smoothness);
            m.SetTexture("_DetailAlbedoMap", det);
            m.SetFloat("_DetailStrength", s.detail_mask ? 1f : 0f);
        }
        else if (pipe == "urp")
        {
            m.SetTexture("_BaseMap", albedo); m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Metallic", s.metallic); m.SetFloat("_Smoothness", s.smoothness);
            if (ms != null) { m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICSPECGLOSSMAP"); }
            if (em != null) Emission(m, em, s.emission_strength);
        }
        else if (pipe == "hdrp")
        {
            m.SetTexture("_BaseColorMap", albedo); m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Metallic", s.metallic); m.SetFloat("_Smoothness", s.smoothness);
        }
        else
        {
            m.SetTexture("_MainTex", albedo); m.SetColor("_Color", Color.white);
            m.SetFloat("_Metallic", s.metallic); m.SetFloat("_Glossiness", s.smoothness);
            if (ms != null)
            {
                m.SetTexture("_MetallicGlossMap", ms); m.SetFloat("_GlossMapScale", 1f);
                m.SetFloat("_SmoothnessTextureChannel", 0f); m.EnableKeyword("_METALLICGLOSSMAP");
            }
            if (det != null)
            {
                m.SetTexture("_DetailAlbedoMap", det);
                if (s.detail_mask) m.SetTexture("_DetailMask", albedo);   // detail mask = atlas alpha
                m.SetFloat("_UVSec", 1f);                                 // detail uses the second UV set
                m.EnableKeyword("_DETAIL_MULX2");
            }
            if (em != null) Emission(m, em, s.emission_strength);
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    static void Emission(Material m, Texture2D em, float k)
    {
        m.SetTexture("_EmissionMap", em);
        m.SetColor("_EmissionColor", Color.white * k);
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
    }
}
#endif
