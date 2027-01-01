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
        const int MaxPromotedCars = 12;
        const float DemoteAfterSec = 15f;
        const float DemoteMinDist = 60f;
        const float RallyClearance = 9.5f;
        const float DoorReach = 2.2f;
        const float SettledWheelY = -0.026f;
        const float WheelMountY = 0.10f;

        struct ParkedCarItem
        {
            public Vector3 Pos;
            public float YawRad;
            public byte ModelId;
            public byte ColorIdx;
            public byte Zone;
            public bool Displaced;
            public bool Flat;          // stepped on: still drawn, but nothing moves it or bumps into it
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
            public BoxCollider PushBody;
            public float LastPush = float.NegativeInfinity;
        }

        sealed class PromotedCar
        {
            public RallyCar Car;
            public int ParkedIndex;
            public byte ModelId;
            public byte ColorIdx;
            public float AbandonedAt;
        }

        ParkedCarItem[] cars = Array.Empty<ParkedCarItem>();
        readonly Dictionary<long, SpatialCell> cells = new Dictionary<long, SpatialCell>();
        readonly List<SpatialCell> allCells = new List<SpatialCell>();
        readonly Queue<DynamicCar> dynamicQueue = new Queue<DynamicCar>();
        readonly List<BoxCollider> pushChain = new(MaxActiveDynamic + 1);
        Vector3 pushOrigin;
        float pushUntil;
        readonly List<PromotedCar> promoted = new List<PromotedCar>();
        float nextDemoteCheck;

        // Both FBX packs bake the nose along -Z. Loading raw meshes skips any
        // prefab rotation. Physics and procedural LODs already face +Z.
        bool useFbx;
        Quaternion MeshRotation => useFbx ? new Quaternion(0f, 1f, 0f, 0f) : Quaternion.identity;

        Mesh[] carBodyMeshes;
        Mesh[] carGlassMeshes;
        Mesh[] carMetalMeshes;
        Mesh[] carTrimMeshes;
        Mesh[] driveChassisMetal;
        Mesh[] driveChassisTrim;
        Mesh[,] driveWheelMetal;
        Mesh[,] driveWheelTrim;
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
        bool dirtyPositions;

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
            pushUntil = 0;
            ClearDynamic();
            ClearPromoted();
            lockedUntil = 0f;
            cachedCam = null;
            if (reducedArea != (PlayableArea.Active != null) || !dataLoaded || dirtyPositions)
            {
                dirtyPositions = false;
                LoadParkedCars();
            }
            else
            {
                for (int i = 0; i < cars.Length; i++) { cars[i].Displaced = false; if (cars[i].Flat) { cars[i].Flat = false; cars[i].Matrix = Matrix4x4.TRS(cars[i].Pos, Quaternion.Euler(0f, cars[i].YawRad * Mathf.Rad2Deg, 0f), Vector3.one); } }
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

            useFbx = complete;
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

            // Companion wheel-split meshes for drivable promoted parked cars (keeps parked_cars_pack2 untouched)
            driveChassisMetal = new Mesh[Specs.Length];
            driveChassisTrim  = new Mesh[Specs.Length];
            driveWheelMetal   = new Mesh[Specs.Length, 4];
            driveWheelTrim    = new Mesh[Specs.Length, 4];
            var driveMeshes = Resources.LoadAll<Mesh>("CityLife/parked_cars_drivable");
            if (useFbx && driveMeshes != null && driveMeshes.Length > 0)
            {
                var dLookup = new Dictionary<string, Mesh>(driveMeshes.Length);
                foreach (var dm in driveMeshes)
                    if (dm && !dLookup.ContainsKey(dm.name)) dLookup[dm.name] = dm;
                string[] corners = { "FL", "FR", "RL", "RR" };
                int drivableLoaded = 0;
                for (int m = 0; m < Specs.Length; m++)
                {
                    string p = $"Car_{m:D2}_";
                    if (dLookup.TryGetValue(p + "Chassis_Metal", out var cm)) { driveChassisMetal[m] = cm; drivableLoaded++; }
                    if (dLookup.TryGetValue(p + "Chassis_Trim", out var ct))  { driveChassisTrim[m] = ct; drivableLoaded++; }
                    for (int c = 0; c < 4; c++)
                    {
                        if (dLookup.TryGetValue($"{p}Wheel_{corners[c]}_Metal", out var wm)) { driveWheelMetal[m, c] = wm; drivableLoaded++; }
                        if (dLookup.TryGetValue($"{p}Wheel_{corners[c]}_Trim", out var wt))  { driveWheelTrim[m, c] = wt; drivableLoaded++; }
                    }
                }
                Debug.Log($"[ParkedCars] Loaded {drivableLoaded} drivable split meshes from parked_cars_drivable.fbx.");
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

        void ClearPromoted()
        {
            for (int i = 0; i < promoted.Count; i++)
            {
                var p = promoted[i];
                if (!p.Car) continue;
                UnregisterCarFromPlayers(p.Car);
                if (Application.isPlaying) Destroy(p.Car.gameObject);
                else DestroyImmediate(p.Car.gameObject);
            }
            promoted.Clear();
        }

        static void RegisterCarWithPlayers(RallyCar car)
        {
            if (!car) return;
            if (Player.Instance) Player.Instance.AddCar(car);
            foreach (var p in PlayerRegistry.ConnectedPlayers)
                if (p && p != Player.Instance) p.AddCar(car);
        }

        static void UnregisterCarFromPlayers(RallyCar car)
        {
            if (!car) return;
            if (Player.Instance) Player.Instance.RemoveCar(car);
            foreach (var p in PlayerRegistry.ConnectedPlayers)
                if (p && p != Player.Instance) p.RemoveCar(car);
        }

        void MoveCarToCell(int idx, Vector3 oldPos, Vector3 newPos)
        {
            int oldCx = Mathf.FloorToInt(oldPos.x / CellSize), oldCz = Mathf.FloorToInt(oldPos.z / CellSize);
            int newCx = Mathf.FloorToInt(newPos.x / CellSize), newCz = Mathf.FloorToInt(newPos.z / CellSize);
            if (oldCx == newCx && oldCz == newCz) return;
            if (cells.TryGetValue(CellKey(oldCx, oldCz), out var oldCell)) oldCell.Cars.Remove(idx);
            GetOrCreateCell(newPos).Cars.Add(idx);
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
                // the roundabout's ramp and its walls stand where the lot had a car
                float along = (x - 1188.5f) * .970f + (z - 83.2f) * .243f, aside = (x - 1188.5f) * .243f - (z - 83.2f) * .970f;
                if (along > -2f && along < 23f && aside > -1.5f && aside < 5f) continue;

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
                if (old.PushBody && old.LastPush + DynamicLifetime > Time.time)
                {
                    old.ExpireAt = Time.time + DynamicLifetime;
                    dynamicQueue.Enqueue(old);
                    continue;
                }
                if (old.Go) Destroy(old.Go);
            }

            if (Time.unscaledTime >= nextPoolRefresh)
            {
                RefreshColliderPool(false);
            }

            if (Time.unscaledTime >= nextDemoteCheck)
            {
                nextDemoteCheck = Time.unscaledTime + 1.0f;
                DemoteOrPrunePromotedCars();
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
                        var matrix = car.Matrix;
                        if (!far && useFbx)
                        {
                            // Postmultiply by 180 degrees of yaw, preserving crushed scales.
                            matrix.SetColumn(0, -matrix.GetColumn(0));
                            matrix.SetColumn(2, -matrix.GetColumn(2));
                        }
                        matBuf[j] = matrix;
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
                        if (cars[idx].Displaced || cars[idx].Flat) continue;
                        Vector3 d = cars[idx].Pos - center;
                        float dSq = d.x * d.x + d.z * d.z;
                        if (dSq <= rSq && poolSeen.Add(idx)) poolCandidates.Add((idx, dSq));
                    }
                }
            }

            if (Time.time < pushUntil) GatherAround(pushOrigin, ColliderReach);
            if (Player.Instance) GatherAround(Player.Instance.Position, ColliderReach);
            for (int c = 0; c < RallyCar.All.Count; c++)
            {
                var rc = RallyCar.All[c];
                if (rc && rc.gameObject.activeInHierarchy && rc.occupied) GatherAround(rc.transform.position, ColliderReach);      // an empty car needs none
            }

            foreach (var flying in RamLanding.Flying)
                if (flying) GatherAround(flying.transform.position, 16f);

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
        internal BoxCollider TestParkedCar(Vector3 ground, Quaternion rotation)
        {
            int index = cars.Length;
            Array.Resize(ref cars, index + 1);
            ref readonly var spec = ref Specs[0];
            cars[index] = new ParkedCarItem
            {
                Pos = ground, YawRad = rotation.eulerAngles.y * Mathf.Deg2Rad,
                Matrix = Matrix4x4.TRS(ground, rotation, Vector3.one),
                PaintColor = spec.Palette[0],
                HitRadius = Mathf.Sqrt(spec.Width * spec.Width + spec.Length * spec.Length) * .42f
            };
            GetOrCreateCell(ground).Cars.Add(index);
            dataLoaded = dirtyPositions = true;
            pushOrigin = ground;
            pushUntil = Time.time + 1f;
            RefreshColliderPool(true);
            int slot = poolCandidates.FindIndex(p => p.idx == index);
            return slot >= 0 && slot < boxPool.Length ? boxPool[slot] : null;
        }

        public static void PreparePush(BoxCollider blade, Vector3 motion)
        {
            if (SessionManager.IsReplica || !Instance || !Instance.dataLoaded || !blade || !blade.enabled) return;
            Instance.PreparePushChain(blade, motion);
        }

        void PreparePushChain(BoxCollider blade, Vector3 motion)
        {
            Vector3 origin = blade.transform.position;
            bool refresh = Time.time >= pushUntil || (pushOrigin - origin).sqrMagnitude > 64f;
            pushOrigin = origin;
            pushUntil = Time.time + .5f;
            if (refresh) RefreshColliderPool(true);

            // Look slightly beyond the solver contact offset. A stationary blade still
            // needs to keep a compressed pile alive when the tracks are slipping.
            Vector3 direction = motion.sqrMagnitude > 1e-6f ? motion.normalized : blade.transform.forward;
            Vector3 step = Vector3.ClampMagnitude(motion, .3f) + direction * .05f;
            pushChain.Clear();
            pushChain.Add(blade);
            int count = Mathf.Min(boxPool.Length, poolCandidates.Count);
            for (int i = 0; i < pushChain.Count; i++)
            {
                var source = pushChain[i];
                Vector3 predicted = source.transform.position + step;
                Quaternion rotation = source.transform.rotation;
                bool Touches(BoxCollider other)
                {
                    var t = other.transform;
                    return (t.position - predicted).sqrMagnitude < 144f &&
                        Physics.ComputePenetration(source, predicted, rotation,
                            other, t.position, t.rotation, out _, out _);
                }
                foreach (var d in dynamicQueue)
                {
                    if (!d.PushBody || !d.PushBody.gameObject.activeInHierarchy ||
                        pushChain.Contains(d.PushBody) || !Touches(d.PushBody)) continue;
                    d.LastPush = Time.time;
                    pushChain.Add(d.PushBody);
                }
                for (int slot = 0; slot < count; slot++)
                {
                    var box = boxPool[slot];
                    int idx = poolCandidates[slot].idx;
                    if (!box.gameObject.activeSelf || cars[idx].Displaced || cars[idx].Flat || !Touches(box)) continue;
                    var body = LaunchCar(idx, Vector3.zero, deferRefresh: true, pushed: true);
                    if (!body) break;
                    box.gameObject.SetActive(false);
                    nextPoolRefresh = 0;
                    pushChain.Add(body);
                }
            }
            pushChain.Clear();
        }

        bool MakeDynamicRoom()
        {
            if (dynamicQueue.Count < MaxActiveDynamic) return true;
            for (int i = 0; i < MaxActiveDynamic; i++)
            {
                var old = dynamicQueue.Dequeue();
                if (old.PushBody && Time.time - old.LastPush < .5f)
                {
                    old.ExpireAt = Time.time + DynamicLifetime;
                    dynamicQueue.Enqueue(old);
                    continue;
                }
                if (old.Go) Destroy(old.Go);
                return true;
            }
            return false;
        }

        internal bool Ram(Collider collider, Vector3 point, Vector3 launch, bool arm = true)
        {
            if (!dataLoaded || boxPool == null || collider is not BoxCollider box) return false;
            int slot = System.Array.IndexOf(boxPool, box);
            if (slot < 0 || slot >= poolCandidates.Count) return false;
            int idx = poolCandidates[slot].idx;
            // A previous collision this step may already have reassigned this pooled box.
            if (cars[idx].Displaced || cars[idx].Flat ||
                (box.transform.position - point).sqrMagnitude > 16f) return false;
            // Keep slot identities stable until every contact in this simulation has been delivered.
            if (!LaunchCar(idx, launch, arm, true)) return false;
            box.gameObject.SetActive(false);
            nextPoolRefresh = 0;
            return true;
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

            // Those already knocked loose fly again. First, so that none thrown below is thrown twice
            foreach (var d in dynamicQueue)
            {
                if (!d.Go || !d.Go.TryGetComponent(out Rigidbody body) || body.isKinematic || !d.Go.TryGetComponent(out BoxCollider box)) continue;
                float off = Vector3.Distance(box.ClosestPoint(center), center);
                if (off >= reach) continue;
                float f = 1f - off / reach;
                Vector3 push = BlownAway(body.worldCenterOfMass - center, pushSpeed, f);
                body.WakeUp();
                body.linearVelocity = Vector3.ClampMagnitude(body.linearVelocity + push, Mathf.Max(push.magnitude, body.linearVelocity.magnitude));
                body.angularVelocity += Vector3.Cross(Vector3.up, push.normalized) * (2.4f * f) + UnityEngine.Random.insideUnitSphere * f;
                d.ExpireAt = Time.time + DynamicLifetime;
                RamLanding.ArmBlown(d.Go);
            }

            bool any = false;
            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                var list = cell.Cars;
                for (int i = 0; i < list.Count; i++)
                {
                    int idx = list[i];
                    ref var pc = ref cars[idx];
                    if (pc.Displaced || pc.Flat) continue;
                    Vector3 d = pc.Pos + Vector3.up * .7f - center;
                    if (d.sqrMagnitude > reachSq) continue;
                    float dist = Mathf.Sqrt(d.sqrMagnitude);
                    float f = 1f - dist / reach;
                    var thrown = LaunchCar(idx, BlownAway(d, pushSpeed, f), false, true);
                    if (thrown) RamLanding.ArmBlown(thrown.gameObject);
                    any = true;
                }
            }
            if (any) RefreshColliderPool(true);
        }

        // Away from the blast along the street, and well up: beside a rocket about 15 m/s
        static Vector3 BlownAway(Vector3 off, float pushSpeed, float share)
        {
            off.y = 0;
            Vector3 flat = off.sqrMagnitude > .01f ? off.normalized : Vector3.forward;
            return (flat + Vector3.up * .8f) * (pushSpeed * 1.1f * share);
        }

        const float FlatHeight = .14f, FlatSpread = 1.18f;                        // of the car's own

        /// <summary>A giant's foot comes down here: what stands under it stays there, flat. Returns how many.</summary>
        public int Flatten(Vector3 at, float reach)
        {
            if (SessionManager.IsReplica || !dataLoaded) return 0;
            int done = 0;
            int cx0 = Mathf.FloorToInt((at.x - reach) / CellSize), cx1 = Mathf.FloorToInt((at.x + reach) / CellSize);
            int cz0 = Mathf.FloorToInt((at.z - reach) / CellSize), cz1 = Mathf.FloorToInt((at.z + reach) / CellSize);
            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                foreach (int idx in cell.Cars)
                {
                    ref var pc = ref cars[idx];
                    if (pc.Displaced || pc.Flat || !Under(pc.Pos, at, reach)) continue;
                    pc.Flat = true;
                    pc.Matrix = Matrix4x4.TRS(pc.Pos + Vector3.up * .03f, Quaternion.Euler(0f, pc.YawRad * Mathf.Rad2Deg, 0f), Pressed(idx));
                    Wrecked++;
                    done++;
                }
            }
            // Those already thrown about
            foreach (var d in dynamicQueue)
            {
                if (!d.Go || !d.Go.TryGetComponent(out Rigidbody body) || body.isKinematic || !Under(d.Go.transform.position, at, reach)) continue;
                body.isKinematic = true;
                if (d.Go.TryGetComponent(out BoxCollider box)) box.enabled = false;
                Vector3 p = d.Go.transform.position;
                d.Go.transform.SetPositionAndRotation(new Vector3(p.x, at.y + .03f, p.z), Quaternion.Euler(0f, d.Go.transform.eulerAngles.y, 0f));
                d.Go.transform.localScale = Pressed(done);
                done++;
            }
            if (done > 0) RefreshColliderPool(true);
            return done;
        }

        internal static bool Under(Vector3 p, Vector3 at, float reach)
        {
            float x = p.x - at.x, z = p.z - at.z;
            return Mathf.Abs(p.y - at.y) < 4f && x * x + z * z < reach * reach;
        }

        // No two quite alike
        internal static Vector3 Pressed(int seed) => new Vector3(FlatSpread, FlatHeight * (.8f + .1f * (seed % 5)), FlatSpread * (.94f + .02f * (seed % 4)));

        BoxCollider LaunchCar(int idx, Vector3 launchVel, bool rammed = false, bool deferRefresh = false, bool pushed = false)
        {
            if (!MakeDynamicRoom()) return null;
            ref var pc = ref cars[idx];
            pc.Displaced = true;
            if (!pushed) Wrecked++;
            if (!deferRefresh) RefreshColliderPool(true);

            int m = pc.ModelId;
            ref readonly var spec = ref Specs[m];

            var go = new GameObject("BrokenParkedCar");
            go.transform.SetPositionAndRotation(pc.Pos, Quaternion.Euler(0f, pc.YawRad * Mathf.Rad2Deg, 0f));

            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(go.transform, false);
            bodyGo.transform.localRotation = MeshRotation;
            bodyGo.AddComponent<MeshFilter>().sharedMesh = carBodyMeshes[m];
            var br = bodyGo.AddComponent<MeshRenderer>();
            br.sharedMaterial = carPaintMat;
            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", pc.PaintColor);
            br.SetPropertyBlock(block);

            var trimGo = new GameObject("Trim");
            trimGo.transform.SetParent(go.transform, false);
            trimGo.transform.localRotation = MeshRotation;
            trimGo.AddComponent<MeshFilter>().sharedMesh = carTrimMeshes[m];
            trimGo.AddComponent<MeshRenderer>().sharedMaterial = carTrimMat;

            if (carGlassMeshes[m])
            {
                var glassGo = new GameObject("Glass");
                glassGo.transform.SetParent(go.transform, false);
                glassGo.transform.localRotation = MeshRotation;
                glassGo.AddComponent<MeshFilter>().sharedMesh = carGlassMeshes[m];
                glassGo.AddComponent<MeshRenderer>().sharedMaterial = carGlassMat;
            }
            if (carMetalMeshes[m])
            {
                var metalGo = new GameObject("Metal");
                metalGo.transform.SetParent(go.transform, false);
                metalGo.transform.localRotation = MeshRotation;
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
            if (rammed) RamLanding.Arm(go);
            if (pushed)
            {
                // The box rests directly on the road. Default contact friction
                // resists sliding in proportion to the car's normal load.
                rb.centerOfMass = Vector3.up * (spec.Height * .38f);
                rb.solverIterations = 12;
                rb.solverVelocityIterations = 4;
                rb.maxDepenetrationVelocity = 2f;
            }
            else
            {
                Vector3 axisDir = launchVel.sqrMagnitude > 1e-4f ? launchVel.normalized : Vector3.forward;
                rb.angularVelocity = (!rammed && launchVel.sqrMagnitude < 100f)
                    ? Vector3.Cross(Vector3.up, axisDir) * 0.35f
                    : Vector3.Cross(Vector3.up, axisDir) * 2.4f + UnityEngine.Random.insideUnitSphere * 1.4f;
            }
            dynamicQueue.Enqueue(new DynamicCar
            {
                Go = go, ModelId = m, ExpireAt = Time.time + DynamicLifetime,
                PushBody = pushed ? bc : null, LastPush = pushed ? Time.time : float.NegativeInfinity
            });
            return bc;
        }

        // =========================================================================
        // 4. On-Demand Promotion / Demotion (Drivable Parked Cars)
        // =========================================================================
        public bool TryGetParkedCarPose(int idx, out byte modelId, out byte colorIdx, out Vector3 pos, out float yawRad)
        {
            if (idx < 0 || idx >= cars.Length)
            {
                modelId = 0; colorIdx = 0; pos = default; yawRad = 0f;
                return false;
            }
            ref readonly var pc = ref cars[idx];
            modelId = pc.ModelId;
            colorIdx = pc.ColorIdx;
            pos = pc.Pos;
            yawRad = pc.YawRad;
            return true;
        }

        public bool TryFindNearestIntactParkedCar(Vector3 pos, float maxDist, out int idx, out string modelName, out bool drivable, out Vector3 carPos)
        {
            idx = -1;
            modelName = null;
            drivable = false;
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
                    int ci = list[i];
                    ref var pc = ref cars[ci];
                    if (pc.Displaced || pc.Flat) continue;
                    if (Mathf.Abs(pos.y - pc.Pos.y) > 2.4f) continue;
                    ref readonly var spec = ref Specs[pc.ModelId];
                    float d = DistToObb2D(pos, pc.Pos, pc.YawRad, spec.Width * 0.5f, spec.Length * 0.5f);
                    if (d < best)
                    {
                        best = d;
                        idx = ci;
                        modelName = spec.Name;
                        drivable = spec.Drivable;
                        carPos = pc.Pos;
                    }
                }
            }
            return idx >= 0;
        }

        /// <summary>Promotes a single parked car instance into a full drivable RallyCar without incrementing Wrecked.</summary>
        public RallyCar PromoteToDrivable(int idx, Vector3? overridePos = null, float? overrideYawRad = null, bool fromNetwork = false)
        {
            if (!dataLoaded || idx < 0 || idx >= cars.Length) return null;
            for (int i = 0; i < promoted.Count; i++)
                if (promoted[i].ParkedIndex == idx && promoted[i].Car) return promoted[i].Car;

            ref var pc = ref cars[idx];
            if (pc.Flat) return null;
            if (!fromNetwork && pc.Displaced) return null;

            byte m = pc.ModelId;
            ref readonly var spec = ref Specs[m];
            if (!spec.Drivable && !fromNetwork) return null;

            // Clear the pooled static BoxCollider BEFORE creating the Rigidbody so PhysX never explodes on frame 1
            pc.Displaced = true;
            RefreshColliderPool(true);
            Physics.SyncTransforms();

            float radius = spec.WheelRadius > 0.1f ? spec.WheelRadius : 0.33f;
            float groundLocalY = SettledWheelY - radius;
            float yawRad = overrideYawRad ?? pc.YawRad;
            Vector3 spawnPos = overridePos ?? (pc.Pos + Vector3.up * (radius + 0.066f));
            Quaternion spawnRot = Quaternion.Euler(0f, yawRad * Mathf.Rad2Deg, 0f);

            var go = new GameObject($"Parked {spec.Name} #{idx}");
            go.transform.SetPositionAndRotation(spawnPos, spawnRot);

            // Visual chassis model anchored so tires sit cleanly on the road at settled ride height
            var model = new GameObject("Model");
            model.transform.SetParent(go.transform, false);
            model.transform.localPosition = new Vector3(0f, groundLocalY, 0f);

            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(model.transform, false);
            bodyGo.transform.localRotation = MeshRotation;
            bodyGo.AddComponent<MeshFilter>().sharedMesh = carBodyMeshes[m];
            var br = bodyGo.AddComponent<MeshRenderer>();
            br.sharedMaterial = carPaintMat;
            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", pc.PaintColor);
            br.SetPropertyBlock(block);

            if (carGlassMeshes[m])
            {
                var glassGo = new GameObject("Glass");
                glassGo.transform.SetParent(model.transform, false);
                glassGo.transform.localRotation = MeshRotation;
                glassGo.AddComponent<MeshFilter>().sharedMesh = carGlassMeshes[m];
                glassGo.AddComponent<MeshRenderer>().sharedMaterial = carGlassMat;
            }

            bool hasSplitWheels = driveWheelTrim != null && driveWheelTrim[m, 0] != null;
            var cMetal = hasSplitWheels && driveChassisMetal[m] ? driveChassisMetal[m] : carMetalMeshes[m];
            var cTrim = hasSplitWheels && driveChassisTrim[m] ? driveChassisTrim[m] : carTrimMeshes[m];
            if (cMetal)
            {
                var metalGo = new GameObject("ChassisMetal");
                metalGo.transform.SetParent(model.transform, false);
                metalGo.transform.localRotation = MeshRotation;
                metalGo.AddComponent<MeshFilter>().sharedMesh = cMetal;
                metalGo.AddComponent<MeshRenderer>().sharedMaterial = carMetalMat;
            }
            if (cTrim)
            {
                var trimGo = new GameObject("ChassisTrim");
                trimGo.transform.SetParent(model.transform, false);
                trimGo.transform.localRotation = MeshRotation;
                trimGo.AddComponent<MeshFilter>().sharedMesh = cTrim;
                trimGo.AddComponent<MeshRenderer>().sharedMaterial = carTrimMat;
            }

            // Raised-belly primary BoxCollider (keeps curbs from snagging) + upper cabin BoxCollider
            float bottomAbove = Mathf.Max(0.30f, radius * 0.92f);
            float topAbove = Mathf.Min(spec.Height * 0.65f, bottomAbove + 0.55f);
            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, groundLocalY + (bottomAbove + topAbove) * 0.5f, 0f);
            col.size = new Vector3(spec.Width * 0.94f, Mathf.Max(0.24f, topAbove - bottomAbove), spec.Length * 0.92f);

            float cabinTop = spec.Height * 0.96f;
            if (cabinTop > topAbove + 0.15f)
            {
                var cabGo = new GameObject("COL_Cabin");
                cabGo.transform.SetParent(model.transform, false);
                var cab = cabGo.AddComponent<BoxCollider>();
                float cabZ = spec.CabinZLength > 0f ? spec.CabinZCenter : -spec.Length * 0.04f;
                float cabLen = spec.CabinZLength > 0f ? spec.CabinZLength : spec.Length * 0.55f;
                cab.center = new Vector3(0f, (topAbove + cabinTop) * 0.5f, cabZ);
                cab.size = new Vector3(spec.Width * 0.78f, cabinTop - topAbove, cabLen);
            }

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = spec.Mass;
            rb.centerOfMass = new Vector3(0f, spec.CogHeight, 0.12f);
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            // 4 wheel hardpoints + centered spinning/steering wheel visual pivots
            string[] names = { "LF", "RF", "LR", "RR" };
            var wheels = new WheelCollider[4];
            var meshes = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                float wx = (i % 2 == 0 ? -1f : 1f) * spec.HalfTrack;
                float wz = i < 2 ? spec.FrontAxleZ : spec.RearAxleZ;
                var wGo = new GameObject("Wheel " + names[i]);
                wGo.transform.SetParent(go.transform, false);
                wGo.transform.localPosition = new Vector3(wx, WheelMountY, wz);
                var wc = wGo.AddComponent<WheelCollider>();
                wc.radius = radius;
                wc.suspensionDistance = 0.25f;
                wheels[i] = wc;

                if (hasSplitWheels)
                {
                    var pivot = new GameObject("Wheel Mesh " + names[i]).transform;
                    pivot.SetParent(go.transform, false);
                    pivot.localPosition = new Vector3(wx, SettledWheelY, wz);
                    if (driveWheelMetal[m, i])
                    {
                        var wm = new GameObject("Metal");
                        wm.transform.SetParent(pivot, false);
                        wm.transform.localRotation = MeshRotation;
                        wm.AddComponent<MeshFilter>().sharedMesh = driveWheelMetal[m, i];
                        wm.AddComponent<MeshRenderer>().sharedMaterial = carMetalMat;
                    }
                    if (driveWheelTrim[m, i])
                    {
                        var wt = new GameObject("Trim");
                        wt.transform.SetParent(pivot, false);
                        wt.transform.localRotation = MeshRotation;
                        wt.AddComponent<MeshFilter>().sharedMesh = driveWheelTrim[m, i];
                        wt.AddComponent<MeshRenderer>().sharedMaterial = carTrimMat;
                    }
                    meshes[i] = pivot;
                }
            }

            // Pick a reference RallyCar for template physics & controls config
            RallyCar templateCar = null;
            for (int i = 0; i < RallyCar.All.Count; i++)
                if (RallyCar.All[i] && RallyCar.All[i].parkedCarIndex < 0) { templateCar = RallyCar.All[i]; break; }

            var rally = go.AddComponent<RallyCar>();
            rally.physics = ParkedCarPhysics.Get(m, templateCar ? templateCar.physics : null);
            rally.controls = templateCar ? templateCar.controls : Resources.Load<RbrControlsConfig>("RbrControls");
            rally.wheels = wheels;
            rally.wheelMeshes = meshes;
            rally.modelWheelRadius = radius;
            rally.label = spec.Name;
            rally.power = spec.PowerScale > 0f ? spec.PowerScale : 1f;
            rally.topSpeed = spec.TopSpeedMs;
            rally.cogHeightOffset = spec.CogHeight;
            rally.vehicleBounds = new Vector3(spec.Width, spec.Height, spec.Length);
            rally.parkedCarIndex = idx;
            rally.parkedModelId = m;
            rally.occupied = false;
            rally.playerControl = false;

            var audio = go.AddComponent<CarAudio>();
            audio.ConfigureVoice(spec.Voice);
            if (!go.GetComponent<CarRam>()) go.AddComponent<CarRam>();

            RegisterCarWithPlayers(rally);
            promoted.Add(new PromotedCar
            {
                Car = rally,
                ParkedIndex = idx,
                ModelId = m,
                ColorIdx = pc.ColorIdx,
                AbandonedAt = Time.time,
            });

            if (!fromNetwork && NetworkVehicle.Instance && !NetworkVehicle.IsClientReplica)
                NetworkVehicle.Instance.RegisterDynamicCar(rally, idx, spawnPos, yawRad);

            if (!fromNetwork && !SessionManager.IsReplica) DemoteOrPrunePromotedCars();
            return rally;
        }

        void DemoteOrPrunePromotedCars()
        {
            if (SessionManager.IsReplica) return;
            promoted.RemoveAll(p => !p.Car);
            int unoccupied = 0;
            for (int i = 0; i < promoted.Count; i++)
            {
                var p = promoted[i];
                if (p.Car.occupied) p.AbandonedAt = Time.time;
                else unoccupied++;
            }
            if (unoccupied <= MaxPromotedCars) return;

            PromotedCar candidate = null;
            float bestDistSq = -1f;
            float minDistSq = DemoteMinDist * DemoteMinDist;

            for (int i = 0; i < promoted.Count; i++)
            {
                var p = promoted[i];
                if (p.Car.occupied || Time.time - p.AbandonedAt < DemoteAfterSec) continue;
                var rb = p.Car.GetComponent<Rigidbody>();
                if (rb && rb.linearVelocity.sqrMagnitude > 0.12f) continue;

                float nearestPlayerSq = float.PositiveInfinity;
                Vector3 cp = p.Car.transform.position;
                foreach (var pl in PlayerRegistry.ConnectedPlayers)
                {
                    if (!pl) continue;
                    float d = (pl.Position - cp).sqrMagnitude;
                    if (d < nearestPlayerSq) nearestPlayerSq = d;
                }
                if (nearestPlayerSq < minDistSq || nearestPlayerSq <= bestDistSq) continue;
                bestDistSq = nearestPlayerSq;
                candidate = p;
            }
            if (candidate == null) return;

            Vector3 carPos = candidate.Car.transform.position;
            float yawRad = candidate.Car.transform.eulerAngles.y * Mathf.Deg2Rad;
            bool canDemote = candidate.Car.transform.up.y > 0.85f && candidate.Car.DebrisDamage < 0.25f && PlayableArea.Contains(carPos);
            Vector3 parkPos = carPos;
            if (canDemote)
            {
                if (Physics.Raycast(carPos + Vector3.up * 0.8f, Vector3.down, out var hit, 3.0f, Player.World, QueryTriggerInteraction.Ignore))
                    parkPos = hit.point;
                else
                    parkPos.y = carPos.y - (Specs[candidate.ModelId].WheelRadius + 0.026f);
            }

            if (NetworkVehicle.Instance && !NetworkVehicle.IsClientReplica)
                NetworkVehicle.Instance.UnregisterDynamicCar(candidate.Car, canDemote, parkPos, yawRad);

            ApplyDemoteOrDestroy(candidate, canDemote, parkPos, yawRad);
        }

        /// <summary>Client-side counterpart to host DemoteOrPrunePromotedCars.</summary>
        public void DemoteOrDestroyFromNetwork(int parkedIndex, bool demote, Vector3 parkPos, float yawRad)
        {
            for (int i = 0; i < promoted.Count; i++)
            {
                if (promoted[i].ParkedIndex != parkedIndex) continue;
                ApplyDemoteOrDestroy(promoted[i], demote, parkPos, yawRad);
                return;
            }
            if (demote && parkedIndex >= 0 && parkedIndex < cars.Length && !cars[parkedIndex].Flat)
            {
                Vector3 oldPos = cars[parkedIndex].Pos;
                cars[parkedIndex].Pos = parkPos;
                cars[parkedIndex].YawRad = yawRad;
                cars[parkedIndex].Matrix = Matrix4x4.TRS(parkPos, Quaternion.Euler(0f, yawRad * Mathf.Rad2Deg, 0f), Vector3.one);
                cars[parkedIndex].Displaced = false;
                dirtyPositions = true;
                MoveCarToCell(parkedIndex, oldPos, parkPos);
                RefreshColliderPool(true);
            }
        }

        void ApplyDemoteOrDestroy(PromotedCar entry, bool demote, Vector3 parkPos, float yawRad)
        {
            promoted.Remove(entry);
            int idx = entry.ParkedIndex;
            if (entry.Car)
            {
                UnregisterCarFromPlayers(entry.Car);
                if (Application.isPlaying) Destroy(entry.Car.gameObject);
                else DestroyImmediate(entry.Car.gameObject);
            }
            if (demote && idx >= 0 && idx < cars.Length && !cars[idx].Flat)
            {
                Vector3 oldPos = cars[idx].Pos;
                cars[idx].Pos = parkPos;
                cars[idx].YawRad = yawRad;
                cars[idx].Matrix = Matrix4x4.TRS(parkPos, Quaternion.Euler(0f, yawRad * Mathf.Rad2Deg, 0f), Vector3.one);
                cars[idx].Displaced = false;
                dirtyPositions = true;
                MoveCarToCell(idx, oldPos, parkPos);
                RefreshColliderPool(true);
            }
        }

        // =========================================================================
        // 5. Proximity & "LOCKED" Door Interaction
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
                    if (pc.Displaced || pc.Flat) continue;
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

            if (TryFindNearestIntactParkedCar(player.Position, DoorReach, out _, out string intactName, out bool drivable, out _))
            {
                if (drivable) return; // Player.UseCar() promotes & enters drivable parked cars
                LockedNoticeText = $"{intactName.ToUpperInvariant()} IS LOCKED";
                lockedUntil = Time.unscaledTime + 2.6f;
                if (doorAudio && lockedClip) doorAudio.PlayOneShot(lockedClip);
                return;
            }

            if (TryGetNearestParkedCar(player.Position, DoorReach, out string name, out _))
            {
                LockedNoticeText = $"{name.ToUpperInvariant()} IS LOCKED";
                lockedUntil = Time.unscaledTime + 2.6f;
                if (doorAudio && lockedClip) doorAudio.PlayOneShot(lockedClip);
            }
        }
    }
}
