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
    /// Real-life Cedar Rapids City Life runtime manager:
    ///   - Renders ~10,000+ post-derecho verified LiDAR/NAIP/CIR trees (4 Midwest archetypes)
    ///   - Renders ~9,500+ official Cedar Rapids GIS street props (streetlights, traffic mast arms
    ///     with live cycling R/Y/G signals, cabinets, MUTCD street signs, fire hydrants, benches, bollards)
    ///   - Uses spatial cell frustum culling + GPU Instancing (Graphics.DrawMeshInstanced) for 60+ FPS
    ///   - Dynamically converts any struck/blasted tree or prop into a real flying physics Rigidbody,
    ///     complete with pressurized fire-hydrant water geysers and foliage leaf bursts.
    /// </summary>
    public partial class CityLifeManager : MonoBehaviour
    {
        public static CityLifeManager Instance { get; private set; }

        const float CellSize = 64f;
        const float TreeDrawDist = 1350f;
        const float TallPropDrawDist = 680f;   // streetlights, traffic mast arms
        const float SmallPropDrawDist = 270f;  // signs, hydrants, cabinets, benches, bollards
        const float BannerDrawDist = 340f;     // district light-pole banners
        const int MaxActiveBroken = 72;

        // Legacy static FBX prop object prefixes to hide so there is zero overlap with real GIS props
        static readonly string[] HideFbxPrefixes =
        {
            "Trees", "Street lamps", "Traffic signals", "Benches", "Bollards", "Sign poles", "Street name signs"
        };

        struct TreeItem
        {
            public Vector3 Pos;
            public float Height;
            public float Radius;
            public byte Arch;      // 0=Oak/Maple, 1=Street/Park, 2=Conifer, 3=Young ReLeaf
            public byte TintSeed;
            public float YawRad;
            public bool Broken;
            public Matrix4x4 Matrix;
            public Vector4 FoliageColor;
        }

        struct PropItem
        {
            public Vector3 Pos;
            public float YawRad;
            public byte Kind;      // 0=Light, 1=Traffic, 2=Cabinet, 3=Sign, 4=Hydrant, 5=Bench, 6=Bollard, 7=Trash/Planter, 8=Scooter, 9=Construction, 10=Cart
            public byte SubType;
            public byte Style;
            public bool Broken;
            public Matrix4x4 Matrix;
            public int MeshKey;    // index into propMeshes
            public int GlowKey;    // -1 or index into glowMeshes (lamps, R/G traffic lenses)
            public sbyte BannerKey; // -1 or index into bannerMeshes (0..4 dual ornate, 5..9 single cobra)
            public bool Tall;
            public float HitRadius;
            public float HitHeight;
            public float SpeedCost;
        }

        class SpatialCell
        {
            public Bounds Bounds;
            public readonly List<int> Trees = new List<int>();
            public readonly List<int> Props = new List<int>();
        }

        class BrokenBody
        {
            public GameObject Go;
            public float ExpireAt;
        }

        TreeItem[] trees = Array.Empty<TreeItem>();
        PropItem[] props = Array.Empty<PropItem>();
        readonly Dictionary<long, SpatialCell> cells = new Dictionary<long, SpatialCell>();
        readonly List<SpatialCell> allCells = new List<SpatialCell>();
        readonly Queue<BrokenBody> brokenQueue = new Queue<BrokenBody>();

        // Procedural meshes & materials
        Mesh[] treeTrunkMeshes;
        Mesh[] treeCanopyMeshes;
        Material trunkMat;
        Material canopyMat;

        // Prop meshes indexed by MeshKey
        // 0..3: Streetlights (0=Downtown Ornate, 1=Roadway Cobra, 2=Residential, 3=Bridge Ornate)
        // 4..7: Traffic Signals (4=MastArm, 5=MastArmCombo, 6=Pedestal, 7=Flasher)
        // 8..9: Cabinets (8=TrafficCabinet, 9=SmallCabinet)
        // 10..21: MUTCD Signs (sub 0..11) — post + textured sign plate (submesh 0=post, submesh 1=sign face)
        // 22: Fire Hydrant
        // 23: Bench
        // 24: Bollard
        // 25..27: Downtown Trash Can, Concrete Fluted Planter, Black Iron Flower Urn
        // 28: Veo E-Scooter
        // 29..31: Orange Delineator Cone, Pedestrian Barricade, Construction Barrel
        // 32..34: GARBY (Gray), CURBY (Blue), YARDBY (Green) Rolling Carts
        Mesh[] propMeshes;
        Mesh[] signFaceMeshes; // separate UV-mapped sign face per subtype (0..11) for clean instancing
        Mesh[] bannerMeshes;   // 0..4 dual ornate/bridge district banners, 5..9 single cobra banners
        Material propMetalMat;
        Material signFaceMat;
        Material bannerMat;
        Texture2D bannerAtlas;

        // Glow meshes (0=Downtown lamp globe, 1=Roadway cobra lens, 2=Residential bulb, 3=Bridge twin globes,
        //              4=Traffic NS Red, 5=Traffic NS Green, 6=Traffic EW Red, 7=Traffic EW Green, 8=Flasher amber)
        Mesh[] glowMeshes;
        Material lampGlowMat;
        Material sigRedMat, sigAmberMat, sigGreenMat;

        // Reusable GPU instancing scratch buffers (max 1023 per DrawMeshInstanced call)
        readonly Matrix4x4[] matBuf = new Matrix4x4[1023];
        readonly Vector4[] colBuf = new Vector4[1023];
        MaterialPropertyBlock mpb;

        // Per-frame bucket lists
        // One set for each way of drawing: seen with a shadow, seen past the reach of shadows, and out of view but throwing a shadow into it
        const int Passes = 3, ShadowOnly = 2;
        static readonly ShadowCastingMode[] PassShadows = { ShadowCastingMode.On, ShadowCastingMode.Off, ShadowCastingMode.ShadowsOnly };
        List<int>[][] treeBuckets, propBuckets, glowBuckets, bannerBuckets;

        ParticleSystem leafPS;
        Material particleMat;
        Camera cachedCam;
        readonly Plane[] frustumPlanes = new Plane[6];
        bool dataLoaded;
        bool reducedArea;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (Instance) return;
            var go = new GameObject("City Life Manager");
            Instance = go.AddComponent<CityLifeManager>();
            DontDestroyOnLoad(go);
        }

        void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void Start()
        {
            mpb = new MaterialPropertyBlock();
            InitMaterialsAndMeshes();
            SetupLeafParticles();
            LoadCityData();
            HideLegacyFbxProps();
            OnLightingChanged(AtmosphereController.NightFactor);
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ClearBroken();
            if (mpb != null && reducedArea != (PlayableArea.Active != null)) LoadCityData();
            else ResetBrokenFlags();
            cachedCam = null;
            HideLegacyFbxProps();
            OnLightingChanged(AtmosphereController.NightFactor);
        }

        void ClearBroken()
        {
            while (brokenQueue.Count > 0)
            {
                var b = brokenQueue.Dequeue();
                if (b.Go) Destroy(b.Go);
            }
        }

        void ResetBrokenFlags()
        {
            for (int i = 0; i < trees.Length; i++) trees[i].Broken = false;
            for (int i = 0; i < props.Length; i++) props[i].Broken = false;
        }

        void HideLegacyFbxProps()
        {
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                string n = r.name;
                for (int i = 0; i < HideFbxPrefixes.Length; i++)
                {
                    if (n.StartsWith(HideFbxPrefixes[i], StringComparison.Ordinal))
                    {
                        r.gameObject.SetActive(false);
                        break;
                    }
                }
            }
        }

        public void OnLightingChanged(float nightFactor)
        {
            if (!lampGlowMat) return;
            // Warm sodium/LED streetlight glow intensifies at Golden Hour & Dusk
            float lum = Mathf.Lerp(0.18f, 2.4f, nightFactor);
            Color baseC = Color.Lerp(new Color(0.88f, 0.86f, 0.78f), new Color(1.0f, 0.84f, 0.52f), nightFactor);
            lampGlowMat.SetColor("_Color", baseC);
            lampGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.78f, 0.36f) * lum);
        }

        // The old street trees and poles were mapped before the casino was built over those streets, so they are left out on
        // its site (the outline from casino_site.py). The casino's own trees and lamps are in casino_trees and casino_props.
        static readonly Vector2[] CasinoSite =
        {
            new(-869.5f, 322f), new(-878f, 322f), new(-878f, 325.5f), new(-891f, 325.5f), new(-891f, 346.5f), new(-996f, 346.5f),
            new(-996f, 352f), new(-982f, 392f), new(-968f, 418f), new(-952f, 442f), new(-936f, 464f), new(-918f, 484f),
            new(-897f, 503f), new(-874f, 522f), new(-850f, 541f), new(-825f, 556f), new(-800f, 571f), new(-780f, 578f),
            new(-760f, 571f), new(-748f, 556f), new(-738f, 541f), new(-715f, 540f), new(-700f, 533f), new(-643f, 531f),
            new(-643f, 470f), new(-640f, 430f), new(-633f, 398f), new(-633f, 338f), new(-633f, 324.5f), new(-614f, 323f),
            new(-606f, 316f), new(-594f, 282f), new(-583f, 245f), new(-581f, 233f), new(-598f, 227f), new(-663f, 227f),
            new(-663f, 208.5f), new(-718f, 208.5f), new(-726f, 204f), new(-731f, 196f), new(-757f, 196f), new(-763f, 208.8f),
            new(-791f, 208.8f), new(-862f, 207f), new(-862f, 216.5f), new(-864f, 229f), new(-869.5f, 235f)
        };

        static bool OnCasinoSite(float x, float z)
        {
            bool inside = false;
            for (int i = 0, j = CasinoSite.Length - 1; i < CasinoSite.Length; j = i++)
            {
                Vector2 a = CasinoSite[i], b = CasinoSite[j];
                if (a.y > z != b.y > z && x < (b.x - a.x) * (z - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        // =========================================================================
        // 1. Load compact binary trees.bytes + props.bytes from Resources/CityLife/
        // =========================================================================
        void LoadCityData()
        {
            reducedArea = PlayableArea.Active != null;
            cells.Clear();
            allCells.Clear();

            trees = Array.Empty<TreeItem>();
            foreach (bool casino in new[] { false, true })
            {
                var treeAsset = Resources.Load<TextAsset>(casino ? "CityLife/casino_trees" : "CityLife/trees");
                if (!treeAsset) continue;
                using var ms = new MemoryStream(treeAsset.bytes);
                using var br = new BinaryReader(ms);
                var magic = br.ReadBytes(4);
                if (magic.Length == 4 && magic[0] == 'C' && magic[1] == 'R' && magic[2] == 'T' && magic[3] == 'R')
                {
                    int count = (int)br.ReadUInt32();
                    int kept = trees.Length;
                    Array.Resize(ref trees, kept + count);
                    for (int i = 0; i < count; i++)
                    {
                        float x = br.ReadSingle();
                        float y = br.ReadSingle();
                        float z = br.ReadSingle();
                        float h = br.ReadSingle();
                        float rad = br.ReadSingle();
                        byte arch = br.ReadByte();
                        byte tint = br.ReadByte();
                        br.ReadByte();
                        br.ReadByte();

                        if (!PlayableArea.Contains(x, z) || (!casino && OnCasinoSite(x, z))) continue;

                        // Leave room for the Five Seasons steel loops and adjacent tree canopies.
                        const float clearance = 12f;
                        float dx = x - FiveSeasonsTree.Position.x;
                        float dz = z - FiveSeasonsTree.Position.z;
                        if (dx * dx + dz * dz < clearance * clearance) continue;

                        float yaw = (tint / 255f) * Mathf.PI * 2f;
                        var pos = new Vector3(x, y, z);

                        var treeScale = TreeScale(ref arch, ref h, rad);
                        trees[kept] = new TreeItem
                        {
                            Pos = pos,
                            Height = h,
                            Radius = rad,
                            Arch = (byte)Mathf.Min(arch, 3),
                            TintSeed = tint,
                            YawRad = yaw,
                            Matrix = Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f), treeScale),
                            FoliageColor = ComputeTreeTint(arch, tint)
                        };
                        GetOrCreateCell(pos).Trees.Add(kept);
                        kept++;
                    }
                    Array.Resize(ref trees, kept);
                }
            }

            props = Array.Empty<PropItem>();
            foreach (bool casino in new[] { false, true })
            {
                var propAsset = Resources.Load<TextAsset>(casino ? "CityLife/casino_props" : "CityLife/props");
                if (!propAsset) continue;
                using var ms = new MemoryStream(propAsset.bytes);
                using var br = new BinaryReader(ms);
                var magic = br.ReadBytes(4);
                if (magic.Length == 4 && magic[0] == 'C' && magic[1] == 'R' && magic[2] == 'P' && magic[3] == 'R')
                {
                    int count = (int)br.ReadUInt32();
                    int kept = props.Length;
                    Array.Resize(ref props, kept + count);
                    for (int i = 0; i < count; i++)
                    {
                        float x = br.ReadSingle();
                        float y = br.ReadSingle();
                        float z = br.ReadSingle();
                        float yaw = br.ReadSingle();
                        byte kind = br.ReadByte();
                        byte sub = br.ReadByte();
                        byte style = br.ReadByte();
                        br.ReadByte();

                        if (!PlayableArea.Contains(x, z) || (!casino && OnCasinoSite(x, z))) continue;

                        var pos = new Vector3(x, y, z);
                        int meshKey = ResolvePropMeshKey(kind, sub);
                        int glowKey = ResolveGlowKey(kind, sub, yaw);
                        sbyte bannerKey = ResolveBannerKey(kind, sub, pos);
                        bool tall = (kind == 0 || kind == 1);
                        float hr = kind == 2 ? 0.85f : kind == 5 ? 1.0f : 0.55f;
                        float hh = kind == 0 ? 7.5f : kind == 1 ? 7.5f : kind == 3 ? 2.8f : kind == 2 ? 1.6f : 1.0f;
                        float sc = kind == 3 ? 0.35f : kind == 6 ? 0.45f : kind == 4 ? 1.4f : kind == 5 ? 0.8f : 2.8f;

                        props[kept] = new PropItem
                        {
                            Pos = pos,
                            YawRad = yaw,
                            Kind = kind,
                            SubType = sub,
                            Style = style,
                            Matrix = Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f), Vector3.one),
                            MeshKey = meshKey,
                            GlowKey = glowKey,
                            BannerKey = bannerKey,
                            Tall = tall,
                            HitRadius = hr,
                            HitHeight = hh,
                            SpeedCost = sc
                        };
                        GetOrCreateCell(pos).Props.Add(kept);
                        kept++;
                    }
                    Array.Resize(ref props, kept);
                }
            }

            int basePropCount = props.Length;
            int flavorCount = GeneratePack1FlavorProps();
            dataLoaded = trees.Length > 0 || props.Length > 0;
            Debug.Log($"[CityLife] Loaded {trees.Length} real-life Cedar Rapids trees & {basePropCount} GIS street props + {flavorCount} Pack 1 flavor props ({props.Length} total) across {allCells.Count} spatial cells.");
        }

        static Vector4 ComputeTreeTint(byte arch, byte seed)
        {
            float t = seed / 255f;
            float t2 = ((seed * 73 + 19) % 255) / 255f;
            if (arch == 2) // Conifer / Blue Spruce / White Pine
                return new Vector4(Mathf.Lerp(0.76f, 0.94f, t), Mathf.Lerp(0.86f, 1.02f, t2), Mathf.Lerp(0.82f, 1.04f, t), 1f);
            if (arch == 3) // Young ReLeaf Sapling (fresh bright summer green)
                return new Vector4(Mathf.Lerp(0.92f, 1.12f, t), Mathf.Lerp(0.96f, 1.12f, t2), Mathf.Lerp(0.78f, 0.94f, t), 1f);
            if (arch == 0) // Mature Bur Oak / Silver Maple (rich deep Midwest canopy)
                return new Vector4(Mathf.Lerp(0.82f, 1.06f, t), Mathf.Lerp(0.84f, 1.04f, t2), Mathf.Lerp(0.74f, 0.92f, t), 1f);
            // Street / Park Linden / Maple
            return new Vector4(Mathf.Lerp(0.86f, 1.10f, t), Mathf.Lerp(0.88f, 1.08f, t2), Mathf.Lerp(0.74f, 0.92f, t), 1f);
        }

        static int ResolvePropMeshKey(byte kind, byte sub)
        {
            switch (kind)
            {
                case 0: return Mathf.Clamp(sub, 0, 3);               // 0..3 Streetlights
                case 1: return 4 + Mathf.Clamp(sub, 0, 3);           // 4..7 Traffic Signals
                case 2: return 8 + Mathf.Clamp(sub, 0, 1);           // 8..9 Cabinets
                case 3: return 10 + Mathf.Clamp(sub, 0, 11);         // 10..21 MUTCD Signs
                case 4: return 22;                                   // Fire Hydrant
                case 5: return 23;                                   // Bench
                case 7: return 25 + Mathf.Clamp(sub, 0, 2);          // 25..27 Trash Can / Planters
                case 8: return 28;                                   // 28 Veo E-Scooter
                case 9: return 29 + Mathf.Clamp(sub, 0, 2);          // 29..31 Construction Kit
                case 10: return 32 + Mathf.Clamp(sub, 0, 2);         // 32..34 GARBY / CURBY / YARDBY
                default: return 24;                                  // Bollard
            }
        }

        static int ResolveGlowKey(byte kind, byte sub, float yawRad)
        {
            if (kind == 0) return Mathf.Clamp(sub, 0, 3); // 0..3 Lamp globes
            if (kind == 1)
            {
                if (sub == 0 || sub == 1)
                {
                    // Group mast arms by axis (N-S vs E-W) so intersections cycle opposing Red/Green!
                    float c = Mathf.Abs(Mathf.Cos(yawRad));
                    return c > 0.707f ? 4 : 5; // 4 = Axis A, 5 = Axis B
                }
                if (sub == 3) return 6; // Amber flasher
            }
            return -1;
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
                        new Vector3((cx + 0.5f) * CellSize, pos.y + 8f, (cz + 0.5f) * CellSize),
                        new Vector3(CellSize + 14f, 52f, CellSize + 14f))
                };
                cells[k] = cell;
                allCells.Add(cell);
            }
            return cell;
        }

        // =========================================================================
        // 2. Render loop: Frustum + Distance Culling + GPU Instancing
        // =========================================================================
        public static Vector3 TreeScale(ref byte arch, ref float h, float rad)
        {
            // Guard against LiDAR wall-hit artifacts next to tall downtown buildings (tall & super skinny)
            if (arch != 2 && h > 10.5f && rad < h * 0.28f)
            {
                h = Mathf.Clamp(rad * 3.1f, 5.2f, 8.6f);
                arch = 3;
            }

            // Enforce natural Midwest tree proportions so no tree ever stretches into a skinny pencil
            float sx, sy;
            if (arch == 2) // Conifer / Spruce
            {
                sy = Mathf.Clamp(h / 9.2f, 0.50f, 2.25f);
                sx = Mathf.Clamp(rad / 2.5f, sy * 0.68f, sy * 1.15f);
            }
            else if (arch == 3) // Young ReLeaf street tree
            {
                sy = Mathf.Clamp(h / 6.2f, 0.55f, 1.35f);
                sx = Mathf.Clamp(rad / 2.1f, sy * 0.78f, sy * 1.22f);
            }
            else if (arch == 0) // Mature Broad Shade Tree (Bur Oak / Silver Maple)
            {
                sy = Mathf.Clamp(h / 9.6f, 0.75f, 2.20f);
                sx = Mathf.Clamp(rad / 3.9f, sy * 0.80f, sy * 1.28f);
            }
            else // Street / Park Tree (Linden / Maple / Locust)
            {
                sy = Mathf.Clamp(h / 8.8f, 0.65f, 1.85f);
                sx = Mathf.Clamp(rad / 3.1f, sy * 0.78f, sy * 1.22f);
            }

            return new Vector3(sx, sy, sx);
        }

        void Update()
        {
            if (!dataLoaded) return;
            if (!cachedCam || !cachedCam.isActiveAndEnabled) cachedCam = Camera.main;
            if (!cachedCam) return;

            // Prune expired fallen props
            while (brokenQueue.Count > 0 && Time.time >= brokenQueue.Peek().ExpireAt)
            {
                var old = brokenQueue.Dequeue();
                if (old.Go) Destroy(old.Go);
            }

            if (!SystemInfo.supportsInstancing) return;
            Vector3 camPos = cachedCam.transform.position;
            GeometryUtility.CalculateFrustumPlanes(cachedCam, frustumPlanes);

            for (int pass = 0; pass < Passes; pass++)
            {
                foreach (var list in treeBuckets[pass]) list.Clear();
                foreach (var list in propBuckets[pass]) list.Clear();
                foreach (var list in glowBuckets[pass]) list.Clear();
                foreach (var list in bannerBuckets[pass]) list.Clear();
            }

            float treeSq = TreeDrawDist * TreeDrawDist;
            float tallSq = TallPropDrawDist * TallPropDrawDist;
            float smallSq = SmallPropDrawDist * SmallPropDrawDist;
            float bannerSq = BannerDrawDist * BannerDrawDist;
            var sun = RenderSettings.sun;
            float shadowReach = sun && sun.shadows != LightShadows.None && QualitySettings.shadows != ShadowQuality.Disable ? QualitySettings.shadowDistance : 0;
            Vector3 light = sun ? sun.transform.forward : Vector3.down;

            for (int c = 0; c < allCells.Count; c++)
            {
                var cell = allCells[c];
                Vector3 diff = cell.Bounds.center - camPos;
                float dSq = diff.x * diff.x + diff.z * diff.z;
                if (dSq > treeSq) continue;
                bool shadowed = cell.Bounds.SqrDistance(camPos) < shadowReach * shadowReach;
                int pass = shadowed ? 0 : 1;
                if (!GeometryUtility.TestPlanesAABB(frustumPlanes, cell.Bounds))
                {
                    if (!shadowed || !GeometryUtility.TestPlanesAABB(frustumPlanes, WithShadow(cell.Bounds, light, shadowReach))) continue;
                    pass = ShadowOnly;
                }

                var cTrees = cell.Trees;
                for (int i = 0; i < cTrees.Count; i++)
                {
                    int idx = cTrees[i];
                    if (!trees[idx].Broken) treeBuckets[pass][trees[idx].Arch].Add(idx);
                }

                if (dSq <= tallSq)
                {
                    bool drawSmall = dSq <= smallSq;
                    bool drawBanner = dSq <= bannerSq;
                    var cProps = cell.Props;
                    for (int i = 0; i < cProps.Count; i++)
                    {
                        int idx = cProps[i];
                        ref var p = ref props[idx];
                        if (p.Broken) continue;
                        if (!p.Tall && !drawSmall) continue;
                        propBuckets[pass][p.MeshKey].Add(idx);
                        if (p.GlowKey >= 0) glowBuckets[pass][p.GlowKey].Add(idx);
                        if (p.BannerKey >= 0 && drawBanner) bannerBuckets[pass][p.BannerKey].Add(idx);
                    }
                }
            }

            for (int pass = 0; pass < Passes; pass++) DrawCity(treeBuckets[pass], propBuckets[pass], glowBuckets[pass], bannerBuckets[pass], PassShadows[pass]);
        }

        // The box and the ground its shadow can fall on
        static Bounds WithShadow(Bounds b, Vector3 light, float reach)
        {
            Vector3 along = light * Mathf.Min(reach, b.size.y / Mathf.Max(.05f, -light.y));
            Vector3 min = b.min + along, max = b.max + along;
            b.Encapsulate(min);
            b.Encapsulate(max);
            return b;
        }

        void DrawCity(List<int>[] treeSets, List<int>[] propSets, List<int>[] glowSets, List<int>[] bannerSets, ShadowCastingMode shadows)
        {
            // Draw instanced trees (trunk + vertex-AO tinted foliage)
            for (int a = 0; a < 4; a++)
            {
                var list = treeSets[a];
                int n = list.Count;
                for (int start = 0; start < n; start += 1023)
                {
                    int batch = Mathf.Min(1023, n - start);
                    for (int j = 0; j < batch; j++)
                    {
                        ref var tr = ref trees[list[start + j]];
                        matBuf[j] = tr.Matrix;
                        colBuf[j] = tr.FoliageColor;
                    }
                    Graphics.DrawMeshInstanced(treeTrunkMeshes[a], 0, trunkMat, matBuf, batch, null, shadows);
                    mpb.Clear();
                    mpb.SetVectorArray("_Color", colBuf);
                    Graphics.DrawMeshInstanced(treeCanopyMeshes[a], 0, canopyMat, matBuf, batch, mpb, shadows);
                }
            }

            // Draw instanced street props
            for (int k = 0; k < propSets.Length; k++)
            {
                var list = propSets[k];
                int n = list.Count;
                if (n == 0) continue;
                bool isSign = (k >= 10 && k <= 21);
                Mesh signFace = isSign ? signFaceMeshes[k - 10] : null;
                for (int start = 0; start < n; start += 1023)
                {
                    int batch = Mathf.Min(1023, n - start);
                    for (int j = 0; j < batch; j++) matBuf[j] = props[list[start + j]].Matrix;
                    Graphics.DrawMeshInstanced(propMeshes[k], 0, propMetalMat, matBuf, batch, null, shadows);
                    if (signFace) Graphics.DrawMeshInstanced(signFace, 0, signFaceMat, matBuf, batch, null, shadows);
                }
            }

            // Draw glowing streetlight bulbs & live cycling R/Y/G traffic signals!
            // 28-second cycle: 0..11s A=Green/B=Red, 11..14s A=Amber/B=Red, 14..25s A=Red/B=Green, 25..28s A=Red/B=Amber
            float phase = SessionManager.Clock % 28f;
            Material matA = phase < 11f ? sigGreenMat : phase < 14f ? sigAmberMat : sigRedMat;
            Material matB = (phase >= 14f && phase < 25f) ? sigGreenMat : (phase >= 25f) ? sigAmberMat : sigRedMat;
            bool flashOn = ((int)(SessionManager.Clock * 2.2f) & 1) == 0;

            for (int g = 0; g < glowSets.Length; g++)
            {
                var list = glowSets[g];
                int n = list.Count;
                if (n == 0) continue;
                if (g == 6 && !flashOn) continue;
                Material gm = g <= 3 ? lampGlowMat : g == 4 ? matA : g == 5 ? matB : sigAmberMat;
                Mesh mesh = g == 4 ? glowMeshes[phase < 11f ? 4 : phase < 14f ? 5 : 6]
                          : g == 5 ? glowMeshes[(phase >= 14f && phase < 25f) ? 4 : phase >= 25f ? 5 : 6]
                          : g == 6 ? glowMeshes[7]
                          : glowMeshes[g];
                for (int start = 0; start < n; start += 1023)
                {
                    int batch = Mathf.Min(1023, n - start);
                    for (int j = 0; j < batch; j++) matBuf[j] = props[list[start + j]].Matrix;
                    Graphics.DrawMeshInstanced(mesh, 0, gm, matBuf, batch, null, shadows);
                }
            }

            // Draw district light-pole banners
            if (bannerMat)
            {
                for (int b = 0; b < bannerSets.Length; b++)
                {
                    var list = bannerSets[b];
                    int n = list.Count;
                    if (n == 0) continue;
                    Mesh bm = bannerMeshes[b];
                    if (!bm) continue;
                    for (int start = 0; start < n; start += 1023)
                    {
                        int batch = Mathf.Min(1023, n - start);
                        for (int j = 0; j < batch; j++) matBuf[j] = props[list[start + j]].Matrix;
                        Graphics.DrawMeshInstanced(bm, 0, bannerMat, matBuf, batch, null, shadows);
                    }
                }
            }
        }

        readonly Dictionary<Mesh, Vector3[]> edges = new Dictionary<Mesh, Vector3[]>();

        // The edges of a street light or signal, two points each
        Vector3[] Edges(Mesh mesh)
        {
            if (edges.TryGetValue(mesh, out var found)) return found;
            var v = mesh.vertices;
            var t = mesh.triangles;
            var list = new List<Vector3>();
            for (int i = 0; i < t.Length; i += 3)
                for (int k = 0; k < 3; k++) { list.Add(v[t[i + k]]); list.Add(v[t[i + (k + 1) % 3]]); }
            return edges[mesh] = list.ToArray();
        }

        /// <summary>Whether a standing street light or signal, its arm included, reaches into this box.</summary>
        public bool Touches(Vector3 middle, Quaternion turn, Vector3 half, out Vector3 at)
        {
            at = default;
            if (!dataLoaded) return false;
            const float reach = 9;                                                // m: the longest arm
            var toBox = Matrix4x4.TRS(middle, turn, Vector3.one).inverse;
            for (int cx = Mathf.FloorToInt((middle.x - reach) / CellSize); cx <= Mathf.FloorToInt((middle.x + reach) / CellSize); cx++)
                for (int cz = Mathf.FloorToInt((middle.z - reach) / CellSize); cz <= Mathf.FloorToInt((middle.z + reach) / CellSize); cz++)
                {
                    if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;
                    foreach (int idx in cell.Props)
                    {
                        ref var p = ref props[idx];
                        if (p.Broken || !p.Tall) continue;
                        float dx = p.Pos.x - middle.x, dz = p.Pos.z - middle.z;
                        if (dx * dx + dz * dz > reach * reach) continue;
                        var m = toBox * p.Matrix;
                        var e = Edges(propMeshes[p.MeshKey]);
                        for (int i = 0; i < e.Length; i += 2)
                        {
                            Vector3 a = m.MultiplyPoint3x4(e[i]), b = m.MultiplyPoint3x4(e[i + 1]);
                            if (!Crosses(a, b, half)) continue;
                            at = p.Matrix.MultiplyPoint3x4((e[i] + e[i + 1]) / 2);
                            return true;
                        }
                    }
                }
            return false;
        }

        static bool Crosses(Vector3 a, Vector3 b, Vector3 half)
        {
            float from = 0, to = 1;
            for (int k = 0; k < 3; k++)
            {
                float d = b[k] - a[k];
                if (Mathf.Abs(d) < 1e-6f) { if (Mathf.Abs(a[k]) > half[k]) return false; continue; }
                float s = (-half[k] - a[k]) / d, t = (half[k] - a[k]) / d;
                from = Mathf.Max(from, Mathf.Min(s, t));
                to = Mathf.Min(to, Mathf.Max(s, t));
                if (from > to) return false;
            }
            return true;
        }

        // =========================================================================
        // 3. Breakaway Physics: Rally Car Collision & Explosive Blast Waves
        // =========================================================================
        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.CityLifeManager);
