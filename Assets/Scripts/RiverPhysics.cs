using System.Collections.Generic;
using CedarRally;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// Upgrades every tile's Cedar River mesh to the animated CRBoom/CedarRiverWater shader
    /// and provides fast O(1) river water-level lookup, buoyancy/drag for cars & player,
    /// and white water-plume splashes when cars, player, or explosions hit the Cedar River.
    /// </summary>
    public class RiverPhysics : MonoBehaviour
    {
        public static RiverPhysics Instance { get; private set; }

        // One 4 m grid over every River mesh in the scene, sized to fit them (about 13 MB with all the southeast tiles)
        const float CellSize = 4f;
        const float NoWater = -9999f;
        float MinX, MinZ;
        int GridW, GridH;

        float[] waterGrid;
        bool gridReady;
        Material riverMat;
        ParticleSystem splashPS;

        readonly Dictionary<Object, bool> wasInWater = new Dictionary<Object, bool>();
        readonly Dictionary<Object, float> nextSplash = new Dictionary<Object, float>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (Instance) return;
            var go = new GameObject("River Physics");
            Instance = go.AddComponent<RiverPhysics>();
            DontDestroyOnLoad(go);
        }

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void Start()
        {
            SetupSplashParticles();
            InitForScene();
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            wasInWater.Clear();
            nextSplash.Clear();
            InitForScene();
        }

        void SetupSplashParticles()
        {
            var go = new GameObject("River Splash Emitter");
            go.transform.SetParent(transform, false);
            splashPS = go.AddComponent<ParticleSystem>();
            var main = splashPS.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 1800;
            main.gravityModifier = 1.05f;
            var em = splashPS.emission; em.enabled = false;
            var sh = splashPS.shape; sh.enabled = false;
            var sz = splashPS.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.55f, 1f, 1.55f));
            var col = splashPS.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.92f, 0.96f, 0.98f), 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.55f, 0.5f), new GradientAlphaKey(0f, 1f) }
            );
            col.color = grad;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = CreateSoftParticleMat();
            r.maxParticleSize = 0.65f;
        }

        public static Material CreateSoftParticleMat()
        {
            var sh = Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Sprites/Default");
            var m = new Material(sh);
            // Soft circular alpha texture
            const int S = 32;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var px = new Color32[S * S];
            float half = (S - 1) * 0.5f;
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float d = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half)) / half;
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(1f - d * d) * 230f);
                px[y * S + x] = new Color32(255, 255, 255, a);
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            m.mainTexture = tex;
            if (m.HasProperty("_Mode")) m.SetFloat("_Mode", 2f); // Fade
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.renderQueue = 3000;
            return m;
        }

        void InitForScene()
        {
            gridReady = false;
            if (!riverMat)
            {
                var resMat = Resources.Load<Material>("CityLife/CedarRiverWater");
                if (resMat) riverMat = new Material(resMat);
                else
                {
                    var sh = Shader.Find("CRBoom/CedarRiverWater");
                    if (sh) riverMat = new Material(sh);
                }
            }

            var rivers = new List<MeshRenderer>();
            var reach = new Bounds();
            foreach (var mr in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (mr.name != "River") continue;
                if (rivers.Count == 0) reach = mr.bounds; else reach.Encapsulate(mr.bounds);
                rivers.Add(mr);
            }
            if (rivers.Count == 0) return;                                        // the menu, or a test scene
            MinX = Mathf.Floor(reach.min.x / CellSize - 1) * CellSize;
            MinZ = Mathf.Floor(reach.min.z / CellSize - 1) * CellSize;
            GridW = Mathf.CeilToInt((reach.max.x - MinX) / CellSize) + 1;
            GridH = Mathf.CeilToInt((reach.max.z - MinZ) / CellSize) + 1;
            if (waterGrid == null || waterGrid.Length != GridW * GridH) waterGrid = new float[GridW * GridH];
            System.Array.Fill(waterGrid, NoWater);

            int riverMeshes = 0;
            int filledCells = 0;
            foreach (var mr in rivers)
            {
                if (riverMat) mr.sharedMaterial = riverMat;
                riverMeshes++;

                var mf = mr.GetComponent<MeshFilter>();
                if (!mf || !mf.sharedMesh) continue;
                var mesh = mf.sharedMesh;
                if (!mesh.isReadable) continue;

                var verts = mesh.vertices;
                var tris = mesh.triangles;
                var l2w = mr.transform.localToWorldMatrix;

                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = l2w.MultiplyPoint3x4(verts[tris[i]]);
                    Vector3 b = l2w.MultiplyPoint3x4(verts[tris[i + 1]]);
                    Vector3 c = l2w.MultiplyPoint3x4(verts[tris[i + 2]]);
                    float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                    float maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                    float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
                    float maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
                    float wy = (a.y + b.y + c.y) / 3f;

                    int gx0 = Mathf.Clamp(Mathf.FloorToInt((minX - MinX) / CellSize), 0, GridW - 1);
                    int gx1 = Mathf.Clamp(Mathf.CeilToInt((maxX - MinX) / CellSize), 0, GridW - 1);
                    int gz0 = Mathf.Clamp(Mathf.FloorToInt((minZ - MinZ) / CellSize), 0, GridH - 1);
                    int gz1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - MinZ) / CellSize), 0, GridH - 1);

                    for (int gz = gz0; gz <= gz1; gz++)
                    {
                        float pz = MinZ + (gz + 0.5f) * CellSize;
                        int row = gz * GridW;
                        for (int gx = gx0; gx <= gx1; gx++)
                        {
                            float px = MinX + (gx + 0.5f) * CellSize;
                            if (PointInTriXZ(px, pz, a.x, a.z, b.x, b.z, c.x, c.z))
                            {
                                if (waterGrid[row + gx] == NoWater) filledCells++;
                                waterGrid[row + gx] = wy;
                            }
                        }
                    }
                }
            }
            gridReady = filledCells > 0;
            Debug.Log($"[RiverPhysics] Upgraded {riverMeshes} Cedar River meshes, rasterized {filledCells} water cells in a {GridW} x {GridH} grid from ({MinX:F0}, {MinZ:F0}).");
        }

        static bool PointInTriXZ(float px, float pz, float ax, float az, float bx, float bz, float cx, float cz)
        {
            float d1 = (px - bx) * (az - bz) - (ax - bx) * (pz - bz);
            float d2 = (px - cx) * (bz - cz) - (bx - cx) * (pz - cz);
            float d3 = (px - ax) * (cz - az) - (cx - ax) * (pz - az);
            bool hasNeg = (d1 < 0) || (d2 < 0) || (d3 < 0);
            bool hasPos = (d1 > 0) || (d2 > 0) || (d3 > 0);
            return !(hasNeg && hasPos);
        }

        public bool SampleWaterY(Vector3 worldPos, out float waterY)
        {
            waterY = NoWater;
            if (!gridReady) return false;
            int gx = Mathf.FloorToInt((worldPos.x - MinX) / CellSize);
            int gz = Mathf.FloorToInt((worldPos.z - MinZ) / CellSize);
            if (gx < 0 || gx >= GridW || gz < 0 || gz >= GridH) return false;
            float wy = waterGrid[gz * GridW + gx];
            if (wy <= NoWater + 1f) return false;
            waterY = wy;
            return true;
        }

        public void Splash(Vector3 pos, float strength = 1f)
        {
            if (!splashPS) return;
            int count = Mathf.Clamp(Mathf.RoundToInt(14 * strength), 6, 48);
            for (int i = 0; i < count; i++)
            {
                Vector2 dir = Random.insideUnitCircle;
                Vector3 vel = new Vector3(dir.x * (2.6f * strength), Random.Range(2.4f, 6.2f) * Mathf.Sqrt(strength), dir.y * (2.6f * strength));
                splashPS.Emit(new ParticleSystem.EmitParams
                {
                    position = pos + new Vector3(dir.x * 0.8f, 0.1f, dir.y * 0.8f),
                    velocity = vel,
                    startSize = Random.Range(0.45f, 1.35f) * Mathf.Clamp(strength, 0.6f, 2.2f),
                    startLifetime = Random.Range(0.55f, 1.35f),
                    startColor = new Color(0.88f, 0.94f, 0.97f, 0.82f),
                    rotation = Random.Range(0f, 360f)
                }, 1);
            }
        }

        public void OnExplosion(Vector3 center, float radius)
        {
            if (!SampleWaterY(center, out float wy)) return;
            if (Mathf.Abs(center.y - wy) < radius * 1.1f)
                Splash(new Vector3(center.x, wy, center.z), Mathf.Clamp(radius * 0.28f, 1.2f, 3.2f));
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.RiverPhysics);
#endif
            if (!gridReady) return;
            // Rally cars: realistic Cedar River splash + water drag + buoyancy
            for (int i = 0; i < RallyCar.All.Count; i++)
            {
                var car = RallyCar.All[i];
                if (!car || !car.gameObject.activeInHierarchy) continue;
                var rb = car.GetComponent<Rigidbody>();
                if (!rb) continue;

                bool inW = SampleWaterY(rb.position, out float wy) && rb.position.y < wy + 0.15f;
                wasInWater.TryGetValue(car, out bool prev);

                if (inW)
                {
                    float depth = Mathf.Clamp(wy + 0.15f - rb.position.y, 0f, 2.5f);
                    float speed = rb.linearVelocity.magnitude;
                    if (!prev && speed > 2.5f)
                        Splash(new Vector3(rb.position.x, wy, rb.position.z), Mathf.Clamp(speed * 0.16f, 0.9f, 2.8f));
                    else if (speed > 3.5f && (!nextSplash.TryGetValue(car, out float nt) || Time.time >= nt))
                    {
                        nextSplash[car] = Time.time + 0.16f;
                        Splash(new Vector3(rb.position.x, wy, rb.position.z), Mathf.Clamp(speed * 0.08f, 0.45f, 1.4f));
                    }

                    // Buoyancy + hydrodynamic drag + subtle downstream SE current
                    float buoy = Mathf.Min(depth * 14.5f, 15.5f);
                    rb.AddForce(Vector3.up * buoy, ForceMode.Acceleration);
                    rb.AddForce(-rb.linearVelocity * (1.35f + depth * 0.9f) + new Vector3(0.7f, 0f, -1.0f), ForceMode.Acceleration);
                    rb.angularVelocity *= 0.96f;
                }
                wasInWater[car] = inW;
            }

            // Player on foot: splash on entering Cedar River (wading/buoyancy handled in PlayerWalk.Walk)
            var player = Player.Instance;
            if (player && player.gameObject.activeInHierarchy && player.Now == Player.State.OnFoot)
            {
                Vector3 pos = player.transform.position;
                bool inW = SampleWaterY(pos, out float wy) && pos.y < wy + 0.1f;
                wasInWater.TryGetValue(player, out bool prevP);
                if (inW && !prevP)
                    Splash(new Vector3(pos.x, wy, pos.z), 0.9f);
                wasInWater[player] = inW;
            }
        }
    }
}
