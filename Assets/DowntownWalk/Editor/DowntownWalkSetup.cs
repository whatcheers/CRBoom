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
    internal const int MapSize = 4096;           // the city map is 3072 across with the southeast tiles

    static bool InDowntownFolder(string path, out string root)
    {
        path = path.Replace('\\', '/');
        root = Path.GetDirectoryName(path).Replace('\\', '/');
        if (root.EndsWith("/textures")) root = root.Substring(0, root.Length - "/textures".Length);
        return File.Exists(root + "/unity_materials.json");
    }

    void OnPreprocessTexture()
    {
        if (assetPath.Replace('\\', '/').Contains("/Resources/UI/"))
        {
            var ui = (TextureImporter)assetImporter;
            ui.npotScale = TextureImporterNPOTScale.None;
            ui.wrapMode = TextureWrapMode.Clamp;
            ui.mipmapEnabled = false;
            ui.maxTextureSize = MapSize;
            return;
        }
        if (assetPath.Replace('\\', '/').Contains("/Resources/CityLife/"))
        {
            var cl = (TextureImporter)assetImporter;
            cl.npotScale = TextureImporterNPOTScale.None;
            cl.wrapMode = TextureWrapMode.Clamp;
            cl.mipmapEnabled = true;
            cl.anisoLevel = 8;
            cl.maxTextureSize = 1024;
            return;
        }
        if (assetPath.Replace('\\', '/').StartsWith("Assets/Textures/Ground/"))
        {
            var gt = (TextureImporter)assetImporter;
            string gn = Path.GetFileNameWithoutExtension(assetPath);
            gt.npotScale = TextureImporterNPOTScale.None;
            gt.wrapMode = TextureWrapMode.Repeat;
            gt.anisoLevel = 8;
            gt.maxTextureSize = 2048;
            if (gn.EndsWith("_Normal"))
            {
                gt.textureType = TextureImporterType.NormalMap;
                gt.sRGBTexture = false;
            }
            else if (gn.EndsWith("_MetallicSmoothness") || gn.EndsWith("_AO"))
            {
                gt.sRGBTexture = false;
            }
            return;
        }
        if (!InDowntownFolder(assetPath, out _)) return;
        var ti = (TextureImporter)assetImporter;
        string n = Path.GetFileNameWithoutExtension(assetPath);
        ti.maxTextureSize = 4096;
        ti.npotScale = TextureImporterNPOTScale.None;
        if (n.EndsWith("_MetallicSmoothness")) ti.sRGBTexture = false;
        if (n.StartsWith("Facade_")) ti.streamingMipmaps = true;   // full size only near the camera
        if (n.StartsWith("Palette_"))
        {
            ti.filterMode = FilterMode.Point;
            ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
        }
        if (n.StartsWith("Detail_"))
        {
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.anisoLevel = 8;
            if (n.EndsWith("_Normal"))
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.sRGBTexture = false;
            }
        }
        if (n.StartsWith("Ground_"))
        {
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.anisoLevel = 8;
            ti.maxTextureSize = 2048;
            if (n.EndsWith("_Normal"))
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.sRGBTexture = false;
            }
            else if (n.EndsWith("_AO"))
            {
                ti.sRGBTexture = false;
            }
        }
        if (n.StartsWith("Facade_") && !n.EndsWith("_MetallicSmoothness"))
        {
            ti.alphaSource = TextureImporterAlphaSource.FromInput;   // alpha = detail mask, not transparency
            ti.alphaIsTransparency = false;
            ti.anisoLevel = 4;
        }
    }

    void OnPreprocessModel()
    {
        if (!assetPath.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase) || !InDowntownFolder(assetPath, out _)) return;
        var mi = (ModelImporter)assetImporter;
        mi.globalScale = 1f;
        mi.useFileScale = true;
        mi.importNormals = ModelImporterNormals.Import;
        mi.generateSecondaryUV = false;          // UV1 holds the detail coordinates; don't overwrite it
        mi.meshCompression = ModelImporterMeshCompression.Off;
        mi.indexFormat = ModelImporterIndexFormat.Auto;
        mi.importCameras = false;
        mi.importLights = false;
        mi.isReadable = true;                    // buildings are cut up during play
    }
}