#endif
            if (SessionManager.IsReplica) return;
            if (!dataLoaded) return;
            for (int c = 0; c < RallyCar.All.Count; c++)
            {
                var car = RallyCar.All[c];
                if (!car || !car.gameObject.activeInHierarchy) continue;
                var rb = car.GetComponent<Rigidbody>();
                if (!rb) continue;

                Vector3 vel = rb.linearVelocity;
                float speed = new Vector3(vel.x, 0f, vel.z).magnitude;
                if (speed < 2.2f) continue;

                Vector3 pos = rb.position + vel * Time.fixedDeltaTime;
                int cx0 = Mathf.FloorToInt((pos.x - 3f) / CellSize);
                int cx1 = Mathf.FloorToInt((pos.x + 3f) / CellSize);
                int cz0 = Mathf.FloorToInt((pos.z - 3f) / CellSize);
                int cz1 = Mathf.FloorToInt((pos.z + 3f) / CellSize);

                for (int cx = cx0; cx <= cx1; cx++)
                for (int cz = cz0; cz <= cz1; cz++)
                {
                    if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;

                    // Check breakaway street props
                    for (int i = 0; i < cell.Props.Count; i++)
                    {
                        int idx = cell.Props[i];
                        ref var p = ref props[idx];
                        if (p.Broken) continue;
                        if (Mathf.Abs(pos.y - p.Pos.y) > 2.6f) continue;
                        float dx = pos.x - p.Pos.x, dz = pos.z - p.Pos.z;
                        float hitR = 1.35f + p.HitRadius;
                        if (dx * dx + dz * dz > hitR * hitR) continue;

                        BreakProp(idx, vel * 1.15f + Vector3.up * Mathf.Clamp(speed * 0.22f, 2f, 6.5f));
                        if (p.Tall && Campaign.Load && Campaign.Load.gameObject == car.gameObject) Campaign.Load.Knock(p.Pos);
                        Vector3 dir = new Vector3(vel.x, 0f, vel.z).normalized;
                        rb.linearVelocity -= dir * Mathf.Min(p.SpeedCost, speed * 0.45f);
                        if (CameraShake.Instance) CameraShake.Instance.Shake(Mathf.Clamp(p.SpeedCost * 0.08f, 0.06f, 0.28f), p.Pos);
                        if (GameAudio.Instance) GameAudio.Instance.Rubble(p.Pos, 180f * p.SpeedCost * speed);
                    }

                    // Check trees
                    for (int i = 0; i < cell.Trees.Count; i++)
                    {
                        int idx = cell.Trees[i];
                        ref var tr = ref trees[idx];
                        if (tr.Broken) continue;
                        if (Mathf.Abs(pos.y - tr.Pos.y) > 2.8f) continue;
                        float dx = pos.x - tr.Pos.x, dz = pos.z - tr.Pos.z;
                        float trunkR = tr.Height > 11f ? 0.55f : 0.35f;
                        float hitR = 1.35f + trunkR;
                        if (dx * dx + dz * dz > hitR * hitR) continue;

                        bool canSnap = (tr.Height < 10.5f && speed > 5.5f) || (speed > 14.5f);
                        if (canSnap)
                        {
                            BreakTree(idx, vel * 0.85f + Vector3.up * 3.5f);
                            Vector3 dir = new Vector3(vel.x, 0f, vel.z).normalized;
                            float cost = tr.Height < 8f ? 2.2f : 5.5f;
                            rb.linearVelocity -= dir * Mathf.Min(cost, speed * 0.55f);
                            if (CameraShake.Instance) CameraShake.Instance.Shake(0.28f, tr.Pos);
                            if (GameAudio.Instance) GameAudio.Instance.Rubble(tr.Pos, 500f * speed);
                        }
                        else
                        {
                            // Heavy mature oak trunk bounces/stops low-speed hit & shakes leaves loose!
                            Vector3 away = new Vector3(dx, 0f, dz).normalized;
                            rb.linearVelocity = Vector3.Reflect(vel * 0.35f, away);
                            EmitLeaves(tr.Pos + Vector3.up * (tr.Height * 0.55f), tr.Radius * 0.7f, tr.FoliageColor, 14);
                            if (CameraShake.Instance) CameraShake.Instance.Shake(0.22f, tr.Pos);
                        }
                    }
                }
            }
        }

        public void Blast(Vector3 center, float radius, float pushSpeed, bool summit = false)
        {
            CedarRally.FlockCameras.Blast(center, radius, pushSpeed);             // each client's own, so clients too
            if (SessionManager.IsReplica) return;
            CedarRally.DirtSite.Blast(center, radius, pushSpeed);
            if (ParkedCarManager.Instance) ParkedCarManager.Instance.Blast(center, radius, pushSpeed);
            if (Pack3FlavorManager.Instance) Pack3FlavorManager.Instance.Blast(center, radius, pushSpeed);
            CedarRally.YardProps.Blast(center, radius, pushSpeed);
            if (!dataLoaded) return;
            float reach = radius * 1.45f;
            float reachSq = reach * reach;
            int cx0 = Mathf.FloorToInt((center.x - reach) / CellSize);
            int cx1 = Mathf.FloorToInt((center.x + reach) / CellSize);
            int cz0 = Mathf.FloorToInt((center.z - reach) / CellSize);
            int cz1 = Mathf.FloorToInt((center.z + reach) / CellSize);

            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                if (!cells.TryGetValue(CellKey(cx, cz), out var cell)) continue;

                for (int i = 0; i < cell.Props.Count; i++)
                {
                    int idx = cell.Props[i];
                    ref var p = ref props[idx];
                    if (p.Broken || (summit && p.Kind == 4)) continue;
                    Vector3 d = p.Pos - center;
                    if (d.sqrMagnitude > reachSq) continue;
                    float dist = Mathf.Sqrt(d.sqrMagnitude);
                    float f = 1f - dist / reach;
                    Vector3 dir = dist > 0.1f ? d / dist : Vector3.forward;
                    BreakProp(idx, (dir + Vector3.up * 0.65f) * (pushSpeed * 0.9f * f));
                }

                for (int i = 0; i < cell.Trees.Count; i++)
                {
                    int idx = cell.Trees[i];
                    ref var tr = ref trees[idx];
                    if (tr.Broken) continue;
                    Vector3 d = tr.Pos - center;
                    if (d.sqrMagnitude > reachSq) continue;
                    float dist = Mathf.Sqrt(d.sqrMagnitude);
                    float f = 1f - dist / reach;
                    Vector3 dir = dist > 0.1f ? d / dist : Vector3.forward;
                    BreakTree(idx, (dir + Vector3.up * 0.55f) * (pushSpeed * 0.75f * f));
                }
            }
        }

        internal System.Collections.IEnumerator SummitHydrants(Vector3 origin)
        {
            var hits = new List<(float range, int index)>();
            for (int i = 0; i < props.Length; ++i)
            {
                if (props[i].Kind != 4 || props[i].Broken) continue;
                float range = Vector3.Distance(origin, props[i].Pos);
                if (range <= 1000) hits.Add((range, i));
            }
            hits.Sort((a, b) => a.range.CompareTo(b.range));
            float start = Time.time;
            int remaining = 4;
            foreach (var hit in hits)
            {
                while (remaining == 0 || Time.time - start < hit.range / 200f)
                {
                    yield return null;
                    remaining = 4;
                }
                if (props[hit.index].Broken) continue;
                var p = props[hit.index].Pos;
                // Only nearby casings need rigidbodies. All outlets follow the wave.
                if (hit.range < 125)
                    BreakProp(hit.index, (p - origin).normalized * 10 + Vector3.up * 9, true);
                else
                {
                    props[hit.index].Broken = true;
                    StructuralReplication.City(hit.index, false, null);
                }
                SummitAftermath.Geyser(p);
                --remaining;
            }
        }

        internal bool Ready => dataLoaded;

        internal bool BreakNearestProp(Vector3 center, float maxRadius, out Vector3 propPos)
        {
            propPos = default;
            if (!dataLoaded || props == null) return false;
            int best = -1;
            float bestSq = maxRadius * maxRadius;
            for (int i = 0; i < props.Length; i++)
            {
                if (props[i].Broken) continue;
                float sq = (props[i].Pos - center).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            if (best < 0) return false;
            propPos = props[best].Pos;
            BreakProp(best, Vector3.up * 5f + Vector3.right * 3f);
            return true;
        }

        internal void ReplicaObject(int idx, bool tree, bool expired, float age)
        {
            if (!dataLoaded) return;
            if (tree)
            {
                if (trees == null || idx < 0 || idx >= trees.Length || trees[idx].Broken) return;
                if (expired) trees[idx].Broken = true;
                else BreakTree(idx, Vector3.zero);
            }
            else
            {
                if (props == null || idx < 0 || idx >= props.Length || props[idx].Broken) return;
                if (expired) props[idx].Broken = true;
                else BreakProp(idx, Vector3.zero, age > 19f);
            }
        }

        void BreakProp(int idx, Vector3 launchVel, bool summit = false)
        {
            ref var p = ref props[idx];
            p.Broken = true;

            // Fire Hydrant broken -> erupt a real 12 m pressurized water geyser!
            if (!summit && p.Kind == 4) SpawnHydrantGeyser(p.Pos);
            else if (p.Kind == 7 && p.SubType >= 1)
                EmitLeaves(p.Pos + Vector3.up * 0.72f, 0.55f, new Vector4(0.95f, 1.05f, 0.85f, 1f), 14);
            else if ((p.Kind == 7 && p.SubType == 0) || p.Kind == 10)
                EmitPack1CartBurst(p.Pos, p.Kind, p.SubType);

            var go = new GameObject("BrokenProp");
            go.transform.SetPositionAndRotation(p.Pos, Quaternion.Euler(0f, p.YawRad * Mathf.Rad2Deg, 0f));
            go.AddComponent<MeshFilter>().sharedMesh = propMeshes[p.MeshKey];
            go.AddComponent<MeshRenderer>().sharedMaterial = propMetalMat;

            if (p.Kind == 3)
            {
                var face = new GameObject("Face");
                face.transform.SetParent(go.transform, false);
                face.AddComponent<MeshFilter>().sharedMesh = signFaceMeshes[Mathf.Clamp(p.SubType, 0, 11)];
                face.AddComponent<MeshRenderer>().sharedMaterial = signFaceMat;
            }
            if (p.BannerKey >= 0 && bannerMat != null && bannerMeshes != null && p.BannerKey < bannerMeshes.Length)
            {
                var ban = new GameObject("Banner");
                ban.transform.SetParent(go.transform, false);
                ban.AddComponent<MeshFilter>().sharedMesh = bannerMeshes[p.BannerKey];
                ban.AddComponent<MeshRenderer>().sharedMaterial = bannerMat;
            }

            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, p.HitHeight * 0.5f, 0f);
            col.size = new Vector3(p.HitRadius * 0.9f, p.HitHeight, p.HitRadius * 0.9f);

            var rb = go.AddComponent<Rigidbody>();
            float mass = p.Tall ? 180f : 35f;
            float tumble = 5.5f;
            float randSpin = 3.5f;
            Vector3 vel = launchVel;
            if (p.Kind == 8)
            {
                mass = 14f;
                vel = launchVel * 1.25f + Vector3.up * 1.8f;
                tumble = 8.5f;
                randSpin = 5.2f;
            }
            else if (p.Kind == 9)
            {
                mass = p.SubType == 0 ? 8f : p.SubType == 2 ? 12f : 18f;
                if (p.SubType == 0 || p.SubType == 2) vel = launchVel * 1.3f + Vector3.up * 2.2f;
                tumble = 9.0f;
                randSpin = 5.5f;
            }
            else if (p.Kind == 10)
            {
                mass = 15f;
                vel = launchVel * 1.15f;
                tumble = 7.0f;
                randSpin = 4.5f;
            }
            else if (p.Kind == 7)
            {
                mass = p.SubType == 0 ? 28f : 58f;
            }
            rb.mass = mass;
            rb.linearVelocity = vel;
            Vector3 axisDir = vel.sqrMagnitude > 1e-4f ? vel.normalized : Vector3.forward;
            rb.angularVelocity = Vector3.Cross(Vector3.up, axisDir) * tumble + UnityEngine.Random.insideUnitSphere * randSpin;

            EnqueueBroken(go, 24f);
            StructuralReplication.City(idx, false, go);
        }

        void BreakTree(int idx, Vector3 launchVel)
        {
            ref var tr = ref trees[idx];
            tr.Broken = true;

            EmitLeaves(tr.Pos + Vector3.up * (tr.Height * 0.6f), tr.Radius * 0.85f, tr.FoliageColor, 28);

            var go = new GameObject("BrokenTree");
            go.transform.SetPositionAndRotation(tr.Pos, Quaternion.Euler(0f, tr.YawRad * Mathf.Rad2Deg, 0f));
            go.transform.localScale = tr.Matrix.lossyScale;

            var trunkGo = new GameObject("Trunk");
            trunkGo.transform.SetParent(go.transform, false);
            trunkGo.AddComponent<MeshFilter>().sharedMesh = treeTrunkMeshes[tr.Arch];
            trunkGo.AddComponent<MeshRenderer>().sharedMaterial = trunkMat;

            var canGo = new GameObject("Canopy");
            canGo.transform.SetParent(go.transform, false);
            canGo.AddComponent<MeshFilter>().sharedMesh = treeCanopyMeshes[tr.Arch];
            var cr = canGo.AddComponent<MeshRenderer>();
            cr.sharedMaterial = canopyMat;
            var b = new MaterialPropertyBlock();
            b.SetColor("_Color", tr.FoliageColor);
            cr.SetPropertyBlock(b);

            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 3.8f, 0f);
            col.size = new Vector3(1.2f, 7.2f, 1.2f);

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = Mathf.Clamp(tr.Height * 35f, 120f, 900f);
            rb.linearVelocity = launchVel;
            rb.angularVelocity = Vector3.Cross(Vector3.up, launchVel.normalized) * 2.8f + UnityEngine.Random.insideUnitSphere * 1.4f;

            EnqueueBroken(go, 28f);
            StructuralReplication.City(idx, true, go);
        }

        void EnqueueBroken(GameObject go, float lifetime)
        {
            while (brokenQueue.Count >= MaxActiveBroken)
            {
                var old = brokenQueue.Dequeue();
                if (old.Go) Destroy(old.Go);
            }
            brokenQueue.Enqueue(new BrokenBody { Go = go, ExpireAt = Time.time + lifetime });
        }

        void SpawnHydrantGeyser(Vector3 pos)
        {
            var go = new GameObject("HydrantGeyser");
            go.transform.position = pos + Vector3.up * 0.18f;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 16f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(11.5f, 16.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.72f);
            main.startColor = new Color(0.88f, 0.95f, 1.0f, 0.85f);
            main.gravityModifier = 1.25f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 320;

            var em = ps.emission;
            em.rateOverTime = 95f;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 7.5f;
            sh.radius = 0.09f;
            sh.rotation = new Vector3(-90f, 0f, 0f);

            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.45f, 1f, 1.8f));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.9f, 0.96f, 1f), 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.65f, 0.6f), new GradientAlphaKey(0f, 1f) }
            );
            col.color = grad;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = particleMat;
            r.maxParticleSize = 0.45f;
            Destroy(go, 19f);
        }

        void SetupLeafParticles()
        {
            particleMat = RiverPhysics.CreateSoftParticleMat();
            var go = new GameObject("Leaf Burst Emitter");
            go.transform.SetParent(transform, false);
            leafPS = go.AddComponent<ParticleSystem>();
            var main = leafPS.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 1000;
            main.gravityModifier = 0.22f;
            var em = leafPS.emission; em.enabled = false;
            var sh = leafPS.shape; sh.enabled = false;
            var drag = leafPS.limitVelocityOverLifetime;
            drag.enabled = true; drag.limit = 2.2f; drag.dampen = 0.12f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = particleMat;
            r.maxParticleSize = 0.35f;
        }

        void EmitLeaves(Vector3 center, float radius, Vector4 tint, int count)
        {
            if (!leafPS) return;
            Color c = new Color(0.28f * tint.x, 0.46f * tint.y, 0.19f * tint.z, 0.92f);
            for (int i = 0; i < count; i++)
            {
                Vector3 off = UnityEngine.Random.insideUnitSphere * radius;
                leafPS.Emit(new ParticleSystem.EmitParams
                {
                    position = center + off,
                    velocity = off.normalized * UnityEngine.Random.Range(1.5f, 5.5f) + Vector3.up * UnityEngine.Random.Range(1.2f, 3.8f),
                    startSize = UnityEngine.Random.Range(0.22f, 0.52f),
                    startLifetime = UnityEngine.Random.Range(1.2f, 2.6f),
                    startColor = c,
                    rotation = UnityEngine.Random.Range(0f, 360f)
                }, 1);
            }
        }

        // =========================================================================
        // 4. Procedural Real-Life Meshes & Materials
        // =========================================================================
        void InitMaterialsAndMeshes()
        {
            var resMat = Resources.Load<Material>("CityLife/CityLifeInstanced");
            Shader instShader = (resMat && resMat.shader) ? resMat.shader : (Shader.Find("CRBoom/CityLifeInstanced") ?? Shader.Find("Standard"));
            var resFol = Resources.Load<Material>("CityLife/CityLifeFoliage");
            Shader folShader = (resFol && resFol.shader) ? resFol.shader : (Shader.Find("CRBoom/CityLifeFoliage") ?? instShader);

            trunkMat = new Material(instShader) { enableInstancing = true };
            trunkMat.SetFloat("_Glossiness", 0.06f);
            trunkMat.SetFloat("_Metallic", 0.0f);

            canopyMat = new Material(folShader) { enableInstancing = true };
            var leafAtlas = Resources.Load<Texture2D>("CityLife/foliage_leaves");
            if (leafAtlas) canopyMat.mainTexture = leafAtlas;
            if (canopyMat.HasProperty("_Cutoff")) canopyMat.SetFloat("_Cutoff", 0.40f);
            if (canopyMat.HasProperty("_WindStrength")) canopyMat.SetFloat("_WindStrength", 0.08f);

            propMetalMat = new Material(instShader) { enableInstancing = true };
            propMetalMat.SetFloat("_Glossiness", 0.42f);
            propMetalMat.SetFloat("_Metallic", 0.35f);

            signFaceMat = new Material(instShader) { enableInstancing = true };
            signFaceMat.SetFloat("_Glossiness", 0.55f);
            signFaceMat.SetFloat("_Metallic", 0.10f);
            var atlas = Resources.Load<Texture2D>("CityLife/mutcd_signs");
            if (atlas) signFaceMat.mainTexture = atlas;

            lampGlowMat = new Material(instShader) { enableInstancing = true };
            lampGlowMat.SetFloat("_Glossiness", 0.8f);
            lampGlowMat.SetColor("_Color", new Color(0.95f, 0.90f, 0.78f));
            lampGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.78f, 0.36f) * 0.25f);

            sigRedMat = MakeSignalMat(instShader, new Color(0.95f, 0.14f, 0.12f));
            sigAmberMat = MakeSignalMat(instShader, new Color(1.00f, 0.68f, 0.08f));
            sigGreenMat = MakeSignalMat(instShader, new Color(0.10f, 0.95f, 0.46f));

            // Build 4 realistic Midwest tree archetypes
            treeTrunkMeshes = new Mesh[4];
            treeCanopyMeshes = new Mesh[4];
            BuildTreeArchetypes();

            // Build 35 street prop meshes (25 GIS + 10 Pack 1 flavor) + 12 MUTCD sign face meshes + 8 glow meshes + 10 banner meshes
            propMeshes = new Mesh[35];
            signFaceMeshes = new Mesh[12];
            glowMeshes = new Mesh[8];
            bannerMeshes = new Mesh[10];
            BuildPropMeshes();
            InitFlavorMaterialsAndMeshes(instShader);

            treeBuckets = NewSets(4);
            propBuckets = NewSets(propMeshes.Length);
            glowBuckets = NewSets(7);
            bannerBuckets = NewSets(bannerMeshes.Length);
        }

        static List<int>[][] NewSets(int kinds)
        {
            var sets = new List<int>[Passes][];
            for (int pass = 0; pass < Passes; pass++)
            {
                sets[pass] = new List<int>[kinds];
                for (int i = 0; i < kinds; i++) sets[pass][i] = new List<int>(256);
            }
            return sets;
        }

        static Material MakeSignalMat(Shader sh, Color col)
        {
            var m = new Material(sh) { enableInstancing = true };
            m.SetColor("_Color", col);
            m.SetColor("_EmissionColor", col * 2.2f);
            m.SetFloat("_Glossiness", 0.85f);
            return m;
        }

        // ---- Simple Mesh Builder helper (supports vertex colors + UVs)
        class MB
        {
            readonly List<Vector3> V = new List<Vector3>();
            readonly List<Vector3> N = new List<Vector3>();
            readonly List<Vector2> UV = new List<Vector2>();
            readonly List<Color> C = new List<Color>();
            readonly List<int> T = new List<int>();

            public void AddCyl(Vector3 a, Vector3 b, float r0, float r1, int segs, Color c0, Color c1, bool capTop = true)
            {
                Vector3 axis = b - a;
                float len = axis.magnitude;
                if (len < 1e-4f) return;
                Vector3 up = axis / len;
                Vector3 refV = Mathf.Abs(up.y) > 0.9f ? Vector3.right : Vector3.up;
                Vector3 right = Vector3.Cross(up, refV).normalized;
                Vector3 fwd = Vector3.Cross(right, up).normalized;

                int baseIdx = V.Count;
                for (int i = 0; i < segs; i++)
                {
                    float ang = (i / (float)segs) * Mathf.PI * 2f;
                    Vector3 d = right * Mathf.Cos(ang) + fwd * Mathf.Sin(ang);
                    V.Add(a + d * r0); N.Add(d); UV.Add(Vector2.zero); C.Add(c0);
                    V.Add(b + d * r1); N.Add(d); UV.Add(Vector2.zero); C.Add(c1);
                }
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    int i0 = baseIdx + i * 2, i1 = baseIdx + n * 2;
                    T.Add(i0); T.Add(i0 + 1); T.Add(i1 + 1);
                    T.Add(i0); T.Add(i1 + 1); T.Add(i1);
                }
                if (capTop && r1 > 0.002f)
                {
                    int tc = V.Count;
                    V.Add(b); N.Add(up); UV.Add(Vector2.zero); C.Add(c1);
                    for (int i = 0; i < segs; i++)
                    {
                        float ang = (i / (float)segs) * Mathf.PI * 2f;
                        Vector3 d = right * Mathf.Cos(ang) + fwd * Mathf.Sin(ang);
                        V.Add(b + d * r1); N.Add(up); UV.Add(Vector2.zero); C.Add(c1);
                    }
                    for (int i = 0; i < segs; i++)
                    {
                        int n = (i + 1) % segs;
                        T.Add(tc); T.Add(tc + 1 + n); T.Add(tc + 1 + i);
                    }
                }
            }

            public void AddBox(Vector3 center, Vector3 size, Color col)
            {
                Vector3 h = size * 0.5f;
                Vector3[] p =
                {
                    center + new Vector3(-h.x, -h.y, -h.z), center + new Vector3( h.x, -h.y, -h.z),
                    center + new Vector3( h.x,  h.y, -h.z), center + new Vector3(-h.x,  h.y, -h.z),
                    center + new Vector3(-h.x, -h.y,  h.z), center + new Vector3( h.x, -h.y,  h.z),
                    center + new Vector3( h.x,  h.y,  h.z), center + new Vector3(-h.x,  h.y,  h.z),
                };
                AddQuad(p[0], p[3], p[2], p[1], Vector3.back, col * 0.92f);
                AddQuad(p[5], p[6], p[7], p[4], Vector3.forward, col);
                AddQuad(p[4], p[7], p[3], p[0], Vector3.left, col * 0.90f);
                AddQuad(p[1], p[2], p[6], p[5], Vector3.right, col * 0.96f);
                AddQuad(p[3], p[7], p[6], p[2], Vector3.up, col * 1.06f);
                AddQuad(p[4], p[0], p[1], p[5], Vector3.down, col * 0.72f);
            }

            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nrm, Color col,
                Vector2? uva = null, Vector2? uvb = null, Vector2? uvc = null, Vector2? uvd = null)
            {
                int i = V.Count;
                V.Add(a); V.Add(b); V.Add(c); V.Add(d);
                N.Add(nrm); N.Add(nrm); N.Add(nrm); N.Add(nrm);
                UV.Add(uva ?? Vector2.zero); UV.Add(uvb ?? Vector2.zero); UV.Add(uvc ?? Vector2.zero); UV.Add(uvd ?? Vector2.zero);
                C.Add(col); C.Add(col); C.Add(col); C.Add(col);
                T.Add(i); T.Add(i + 1); T.Add(i + 2);
                T.Add(i); T.Add(i + 2); T.Add(i + 3);
            }

            public void AddPolyFace(Vector3[] pts, Vector2[] uvs, Vector3 nrm, Color col, bool flip = false)
            {
                int i0 = V.Count;
                for (int i = 0; i < pts.Length; i++)
                {
                    V.Add(pts[i]); N.Add(nrm); UV.Add(uvs[i]); C.Add(col);
                }
                for (int i = 1; i < pts.Length - 1; i++)
                {
                    if (!flip) { T.Add(i0); T.Add(i0 + i); T.Add(i0 + i + 1); }
                    else { T.Add(i0); T.Add(i0 + i + 1); T.Add(i0 + i); }
                }
            }

            // Organic faceted low-poly foliage blob with baked AO + sunlit top vertex shading
            public void AddFoliageBlob(Vector3 center, Vector3 radii, Color darkCol, Color midCol, Color topCol, int seed)
            {
                // Geodesic icosahedron (12 verts, 20 tris) — organic silhouette, ultra-low poly!
                float phi = (1f + Mathf.Sqrt(5f)) * 0.5f;
                Vector3[] ico =
                {
                    new Vector3(-1,  phi, 0), new Vector3( 1,  phi, 0), new Vector3(-1, -phi, 0), new Vector3( 1, -phi, 0),
                    new Vector3( 0, -1,  phi), new Vector3( 0,  1,  phi), new Vector3( 0, -1, -phi), new Vector3( 0,  1, -phi),
                    new Vector3( phi, 0, -1), new Vector3( phi, 0,  1), new Vector3(-phi, 0, -1), new Vector3(-phi, 0,  1),
                };
                int[] f =
                {
                    0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
                    1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                    3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
                    4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
                };

                int baseIdx = V.Count;
                for (int i = 0; i < ico.Length; i++)
                {
                    Vector3 d = ico[i].normalized;
                    // Deterministic subtle organic lumpiness
                    float j = 0.88f + 0.24f * Mathf.Abs(Mathf.Sin((i + seed * 3.1f) * 12.7f));
                    Vector3 p = center + new Vector3(d.x * radii.x * j, d.y * radii.y * j, d.z * radii.z * j);
                    float yFrac = Mathf.Clamp01(d.y * 0.5f + 0.5f);
                    Color vc = yFrac < 0.45f
                        ? Color.Lerp(darkCol, midCol, yFrac / 0.45f)
                        : Color.Lerp(midCol, topCol, (yFrac - 0.45f) / 0.55f);
                    V.Add(p);
                    N.Add(Vector3.Normalize(d + Vector3.up * 0.35f));
                    UV.Add(Vector2.zero);
                    C.Add(vc);
                }
                for (int i = 0; i < f.Length; i++) T.Add(baseIdx + f[i]);
            }

            // Tiered conifer bough skirt
            public void AddConeTier(float yBot, float yTop, float rBot, float rTop, int segs, Color botCol, Color topCol)
            {
                int baseIdx = V.Count;
                for (int i = 0; i < segs; i++)
                {
                    float a = (i / (float)segs) * Mathf.PI * 2f;
                    float notch = (i % 2 == 0) ? 1.08f : 0.84f;
                    Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    V.Add(new Vector3(d.x * rBot * notch, yBot, d.z * rBot * notch));
                    N.Add((d + Vector3.up * 0.45f).normalized);
                    UV.Add(Vector2.zero);
                    C.Add(botCol);

                    V.Add(new Vector3(d.x * rTop, yTop, d.z * rTop));
                    N.Add((d + Vector3.up * 0.55f).normalized);
                    UV.Add(Vector2.zero);
                    C.Add(topCol);
                }
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    int i0 = baseIdx + i * 2, i1 = baseIdx + n * 2;
                    T.Add(i0); T.Add(i0 + 1); T.Add(i1 + 1);
                    T.Add(i0); T.Add(i1 + 1); T.Add(i1);
                }
            }

            // Add a crossed/angled alpha-cutout leaf-cluster card with spherical crown normal for natural volumetric lighting
            public void AddLeafCard(Vector3 center, float size, Vector3 crownOrigin, float yaw, float pitch, float roll,
                bool conifer, Color baseCol, Color topCol, float yMin, float yMax)
            {
                Quaternion q = Quaternion.Euler(pitch, yaw, roll);
                float h = size * 0.5f;
                Vector3[] lp = { new(-h, -h, 0), new(-h, h, 0), new(h, h, 0), new(h, -h, 0) };
                float u0 = conifer ? 0.505f : 0.005f;
                float u1 = conifer ? 0.995f : 0.495f;
                Vector2[] uvs = { new(u0, 0.005f), new(u0, 0.995f), new(u1, 0.995f), new(u1, 0.005f) };

                int i0 = V.Count;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 p = center + q * lp[k];
                    // Outward spherical crown normal blended slightly upward -> soft, natural tree lighting from every angle!
                    Vector3 nrm = (p - crownOrigin + Vector3.up * 1.1f).normalized;
                    float yf = Mathf.Clamp01((p.y - yMin) / Mathf.Max(0.5f, yMax - yMin));
                    float radial = Mathf.Clamp01((p - crownOrigin).magnitude / Mathf.Max(1f, size * 1.4f));
                    Color c = Color.Lerp(baseCol, topCol, Mathf.Clamp01(yf * 0.65f + radial * 0.35f));
                    V.Add(p); N.Add(nrm); UV.Add(uvs[k]); C.Add(c);
                }
                T.Add(i0); T.Add(i0 + 1); T.Add(i0 + 2);
                T.Add(i0); T.Add(i0 + 2); T.Add(i0 + 3);
            }

            public void AddLeafCluster(Vector3 center, float size, Vector3 crownOrigin, bool conifer, Color darkCol, Color topCol, float yMin, float yMax, int seed)
            {
                // 3 intersecting angled leaf-bough cards per cluster -> lush 3D volume from every camera angle & overhead!
                float y0 = (seed * 53.7f) % 360f;
                AddLeafCard(center, size, crownOrigin, y0,        22f,  10f, conifer, darkCol, topCol, yMin, yMax);
                AddLeafCard(center, size, crownOrigin, y0 + 62f, -26f, -14f, conifer, darkCol, topCol, yMin, yMax);
                AddLeafCard(center, size * 0.92f, crownOrigin, y0 + 124f, 72f, 20f, conifer, darkCol, topCol, yMin, yMax);
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(V);
                m.SetNormals(N);
                m.SetUVs(0, UV);
                m.SetColors(C);
                m.SetTriangles(T, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        void BuildTreeArchetypes()
        {
            Color barkDark = new Color(0.26f, 0.21f, 0.16f);
            Color barkMid  = new Color(0.36f, 0.30f, 0.23f);

            // 0: Mature Broad Shade Tree (Bur Oak / Silver Maple) — ~9.6 m tall, ~3.9 m crown radius
            {
                var tr = new MB();
                tr.AddCyl(new Vector3(0, -0.40f, 0), new Vector3(0, 3.6f, 0), 0.44f, 0.27f, 7, barkDark, barkMid);
                tr.AddCyl(new Vector3(0, 2.7f, 0), new Vector3( 2.0f, 5.4f,  1.1f), 0.20f, 0.08f, 5, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 2.9f, 0), new Vector3(-2.1f, 5.6f,  0.7f), 0.20f, 0.08f, 5, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 3.0f, 0), new Vector3( 0.2f, 5.7f, -2.0f), 0.19f, 0.08f, 5, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 3.2f, 0), new Vector3(-1.3f, 5.5f, -1.5f), 0.16f, 0.07f, 5, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 3.3f, 0), new Vector3( 1.4f, 6.2f, -0.9f), 0.16f, 0.07f, 5, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 3.4f, 0), new Vector3( 0.1f, 6.8f,  0.4f), 0.18f, 0.08f, 5, barkMid, barkDark);
                treeTrunkMeshes[0] = tr.ToMesh("TreeTrunk_Oak");

                var ca = new MB();
                Color d = new Color(0.46f, 0.54f, 0.40f), t = new Color(0.96f, 1.02f, 0.88f);
                Vector3 org = new Vector3(0, 5.4f, 0);
                Vector4[] pts =
                {
                    new( 0.0f, 6.6f,  0.0f, 4.0f), new( 0.2f, 8.2f,  0.1f, 3.3f),
                    new( 2.2f, 5.8f,  1.3f, 3.4f), new(-2.3f, 6.0f,  1.0f, 3.5f),
                    new( 0.4f, 5.9f, -2.4f, 3.4f), new(-1.8f, 5.6f, -1.8f, 3.2f),
                    new( 2.0f, 6.2f, -1.5f, 3.2f), new(-0.4f, 6.4f,  2.3f, 3.3f),
                    new( 1.4f, 7.6f,  0.9f, 2.9f), new(-1.4f, 7.5f, -0.7f, 3.0f),
                    new( 0.8f, 7.4f, -1.4f, 2.8f), new(-1.2f, 7.4f,  1.3f, 2.9f),
                    new( 2.7f, 5.1f, -0.2f, 2.8f), new(-2.6f, 5.2f, -0.4f, 2.8f),
                };
                for (int i = 0; i < pts.Length; i++)
                    ca.AddLeafCluster(new Vector3(pts[i].x, pts[i].y, pts[i].z), pts[i].w, org, false, d, t, 3.8f, 9.6f, i + 1);
                treeCanopyMeshes[0] = ca.ToMesh("TreeCanopy_Oak");
            }

            // 1: Street / Park Tree (Linden / Red Maple / Honey Locust) — ~8.8 m tall, ~3.1 m radius
            {
                var tr = new MB();
                tr.AddCyl(new Vector3(0, -0.35f, 0), new Vector3(0, 3.5f, 0), 0.30f, 0.18f, 6, barkDark, barkMid);
                tr.AddCyl(new Vector3(0, 2.8f, 0), new Vector3( 1.2f, 5.4f,  0.7f), 0.13f, 0.06f, 5, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 3.0f, 0), new Vector3(-1.1f, 5.5f, -0.6f), 0.13f, 0.06f, 5, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 3.2f, 0), new Vector3( 0.0f, 6.3f,  0.3f), 0.14f, 0.06f, 5, barkMid, barkDark);
                treeTrunkMeshes[1] = tr.ToMesh("TreeTrunk_Street");

                var ca = new MB();
                Color d = new Color(0.50f, 0.58f, 0.42f), t = new Color(1.00f, 1.05f, 0.90f);
                Vector3 org = new Vector3(0, 5.3f, 0);
                Vector4[] pts =
                {
                    new( 0.0f, 6.0f,  0.0f, 3.4f), new( 0.0f, 7.6f,  0.0f, 2.7f),
                    new( 1.6f, 5.4f,  0.9f, 2.8f), new(-1.6f, 5.6f,  0.7f, 2.8f),
                    new( 0.2f, 5.5f, -1.7f, 2.8f), new(-1.2f, 5.2f, -1.2f, 2.6f),
                    new( 1.3f, 5.8f, -1.0f, 2.6f), new(-0.2f, 5.8f,  1.6f, 2.7f),
                    new( 0.9f, 7.0f,  0.6f, 2.4f), new(-0.9f, 6.9f, -0.6f, 2.4f),
                };
                for (int i = 0; i < pts.Length; i++)
                    ca.AddLeafCluster(new Vector3(pts[i].x, pts[i].y, pts[i].z), pts[i].w, org, false, d, t, 3.6f, 8.8f, i + 31);
                treeCanopyMeshes[1] = ca.ToMesh("TreeCanopy_Street");
            }

            // 2: Conifer / Spruce / Pine — tiered evergreen bough cards tapering to a real spire (~9.2 m tall)
            {
                var tr = new MB();
                tr.AddCyl(new Vector3(0, -0.35f, 0), new Vector3(0, 7.8f, 0), 0.28f, 0.06f, 6, barkDark, barkMid);
                treeTrunkMeshes[2] = tr.ToMesh("TreeTrunk_Conifer");

                var ca = new MB();
                Color d = new Color(0.45f, 0.55f, 0.52f), t = new Color(0.92f, 1.00f, 0.96f);
                Vector3 org = new Vector3(0, 4.5f, 0);
                // 6 radial tiers of drooping spruce boughs
                float[] ty = { 2.0f, 3.4f, 4.8f, 6.1f, 7.3f, 8.4f };
                float[] trd = { 1.45f, 1.25f, 1.00f, 0.72f, 0.42f, 0.12f };
                float[] tsz = { 2.6f,  2.3f,  2.0f,  1.65f, 1.30f, 1.05f };
                int[] tn = { 6, 6, 5, 5, 4, 3 };
                for (int tier = 0; tier < ty.Length; tier++)
                {
                    int cnt = tn[tier];
                    for (int k = 0; k < cnt; k++)
                    {
                        float ang = (k / (float)cnt) * Mathf.PI * 2f + tier * 0.65f;
                        Vector3 pos = new Vector3(Mathf.Cos(ang) * trd[tier], ty[tier], Mathf.Sin(ang) * trd[tier]);
                        float yawDeg = ang * Mathf.Rad2Deg;
                        // Slightly drooping outer bough card + crossing vertical sprig
                        ca.AddLeafCard(pos, tsz[tier], org, yawDeg, 58f, 0f, true, d, t, 1.5f, 9.2f);
                        ca.AddLeafCard(pos + Vector3.up * 0.25f, tsz[tier] * 0.82f, org, yawDeg + 90f, 18f, 0f, true, d, t, 1.5f, 9.2f);
                    }
                }
                treeCanopyMeshes[2] = ca.ToMesh("TreeCanopy_Conifer");
            }

            // 3: Young Post-Derecho ReLeaf Street Tree — ~6.2 m tall, crisp fresh foliage
            {
                var tr = new MB();
                tr.AddCyl(new Vector3(0, -0.30f, 0), new Vector3(0, 3.1f, 0), 0.14f, 0.07f, 5, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 2.5f, 0), new Vector3( 0.6f, 4.1f,  0.4f), 0.06f, 0.03f, 4, barkMid, barkDark);
                tr.AddCyl(new Vector3(0, 2.6f, 0), new Vector3(-0.6f, 4.2f, -0.3f), 0.06f, 0.03f, 4, barkMid, barkDark);
                treeTrunkMeshes[3] = tr.ToMesh("TreeTrunk_Sapling");

                var ca = new MB();
                Color d = new Color(0.55f, 0.64f, 0.45f), t = new Color(1.04f, 1.08f, 0.90f);
                Vector3 org = new Vector3(0, 4.1f, 0);
                Vector4[] pts =
                {
                    new( 0.0f, 4.4f,  0.0f, 2.5f), new( 0.0f, 5.4f,  0.0f, 2.0f),
                    new( 0.9f, 4.1f,  0.6f, 2.0f), new(-0.9f, 4.2f,  0.5f, 2.0f),
                    new( 0.1f, 4.1f, -0.9f, 2.0f), new(-0.7f, 4.5f, -0.6f, 1.8f),
                };
                for (int i = 0; i < pts.Length; i++)
                    ca.AddLeafCluster(new Vector3(pts[i].x, pts[i].y, pts[i].z), pts[i].w, org, false, d, t, 2.9f, 6.2f, i + 71);
                treeCanopyMeshes[3] = ca.ToMesh("TreeCanopy_Sapling");
            }
        }

        void BuildPropMeshes()
        {
            Color ironBlack = new Color(0.14f, 0.15f, 0.17f);
            Color ironChar  = new Color(0.22f, 0.23f, 0.26f);
            Color galvSteel = new Color(0.66f, 0.69f, 0.72f);
            Color galvDark  = new Color(0.48f, 0.51f, 0.55f);
            Color woodPole  = new Color(0.42f, 0.33f, 0.24f);
            Color sigYellow = new Color(0.92f, 0.72f, 0.10f);
            Color concrete  = new Color(0.70f, 0.69f, 0.66f);

            // ---- 0: Downtown Ornate Black Streetlamp (Cedar Rapids signature acorn/coach lamp)
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.15f, 0), new Vector3(0, 0.85f, 0), 0.17f, 0.11f, 8, ironBlack, ironChar);
                mb.AddCyl(new Vector3(0, 0.85f, 0), new Vector3(0, 4.9f, 0), 0.085f, 0.055f, 6, ironChar, ironBlack);
                mb.AddBox(new Vector3(0, 4.45f, 0), new Vector3(0.55f, 0.05f, 0.05f), ironBlack); // crossbar
                mb.AddCyl(new Vector3(0, 4.88f, 0), new Vector3(0, 5.05f, 0), 0.07f, 0.16f, 6, ironBlack, ironBlack);
                mb.AddCyl(new Vector3(0, 5.45f, 0), new Vector3(0, 5.65f, 0), 0.21f, 0.03f, 6, ironBlack, ironBlack); // finial cap
                propMeshes[0] = mb.ToMesh("Lamp_DowntownOrnate");

                var gl = new MB();
                gl.AddCyl(new Vector3(0, 5.03f, 0), new Vector3(0, 5.47f, 0), 0.14f, 0.18f, 8, Color.white, Color.white);
                glowMeshes[0] = gl.ToMesh("Glow_DowntownLamp");
            }

            // ---- 1: Roadway Cobra-Head Steel Streetlight (extends +Z over travel lane)
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.15f, 0), new Vector3(0, 0.4f, 0), 0.20f, 0.15f, 6, concrete, galvDark);
                mb.AddCyl(new Vector3(0, 0.4f, 0), new Vector3(0, 8.8f, 0), 0.12f, 0.075f, 6, galvSteel, galvDark);
                // Swept davit arm over +Z road
                mb.AddCyl(new Vector3(0, 8.6f, 0), new Vector3(0, 9.25f, 1.35f), 0.06f, 0.05f, 5, galvSteel, galvSteel);
                mb.AddCyl(new Vector3(0, 9.25f, 1.35f), new Vector3(0, 9.40f, 2.75f), 0.05f, 0.045f, 5, galvSteel, galvDark);
                mb.AddBox(new Vector3(0, 9.38f, 2.95f), new Vector3(0.32f, 0.14f, 0.65f), galvDark);
                propMeshes[1] = mb.ToMesh("Lamp_RoadwayCobra");

                var gl = new MB();
                gl.AddBox(new Vector3(0, 9.28f, 2.98f), new Vector3(0.24f, 0.06f, 0.48f), Color.white);
                glowMeshes[1] = gl.ToMesh("Glow_RoadwayCobra");
            }

            // ---- 2: Residential Streetlight / Utility Pole
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.20f, 0), new Vector3(0, 7.8f, 0), 0.14f, 0.10f, 6, woodPole * 0.85f, woodPole);
                mb.AddCyl(new Vector3(0, 7.1f, 0.05f), new Vector3(0, 7.45f, 1.65f), 0.04f, 0.035f, 5, galvSteel, galvDark);
                mb.AddBox(new Vector3(0, 7.42f, 1.78f), new Vector3(0.26f, 0.12f, 0.45f), galvDark);
                propMeshes[2] = mb.ToMesh("Lamp_Residential");

                var gl = new MB();
                gl.AddBox(new Vector3(0, 7.33f, 1.80f), new Vector3(0.20f, 0.06f, 0.34f), Color.white);
                glowMeshes[2] = gl.ToMesh("Glow_Residential");
            }

            // ---- 3: Bridge Ornate Twin-Globe Lamp
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.15f, 0), new Vector3(0, 0.9f, 0), 0.19f, 0.12f, 8, ironBlack, ironChar);
                mb.AddCyl(new Vector3(0, 0.9f, 0), new Vector3(0, 5.4f, 0), 0.09f, 0.065f, 6, ironChar, ironBlack);
                mb.AddBox(new Vector3(0, 5.25f, 0), new Vector3(1.15f, 0.07f, 0.07f), ironBlack);
                mb.AddCyl(new Vector3(-0.52f, 5.68f, 0), new Vector3(-0.52f, 5.84f, 0), 0.18f, 0.03f, 6, ironBlack, ironBlack);
                mb.AddCyl(new Vector3( 0.52f, 5.68f, 0), new Vector3( 0.52f, 5.84f, 0), 0.18f, 0.03f, 6, ironBlack, ironBlack);
                propMeshes[3] = mb.ToMesh("Lamp_BridgeTwin");

                var gl = new MB();
                gl.AddCyl(new Vector3(-0.52f, 5.30f, 0), new Vector3(-0.52f, 5.70f, 0), 0.13f, 0.16f, 8, Color.white, Color.white);
                gl.AddCyl(new Vector3( 0.52f, 5.30f, 0), new Vector3( 0.52f, 5.70f, 0), 0.13f, 0.16f, 8, Color.white, Color.white);
                glowMeshes[3] = gl.ToMesh("Glow_BridgeTwin");
            }

            // ---- 4 & 5: Traffic Signal Mast Arm Pole (4=Standard, 5=Combo w/ Streetlight Extension)
            for (int combo = 0; combo < 2; combo++)
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.15f, 0), new Vector3(0, 0.45f, 0), 0.24f, 0.20f, 8, concrete, galvDark);
                float topH = combo == 1 ? 10.2f : 7.0f;
                mb.AddCyl(new Vector3(0, 0.45f, 0), new Vector3(0, topH, 0), 0.16f, 0.10f, 8, galvSteel, galvDark);
                // Cantilever horizontal mast arm extending +7.2 m over road (+Z)
                mb.AddCyl(new Vector3(0, 6.2f, 0), new Vector3(0, 6.55f, 7.2f), 0.11f, 0.055f, 6, galvSteel, galvDark);
                // Two vertical 3-light signal housings hanging at z=3.6 m and z=6.6 m
                foreach (float zPos in new[] { 3.6f, 6.6f })
                {
                    mb.AddBox(new Vector3(0, 5.95f, zPos), new Vector3(0.36f, 1.05f, 0.34f), sigYellow);
                    // Dark front backing plate
                    mb.AddBox(new Vector3(0, 5.95f, zPos), new Vector3(0.46f, 1.15f, 0.08f), ironBlack);
                }
                // Side pedestrian walk box
                mb.AddBox(new Vector3(0.24f, 2.75f, 0), new Vector3(0.34f, 0.38f, 0.22f), ironBlack);
                if (combo == 1)
                {
                    mb.AddCyl(new Vector3(0, 9.9f, 0), new Vector3(0, 10.45f, 2.4f), 0.055f, 0.045f, 5, galvSteel, galvDark);
                    mb.AddBox(new Vector3(0, 10.42f, 2.55f), new Vector3(0.30f, 0.14f, 0.58f), galvDark);
                }
                propMeshes[4 + combo] = mb.ToMesh(combo == 0 ? "Traffic_MastArm" : "Traffic_MastArmCombo");
            }

            // Traffic signal glowing lens meshes (4=Green bottom, 5=Amber middle, 6=Red top — visible from BOTH sides along X!)
            float[] lensY = { 5.65f, 5.95f, 6.25f }; // bottom=green, mid=amber, top=red
            for (int li = 0; li < 3; li++)
            {
                var gl = new MB();
                foreach (float zPos in new[] { 3.6f, 6.6f })
                {
                    gl.AddBox(new Vector3(0f, lensY[li], zPos), new Vector3(0.42f, 0.22f, 0.22f), Color.white);
                }
                glowMeshes[4 + li] = gl.ToMesh($"Glow_TrafficLens_{li}");
            }

            // ---- 6: Traffic Pedestrian Pedestal Pole
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.15f, 0), new Vector3(0, 3.1f, 0), 0.075f, 0.06f, 6, galvSteel, galvDark);
                mb.AddBox(new Vector3(0, 2.85f, 0.12f), new Vector3(0.36f, 0.40f, 0.24f), ironBlack);
                mb.AddBox(new Vector3(0, 1.15f, 0.10f), new Vector3(0.14f, 0.22f, 0.06f), sigYellow);
                propMeshes[6] = mb.ToMesh("Traffic_Pedestal");
            }

            // ---- 7: Flasher Beacon Pole
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.15f, 0), new Vector3(0, 4.4f, 0), 0.07f, 0.055f, 6, galvSteel, galvDark);
                mb.AddBox(new Vector3(0, 4.15f, 0), new Vector3(0.36f, 0.42f, 0.30f), sigYellow);
                propMeshes[7] = mb.ToMesh("Traffic_Flasher");

                var gl = new MB();
                gl.AddBox(new Vector3(0, 4.15f, 0), new Vector3(0.40f, 0.24f, 0.24f), Color.white);
                glowMeshes[7] = gl.ToMesh("Glow_Flasher");
            }

            // ---- 8 & 9: Traffic Control Cabinets
            {
                var mb = new MB();
                mb.AddBox(new Vector3(0, 0.08f, 0), new Vector3(0.84f, 0.24f, 0.62f), concrete);
                mb.AddBox(new Vector3(0, 0.92f, 0), new Vector3(0.72f, 1.44f, 0.50f), new Color(0.74f, 0.77f, 0.80f));
                mb.AddBox(new Vector3(0, 1.66f, 0), new Vector3(0.76f, 0.08f, 0.54f), galvDark);
                propMeshes[8] = mb.ToMesh("Cabinet_Traffic");

                var mb2 = new MB();
                mb2.AddBox(new Vector3(0, 0.06f, 0), new Vector3(0.60f, 0.18f, 0.48f), concrete);
                mb2.AddBox(new Vector3(0, 0.66f, 0), new Vector3(0.50f, 1.02f, 0.38f), new Color(0.70f, 0.73f, 0.76f));
                propMeshes[9] = mb2.ToMesh("Cabinet_Small");
            }

            // ---- 10..21: MUTCD Street Signs (12 real shapes + atlas UVs!)
            for (int sub = 0; sub < 12; sub++)
            {
                var post = new MB();
                post.AddCyl(new Vector3(0, -0.15f, 0), new Vector3(0, 2.58f, 0), 0.032f, 0.028f, 5, galvDark, galvSteel);
                propMeshes[10 + sub] = post.ToMesh($"SignPost_{sub}");

                signFaceMeshes[sub] = BuildSignPlateMesh(sub);
            }

            // ---- 22: Cedar Rapids Fire Hydrant (forest-green cast-iron barrel + silver bonnet & nozzle caps)
            {
                var mb = new MB();
                Color hydGreen = new Color(0.14f, 0.42f, 0.22f);
                Color hydDark  = new Color(0.09f, 0.28f, 0.14f);
                mb.AddCyl(new Vector3(0, -0.10f, 0), new Vector3(0, 0.10f, 0), 0.21f, 0.19f, 8, hydDark, hydGreen);
                mb.AddCyl(new Vector3(0, 0.10f, 0), new Vector3(0, 0.68f, 0), 0.145f, 0.135f, 8, hydGreen, hydGreen);
                mb.AddCyl(new Vector3(0, 0.68f, 0), new Vector3(0, 0.82f, 0), 0.165f, 0.08f, 8, galvSteel, galvSteel); // silver bonnet
                mb.AddCyl(new Vector3(0, 0.82f, 0), new Vector3(0, 0.90f, 0), 0.045f, 0.04f, 5, galvSteel, galvDark);   // pentagon nut
                // Side hose nozzles + front steamer nozzle
                mb.AddCyl(new Vector3(-0.22f, 0.50f, 0), new Vector3(0.22f, 0.50f, 0), 0.06f, 0.06f, 6, galvSteel, galvSteel);
                mb.AddCyl(new Vector3(0, 0.44f, 0.05f), new Vector3(0, 0.44f, 0.22f), 0.075f, 0.075f, 6, galvSteel, galvSteel);
                propMeshes[22] = mb.ToMesh("Prop_FireHydrant");
            }

            // ---- 23: Park / Street Bench
            {
                var mb = new MB();
                Color cedar = new Color(0.56f, 0.36f, 0.21f);
                mb.AddBox(new Vector3(-0.72f, 0.32f, 0), new Vector3(0.08f, 0.64f, 0.52f), ironBlack);
                mb.AddBox(new Vector3( 0.72f, 0.32f, 0), new Vector3(0.08f, 0.64f, 0.52f), ironBlack);
                mb.AddBox(new Vector3(0, 0.46f,  0.04f), new Vector3(1.65f, 0.06f, 0.44f), cedar); // seat
                mb.AddBox(new Vector3(0, 0.78f, -0.20f), new Vector3(1.65f, 0.36f, 0.06f), cedar * 0.94f); // backrest
                propMeshes[23] = mb.ToMesh("Prop_Bench");
            }

            // ---- 24: Bollard
            {
                var mb = new MB();
                mb.AddCyl(new Vector3(0, -0.10f, 0), new Vector3(0, 0.92f, 0), 0.11f, 0.095f, 8, ironBlack, ironChar);
                mb.AddCyl(new Vector3(0, 0.72f, 0), new Vector3(0, 0.80f, 0), 0.102f, 0.102f, 8, new Color(0.88f, 0.88f, 0.85f), new Color(0.88f, 0.88f, 0.85f));
                propMeshes[24] = mb.ToMesh("Prop_Bollard");
            }
        }

        // Atlas is 4 cols x 3 rows (512 x 384), row 0 at TOP in PNG => UV.y = 1 - (row+1)/3 .. 1 - row/3
        // Looking at +Z front face from +Z (facing -Z): +X is viewer's LEFT (u0), -X is viewer's RIGHT (u1).
        Mesh BuildSignPlateMesh(int sub)
        {
            int col = sub % 4;
            int row = sub / 4;
            float u0 = col * 0.25f, u1 = u0 + 0.25f;
            float v1 = 1f - row / 3f, v0 = v1 - 1f / 3f;
            float uc = (u0 + u1) * 0.5f, vc = (v0 + v1) * 0.5f;

            var mb = new MB();
            float cy = 2.32f;
            float zf = 0.042f, zb = 0.025f;
            Color backCol = new Color(0.66f, 0.69f, 0.72f);

            if (sub == 0) // STOP: true octagon (CCW in XY => +Z outward in Unity left-handed coords)
            {
                float r = 0.38f, k = r * 0.42f;
                Vector2[] s = { new(k, r), new(-k, r), new(-r, k), new(-r, -k), new(-k, -r), new(k, -r), new(r, -k), new(r, k) };
                Vector3[] pf = new Vector3[8], pb = new Vector3[8];
                Vector2[] uvs = new Vector2[8], uvb = new Vector2[8];
                for (int i = 0; i < 8; i++)
                {
                    pf[i] = new Vector3(s[i].x, cy + s[i].y, zf);
                    pb[i] = new Vector3(s[i].x, cy + s[i].y, zb);
                    // +X -> u0 (left), -X -> u1 (right)
                    uvs[i] = new Vector2(Mathf.Lerp(u1, u0, (s[i].x / r + 1f) * 0.5f), Mathf.Lerp(v0, v1, (s[i].y / r + 1f) * 0.5f));
                    uvb[i] = Vector2.zero;
                }
                mb.AddPolyFace(pf, uvs, Vector3.forward, Color.white, false);
                mb.AddPolyFace(pb, uvb, Vector3.back, backCol, true);
            }
            else if (sub == 1) // YIELD: inverted triangle (CCW in XY => +Z outward)
            {
                Vector3[] pf = { new(0.40f, cy + 0.36f, zf), new(-0.40f, cy + 0.36f, zf), new(0f, cy - 0.38f, zf) };
                Vector3[] pb = { new(0.40f, cy + 0.36f, zb), new(-0.40f, cy + 0.36f, zb), new(0f, cy - 0.38f, zb) };
                Vector2[] uvs = { new(u0 + 0.02f, v1 - 0.03f), new(u1 - 0.02f, v1 - 0.03f), new(uc, v0 + 0.03f) };
                Vector2[] uvb = { Vector2.zero, Vector2.zero, Vector2.zero };
                mb.AddPolyFace(pf, uvs, Vector3.forward, Color.white, false);
                mb.AddPolyFace(pb, uvb, Vector3.back, backCol, true);
            }
            else if (sub == 8 || sub == 9) // PED XING / WARNING: diamond (CCW in XY => +Z outward)
            {
                float r = 0.42f;
                Vector3[] pf = { new(0, cy + r, zf), new(-r, cy, zf), new(0, cy - r, zf), new(r, cy, zf) };
                Vector3[] pb = { new(0, cy + r, zb), new(-r, cy, zb), new(0, cy - r, zb), new(r, cy, zb) };
                Vector2[] uvs = { new(uc, v1 - 0.01f), new(u1 - 0.01f, vc), new(uc, v0 + 0.01f), new(u0 + 0.01f, vc) };
                Vector2[] uvb = { Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero };
                mb.AddPolyFace(pf, uvs, Vector3.forward, Color.white, false);
                mb.AddPolyFace(pb, uvb, Vector3.back, backCol, true);
            }
            else
            {
                float w = (sub == 5 || sub == 10) ? 0.46f : (sub == 6) ? 0.36f : (sub == 7) ? 0.24f : 0.30f;
                float h = (sub == 5 || sub == 10) ? 0.18f : (sub == 6) ? 0.36f : (sub == 7) ? 0.34f : 0.38f;
                float padV = (sub == 5 || sub == 10) ? 0.08f : 0.01f;
                // +Z front face: (+w,-h) -> (+w,+h) -> (-w,+h) -> (-w,-h) has cross = +Z!
                mb.AddQuad(
                    new Vector3( w, cy - h, zf), new Vector3( w, cy + h, zf),
                    new Vector3(-w, cy + h, zf), new Vector3(-w, cy - h, zf),
                    Vector3.forward, Color.white,
                    new Vector2(u0 + 0.01f, v0 + padV), new Vector2(u0 + 0.01f, v1 - padV),
                    new Vector2(u1 - 0.01f, v1 - padV), new Vector2(u1 - 0.01f, v0 + padV));
                mb.AddQuad(
                    new Vector3(-w, cy - h, zb), new Vector3(-w, cy + h, zb),
                    new Vector3( w, cy + h, zb), new Vector3( w, cy - h, zb),
                    Vector3.back, backCol);
            }

            return mb.ToMesh($"SignFace_{sub}");
        }
    }
}
