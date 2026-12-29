using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower
{
    /// <summary>
    /// Real Cedar Rapids (41.98 deg N) lighting & time-of-day atmosphere controller.
    /// Switch presets from the Pause Menu or press F6 to cycle:
    ///   Midday -> Morning -> Golden Hour -> Dusk
    /// Drives Directional Sun, Fog, Ambient Trilight, Procedural Skybox, Cloud Dome, and Streetlight NightFactor.
    /// </summary>
    public class AtmosphereController : MonoBehaviour
    {
        public static AtmosphereController Instance { get; private set; }
        public static int PresetIndex { get; private set; }
        public static float NightFactor { get; private set; }
        public static string CurrentPresetName => Presets[PresetIndex].Name;
        public static int PresetCount => Presets.Length;
        public static string PresetName(int index) => Presets[Mathf.Clamp(index, 0, Presets.Length - 1)].Name;

        public struct Preset
        {
            public string Name;
            public Vector3 SunForward; // direction light rays travel
            public Color SunColor;
            public float SunIntensity;
            public Color FogColor;
            public float FogStart, FogEnd;
            public Color AmbientSky, AmbientEquator, AmbientGround;
            public Color SkyTint, GroundTint;
            public float SkyExposure, AtmosphereThickness, SunSize;
            public float NightFactor;
            public Color CloudLit, CloudShadow;
            public float CloudCoverage, CloudOpacity;
        }

        // Authentic Cedar Rapids summer solar angles (41.98 deg N)
        static readonly Preset[] Presets =
        {
            // 0: Midday (default — matches original calibrated city look, crisp bright Iowa summer)
            new Preset
            {
                Name = "MIDDAY",
                SunForward = new Vector3(0.52f, -0.86f, 0.62f).normalized,
                SunColor = new Color(1.00f, 0.96f, 0.88f),
                SunIntensity = 1.08f,
                FogColor = new Color(0.80f, 0.86f, 0.91f),
                FogStart = 380f, FogEnd = 3900f,
                AmbientSky = new Color(0.63f, 0.71f, 0.82f),
                AmbientEquator = new Color(0.57f, 0.59f, 0.63f),
                AmbientGround = new Color(0.47f, 0.44f, 0.39f),
                SkyTint = new Color(0.48f, 0.56f, 0.66f),
                GroundTint = new Color(0.36f, 0.35f, 0.33f),
                SkyExposure = 1.15f, AtmosphereThickness = 0.95f, SunSize = 0.04f,
                NightFactor = 0.0f,
                CloudLit = new Color(1.00f, 0.99f, 0.97f),
                CloudShadow = new Color(0.66f, 0.74f, 0.84f),
                CloudCoverage = 0.48f, CloudOpacity = 0.88f
            },
            // 1: Morning (cool crisp sun rising ESE over Quaker Oats & the Cedar River)
            new Preset
            {
                Name = "MORNING",
                SunForward = new Vector3(-0.88f, -0.40f, 0.25f).normalized,
                SunColor = new Color(1.00f, 0.90f, 0.74f),
                SunIntensity = 1.02f,
                FogColor = new Color(0.82f, 0.84f, 0.87f),
                FogStart = 300f, FogEnd = 3400f,
                AmbientSky = new Color(0.56f, 0.66f, 0.80f),
                AmbientEquator = new Color(0.64f, 0.62f, 0.60f),
                AmbientGround = new Color(0.42f, 0.40f, 0.36f),
                SkyTint = new Color(0.46f, 0.56f, 0.70f),
                GroundTint = new Color(0.34f, 0.33f, 0.31f),
                SkyExposure = 1.08f, AtmosphereThickness = 1.15f, SunSize = 0.055f,
                NightFactor = 0.08f,
                CloudLit = new Color(1.00f, 0.94f, 0.84f),
                CloudShadow = new Color(0.62f, 0.69f, 0.79f),
                CloudCoverage = 0.44f, CloudOpacity = 0.84f
            },
            // 2: Golden Hour (dramatic low western Iowa sunset across downtown & Mays Island)
            new Preset
            {
                Name = "GOLDEN HOUR",
                SunForward = new Vector3(0.95f, -0.22f, -0.20f).normalized,
                SunColor = new Color(1.00f, 0.66f, 0.34f),
                SunIntensity = 1.15f,
                FogColor = new Color(0.84f, 0.63f, 0.46f),
                FogStart = 260f, FogEnd = 3200f,
                AmbientSky = new Color(0.48f, 0.44f, 0.60f),
                AmbientEquator = new Color(0.70f, 0.51f, 0.38f),
                AmbientGround = new Color(0.34f, 0.28f, 0.24f),
                SkyTint = new Color(0.64f, 0.46f, 0.40f),
                GroundTint = new Color(0.28f, 0.24f, 0.22f),
                SkyExposure = 1.05f, AtmosphereThickness = 1.55f, SunSize = 0.07f,
                NightFactor = 0.55f,
                CloudLit = new Color(1.00f, 0.73f, 0.46f),
                CloudShadow = new Color(0.46f, 0.39f, 0.50f),
                CloudCoverage = 0.52f, CloudOpacity = 0.86f
            },
            // 3: Dusk (deep Iowa twilight with warm glowing Cedar Rapids streetlights & traffic signals)
            new Preset
            {
                Name = "DUSK",
                SunForward = new Vector3(0.97f, -0.07f, -0.23f).normalized,
                SunColor = new Color(0.92f, 0.46f, 0.28f),
                SunIntensity = 0.32f,
                FogColor = new Color(0.16f, 0.20f, 0.30f),
                FogStart = 200f, FogEnd = 2600f,
                AmbientSky = new Color(0.20f, 0.25f, 0.39f),
                AmbientEquator = new Color(0.25f, 0.23f, 0.31f),
                AmbientGround = new Color(0.14f, 0.14f, 0.17f),
                SkyTint = new Color(0.18f, 0.22f, 0.36f),
                GroundTint = new Color(0.09f, 0.10f, 0.14f),
                SkyExposure = 0.58f, AtmosphereThickness = 1.35f, SunSize = 0.05f,
                NightFactor = 1.0f,
                CloudLit = new Color(0.56f, 0.42f, 0.48f),
                CloudShadow = new Color(0.18f, 0.21f, 0.33f),
                CloudCoverage = 0.46f, CloudOpacity = 0.72f
            }
        };

        Light sunLight;
        Material runtimeSkybox;
        Transform cloudDome;
        Material cloudMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (Instance) return;
            var go = new GameObject("Atmosphere Controller");
            Instance = go.AddComponent<AtmosphereController>();
            DontDestroyOnLoad(go);
        }

        void Start()
        {
            FindOrCreateSun();
            ApplyPreset(PresetIndex);
        }

        void OnEnable()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            Camera.onPreCull += OnPreCullCamera;
        }

        void OnDisable()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            Camera.onPreCull -= OnPreCullCamera;
        }

        void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m)
        {
            sunLight = null;
            FindOrCreateSun();
            ApplyPreset(PresetIndex);
        }

        void Update()
        {
            if (!GameMenu.Open && !GameHUD.BlocksGameplay && Input.GetKeyDown(KeyCode.F6))
                CyclePreset();
        }

        void OnPreCullCamera(Camera cam)
        {
            if (!cam || !cloudDome) return;
            if (cam.clearFlags != CameraClearFlags.Skybox || cam.farClipPlane < 20f)
            {
                cloudDome.gameObject.SetActive(false);
                return;
            }
            UpdateCloudDome(cam);
        }

        internal void UpdateCloudDome(Camera cam)
        {
            if (!cloudDome) return;
            if (!cam || cam.farClipPlane < 20f)
            {
                cloudDome.gameObject.SetActive(false);
                return;
            }
            if (!cloudDome.gameObject.activeSelf) cloudDome.gameObject.SetActive(true);
            cloudDome.position = cam.transform.position;
            float r = Mathf.Clamp(cam.farClipPlane * 0.25f, 40f, 500f);
            cloudDome.localScale = new Vector3(r, r, r);
        }

        void EnsureCloudDome()
        {
            if (cloudDome && cloudMat) return;
            var shader = Resources.Load<Shader>("SkyClouds");
            if (!shader) return;
            if (!cloudDome)
            {
                var existing = transform.Find("Sky Clouds");
                if (existing) cloudDome = existing;
                else
                {
                    var go = new GameObject("Sky Clouds");
                    go.transform.SetParent(transform, false);
                    var mf = go.AddComponent<MeshFilter>();
                    mf.sharedMesh = BuildHemisphereMesh(24, 12);
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    cloudDome = go.transform;
                }
            }
            if (!cloudMat)
            {
                cloudMat = new Material(shader) { name = "Sky Clouds Runtime" };
                var mr = cloudDome.GetComponent<MeshRenderer>();
                if (mr) mr.sharedMaterial = cloudMat;
            }
        }

        static Mesh BuildHemisphereMesh(int lonSegs, int latSegs)
        {
            int cols = lonSegs + 1;
            int rows = latSegs + 1;
            var verts = new Vector3[cols * rows];
            for (int y = 0; y <= latSegs; y++)
            {
                float v = y / (float)latSegs;
                float phi = v * (Mathf.PI * 0.52f) - Mathf.PI * 0.02f; // slight skirt below horizon
                float sinP = Mathf.Sin(phi), cosP = Mathf.Cos(phi);
                for (int x = 0; x <= lonSegs; x++)
                {
                    float u = x / (float)lonSegs;
                    float theta = u * Mathf.PI * 2f;
                    verts[y * cols + x] = new Vector3(cosP * Mathf.Cos(theta), sinP, cosP * Mathf.Sin(theta));
                }
            }
            var tris = new int[lonSegs * latSegs * 6];
            int t = 0;
            for (int y = 0; y < latSegs; y++)
            {
                for (int x = 0; x < lonSegs; x++)
                {
                    int i0 = y * cols + x;
                    int i1 = i0 + 1;
                    int i2 = i0 + cols;
                    int i3 = i2 + 1;
                    tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
                    tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
                }
            }
            var m = new Mesh { name = "SkyCloudDome" };
            m.vertices = verts;
            m.triangles = tris;
            m.RecalculateBounds();
            return m;
        }

        void FindOrCreateSun()
        {
            if (RenderSettings.sun) { sunLight = RenderSettings.sun; return; }
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.type == LightType.Directional) { sunLight = l; RenderSettings.sun = l; return; }
            }
        }

        public static void CyclePreset()
        {
            SetPreset((PresetIndex + 1) % Presets.Length);
        }

        public static void SetPreset(int index)
        {
            PresetIndex = ((index % Presets.Length) + Presets.Length) % Presets.Length;
            if (Instance) Instance.ApplyPreset(PresetIndex);
        }

        public float Dust { get; private set; }
        public void SetDust(float amount)
        {
            Dust = amount;
            var p = Presets[PresetIndex];
            if (sunLight)
            {
                sunLight.intensity = p.SunIntensity * (1 - .65f * amount);
                sunLight.color = Color.Lerp(p.SunColor, p.SunColor * new Color(1, .76f, .54f), amount);
            }
            RenderSettings.ambientSkyColor = p.AmbientSky * (1 - .42f * amount);
            RenderSettings.ambientEquatorColor = p.AmbientEquator * (1 - .34f * amount);
            RenderSettings.ambientGroundColor = p.AmbientGround * (1 - .24f * amount);
            RenderSettings.fogColor = Color.Lerp(p.FogColor, p.FogColor * new Color(.83f, .68f, .51f), amount);
            RenderSettings.fogEndDistance = p.FogEnd * (1 - .31f * amount);
            if (runtimeSkybox)
            {
                if (runtimeSkybox.HasProperty("_Exposure")) runtimeSkybox.SetFloat("_Exposure", p.SkyExposure * (1 - .5f * amount));
                if (runtimeSkybox.HasProperty("_SkyTint")) runtimeSkybox.SetColor("_SkyTint", Color.Lerp(p.SkyTint, new Color(.62f, .45f, .31f), amount));
            }
            ApplyClouds(p, amount);
        }

        void ApplyClouds(Preset p, float dust)
        {
            EnsureCloudDome();
            if (!cloudMat) return;
            Vector3 sunDir = -p.SunForward.normalized;
            Color haze = new Color(.62f, .45f, .31f);
            cloudMat.SetVector("_SunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
            cloudMat.SetColor("_CloudLitColor", Color.Lerp(p.CloudLit, p.CloudLit * new Color(1f, .78f, .56f), dust));
            cloudMat.SetColor("_CloudShadowColor", Color.Lerp(p.CloudShadow, haze * .8f, dust * .65f));
            cloudMat.SetColor("_SunTint", Color.Lerp(p.SunColor, haze, dust * .4f));
            cloudMat.SetColor("_HorizonColor", Color.Lerp(p.FogColor, p.FogColor * new Color(.83f, .68f, .51f), dust));
            cloudMat.SetFloat("_Coverage", Mathf.Clamp01(p.CloudCoverage + dust * .12f));
            cloudMat.SetFloat("_Opacity", p.CloudOpacity * (1f - .35f * dust));
        }

        void ApplyPreset(int idx)
        {
            if (!sunLight) FindOrCreateSun();
            var p = Presets[idx];
            NightFactor = p.NightFactor;

            if (sunLight)
            {
                sunLight.transform.rotation = Quaternion.LookRotation(p.SunForward);
                sunLight.color = p.SunColor;
                sunLight.intensity = p.SunIntensity;
                sunLight.shadows = LightShadows.Soft;
            }

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = p.FogColor;
            RenderSettings.fogStartDistance = p.FogStart;
            RenderSettings.fogEndDistance = p.FogEnd;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = p.AmbientSky;
            RenderSettings.ambientEquatorColor = p.AmbientEquator;
            RenderSettings.ambientGroundColor = p.AmbientGround;

            // Clone procedural skybox once so runtime edits never mutate built-in asset
            if (!runtimeSkybox)
            {
                var resSky = Resources.Load<Material>("CityLife/ProceduralSkybox");
                if (resSky) runtimeSkybox = new Material(resSky);
                else
                {
                    var sh = Shader.Find("Skybox/Procedural");
                    if (sh) runtimeSkybox = new Material(sh);
                    else if (RenderSettings.skybox) runtimeSkybox = new Material(RenderSettings.skybox);
                }
            }
            if (runtimeSkybox)
            {
                if (runtimeSkybox.HasProperty("_SkyTint")) runtimeSkybox.SetColor("_SkyTint", p.SkyTint);
                if (runtimeSkybox.HasProperty("_GroundColor")) runtimeSkybox.SetColor("_GroundColor", p.GroundTint);
                if (runtimeSkybox.HasProperty("_Exposure")) runtimeSkybox.SetFloat("_Exposure", p.SkyExposure);
                if (runtimeSkybox.HasProperty("_AtmosphereThickness")) runtimeSkybox.SetFloat("_AtmosphereThickness", p.AtmosphereThickness);
                if (runtimeSkybox.HasProperty("_SunSize")) runtimeSkybox.SetFloat("_SunSize", p.SunSize);
                if (runtimeSkybox.HasProperty("_SunSizeConvergence")) runtimeSkybox.SetFloat("_SunSizeConvergence", 6f);
                RenderSettings.skybox = runtimeSkybox;
            }

            if (Dust > 0) SetDust(Dust);
            else ApplyClouds(p, 0f);
            if (CityLifeManager.Instance) CityLifeManager.Instance.OnLightingChanged(NightFactor);
        }
    }
}