public static class DowntownWalkSetup
{
    [System.Serializable] class Spec
    {
        public string name, albedo, msmap, bump, ao, detail, detail_bump, emission;
        public bool detail_mask;
        public float metallic, smoothness, emission_strength, detail_bump_scale, bump_scale, ao_strength, uv_scale;
    }
    [System.Serializable] class SpecList { public Spec[] materials; }

    static string DetectPipe()
    {
        var rp = GraphicsSettings.currentRenderPipeline;
        return rp == null ? "builtin" : rp.GetType().Name.Contains("Universal") ? "urp" : rp.GetType().Name.Contains("HD") ? "hdrp" : "builtin";
    }

    [MenuItem("Tools/Downtown Walk/Refresh Ground Materials")]
    public static void RefreshGroundMaterials()
    {
        const string root = "Assets/DowntownWalk";
        const string jsonPath = root + "/unity_materials.json";
        const string matDir = root + "/Materials";
        var json = AssetDatabase.LoadAssetAtPath<TextAsset>(jsonPath);
        if (json == null) throw new FileNotFoundException("Missing " + jsonPath);
        string pipe = DetectPipe();
        if (!AssetDatabase.IsValidFolder(matDir)) AssetDatabase.CreateFolder(root, "Materials");
        var list = JsonUtility.FromJson<SpecList>(json.text);
        int n = 0;
        foreach (var s in list.materials)
        {
            if (string.IsNullOrEmpty(s.name) || !s.name.StartsWith("Ground_")) continue;
            Build(s, root, pipe, matDir + "/" + s.name + ".mat");
            n++;
        }

        // Create/update drag-and-drop sample materials for bonus CC0 demolition/dirt sets.
        const string bonusDir = "Assets/Textures/Ground";
        if (AssetDatabase.IsValidFolder(bonusDir))
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { bonusDir }))
            {
                string tp = AssetDatabase.GUIDToAssetPath(guid);
                if (tp.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase))
                    AssetDatabase.ImportAsset(tp, ImportAssetOptions.ForceUpdate);
            }
            string[] bonusSets = { "Ground_Gravel_Dirty", "Concrete_Dirty", "Rubble_Construction", "Dirt_Earth" };
            Shader sh = Shader.Find(pipe == "urp" ? "Universal Render Pipeline/Lit" : pipe == "hdrp" ? "HDRP/Lit" : "Standard");
            foreach (var b in bonusSets)
            {
                var alb = AssetDatabase.LoadAssetAtPath<Texture2D>($"{bonusDir}/{b}.png");
                if (alb == null) continue;
                var ms = AssetDatabase.LoadAssetAtPath<Texture2D>($"{bonusDir}/{b}_MetallicSmoothness.png");
                var nor = AssetDatabase.LoadAssetAtPath<Texture2D>($"{bonusDir}/{b}_Normal.png");
                var ao = AssetDatabase.LoadAssetAtPath<Texture2D>($"{bonusDir}/{b}_AO.png");
                string mpath = $"{bonusDir}/{b}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(mpath);
                if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, mpath); }
                else m.shader = sh;
                if (pipe == "urp")
                {
                    m.SetTexture("_BaseMap", alb); m.SetColor("_BaseColor", Color.white);
                    m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 1f);
                    if (ms != null) { m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICSPECGLOSSMAP"); }
                    if (nor != null) { m.SetTexture("_BumpMap", nor); m.SetFloat("_BumpScale", 0.85f); m.EnableKeyword("_NORMALMAP"); }
                    if (ao != null) { m.SetTexture("_OcclusionMap", ao); m.SetFloat("_OcclusionStrength", 0.75f); }
                }
                else if (pipe == "hdrp")
                {
                    m.SetTexture("_BaseColorMap", alb); m.SetColor("_BaseColor", Color.white);
                }
                else
                {
                    m.SetTexture("_MainTex", alb); m.SetColor("_Color", Color.white);
                    m.SetFloat("_Metallic", 0f); m.SetFloat("_Glossiness", 1f);
                    if (ms != null)
                    {
                        m.SetTexture("_MetallicGlossMap", ms); m.SetFloat("_GlossMapScale", 1f);
                        m.SetFloat("_SmoothnessTextureChannel", 0f); m.EnableKeyword("_METALLICGLOSSMAP");
                    }
                    if (nor != null) { m.SetTexture("_BumpMap", nor); m.SetFloat("_BumpScale", 0.85f); m.EnableKeyword("_NORMALMAP"); }
                    if (ao != null) { m.SetTexture("_OcclusionMap", ao); m.SetFloat("_OcclusionStrength", 0.75f); }
                }
                EditorUtility.SetDirty(m);
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"Downtown Walk: refreshed {n} Ground_* materials ({pipe})");
    }

    [MenuItem("Tools/Downtown Walk/Set Up Materials")]
    public static void Setup() => Setup(false);
    /// <summary>Only for models that have no materials yet; the others keep theirs.</summary>
    public static void SetupNew() => Setup(true);

    /// <summary>Makes only the materials whose names start with this, for the model in one folder: quick, no other tile is imported again.</summary>
    public static void SetupNamed(string dir, string prefix)
    {
        string fbx = Directory.GetFiles(dir, "*.fbx")[0].Replace('\\', '/');
        var list = JsonUtility.FromJson<SpecList>(File.ReadAllText(dir + "/unity_materials.json"));
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        foreach (var s in list.materials)
            if (s.name.StartsWith(prefix))
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), s.name), Build(s, dir, DetectPipe(), dir + "/Materials/" + s.name + ".mat"));
        AssetDatabase.SaveAssets();
        importer.SaveAndReimport();
    }

    static void Setup(bool onlyNew)
    {
        string pipe = DetectPipe();
        int totalMats = 0, totalModels = 0;
        // A picture imported under the old 2048 limit keeps it until it is imported again
        const string map = "Assets/Resources/UI/cedar_rapids_map.png";
        if (AssetImporter.GetAtPath(map) is TextureImporter ui && ui.maxTextureSize != DowntownWalkImport.MapSize)
            AssetDatabase.ImportAsset(map, ImportAssetOptions.ForceUpdate);

        foreach (var guid in AssetDatabase.FindAssets("unity_materials t:TextAsset"))
        {
            string jsonPath = AssetDatabase.GUIDToAssetPath(guid).Replace('\\', '/');
            if (!jsonPath.EndsWith("/unity_materials.json")) continue;
            string dir = Path.GetDirectoryName(jsonPath).Replace('\\', '/');
            string fbx = null;
            foreach (var f in Directory.GetFiles(dir, "*.fbx"))
            {
                fbx = f.Replace('\\', '/');
                break;
            }
            if (fbx == null) continue;

            if (onlyNew && AssetImporter.GetAtPath(fbx) is ModelImporter known && known.GetExternalObjectMap().Count > 0) continue;

            var json = AssetDatabase.LoadAssetAtPath<TextAsset>(jsonPath);
            var list = JsonUtility.FromJson<SpecList>(json.text);
            string matDir = dir + "/Materials";
            if (!AssetDatabase.IsValidFolder(matDir)) AssetDatabase.CreateFolder(dir, "Materials");

            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            int n = 0;
            foreach (var s in list.materials)
            {
                // Reuse shared root materials (Ground_*, Prop_*) if we are in a child tile folder
                Material m = null;
                if (dir != "Assets/DowntownWalk" && (s.name.StartsWith("Ground_") || s.name.StartsWith("Prop_")))
                    m = AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/" + s.name + ".mat");
                if (m == null) m = Build(s, dir, pipe, matDir + "/" + s.name + ".mat");
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), s.name), m);
                n++;
            }
            AssetDatabase.SaveAssets();
            importer.SaveAndReimport();
            totalMats += n;
            totalModels++;
            Debug.Log($"Downtown Walk: set up {n} materials for {fbx} ({pipe})");
        }
        if (totalModels == 0 && !onlyNew)
            EditorUtility.DisplayDialog("Downtown Walk", "Couldn't find any FBX + unity_materials.json in Assets.", "OK");
    }

    static Texture2D Tex(string dir, string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var t = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/textures/" + name + ".png");
        if (t == null && dir != "Assets/DowntownWalk")
            t = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/DowntownWalk/textures/" + name + ".png");
        return t;
    }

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

        var albedo = Tex(dir, s.albedo); var ms = Tex(dir, s.msmap); var bump = Tex(dir, s.bump); var ao = Tex(dir, s.ao); var det = Tex(dir, s.detail); var detN = Tex(dir, s.detail_bump); var em = Tex(dir, s.emission);
        Vector2 sc = s.uv_scale > 0f ? new Vector2(s.uv_scale, s.uv_scale) : Vector2.one;
        if (sh.name == "DowntownWalk/Facade URP")
        {
            m.SetTexture("_BaseMap", albedo);
            m.SetTexture("_MetallicGlossMap", ms);
            m.SetFloat("_UseMetallicMap", ms != null ? 1f : 0f);
            m.SetFloat("_Metallic", s.metallic);
            m.SetFloat("_Smoothness", s.smoothness);
            m.SetTexture("_DetailAlbedoMap", det);
            m.SetFloat("_DetailStrength", s.detail_mask ? 1f : 0f);
            m.SetTexture("_DetailBumpMap", detN);
            m.SetFloat("_DetailBumpScale", detN != null ? (s.detail_bump_scale > 0f ? s.detail_bump_scale : 0.65f) : 0f);
        }
        else if (pipe == "urp")
        {
            m.SetTexture("_BaseMap", albedo); m.SetTextureScale("_BaseMap", sc); m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Metallic", s.metallic); m.SetFloat("_Smoothness", s.smoothness);
            if (ms != null) { m.SetTexture("_MetallicGlossMap", ms); m.EnableKeyword("_METALLICSPECGLOSSMAP"); }
            else { m.SetTexture("_MetallicGlossMap", null); m.DisableKeyword("_METALLICSPECGLOSSMAP"); }
            if (bump != null) { m.SetTexture("_BumpMap", bump); m.SetFloat("_BumpScale", s.bump_scale > 0f ? s.bump_scale : 1f); m.EnableKeyword("_NORMALMAP"); }
            else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
            if (ao != null) { m.SetTexture("_OcclusionMap", ao); m.SetFloat("_OcclusionStrength", s.ao_strength > 0f ? s.ao_strength : 1f); }
            else { m.SetTexture("_OcclusionMap", null); }
            if (em != null) Emission(m, em, s.emission_strength);
        }
        else if (pipe == "hdrp")
        {
            m.SetTexture("_BaseColorMap", albedo); m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Metallic", s.metallic); m.SetFloat("_Smoothness", s.smoothness);
        }
        else
        {
            m.SetTexture("_MainTex", albedo);
            m.SetTextureScale("_MainTex", sc);
            m.SetColor("_Color", s.name == "Ground_Ground_base" ? new Color(0.68f, 0.79f, 0.58f, 1f) : Color.white);
            m.SetFloat("_Metallic", s.metallic); m.SetFloat("_Glossiness", s.smoothness);
            if (ms != null)
            {
                m.SetTexture("_MetallicGlossMap", ms); m.SetFloat("_GlossMapScale", 1f);
                m.SetFloat("_SmoothnessTextureChannel", 0f); m.EnableKeyword("_METALLICGLOSSMAP");
            }
            else
            {
                m.SetTexture("_MetallicGlossMap", null);
                m.DisableKeyword("_METALLICGLOSSMAP");
            }
            if (bump != null)
            {
                m.SetTexture("_BumpMap", bump);
                m.SetFloat("_BumpScale", s.bump_scale > 0f ? s.bump_scale : 1f);
                m.EnableKeyword("_NORMALMAP");
            }
            else
            {
                m.SetTexture("_BumpMap", null);
                m.DisableKeyword("_NORMALMAP");
            }
            if (ao != null)
            {
                m.SetTexture("_OcclusionMap", ao);
                m.SetFloat("_OcclusionStrength", s.ao_strength > 0f ? s.ao_strength : 1f);
            }
            else
            {
                m.SetTexture("_OcclusionMap", null);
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
