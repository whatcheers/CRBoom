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
    /// Pack 2: 15 real-world-inspired Midwest parked vehicles scattered deterministically
    /// across Cedar Rapids surface parking lots and curbside parallel-parking lanes.
    ///   - GPU-instanced rendering (body paint tinted per instance + shared trim mesh)
    ///   - Pooled static BoxColliders around the player & rally cars for solid collisions
    ///   - Blastable & rammable into dynamic flying Rigidbodies
    ///   - Pressing [E] beside a parked car plays a door-handle clunk and shows LOCKED
    /// </summary>
    public partial class ParkedCarManager : MonoBehaviour
    {
        public static ParkedCarManager Instance { get; private set; }

        public string LockedNoticeText { get; private set; }
        /// <summary>Parked cars thrown about in this city.</summary>
        public int Wrecked { get; private set; }
        public float LockedNoticeRemaining => Mathf.Max(0f, lockedUntil - Time.unscaledTime);

        const float CellSize = 64f;
        const float DrawDist = 420f;
        const int ColliderPoolSize = 160;         // full lots: about 100 cars stand within reach
        const float DetailDist = 60f;              // beyond this a car is drawn with its simple mesh
        const float ColliderReach = 38f;
        const float ColliderRefreshInterval = 0.15f;
        const int MaxActiveDynamic = 28;
        const float DynamicLifetime = 35f;
        const float RallyClearance = 9.5f;
        const float DoorReach = 2.2f;

        struct ParkedCarItem
        {
            public Vector3 Pos;
            public float YawRad;
            public byte ModelId;
            public byte ColorIdx;
            public byte Zone;
            public bool Displaced;
            public Matrix4x4 Matrix;
            public Vector4 PaintColor;
            public float HitRadius;
        }

        class SpatialCell
        {
            public Bounds Bounds;
            public readonly List<int> Cars = new List<int>();
        }

        class DynamicCar
        {
            public GameObject Go;
            public int ModelId;
            public float ExpireAt;
        }

        ParkedCarItem[] cars = Array.Empty<ParkedCarItem>();
        readonly Dictionary<long, SpatialCell> cells = new Dictionary<long, SpatialCell>();
        readonly List<SpatialCell> allCells = new List<SpatialCell>();
        readonly Queue<DynamicCar> dynamicQueue = new Queue<DynamicCar>();

        Mesh[] carBodyMeshes;
        Mesh[] carGlassMeshes;
        Mesh[] carMetalMeshes;
        Mesh[] carTrimMeshes;
        Mesh[] farBodyMeshes, farTrimMeshes;
        Material carPaintMat;
        Material carGlassMat;
        Material carMetalMat;
        Material carTrimMat;

        // GPU instancing scratch buffers
        readonly Matrix4x4[] matBuf = new Matrix4x4[1023];
        readonly Vector4[] colBuf = new Vector4[1023];
        MaterialPropertyBlock mpb;

        const int Passes = 6, ShadowOnly = 2, Far = 3;      // the same three again for far cars
        static readonly ShadowCastingMode[] PassShadows = { ShadowCastingMode.On, ShadowCastingMode.Off, ShadowCastingMode.ShadowsOnly };
        List<int>[][] carBuckets;

        // Pooled static BoxColliders snapped to closest intact parked cars
        Transform poolRoot;
        GameObject[] colPool;
        BoxCollider[] boxPool;
        float nextPoolRefresh;
        readonly List<(int idx, float dSq)> poolCandidates = new List<(int, float)>(128);
        readonly HashSet<int> poolSeen = new HashSet<int>();

        // Locked door audio & HUD state
        AudioSource doorAudio;
        AudioClip lockedClip;
        float lockedUntil;

        Camera cachedCam;
        readonly Plane[] frustumPlanes = new Plane[6];
        bool dataLoaded;
        bool reducedArea;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (Instance) return;
            var go = new GameObject("Parked Car Manager");
            Instance = go.AddComponent<ParkedCarManager>();
            DontDestroyOnLoad(go);
        }

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void Awake()
        {
            mpb = new MaterialPropertyBlock();
            InitAudio();
            InitMaterialsAndMeshes();
            InitColliderPool();
        }

        void Start()
        {
            LoadParkedCars();
            RefreshColliderPool(true);
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ClearDynamic();
            lockedUntil = 0f;
            cachedCam = null;
            if (reducedArea != (PlayableArea.Active != null) || !dataLoaded) LoadParkedCars();
            else
            {
                for (int i = 0; i < cars.Length; i++) cars[i].Displaced = false;
            }
            RefreshColliderPool(true);
        }

        void InitAudio()
        {
            doorAudio = gameObject.AddComponent<AudioSource>();
            doorAudio.playOnAwake = false;
            doorAudio.spatialBlend = 0f;
            doorAudio.volume = 0.55f;
            lockedClip = BuildLockedDoorClip();
        }

        // Synthesize two crisp metallic door-handle clunks (90 ms apart, 0.22 s mono)
        static AudioClip BuildLockedDoorClip()
        {
            const int sr = 44100;
            int len = Mathf.RoundToInt(sr * 0.22f);
            float[] data = new float[len];
            void Click(float startSec, float baseHz, float amp)
            {
                int s0 = Mathf.RoundToInt(startSec * sr);
                int dur = Mathf.RoundToInt(0.055f * sr);
                for (int i = 0; i < dur && s0 + i < len; i++)
                {
                    float t = i / (float)sr;
                    float env = Mathf.Exp(-t * 95f);
                    float s = Mathf.Sin(2f * Mathf.PI * baseHz * t) * 0.6f
                            + Mathf.Sin(2f * Mathf.PI * (baseHz * 2.3f) * t) * 0.28f
                            + Mathf.Sin(2f * Mathf.PI * (baseHz * 4.1f) * t) * 0.12f;
                    data[s0 + i] += s * env * amp;
                }
            }
            Click(0.00f, 210f, 0.85f);
            Click(0.09f, 165f, 0.70f);

            var clip = AudioClip.Create("LockedDoorClunk", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        void InitMaterialsAndMeshes()
        {
            var resMat = Resources.Load<Material>("CityLife/CityLifeInstanced");
            Shader instShader = (resMat && resMat.shader) ? resMat.shader : (Shader.Find("CRBoom/CityLifeInstanced") ?? Shader.Find("Standard"));

            // 4-material PBR instancing: glossy metallic clearcoat paint, reflective dark glass,
            // bright chrome/alloy metal, and satin/matte rubber tires, bumpers & livery
            carPaintMat = new Material(instShader) { enableInstancing = true };
            carPaintMat.SetFloat("_Glossiness", 0.86f);
            carPaintMat.SetFloat("_Metallic", 0.45f);

            carGlassMat = new Material(instShader) { enableInstancing = true };
            carGlassMat.SetFloat("_Glossiness", 0.96f);
            carGlassMat.SetFloat("_Metallic", 0.25f);

            carMetalMat = new Material(instShader) { enableInstancing = true };
            carMetalMat.SetFloat("_Glossiness", 0.86f);
            carMetalMat.SetFloat("_Metallic", 0.88f);

            carTrimMat = new Material(instShader) { enableInstancing = true };
            carTrimMat.SetFloat("_Glossiness", 0.28f);
            carTrimMat.SetFloat("_Metallic", 0.10f);

            carBodyMeshes  = new Mesh[Specs.Length];
            carGlassMeshes = new Mesh[Specs.Length];
            carMetalMeshes = new Mesh[Specs.Length];
            carTrimMeshes  = new Mesh[Specs.Length];

            // the simple meshes serve the far cars, and every car if the detailed ones are missing
            BuildAllCarMeshes();
            farBodyMeshes = (Mesh[])carBodyMeshes.Clone();
            farTrimMeshes = (Mesh[])carTrimMeshes.Clone();
            Array.Clear(carBodyMeshes, 0, carBodyMeshes.Length);
            Array.Clear(carTrimMeshes, 0, carTrimMeshes.Length);

            var fbxMeshes = Resources.LoadAll<Mesh>("CityLife/parked_cars_pack2");
            int loadedCount = 0;
            if (fbxMeshes != null && fbxMeshes.Length > 0)
            {
                var lookup = new Dictionary<string, Mesh>(fbxMeshes.Length);
                foreach (var fm in fbxMeshes)
                {
                    if (fm && !lookup.ContainsKey(fm.name)) lookup[fm.name] = fm;
                }
                for (int m = 0; m < Specs.Length; m++)
                {
                    string p = $"Car_{m:D2}_";
                    if (lookup.TryGetValue(p + "Body", out var b))  { carBodyMeshes[m] = b; loadedCount++; }
                    if (lookup.TryGetValue(p + "Glass", out var g)) { carGlassMeshes[m] = g; loadedCount++; }
                    if (lookup.TryGetValue(p + "Metal", out var mt)){ carMetalMeshes[m] = mt; loadedCount++; }
                    if (lookup.TryGetValue(p + "Trim", out var t))  { carTrimMeshes[m] = t; loadedCount++; }
                }
            }

            bool complete = true;
            for (int m = 0; m < Specs.Length; m++)
                if (!carBodyMeshes[m] || !carTrimMeshes[m]) { complete = false; break; }

            if (complete)
            {
                Debug.Log($"[ParkedCars] Loaded {loadedCount} Blender 4-material meshes from parked_cars_pack2.fbx (Car_00_Body bounds={carBodyMeshes[0].bounds.size}).");
            }
            else
            {
                Debug.LogWarning($"[ParkedCars] FBX parked_cars_pack2 incomplete ({loadedCount} meshes); falling back to procedural meshes.");
                Array.Clear(carGlassMeshes, 0, carGlassMeshes.Length);
                Array.Clear(carMetalMeshes, 0, carMetalMeshes.Length);
                carBodyMeshes = (Mesh[])farBodyMeshes.Clone();
                carTrimMeshes = (Mesh[])farTrimMeshes.Clone();
            }

            carBuckets = new List<int>[Passes][];
            for (int p = 0; p < Passes; p++)
            {
                carBuckets[p] = new List<int>[Specs.Length];
                for (int m = 0; m < Specs.Length; m++) carBuckets[p][m] = new List<int>(64);
            }
        }

        void InitColliderPool()
        {
            poolRoot = new GameObject("ParkedCarColliderPool").transform;
            poolRoot.SetParent(transform, false);
            colPool = new GameObject[ColliderPoolSize];
            boxPool = new BoxCollider[ColliderPoolSize];
            for (int i = 0; i < ColliderPoolSize; i++)
            {
                var go = new GameObject("ParkedCarCol");
                go.layer = 0;
                go.transform.SetParent(poolRoot, false);
                var bc = go.AddComponent<BoxCollider>();
                go.SetActive(false);
                colPool[i] = go;
                boxPool[i] = bc;
            }
        }

        void ClearDynamic()
        {
            while (dynamicQueue.Count > 0)
            {
                var d = dynamicQueue.Dequeue();
                if (d.Go) Destroy(d.Go);
            }
        }

        static long CellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        SpatialCell GetOrCreateCell(Vector3 pos)
        {
            int cx = Mathf.FloorToInt(pos.x / CellSize);
            int cz = Mathf.FloorToInt(pos.z / CellSize);
            long k = CellKey(cx, cz);
            if (!cells.TryGetValue(k, out var cell))
            {
                cell = new SpatialCell
                {
                    Bounds = new Bounds(
                        new Vector3((cx + 0.5f) * CellSize, pos.y + 2f, (cz + 0.5f) * CellSize),
                        new Vector3(CellSize + 12f, 24f, CellSize + 12f))
                };
                cells[k] = cell;
                allCells.Add(cell);
            }
            return cell;
        }

        void LoadParkedCars()
        {
            reducedArea = PlayableArea.Active != null;
            cells.Clear();
            allCells.Clear();
            cars = Array.Empty<ParkedCarItem>();

            var asset = Resources.Load<TextAsset>("CityLife/parked_cars");
            if (!asset)
            {
                dataLoaded = false;
                Debug.LogWarning("[ParkedCars] Resources/CityLife/parked_cars.bytes not found.");
                return;
            }

            var rallyCars = FindObjectsByType<RallyCar>(FindObjectsInactive.Include);
            var rallyPos = new Vector3[rallyCars.Length];
            for (int i = 0; i < rallyCars.Length; i++)
                rallyPos[i] = rallyCars[i] ? rallyCars[i].transform.position : new Vector3(1e9f, 0f, 1e9f);

            using var ms = new MemoryStream(asset.bytes);
            using var br = new BinaryReader(ms);
            var magic = br.ReadBytes(4);
            if (magic.Length != 4 || magic[0] != 'C' || magic[1] != 'R' || magic[2] != 'P' || magic[3] != 'C')
            {
                dataLoaded = false;
                return;
            }

            int count = (int)br.ReadUInt32();
            cars = new ParkedCarItem[count];
            int kept = 0;
            const float rallySq = RallyClearance * RallyClearance;

            for (int i = 0; i < count; i++)
            {
                float x = br.ReadSingle();
                float y = br.ReadSingle();
                float z = br.ReadSingle();
                float yaw = br.ReadSingle();
                byte mid = br.ReadByte();
                byte cidx = br.ReadByte();
                byte zone = br.ReadByte();
                br.ReadByte();

                if (mid >= Specs.Length) mid = 0;
                if (!PlayableArea.Contains(x, z)) continue;

                float fx = x - FiveSeasonsTree.Position.x;
                float fz = z - FiveSeasonsTree.Position.z;
                if (fx * fx + fz * fz < 144f) continue;

                bool tooCloseRally = false;
                for (int r = 0; r < rallyPos.Length; r++)
                {
                    float rx = x - rallyPos[r].x, rz = z - rallyPos[r].z;
                    if (rx * rx + rz * rz < rallySq) { tooCloseRally = true; break; }
                }
                if (tooCloseRally) continue;

                var pos = new Vector3(x, y, z);
                ref readonly var spec = ref Specs[mid];
                Color col = spec.Palette[cidx % spec.Palette.Length];

                cars[kept] = new ParkedCarItem
                {
                    Pos = pos,
                    YawRad = yaw,
                    ModelId = mid,
                    ColorIdx = cidx,
                    Zone = zone,
                    Displaced = false,
                    Matrix = Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f), Vector3.one),
                    PaintColor = new Vector4(col.r, col.g, col.b, 1f),
                    HitRadius = Mathf.Sqrt(spec.Width * spec.Width + spec.Length * spec.Length) * 0.42f
                };
                GetOrCreateCell(pos).Cars.Add(kept);
                kept++;
            }

            Array.Resize(ref cars, kept);
            dataLoaded = cars.Length > 0;
            Debug.Log($"[ParkedCars] Loaded {cars.Length} parked vehicles across {allCells.Count} spatial cells.");
        }

        // =========================================================================
        // 1. Update: Rendering, Dynamic Lifetime, Pool Refresh, Locked Door Input
        // =========================================================================
        void Update()
        {
            if (!dataLoaded) return;

            while (dynamicQueue.Count > 0 && Time.time >= dynamicQueue.Peek().ExpireAt)
            {
                var old = dynamicQueue.Dequeue();
                if (old.Go) Destroy(old.Go);
            }

            if (Time.unscaledTime >= nextPoolRefresh)
            {
                RefreshColliderPool(false);
            }

            HandleLockedDoorInput();

            if (!cachedCam || !cachedCam.isActiveAndEnabled) cachedCam = Camera.main;
            if (!cachedCam || !SystemInfo.supportsInstancing) return;

            Vector3 camPos = cachedCam.transform.position;
            GeometryUtility.CalculateFrustumPlanes(cachedCam, frustumPlanes);

            for (int p = 0; p < Passes; p++)
                for (int m = 0; m < Specs.Length; m++) carBuckets[p][m].Clear();

            float drawSq = DrawDist * DrawDist;
            var sun = RenderSettings.sun;
            float shadowReach = sun && sun.shadows != LightShadows.None && QualitySettings.shadows != ShadowQuality.Disable ? QualitySettings.shadowDistance : 0f;
            Vector3 light = sun ? sun.transform.forward : Vector3.down;

            for (int c = 0; c < allCells.Count; c++)
            {
                var cell = allCells[c];
                Vector3 diff = cell.Bounds.center - camPos;
                float dSq = diff.x * diff.x + diff.z * diff.z;
                if (dSq > drawSq) continue;

                bool shadowed = cell.Bounds.SqrDistance(camPos) < shadowReach * shadowReach;
                int pass = shadowed ? 0 : 1;
                if (!GeometryUtility.TestPlanesAABB(frustumPlanes, cell.Bounds))
                {
                    if (!shadowed || !GeometryUtility.TestPlanesAABB(frustumPlanes, WithShadow(cell.Bounds, light, shadowReach))) continue;
                    pass = ShadowOnly;
                }

                var list = cell.Cars;
                bool allFar = cell.Bounds.SqrDistance(camPos) > DetailDist * DetailDist;
                for (int i = 0; i < list.Count; i++)
                {
                    int idx = list[i];
                    if (cars[idx].Displaced) continue;
                    bool far = allFar || (cars[idx].Pos - camPos).sqrMagnitude > DetailDist * DetailDist;
                    carBuckets[far ? pass + Far : pass][cars[idx].ModelId].Add(idx);
                }
            }

            for (int p = 0; p < Passes; p++) DrawCars(carBuckets[p], PassShadows[p % Far], p >= Far);
        }

        static Bounds WithShadow(Bounds b, Vector3 light, float reach)
        {
            Vector3 along = light * Mathf.Min(reach, b.size.y / Mathf.Max(0.05f, -light.y));
            b.Encapsulate(b.min + along);
            b.Encapsulate(b.max + along);
            return b;
        }

        void DrawCars(List<int>[] buckets, ShadowCastingMode shadows, bool far)
        {
            for (int m = 0; m < Specs.Length; m++)
            {
                var list = buckets[m];
                int n = list.Count;
                if (n == 0) continue;
                Mesh body  = far ? farBodyMeshes[m] : carBodyMeshes[m];
                Mesh glass = far ? null : carGlassMeshes[m];
                Mesh metal = far ? null : carMetalMeshes[m];
                Mesh trim  = far ? farTrimMeshes[m] : carTrimMeshes[m];

                for (int start = 0; start < n; start += 1023)
                {
                    int batch = Mathf.Min(1023, n - start);
                    for (int j = 0; j < batch; j++)
                    {
                        ref var car = ref cars[list[start + j]];
                        matBuf[j] = car.Matrix;
                        colBuf[j] = car.PaintColor;
                    }
                    mpb.Clear();
                    mpb.SetVectorArray("_Color", colBuf);
                    Graphics.DrawMeshInstanced(body, 0, carPaintMat, matBuf, batch, mpb, shadows);
                    Graphics.DrawMeshInstanced(trim, 0, carTrimMat, matBuf, batch, null, shadows);
                    if (glass) Graphics.DrawMeshInstanced(glass, 0, carGlassMat, matBuf, batch, null, shadows);
                    if (metal) Graphics.DrawMeshInstanced(metal, 0, carMetalMat, matBuf, batch, null, shadows);
                }
            }
        }

        // =========================================================================
        // 2. Pooled Static BoxColliders around Player & Active Rally Cars
        // =========================================================================
        void RefreshColliderPool(bool force)
        {
            nextPoolRefresh = Time.unscaledTime + ColliderRefreshInterval;
            if (!dataLoaded || colPool == null) return;

            poolCandidates.Clear();
            poolSeen.Clear();

            void GatherAround(Vector3 center, float reach)
            {
                float rSq = reach * reach;
                int cx0 = Mathf.FloorToInt((center.x - reach) / CellSize);
                int cx1 = Mathf.FloorToInt((center.x + reach) / CellSize);
                int cz0 = Mathf.FloorToInt((center.z - reach) / CellSize);
                int cz1 = Mathf.FloorToInt((center.z + reach) / CellSize);

                for (int cx = cx0; cx <= cx1; cx++)
                for (int cz = cz0; cz <= cz1; cz++)
                {
                    if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                    var list = cell.Cars;
                    for (int i = 0; i < list.Count; i++)
                    {
                        int idx = list[i];
                        if (cars[idx].Displaced || !poolSeen.Add(idx)) continue;
                        Vector3 d = cars[idx].Pos - center;
                        float dSq = d.x * d.x + d.z * d.z;
                        if (dSq <= rSq) poolCandidates.Add((idx, dSq));
                    }
                }
            }

            if (Player.Instance) GatherAround(Player.Instance.Position, ColliderReach);
            for (int c = 0; c < RallyCar.All.Count; c++)
            {
                var rc = RallyCar.All[c];
                if (rc && rc.gameObject.activeInHierarchy && rc.occupied) GatherAround(rc.transform.position, ColliderReach);      // an empty car needs none
            }

            if (poolCandidates.Count > 1)
                poolCandidates.Sort((a, b) => a.dSq.CompareTo(b.dSq));

            int used = Mathf.Min(ColliderPoolSize, poolCandidates.Count);
            for (int i = 0; i < used; i++)
            {
                ref var car = ref cars[poolCandidates[i].idx];
                ref readonly var spec = ref Specs[car.ModelId];
                var go = colPool[i];
                go.transform.SetPositionAndRotation(car.Pos, Quaternion.Euler(0f, car.YawRad * Mathf.Rad2Deg, 0f));
                var bc = boxPool[i];
                bc.center = new Vector3(0f, spec.Height * 0.5f, 0f);
                bc.size = new Vector3(spec.Width, spec.Height, spec.Length);
                if (!go.activeSelf) go.SetActive(true);
            }
            for (int i = used; i < ColliderPoolSize; i++)
            {
                if (colPool[i].activeSelf) colPool[i].SetActive(false);
            }
        }

        // =========================================================================
        // 3. Ramming & Explosive Blast Physics
        // =========================================================================
        void FixedUpdate()
        {
            if (SessionManager.IsReplica || !dataLoaded) return;

            for (int c = 0; c < RallyCar.All.Count; c++)
            {
                var rcar = RallyCar.All[c];
                if (!rcar || !rcar.gameObject.activeInHierarchy) continue;
                var rb = rcar.GetComponent<Rigidbody>();
                if (!rb) continue;

                Vector3 vel = rb.linearVelocity;
                float speed = new Vector3(vel.x, 0f, vel.z).magnitude;
                if (speed < 4.2f) continue;

                Vector3 pos = rb.position + vel * Time.fixedDeltaTime;
                int cx0 = Mathf.FloorToInt((pos.x - 5f) / CellSize);
                int cx1 = Mathf.FloorToInt((pos.x + 5f) / CellSize);
                int cz0 = Mathf.FloorToInt((pos.z - 5f) / CellSize);
                int cz1 = Mathf.FloorToInt((pos.z + 5f) / CellSize);

                for (int cx = cx0; cx <= cx1; cx++)
                for (int cz = cz0; cz <= cz1; cz++)
                {
                    if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                    var list = cell.Cars;
                    for (int i = 0; i < list.Count; i++)
                    {
                        int idx = list[i];
                        ref var pc = ref cars[idx];
                        if (pc.Displaced) continue;
                        if (Mathf.Abs(pos.y - pc.Pos.y) > 2.6f) continue;
                        float dx = pos.x - pc.Pos.x, dz = pos.z - pc.Pos.z;
                        float hitR = 1.6f + pc.HitRadius;
                        if (dx * dx + dz * dz > hitR * hitR) continue;

                        ref readonly var spec = ref Specs[pc.ModelId];
                        LaunchCar(idx, vel * 0.78f + Vector3.up * Mathf.Clamp(speed * 0.16f, 1.5f, 5.0f));
                        Vector3 dir = new Vector3(vel.x, 0f, vel.z).normalized;
                        rb.linearVelocity -= dir * Mathf.Min(spec.SpeedCost, speed * 0.55f);
                        if (CameraShake.Instance) CameraShake.Instance.Shake(0.32f, pc.Pos);
                        if (GameAudio.Instance) GameAudio.Instance.Rubble(pc.Pos, 900f * speed);
                    }
                }
            }
        }

        /// <summary>Takes the cars that stand in this way off the street, without a trace.</summary>
        public void Clear(IReadOnlyList<Vector3> way, float within)
        {
            for (int i = 0; i < cars.Length; i++)
                if (CedarRally.Places.Along(way, cars[i].Pos) < within) cars[i].Displaced = true;
            RefreshColliderPool(true);
        }

        public void Blast(Vector3 center, float radius, float pushSpeed)
        {
            if (SessionManager.IsReplica || !dataLoaded) return;

            float reach = radius * 1.35f;
            float reachSq = reach * reach;
            int cx0 = Mathf.FloorToInt((center.x - reach) / CellSize);
            int cx1 = Mathf.FloorToInt((center.x + reach) / CellSize);
            int cz0 = Mathf.FloorToInt((center.z - reach) / CellSize);
            int cz1 = Mathf.FloorToInt((center.z + reach) / CellSize);

            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                var list = cell.Cars;
                for (int i = 0; i < list.Count; i++)
                {
                    int idx = list[i];
                    ref var pc = ref cars[idx];
                    if (pc.Displaced) continue;
                    Vector3 d = pc.Pos - center;
                    if (d.sqrMagnitude > reachSq) continue;
                    float dist = Mathf.Sqrt(d.sqrMagnitude);
                    float f = 1f - dist / reach;
                    Vector3 dir = dist > 0.1f ? d / dist : Vector3.forward;
                    LaunchCar(idx, (dir + Vector3.up * 0.55f) * (pushSpeed * 0.85f * f));
                }
            }
        }

        void LaunchCar(int idx, Vector3 launchVel)
        {
            ref var pc = ref cars[idx];
            pc.Displaced = true;
            Wrecked++;
            RefreshColliderPool(true);

            int m = pc.ModelId;
            ref readonly var spec = ref Specs[m];

            var go = new GameObject("BrokenParkedCar");
            go.transform.SetPositionAndRotation(pc.Pos, Quaternion.Euler(0f, pc.YawRad * Mathf.Rad2Deg, 0f));

            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(go.transform, false);
            bodyGo.AddComponent<MeshFilter>().sharedMesh = carBodyMeshes[m];
            var br = bodyGo.AddComponent<MeshRenderer>();
            br.sharedMaterial = carPaintMat;
            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", pc.PaintColor);
            br.SetPropertyBlock(block);

            var trimGo = new GameObject("Trim");
            trimGo.transform.SetParent(go.transform, false);
            trimGo.AddComponent<MeshFilter>().sharedMesh = carTrimMeshes[m];
            trimGo.AddComponent<MeshRenderer>().sharedMaterial = carTrimMat;

            if (carGlassMeshes[m])
            {
                var glassGo = new GameObject("Glass");
                glassGo.transform.SetParent(go.transform, false);
                glassGo.AddComponent<MeshFilter>().sharedMesh = carGlassMeshes[m];
                glassGo.AddComponent<MeshRenderer>().sharedMaterial = carGlassMat;
            }
            if (carMetalMeshes[m])
            {
                var metalGo = new GameObject("Metal");
                metalGo.transform.SetParent(go.transform, false);
                metalGo.AddComponent<MeshFilter>().sharedMesh = carMetalMeshes[m];
                metalGo.AddComponent<MeshRenderer>().sharedMaterial = carMetalMat;
            }

            var bc = go.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, spec.Height * 0.5f, 0f);
            bc.size = new Vector3(spec.Width, spec.Height, spec.Length);
            Explosive.Ride(bc);

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = spec.Mass;
            rb.linearDamping = 0.22f;
            rb.angularDamping = 0.45f;
            rb.linearVelocity = launchVel;
            Vector3 axisDir = launchVel.sqrMagnitude > 1e-4f ? launchVel.normalized : Vector3.forward;
            rb.angularVelocity = Vector3.Cross(Vector3.up, axisDir) * 2.4f + UnityEngine.Random.insideUnitSphere * 1.4f;

            while (dynamicQueue.Count >= MaxActiveDynamic)
            {
                var old = dynamicQueue.Dequeue();
                if (old.Go) Destroy(old.Go);
            }
            dynamicQueue.Enqueue(new DynamicCar { Go = go, ModelId = m, ExpireAt = Time.time + DynamicLifetime });
        }

        // =========================================================================
        // 4. Proximity & "LOCKED" Door Interaction
        // =========================================================================
        public bool TryGetNearestParkedCar(Vector3 pos, float maxDist, out string modelName, out Vector3 carPos)
        {
            modelName = null;
            carPos = default;
            if (!dataLoaded) return false;

            float best = maxDist;
            float scanR = maxDist + 4.5f;
            int cx0 = Mathf.FloorToInt((pos.x - scanR) / CellSize);
            int cx1 = Mathf.FloorToInt((pos.x + scanR) / CellSize);
            int cz0 = Mathf.FloorToInt((pos.z - scanR) / CellSize);
            int cz1 = Mathf.FloorToInt((pos.z + scanR) / CellSize);

            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                var list = cell.Cars;
                for (int i = 0; i < list.Count; i++)
                {
                    ref var pc = ref cars[list[i]];
                    if (pc.Displaced) continue;
                    if (Mathf.Abs(pos.y - pc.Pos.y) > 2.4f) continue;
                    ref readonly var spec = ref Specs[pc.ModelId];
                    float d = DistToObb2D(pos, pc.Pos, pc.YawRad, spec.Width * 0.5f, spec.Length * 0.5f);
                    if (d < best)
                    {
                        best = d;
                        modelName = spec.Name;
                        carPos = pc.Pos;
                    }
                }
            }

            foreach (var dyn in dynamicQueue)
            {
                if (!dyn.Go) continue;
                Vector3 dp = dyn.Go.transform.position;
                if (Mathf.Abs(pos.y - dp.y) > 2.4f) continue;
                ref readonly var spec = ref Specs[dyn.ModelId];
                float d = DistToObb2D(pos, dp, dyn.Go.transform.eulerAngles.y * Mathf.Deg2Rad, spec.Width * 0.5f, spec.Length * 0.5f);
                if (d < best)
                {
                    best = d;
                    modelName = spec.Name;
                    carPos = dp;
                }
            }

            return modelName != null;
        }

        static float DistToObb2D(Vector3 point, Vector3 center, float yawRad, float hw, float hl)
        {
            float dx = point.x - center.x;
            float dz = point.z - center.z;
            float s = Mathf.Sin(yawRad), c = Mathf.Cos(yawRad);
            // Local right = (c, -s), local forward = (s, c)
            float lx = dx * c - dz * s;
            float lz = dx * s + dz * c;
            float ox = Mathf.Max(0f, Mathf.Abs(lx) - hw);
            float oz = Mathf.Max(0f, Mathf.Abs(lz) - hl);
            return Mathf.Sqrt(ox * ox + oz * oz);
        }

        void HandleLockedDoorInput()
        {
            var player = Player.Instance;
            if (!player || !player.IsLocal || player.Now != Player.State.OnFoot || player.Flying) return;
            if (player.NearCar || GameMenu.Open || GameHUD.BlocksGameplay) return;
            if (NetworkWeapons.CanMount(player)) return;
            if (!Input.GetKeyDown(KeyCode.E)) return;

            if (TryGetNearestParkedCar(player.Position, DoorReach, out string name, out _))
            {
                LockedNoticeText = $"{name.ToUpperInvariant()} IS LOCKED — ONLY RALLY CARS ARE DRIVABLE";
                lockedUntil = Time.unscaledTime + 2.6f;
                if (doorAudio && lockedClip) doorAudio.PlayOneShot(lockedClip);
            }
        }
    }
}
