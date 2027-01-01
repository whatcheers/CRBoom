using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>Roads by the city's own pavement survey, and lawns mixed from three turfs. The pictures are made by downtown-walk/scripts/make_ground_textures.py.</summary>
    public sealed class GroundLook : AssetPostprocessor
    {
        const string Folder = "Assets/Textures/City/", Paint = "Assets/DowntownWalk/Materials/Ground_";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var t = (TextureImporter)assetImporter; string n = Path.GetFileNameWithoutExtension(assetPath); bool map = n.StartsWith("Street") || n.StartsWith("Lot") || n == "SportIndex";
            t.maxTextureSize = 8192; t.npotScale = TextureImporterNPOTScale.None; t.anisoLevel = 8; t.alphaIsTransparency = false;
            t.mipmapEnabled = !map; t.wrapMode = map ? TextureWrapMode.Clamp : TextureWrapMode.Repeat; t.sRGBTexture = !map && n != "RoadMarks"; if (n == "SportGround") t.wrapMode = TextureWrapMode.Clamp;
            if (n.EndsWith("_Normal")) t.textureType = TextureImporterType.NormalMap; else t.textureCompression = TextureImporterCompression.CompressedHQ;
            if (n is "LotDirection" or "SportIndex") { t.textureType = TextureImporterType.SingleChannel; t.textureCompression = TextureImporterCompression.Uncompressed; var c = new TextureImporterSettings(); t.ReadTextureSettings(c); c.singleChannelComponent = TextureImporterSingleChannelComponent.Red; t.SetTextureSettings(c); }
        }

        [System.Serializable] class Streets { public float[] map, headings; }

        [MenuItem("Alliant Tower/Set Up Roads and Lawns")]
        public static void Apply()
        {
            Texture2D T(string n) => AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + n + ".png") ?? throw new FileNotFoundException(Folder + n + ".png");
            Material M(string n, string shader)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(Paint + n + ".mat"); var s = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/" + shader + ".shader");
                if (!m || !s || ShaderUtil.ShaderHasError(s)) throw new System.InvalidOperationException($"Ground_{n} or {shader} is missing or broken.");
                m.shader = s; m.shaderKeywords = new string[0]; m.mainTextureScale = Vector2.one; EditorUtility.SetDirty(m); return m;
            }
            foreach (var n in new[] { "CityRoad", "CityLot", "CityWalk", "CityLawn", "CityPlaza" }) if (AssetDatabase.LoadAssetAtPath<Shader>($"Assets/Shaders/{n}.shader") is { } s) foreach (var e in ShaderUtil.GetShaderMessages(s)) Debug.Log($"GROUND {n} line {e.line}: {e.severity} {e.message}");
            var city = JsonUtility.FromJson<Streets>(File.ReadAllText(Folder + "streets.json")); var h = city.headings;
            foreach (var (name, shader) in new[] { ("Roads", "CityRoad"), ("Parking_lots", "CityLot"), ("Sidewalks", "CityWalk") })
            {
                var r = M(name, shader);
                r.color = Color.white; r.SetFloat("_Glossiness", .12f); r.SetFloat("_Metallic", 0);
                r.SetTexture("_MainTex", T("RoadAsphalt")); r.SetTexture("_BumpMap", T("RoadAsphalt_Normal")); r.SetTexture("_Concrete", T("RoadConcrete")); r.SetTexture("_ConcreteBump", T("RoadConcrete_Normal"));
                r.SetTexture("_Broken", T("RoadBroken")); r.SetTexture("_BrokenBump", T("RoadBroken_Normal")); r.SetTexture("_Marks", T("RoadMarks")); r.SetTexture("_MarksBump", T("RoadMarks_Normal"));
                r.SetTexture("_Streets", T("StreetCondition")); r.SetTexture("_Ways", T("StreetDirection")); r.SetVector("_Map", new Vector4(city.map[0], city.map[1], city.map[2], city.map[3]));
                r.SetVector("_HeadCos", new Vector4(Mathf.Cos(h[0]), Mathf.Cos(h[1]), Mathf.Cos(h[2]), Mathf.Cos(h[3]))); r.SetVector("_HeadSin", new Vector4(Mathf.Sin(h[0]), Mathf.Sin(h[1]), Mathf.Sin(h[2]), Mathf.Sin(h[3])));
                if (shader != "CityLot") continue;
                r.SetTexture("_Lots", T("LotCondition")); r.SetTexture("_LotWays", T("LotDirection"));
                r.SetTexture("_Gravel", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Ground/Ground_Gravel_Dirty.png")); r.SetTexture("_GravelBump", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/Ground/Ground_Gravel_Dirty_Normal.png"));
            }
            // Plazas keep their brick. Ballfields, tracks and courts are plazas in the model too: those get what the aerial shows (make_field_map.py)
            var z = M("Plazas", "CityPlaza"); z.color = Color.white; z.mainTextureScale = Vector2.one * 2.5f; z.SetVector("_Map", new Vector4(city.map[0], city.map[1], city.map[2], city.map[3]));
            z.SetTexture("_Index", T("SportIndex")); z.SetTexture("_Ground", T("SportGround")); z.SetTexture("_Grit", T("RoadAsphalt"));
            z.SetTexture("_LawnDry", T("LawnDry")); z.SetTexture("_LawnLush", T("LawnLush")); z.SetTexture("_LawnWorn", T("LawnWorn")); z.SetTexture("_LawnBump", T("LawnDry_Normal"));
            foreach (var (name, tired) in new[] { ("Grass", .25f), ("Ground_base", .45f), ("Scrub", .7f) })
            {
                var m = M(name, "CityLawn"); m.color = Color.white; m.SetFloat("_Tired", tired); m.SetFloat("_Glossiness", .05f); m.SetFloat("_Metallic", 0);
                m.SetTexture("_MainTex", T("LawnDry")); m.SetTexture("_LawnDry", T("LawnDry")); m.SetTexture("_LawnLush", T("LawnLush")); m.SetTexture("_LawnWorn", T("LawnWorn")); m.SetTexture("_LawnBump", T("LawnDry_Normal"));
            }
            AssetDatabase.SaveAssets(); Debug.Log("GROUND roads and lawns set up");
        }

        // x, z, heading (degrees from north), metres up. Survey scores are out of 100
        static readonly (string name, float x, float z, float turn, float up)[] Views =
        {
            ("6th St SE score 7", 490, 238, 143, 1.8f), ("4th St NE concrete score 0", 5, 539, 147, 1.8f), ("3rd St SW score 1", -460, -520, 155, 1.8f),
            ("5th Ave SE score 7", 1382, 632, 92, 1.8f), ("1st St SE score 86", 26, -120, 142, 1.8f), ("5th Ave SE from above", 1382, 632, 92, 45), ("lawn downtown", 0, 0, 40, 1.8f), ("lawn SE", 1500, 560, 40, 1.8f),
            ("lot, worn asphalt", 368, -561, 52, 3), ("lot, concrete", -320, 450, 64, 3), ("lot, gravel", 680, -397, 52, 3), ("lot, fresh", 554, 729, 52, 3), ("lot from above", 368, -561, 52, 45),
            ("walk downtown", 150, 0, 142, 1.8f), ("walk NW", -700, 200, 180, 1.8f), ("walk SE", 1382, 645, 92, 1.8f),
            ("field Clark Field", 931, 1480, 0, 1.8f), ("field Clark Field from above", 931, 1470, 0, 75), ("field Kingston from above", -1831, -1140, 0, 75), ("field Veterans from above", -1512, -1060, 0, 75), ("field Mount Mercy from above", 1326, 2140, 0, 75),
            ("field tennis", 878, 1380, 30, 6), ("field ballpark", 678, -1910, 0, 6), ("field school court", 1843, 990, 0, 6), ("field brick plaza stays", 180, -373, 40, 3),
        };

        /// <summary>Batch: the same views with the materials as they are and, unless told -onlyAfter, before that as they were.</summary>
        public static void Pictures()
        {
            string to = Path.GetFullPath("../../.work/harness/ground"); Directory.CreateDirectory(to);
            EditorSceneManager.OpenScene(ReducedSceneBuilder.ScenePath); Physics.SyncTransforms(); RenderSettings.fog = false;
            if (!System.Environment.GetCommandLineArgs().Any(a => a is "-onlyAfter" or "-onlyFields")) Shoot(to + "/before-", 8);      // the first eight were taken before the roads changed
            Apply(); Shoot(to + "/after-", System.Environment.GetCommandLineArgs().Contains("-onlyFields") ? System.Array.FindIndex(Views, v => v.name.StartsWith("field")) : 0); EditorApplication.Exit(0);
        }

        static void Shoot(string to, int first = 0)
        {
            var cam = new GameObject("Ground camera").AddComponent<Camera>(); cam.fieldOfView = 62; cam.farClipPlane = 3000; cam.nearClipPlane = .1f; cam.allowHDR = true;
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 }; var pic = new Texture2D(1280, 720, TextureFormat.RGB24, false); cam.targetTexture = rt;
            for (int k = first; k < Views.Length; k++)
            {
                var v = Views[k]; var at = new Vector3(v.x, 0, v.z);
                bool walk = v.name.StartsWith("walk");
                if (walk || v.name.StartsWith("lawn"))
                    for (int i = 0; i < 4000; i++)
                    {
                        float a = i * 2.4f, d = 4 * Mathf.Sqrt(i); var p = new Vector3(v.x + d * Mathf.Cos(a), 0, v.z + d * Mathf.Sin(a)); var look = Quaternion.Euler(0, v.turn, 0) * Vector3.forward;
                        if (Enumerable.Range(0, 8).All(s => Down(p + look * s * 2, out var g) && (walk ? g.collider.name == "Sidewalks" : g.collider.name is "Grass" or "Ground base"))) { at = p; break; }
                    }
                float y = Down(at, out var hit) ? hit.point.y : 3; Debug.Log($"GROUND view {v.name} at {at} on {(hit.collider ? hit.collider.name : "nothing")}");
                cam.transform.SetPositionAndRotation(new Vector3(at.x, y + v.up, at.z), Quaternion.Euler(v.up > 9 ? 55 : 16, v.turn, 0)); cam.Render();
                RenderTexture.active = rt; pic.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); File.WriteAllBytes($"{to}{k}.jpg", pic.EncodeToJPG(90));
            }
            RenderTexture.active = null; Object.DestroyImmediate(cam.gameObject);
        }
        static bool Down(Vector3 p, out RaycastHit hit) => Physics.Raycast(new Vector3(p.x, 150, p.z), Vector3.down, out hit, 300);
    }
}
