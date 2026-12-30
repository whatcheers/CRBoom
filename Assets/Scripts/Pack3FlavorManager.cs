using System;
using System.Collections.Generic;
using System.IO;
using CedarRally;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// Pack 3 Mega Flavor Manager (all 3 groups combined):
    ///   - Group A: Parking booths, barrier gate arms, cafe bistro & umbrella tables, sandwich boards,
    ///              solar pay kiosks, mint-green bike racks, wayfinding monoliths, monument signs, glowing blade signs
    ///   - Group B: Industrial tanker semi-trailers, red roll-off dumpsters, skid-steer loaders, flagpole trios,
    ///              NewBo Corten gateway pylons & bandshell, dog-park agility ramps, animated smokestack steam plumes
    ///   - Group C: Driveway RV campers, park picnic tables, wooden utility poles w/ transformers, Little Free Libraries, mailboxes
    /// </summary>
    public class Pack3FlavorManager : MonoBehaviour
    {
        public static Pack3FlavorManager Instance { get; private set; }

        struct Spec
        {
            public string Name;
            public float Width, Length, Height, Mass, SpeedCost;
            public bool Large;       // drawn out to 520 m instead of 280 m
            public bool Solid;       // gets pooled static BoxCollider
            public bool Anchored;    // resists light car taps, launches on heavy blasts
            public Color[] Palette;
        }

        static readonly Color[] UmbrellaCols = { new(0.78f, 0.16f, 0.16f), new(0.12f, 0.56f, 0.52f), new(0.12f, 0.24f, 0.54f), new(0.86f, 0.64f, 0.12f), new(0.18f, 0.44f, 0.24f) };
        static readonly Color[] LibraryCols  = { new(0.74f, 0.16f, 0.16f), new(0.14f, 0.52f, 0.56f), new(0.16f, 0.34f, 0.68f), new(0.84f, 0.62f, 0.12f), new(0.46f, 0.28f, 0.58f) };
        static readonly Color[] RvStripes    = { new(0.16f, 0.46f, 0.56f), new(0.58f, 0.16f, 0.18f), new(0.28f, 0.34f, 0.42f), new(0.62f, 0.44f, 0.22f) };
        static readonly Color[] WoodCols     = { new(0.52f, 0.34f, 0.20f), new(0.44f, 0.30f, 0.19f), new(0.26f, 0.42f, 0.24f), new(0.32f, 0.34f, 0.38f) };

        static readonly Spec[] Specs =
        {
            new() { Name = "Guard Booth",         Width = 2.0f,  Length = 2.3f,  Height = 2.4f, Mass = 480f,  SpeedCost = 4.5f, Solid = true,  Large = false, Palette = new[] { new Color(0.92f, 0.93f, 0.94f), new Color(0.86f, 0.87f, 0.85f) } },
            new() { Name = "Barrier Gate",        Width = 3.8f,  Length = 0.6f,  Height = 1.2f, Mass = 38f,   SpeedCost = 0.4f, Solid = false, Large = false, Palette = new[] { new Color(0.94f, 0.74f, 0.10f), new Color(0.92f, 0.92f, 0.90f) } },
            new() { Name = "Bistro Table",        Width = 1.9f,  Length = 1.0f,  Height = 0.85f,Mass = 26f,   SpeedCost = 0.3f, Solid = false, Large = false, Palette = new[] { new Color(0.18f, 0.20f, 0.22f), new Color(0.16f, 0.38f, 0.36f), new Color(0.52f, 0.34f, 0.20f) } },
            new() { Name = "Umbrella Table",      Width = 2.2f,  Length = 2.2f,  Height = 2.45f,Mass = 36f,   SpeedCost = 0.5f, Solid = false, Large = false, Palette = UmbrellaCols },
            new() { Name = "Sandwich Board",      Width = 0.7f,  Length = 0.6f,  Height = 1.0f, Mass = 12f,   SpeedCost = 0.15f,Solid = false, Large = false, Palette = new[] { new Color(0.14f, 0.15f, 0.18f), new Color(0.32f, 0.20f, 0.14f), new Color(0.12f, 0.28f, 0.44f) } },
            new() { Name = "Pay Kiosk",           Width = 0.5f,  Length = 0.5f,  Height = 1.9f, Mass = 65f,   SpeedCost = 0.9f, Solid = false, Large = false, Palette = new[] { new Color(0.18f, 0.20f, 0.23f) } },
            new() { Name = "Bike Rack",           Width = 1.9f,  Length = 0.7f,  Height = 0.85f,Mass = 42f,   SpeedCost = 0.6f, Solid = false, Large = false, Palette = new[] { new Color(0.24f, 0.66f, 0.48f), new Color(0.20f, 0.56f, 0.46f) } },
            new() { Name = "Wayfinding Monolith", Width = 0.8f,  Length = 0.3f,  Height = 2.45f,Mass = 95f,   SpeedCost = 1.2f, Solid = false, Large = false, Palette = new[] { new Color(0.10f, 0.30f, 0.64f) } },
            new() { Name = "Monument Sign",       Width = 3.0f,  Length = 0.6f,  Height = 1.65f,Mass = 420f,  SpeedCost = 3.8f, Solid = true,  Large = true,  Palette = new[] { new Color(0.56f, 0.27f, 0.20f), new Color(0.68f, 0.64f, 0.55f), new Color(0.42f, 0.38f, 0.34f) } },
            new() { Name = "Tanker Trailer",      Width = 2.55f, Length = 13.0f, Height = 3.65f,Mass = 5500f, SpeedCost = 8.0f, Solid = true,  Large = true,  Anchored = true, Palette = new[] { new Color(0.86f, 0.88f, 0.90f) } },
            new() { Name = "Roll-Off Dumpster",   Width = 2.4f,  Length = 6.1f,  Height = 1.75f,Mass = 1800f, SpeedCost = 6.5f, Solid = true,  Large = true,  Palette = new[] { new Color(0.72f, 0.12f, 0.12f), new Color(0.14f, 0.36f, 0.24f), new Color(0.16f, 0.32f, 0.56f) } },
            new() { Name = "Skid-Steer Loader",   Width = 1.7f,  Length = 3.1f,  Height = 2.0f, Mass = 2100f, SpeedCost = 6.0f, Solid = true,  Large = false, Palette = new[] { new Color(0.94f, 0.72f, 0.10f), new Color(0.92f, 0.92f, 0.90f), new Color(0.88f, 0.42f, 0.10f) } },
            new() { Name = "Flagpole Trio",       Width = 4.6f,  Length = 0.9f,  Height = 9.8f, Mass = 380f,  SpeedCost = 3.2f, Solid = true,  Large = true,  Anchored = true, Palette = new[] { new Color(0.94f, 0.94f, 0.94f) } },
            new() { Name = "NewBo Pylons",        Width = 6.9f,  Length = 1.3f,  Height = 6.1f, Mass = 1800f, SpeedCost = 6.5f, Solid = true,  Large = true,  Anchored = true, Palette = new[] { new Color(0.64f, 0.29f, 0.14f) } },
            new() { Name = "NewBo Bandshell",     Width = 10.4f, Length = 6.2f,  Height = 4.8f, Mass = 4500f, SpeedCost = 8.0f, Solid = true,  Large = true,  Anchored = true, Palette = new[] { new Color(0.54f, 0.35f, 0.20f), new Color(0.24f, 0.26f, 0.30f) } },
            new() { Name = "Dog Agility Ramp",    Width = 3.4f,  Length = 1.8f,  Height = 1.3f, Mass = 55f,   SpeedCost = 0.7f, Solid = false, Large = false, Palette = new[] { new Color(0.82f, 0.16f, 0.16f), new Color(0.14f, 0.56f, 0.52f) } },
            new() { Name = "RV Camper",           Width = 2.4f,  Length = 6.8f,  Height = 2.95f,Mass = 2600f, SpeedCost = 6.8f, Solid = true,  Large = true,  Palette = RvStripes },
            new() { Name = "Picnic Table",        Width = 1.85f, Length = 1.92f, Height = 0.8f, Mass = 68f,   SpeedCost = 0.8f, Solid = false, Large = false, Palette = WoodCols },
            new() { Name = "Utility Pole",        Width = 2.4f,  Length = 0.8f,  Height = 9.6f, Mass = 420f,  SpeedCost = 3.5f, Solid = true,  Large = true,  Anchored = true, Palette = new[] { new Color(0.42f, 0.32f, 0.22f) } },
            new() { Name = "Little Free Library", Width = 0.55f, Length = 0.55f, Height = 1.6f, Mass = 22f,   SpeedCost = 0.25f,Solid = false, Large = false, Palette = LibraryCols },
            new() { Name = "Mailbox",             Width = 0.30f, Length = 0.56f, Height = 1.25f,Mass = 14f,   SpeedCost = 0.15f,Solid = false, Large = false, Palette = new[] { new Color(0.14f, 0.15f, 0.17f), new Color(0.68f, 0.70f, 0.72f), new Color(0.18f, 0.32f, 0.22f) } },
            new() { Name = "Vertical Blade Sign", Width = 0.45f, Length = 1.0f,  Height = 5.2f, Mass = 160f,  SpeedCost = 1.8f, Solid = false, Large = true,  Palette = new[] { new Color(0.14f, 0.36f, 0.56f), new Color(0.58f, 0.16f, 0.18f), new Color(0.16f, 0.46f, 0.42f) } },
        };

        const float CellSize = 64f;
        const float SmallDrawDist = 280f;
        const float LargeDrawDist = 520f;
        const int ColliderPoolSize = 48;
        const float ColliderReach = 42f;
        const int MaxActiveBroken = 36;

        struct Item
        {
            public Vector3 Pos;
            public float YawRad;
            public byte ModelId;
            public bool Broken;
            public bool Flat;          // stepped on: still drawn, but nothing moves it or bumps into it
            public Matrix4x4 Matrix;
            public Vector4 Color;
            public float HitRadius;
        }

        class Cell
        {
            public Bounds Bounds;
            public readonly List<int> Items = new List<int>();
        }

        struct SteamDef { public Vector3 Pos; public float Scale, Drift; }

        Item[] items = Array.Empty<Item>();
        SteamDef[] steams = Array.Empty<SteamDef>();
        readonly Dictionary<long, Cell> cells = new Dictionary<long, Cell>();
        readonly List<Cell> allCells = new List<Cell>();
        readonly Queue<(GameObject go, float expire)> brokenQueue = new Queue<(GameObject, float)>();
        readonly List<GameObject> steamObjects = new List<GameObject>();

        Mesh[] paintMeshes, glassMeshes, metalMeshes, trimMeshes;
        Material paintMat, glassMat, metalMat, trimMat, steamMat;
        readonly Matrix4x4[] matBuf = new Matrix4x4[1023];
        readonly Vector4[] colBuf = new Vector4[1023];
        MaterialPropertyBlock mpb;

        const int Passes = 3, ShadowOnly = 2;
        static readonly ShadowCastingMode[] PassShadows = { ShadowCastingMode.On, ShadowCastingMode.Off, ShadowCastingMode.ShadowsOnly };
        List<int>[][] buckets;

        Transform poolRoot;
        GameObject[] colPool;
        BoxCollider[] boxPool;
        float nextPoolRefresh;
        readonly List<(int idx, float dSq)> poolCands = new List<(int, float)>(128);
        readonly HashSet<int> poolSeen = new HashSet<int>();

        Camera cachedCam;
        readonly Plane[] frustum = new Plane[6];
        bool dataLoaded;
        bool reducedArea;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (Instance) return;
            var go = new GameObject("Pack 3 Flavor Manager");
            Instance = go.AddComponent<Pack3FlavorManager>();
            DontDestroyOnLoad(go);
        }

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void Awake()
        {
            mpb = new MaterialPropertyBlock();
            InitMaterialsAndMeshes();
            InitColliderPool();
        }

        void Start()
        {
            LoadData();
            SpawnSteamPlumes();
            RefreshColliderPool();
            UpdateDuskGlow();
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            while (brokenQueue.Count > 0) { var b = brokenQueue.Dequeue(); if (b.go) Destroy(b.go); }
            ClearSteam();
            cachedCam = null;
            if (reducedArea != (PlayableArea.Active != null) || !dataLoaded) LoadData();
            else for (int i = 0; i < items.Length; i++) { items[i].Broken = false; if (items[i].Flat) { items[i].Flat = false; items[i].Matrix = Matrix4x4.TRS(items[i].Pos, Quaternion.Euler(0f, items[i].YawRad * Mathf.Rad2Deg, 0f), Vector3.one); } }
            SpawnSteamPlumes();
            RefreshColliderPool();
            UpdateDuskGlow();
        }

        void InitMaterialsAndMeshes()
        {
            var resMat = Resources.Load<Material>("CityLife/CityLifeInstanced");
            Shader sh = (resMat && resMat.shader) ? resMat.shader : (Shader.Find("CRBoom/CityLifeInstanced") ?? Shader.Find("Standard"));

            paintMat = new Material(sh) { enableInstancing = true };
            paintMat.SetFloat("_Glossiness", 0.52f);
            paintMat.SetFloat("_Metallic", 0.20f);

            glassMat = new Material(sh) { enableInstancing = true };
            glassMat.SetFloat("_Glossiness", 0.94f);
            glassMat.SetFloat("_Metallic", 0.25f);

            metalMat = new Material(sh) { enableInstancing = true };
            metalMat.SetFloat("_Glossiness", 0.85f);
            metalMat.SetFloat("_Metallic", 0.88f);

            trimMat = new Material(sh) { enableInstancing = true };
            trimMat.SetFloat("_Glossiness", 0.28f);
            trimMat.SetFloat("_Metallic", 0.08f);

            steamMat = RiverPhysics.CreateSoftParticleMat();

            paintMeshes = new Mesh[Specs.Length];
            glassMeshes = new Mesh[Specs.Length];
            metalMeshes = new Mesh[Specs.Length];
            trimMeshes  = new Mesh[Specs.Length];

            var fbx = Resources.LoadAll<Mesh>("CityLife/pack3_flavor");
            int found = 0;
            if (fbx != null)
            {
                var map = new Dictionary<string, Mesh>(fbx.Length);
                foreach (var m in fbx) if (m && !map.ContainsKey(m.name)) map[m.name] = m;
                for (int i = 0; i < Specs.Length; i++)
                {
                    string p = $"P3_{i:D2}_";
                    if (map.TryGetValue(p + "Paint", out var pm)) { paintMeshes[i] = pm; found++; }
                    if (map.TryGetValue(p + "Glass", out var gm)) { glassMeshes[i] = gm; found++; }
                    if (map.TryGetValue(p + "Metal", out var mm)) { metalMeshes[i] = mm; found++; }
                    if (map.TryGetValue(p + "Trim",  out var tm)) { trimMeshes[i]  = tm; found++; }
                }
            }
            Debug.Log($"[Pack3] Loaded {found} meshes from pack3_flavor.fbx.");

            buckets = new List<int>[Passes][];
            for (int p = 0; p < Passes; p++)
            {
                buckets[p] = new List<int>[Specs.Length];
                for (int m = 0; m < Specs.Length; m++) buckets[p][m] = new List<int>(64);
            }
        }

        void InitColliderPool()
        {
            poolRoot = new GameObject("Pack3ColliderPool").transform;
            poolRoot.SetParent(transform, false);
            colPool = new GameObject[ColliderPoolSize];
            boxPool = new BoxCollider[ColliderPoolSize];
            for (int i = 0; i < ColliderPoolSize; i++)
            {
                var go = new GameObject("Pack3Col");
                go.layer = 0;
                go.transform.SetParent(poolRoot, false);
                boxPool[i] = go.AddComponent<BoxCollider>();
                go.SetActive(false);
                colPool[i] = go;
            }
        }

        static long CellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        Cell GetOrCreateCell(Vector3 pos)
        {
            int cx = Mathf.FloorToInt(pos.x / CellSize);
            int cz = Mathf.FloorToInt(pos.z / CellSize);
            long k = CellKey(cx, cz);
            if (!cells.TryGetValue(k, out var c))
            {
                c = new Cell { Bounds = new Bounds(new Vector3((cx + 0.5f) * CellSize, pos.y + 4f, (cz + 0.5f) * CellSize), new Vector3(CellSize + 18f, 36f, CellSize + 18f)) };
                cells[k] = c;
                allCells.Add(c);
            }
            return c;
        }

        void LoadData()
        {
            reducedArea = PlayableArea.Active != null;
            cells.Clear(); allCells.Clear();
            items = Array.Empty<Item>();
            steams = Array.Empty<SteamDef>();

            var asset = Resources.Load<TextAsset>("CityLife/pack3_props");
            if (!asset) { dataLoaded = false; Debug.LogWarning("[Pack3] pack3_props.bytes not found."); return; }

            var rallyCars = FindObjectsByType<RallyCar>(FindObjectsInactive.Include);
            var rallyPos = new Vector3[rallyCars.Length];
            for (int i = 0; i < rallyCars.Length; i++) rallyPos[i] = rallyCars[i] ? rallyCars[i].transform.position : new Vector3(1e9f, 0f, 1e9f);

            using var ms = new MemoryStream(asset.bytes);
            using var br = new BinaryReader(ms);
            var magic = br.ReadBytes(4);
            if (magic.Length != 4 || magic[0] != 'C' || magic[1] != 'R' || magic[2] != 'P' || magic[3] != '3') { dataLoaded = false; return; }

            int pCount = (int)br.ReadUInt32();
            int sCount = (int)br.ReadUInt32();

            items = new Item[pCount];
            int kept = 0;
            for (int i = 0; i < pCount; i++)
            {
                float x = br.ReadSingle(), y = br.ReadSingle(), z = br.ReadSingle(), yaw = br.ReadSingle();
                byte mid = br.ReadByte(), cidx = br.ReadByte();
                br.ReadByte(); br.ReadByte();
                if (mid >= Specs.Length || !PlayableArea.Contains(x, z)) continue;
                if (mid == 17 && (x - 169.15f) * (x - 169.15f) + (z - 59.21f) * (z - 59.21f) < 4f) continue; // median island picnic table
                if (mid == 9 && (x - 2146.17f) * (x - 2146.17f) + (z + 2396.02f) * (z + 2396.02f) < 16f) continue; // stray riverbank trailer on Sac & Fox trail
                float fx = x - FiveSeasonsTree.Position.x, fz = z - FiveSeasonsTree.Position.z;
                if (fx * fx + fz * fz < 144f) continue;

                bool tooClose = false;
                for (int r = 0; r < rallyPos.Length; r++)
                {
                    float rx = x - rallyPos[r].x, rz = z - rallyPos[r].z;
                    if (rx * rx + rz * rz < 90.25f) { tooClose = true; break; }
                }
                if (tooClose) continue;

                var pos = new Vector3(x, y, z);
                ref readonly var sp = ref Specs[mid];
                Color col = sp.Palette[cidx % sp.Palette.Length];
                items[kept] = new Item
                {
                    Pos = pos, YawRad = yaw, ModelId = mid, Broken = false,
                    Matrix = Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f), Vector3.one),
                    Color = new Vector4(col.r, col.g, col.b, 1f),
                    HitRadius = Mathf.Sqrt(sp.Width * sp.Width + sp.Length * sp.Length) * 0.40f
                };
                GetOrCreateCell(pos).Items.Add(kept);
                kept++;
            }
            Array.Resize(ref items, kept);

            var sList = new List<SteamDef>(sCount);
            for (int i = 0; i < sCount; i++)
            {
                float x = br.ReadSingle(), y = br.ReadSingle(), z = br.ReadSingle();
                float sc = br.ReadSingle(), dr = br.ReadSingle();
                if (!PlayableArea.Contains(x, z)) continue;
                sList.Add(new SteamDef { Pos = new Vector3(x, y, z), Scale = sc, Drift = dr });
            }
            steams = sList.ToArray();
            dataLoaded = items.Length > 0 || steams.Length > 0;
            Debug.Log($"[Pack3] Loaded {items.Length} flavor props & {steams.Length} smokestack steam plumes across {allCells.Count} cells.");
        }

        void ClearSteam()
        {
            foreach (var g in steamObjects) if (g) Destroy(g);
            steamObjects.Clear();
        }

        void SpawnSteamPlumes()
        {
            ClearSteam();
            for (int i = 0; i < steams.Length; i++)
            {
                var st = steams[i];
                var go = new GameObject($"SteamPlume_{i}");
                go.transform.SetParent(transform, false);
                go.transform.position = st.Pos;

                var ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = true;
                main.prewarm = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(14f, 22f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f * st.Scale, 3.8f * st.Scale);
                main.startSize = new ParticleSystem.MinMaxCurve(5.5f * st.Scale, 11.5f * st.Scale);
                main.startColor = new Color(0.95f, 0.96f, 0.98f, 0.34f);
                main.gravityModifier = -0.02f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 90;

                var em = ps.emission; em.rateOverTime = 4.2f;
                var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 14f; sh.radius = 2.6f * st.Scale; sh.rotation = new Vector3(-90f, 0f, 0f);
                var vel = ps.velocityOverLifetime; vel.enabled = true; vel.x = 2.4f * st.Drift; vel.y = 1.6f * st.Scale; vel.z = 1.1f * st.Drift;
                var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 3.2f));
                var col = ps.colorOverLifetime; col.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.92f, 0.94f, 0.96f), 1f) },
                          new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.45f, 0.14f), new GradientAlphaKey(0.28f, 0.6f), new GradientAlphaKey(0f, 1f) });
                col.color = g;

                var r = go.GetComponent<ParticleSystemRenderer>();
                r.sharedMaterial = steamMat;
                r.maxParticleSize = 0.65f;
                steamObjects.Add(go);
            }
        }

        void UpdateDuskGlow()
        {
            if (!glassMat) return;
            float nf = AtmosphereController.NightFactor;
            float lum = Mathf.Lerp(0.18f, 1.35f, nf);
            glassMat.SetColor("_EmissionColor", new Color(0.98f, 0.78f, 0.36f) * (lum * 0.25f));
        }

        void Update()
        {
            if (!dataLoaded) return;
            while (brokenQueue.Count > 0 && Time.time >= brokenQueue.Peek().expire)
            {
                var old = brokenQueue.Dequeue();
                if (old.go) Destroy(old.go);
            }
            if (Time.unscaledTime >= nextPoolRefresh) RefreshColliderPool();
            UpdateDuskGlow();

            if (!cachedCam || !cachedCam.isActiveAndEnabled) cachedCam = Camera.main;
            if (!cachedCam || !SystemInfo.supportsInstancing) return;

            Vector3 camPos = cachedCam.transform.position;
            GeometryUtility.CalculateFrustumPlanes(cachedCam, frustum);
            for (int p = 0; p < Passes; p++)
                for (int m = 0; m < Specs.Length; m++) buckets[p][m].Clear();

            float smallSq = SmallDrawDist * SmallDrawDist;
            float largeSq = LargeDrawDist * LargeDrawDist;
            var sun = RenderSettings.sun;
            float shadowReach = sun && sun.shadows != LightShadows.None && QualitySettings.shadows != ShadowQuality.Disable ? QualitySettings.shadowDistance : 0f;
            Vector3 light = sun ? sun.transform.forward : Vector3.down;

            for (int c = 0; c < allCells.Count; c++)
            {
                var cell = allCells[c];
                Vector3 d = cell.Bounds.center - camPos;
                float dSq = d.x * d.x + d.z * d.z;
                if (dSq > largeSq) continue;
                bool drawSmall = dSq <= smallSq;
                bool shadowed = cell.Bounds.SqrDistance(camPos) < shadowReach * shadowReach;
                int pass = shadowed ? 0 : 1;
                if (!GeometryUtility.TestPlanesAABB(frustum, cell.Bounds))
                {
                    if (!shadowed) continue;
                    var sb = cell.Bounds;
                    Vector3 along = light * Mathf.Min(shadowReach, sb.size.y / Mathf.Max(0.05f, -light.y));
                    sb.Encapsulate(sb.min + along); sb.Encapsulate(sb.max + along);
                    if (!GeometryUtility.TestPlanesAABB(frustum, sb)) continue;
                    pass = ShadowOnly;
                }
                var list = cell.Items;
                for (int i = 0; i < list.Count; i++)
                {
                    int idx = list[i];
                    ref var it = ref items[idx];
                    if (it.Broken) continue;
                    if (!drawSmall && !Specs[it.ModelId].Large) continue;
                    buckets[pass][it.ModelId].Add(idx);
                }
            }

            for (int p = 0; p < Passes; p++) DrawPass(buckets[p], PassShadows[p]);
        }

        void DrawPass(List<int>[] b, ShadowCastingMode shadows)
        {
            for (int m = 0; m < Specs.Length; m++)
            {
                var list = b[m]; int n = list.Count;
                if (n == 0) continue;
                Mesh pm = paintMeshes[m], gm = glassMeshes[m], mm = metalMeshes[m], tm = trimMeshes[m];
                for (int start = 0; start < n; start += 1023)
                {
                    int batch = Mathf.Min(1023, n - start);
                    for (int j = 0; j < batch; j++)
                    {
                        ref var it = ref items[list[start + j]];
                        matBuf[j] = it.Matrix;
                        colBuf[j] = it.Color;
                    }
                    if (pm) { mpb.Clear(); mpb.SetVectorArray("_Color", colBuf); Graphics.DrawMeshInstanced(pm, 0, paintMat, matBuf, batch, mpb, shadows); }
                    if (tm) Graphics.DrawMeshInstanced(tm, 0, trimMat, matBuf, batch, null, shadows);
                    if (mm) Graphics.DrawMeshInstanced(mm, 0, metalMat, matBuf, batch, null, shadows);
                    if (gm) Graphics.DrawMeshInstanced(gm, 0, glassMat, matBuf, batch, null, shadows);
                }
            }
        }

        void RefreshColliderPool()
        {
            nextPoolRefresh = Time.unscaledTime + 0.2f;
            if (!dataLoaded || colPool == null) return;
            poolCands.Clear(); poolSeen.Clear();

            void Gather(Vector3 center)
            {
                float rSq = ColliderReach * ColliderReach;
                int cx0 = Mathf.FloorToInt((center.x - ColliderReach) / CellSize), cx1 = Mathf.FloorToInt((center.x + ColliderReach) / CellSize);
                int cz0 = Mathf.FloorToInt((center.z - ColliderReach) / CellSize), cz1 = Mathf.FloorToInt((center.z + ColliderReach) / CellSize);
                for (int cx = cx0; cx <= cx1; cx++)
                for (int cz = cz0; cz <= cz1; cz++)
                {
                    if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                    foreach (int idx in cell.Items)
                    {
                        if (items[idx].Broken || items[idx].Flat || !Specs[items[idx].ModelId].Solid || !poolSeen.Add(idx)) continue;
                        Vector3 d = items[idx].Pos - center;
                        float dSq = d.x * d.x + d.z * d.z;
                        if (dSq <= rSq) poolCands.Add((idx, dSq));
                    }
                }
            }
            if (Player.Instance) Gather(Player.Instance.Position);
            for (int c = 0; c < RallyCar.All.Count; c++) if (RallyCar.All[c]) Gather(RallyCar.All[c].transform.position);
            if (poolCands.Count > 1) poolCands.Sort((a, b) => a.dSq.CompareTo(b.dSq));

            int used = Mathf.Min(ColliderPoolSize, poolCands.Count);
            for (int i = 0; i < used; i++)
            {
                ref var it = ref items[poolCands[i].idx];
                ref readonly var sp = ref Specs[it.ModelId];
                colPool[i].transform.SetPositionAndRotation(it.Pos, Quaternion.Euler(0f, it.YawRad * Mathf.Rad2Deg, 0f));
                boxPool[i].center = new Vector3(0f, sp.Height * 0.5f, 0f);
                boxPool[i].size = new Vector3(sp.Width, sp.Height, sp.Length);
                if (!colPool[i].activeSelf) colPool[i].SetActive(true);
            }
            for (int i = used; i < ColliderPoolSize; i++) if (colPool[i].activeSelf) colPool[i].SetActive(false);
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.Pack3FlavorManager);
#endif
            if (SessionManager.IsReplica || !dataLoaded) return;
            for (int c = 0; c < RallyCar.All.Count; c++)
            {
                var rcar = RallyCar.All[c];
                if (!rcar || !rcar.gameObject.activeInHierarchy) continue;
                var rb = rcar.GetComponent<Rigidbody>(); if (!rb) continue;
                Vector3 vel = rb.linearVelocity;
                float speed = new Vector3(vel.x, 0f, vel.z).magnitude;
                if (speed < 3.0f) continue;

                Vector3 pos = rb.position + vel * Time.fixedDeltaTime;
                int cx0 = Mathf.FloorToInt((pos.x - 6f) / CellSize), cx1 = Mathf.FloorToInt((pos.x + 6f) / CellSize);
                int cz0 = Mathf.FloorToInt((pos.z - 6f) / CellSize), cz1 = Mathf.FloorToInt((pos.z + 6f) / CellSize);
                for (int cx = cx0; cx <= cx1; cx++)
                for (int cz = cz0; cz <= cz1; cz++)
                {
                    if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                    foreach (int idx in cell.Items)
                    {
                        ref var it = ref items[idx];
                        if (it.Broken || it.Flat) continue;
                        ref readonly var sp = ref Specs[it.ModelId];
                        if (sp.Anchored) continue;
                        if (Mathf.Abs(pos.y - it.Pos.y) > 2.6f) continue;
                        float dx = pos.x - it.Pos.x, dz = pos.z - it.Pos.z;
                        float hitR = 1.4f + it.HitRadius;
                        if (dx * dx + dz * dz > hitR * hitR) continue;
                        Launch(idx, vel * 0.95f + Vector3.up * Mathf.Clamp(speed * 0.22f, 1.8f, 6.0f));
                        Vector3 dir = new Vector3(vel.x, 0f, vel.z).normalized;
                        rb.linearVelocity -= dir * Mathf.Min(sp.SpeedCost, speed * 0.45f);
                        if (CameraShake.Instance) CameraShake.Instance.Shake(Mathf.Clamp(sp.SpeedCost * 0.06f, 0.06f, 0.28f), it.Pos);
                        if (GameAudio.Instance) GameAudio.Instance.Rubble(it.Pos, 350f * sp.SpeedCost * speed);
                    }
                }
            }
        }

        /// <summary>Takes what stands in this way off the street, without a trace.</summary>
        public void Clear(IReadOnlyList<Vector3> way, float within)
        {
            for (int i = 0; i < items.Length; i++)
                if (CedarRally.Places.Along(way, items[i].Pos) < within + Specs[items[i].ModelId].Length * .5f) items[i].Broken = true;
            RefreshColliderPool();
        }

        public void Blast(Vector3 center, float radius, float pushSpeed)
        {
            if (SessionManager.IsReplica || !dataLoaded) return;
            float reach = radius * 1.4f; float reachSq = reach * reach;
            int cx0 = Mathf.FloorToInt((center.x - reach) / CellSize), cx1 = Mathf.FloorToInt((center.x + reach) / CellSize);
            int cz0 = Mathf.FloorToInt((center.z - reach) / CellSize), cz1 = Mathf.FloorToInt((center.z + reach) / CellSize);
            bool any = false;
            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                foreach (int idx in cell.Items)
                {
                    ref var it = ref items[idx];
                    if (it.Broken || it.Flat) continue;
                    Vector3 d = it.Pos - center;
                    if (d.sqrMagnitude > reachSq) continue;
                    float dist = Mathf.Sqrt(d.sqrMagnitude);
                    float f = 1f - dist / reach;
                    if (Specs[it.ModelId].Anchored && f < 0.35f) continue;
                    Vector3 dir = dist > 0.1f ? d / dist : Vector3.forward;
                    Launch(idx, (dir + Vector3.up * 0.58f) * (pushSpeed * 0.85f * f), true);
                    any = true;
                }
            }
            if (any) RefreshColliderPool();
        }

        static bool Rolls(int model) => Specs[model].Name is "Tanker Trailer" or "Roll-Off Dumpster" or "Skid-Steer Loader" or "RV Camper";

        /// <summary>Trailers, campers and loaders under a giant's foot. Returns how many.</summary>
        public int Flatten(Vector3 at, float reach)
        {
            if (SessionManager.IsReplica || !dataLoaded) return 0;
            int done = 0;
            for (int idx = 0; idx < items.Length; idx++)
            {
                ref var it = ref items[idx];
                if (it.Broken || it.Flat || !Rolls(it.ModelId) || !ParkedCarManager.Under(it.Pos, at, reach + Specs[it.ModelId].Length * .25f)) continue;
                it.Flat = true;
                it.Matrix = Matrix4x4.TRS(it.Pos + Vector3.up * .03f, Quaternion.Euler(0f, it.YawRad * Mathf.Rad2Deg, 0f), ParkedCarManager.Pressed(idx));
                done++;
            }
            if (done > 0) RefreshColliderPool();
            return done;
        }

        void Launch(int idx, Vector3 vel, bool deferRefresh = false)
        {
            ref var it = ref items[idx];
            it.Broken = true;
            if (!deferRefresh) RefreshColliderPool();
            int m = it.ModelId; ref readonly var sp = ref Specs[m];
            Color tone = it.Color;                                                // a ref local cannot go into Part below

            var go = new GameObject("BrokenPack3");
            go.transform.SetPositionAndRotation(it.Pos, Quaternion.Euler(0f, it.YawRad * Mathf.Rad2Deg, 0f));

            void Part(string n, Mesh mesh, Material mat, bool tint)
            {
                if (!mesh) return;
                var pg = new GameObject(n); pg.transform.SetParent(go.transform, false);
                pg.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = pg.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                if (tint) { var b = new MaterialPropertyBlock(); b.SetColor("_Color", tone); mr.SetPropertyBlock(b); }
            }
            Part("Paint", paintMeshes[m], paintMat, true);
            Part("Trim",  trimMeshes[m],  trimMat,  false);
            Part("Metal", metalMeshes[m], metalMat, false);
            Part("Glass", glassMeshes[m], glassMat, false);

            var bc = go.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, sp.Height * 0.5f, 0f);
            bc.size = new Vector3(sp.Width, sp.Height, sp.Length);
            Explosive.Ride(bc);

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = sp.Mass;
            rb.linearDamping = 0.2f; rb.angularDamping = 0.4f;
            rb.linearVelocity = vel;
            Vector3 ax = vel.sqrMagnitude > 1e-4f ? vel.normalized : Vector3.forward;
            rb.angularVelocity = Vector3.Cross(Vector3.up, ax) * 4.2f + UnityEngine.Random.insideUnitSphere * 2.5f;

            while (brokenQueue.Count >= MaxActiveBroken) { var o = brokenQueue.Dequeue(); if (o.go) Destroy(o.go); }
            brokenQueue.Enqueue((go, Time.time + 28f));
        }
    }
}
