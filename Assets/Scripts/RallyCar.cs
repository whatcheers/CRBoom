using UnityEngine;
using AlliantTower;

namespace CedarRally
{
    /// <summary>
    /// Richard Burns Rally (NGP) vehicle physics controller.
    /// Runs a 4x substepped (200 Hz) suspension, combined-slip Pacejka tire, and 3-differential drivetrain solver
    /// driven directly by CarPhysicsData. Disables Unity WheelColliders at runtime and uses their transforms as hardpoints
    /// for full backwards compatibility with existing scenes.
    ///
    /// Input is processed through RbrControlsConfig + RbrInputProcessor for authentic RBR feel:
    /// steering linearity, pedal dead zones, speed sensitivity, clutch bite point, ABS/TC/ESC assists,
    /// and full NGP ControlUnit auto-shift logic.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public partial class RallyCar : MonoBehaviour
    {
        // PhysX supplies the actual collision impulse. Engine damage persists until the car is reset.
        public float DebrisDamage { get; private set; }
        public event System.Action Recovered;
        [System.NonSerialized] public float steeringPullDeg, frontAeroScale = 1f, rearAeroScale = 1f;

        public void DebrisStrike(float damage)
        {
            DebrisDamage = Mathf.Clamp01(DebrisDamage + damage / 1600f);
        }

        const int Substeps = 4;
        const float RadToRpm = 30f / Mathf.PI;
        const float AirDensity = 1.225f;
        const float MaxSuspensionTravel = 0.24f;
        const float RollCenterOffset = 0.12f; // MacPherson strut geometric roll/anti-dive height above contact patch

        [Header("Physics Data")]
        public CarPhysicsData physics;

        [Header("Controls")]
        [Tooltip("RBR control configuration (steering, pedals, shifting, assists, FFB, camera). If null, uses built-in defaults.")]
        public RbrControlsConfig controls;

        [Header("Wheel Colliders (LF, RF, LR, RR) - used as hardpoints")]
        public WheelCollider[] wheels = new WheelCollider[4];
        public Transform[] wheelMeshes = new Transform[4];
        [Tooltip("Wheel radius of the car model in metres. 0 uses the physics data. Gearing and brakes are scaled to match.")]
        public float modelWheelRadius;

        [Header("Input State (read by Player, HUD, CarAudio)")]
        public bool playerControl = true;
        [Tooltip("Someone is in it. An empty car has its engine off, rolls to a stop and holds the brake.")]
        public bool occupied = true;
        [Range(0f, 1f)] public float throttle;
        [Range(-1f, 1f)] public float steer;
        [Range(0f, 1f)] public float brake;
        [Range(0f, 1f)] public float handbrake;
        [Range(0f, 1f)] public float clutch;       // 0 = disengaged, 1 = fully engaged
        public bool shiftUp;
        public bool shiftDown;
        public bool reverse;

        /// <summary>Share of its usual engine; m/s it will not go past, or 0; what the screen calls it.</summary>
        [System.NonSerialized] public float power = 1, topSpeed;
        [System.NonSerialized] public string label;
        /// <summary>Per-car CoG height offset (default preserves Impreza tuning) and full body dimensions (W, H, L).</summary>
        [System.NonSerialized] public float cogHeightOffset = 0.04f;
        [System.NonSerialized] public Vector3 vehicleBounds = new Vector3(1.76f, 1.40f, 4.35f);
        /// <summary>Index in ParkedCarManager.cars[] for promoted parked cars, or -1 for static/campaign vehicles.</summary>
        [System.NonSerialized] public int parkedCarIndex = -1;
        [System.NonSerialized] public byte parkedModelId;
        /// <summary>Its driver takes a passenger: E gets into the other seat, as long as a StoryDrive has the wheel.</summary>
        [System.NonSerialized] public bool passengerInvite;
        /// <summary>What drives it by itself, or null.</summary>
        internal StoryDrive Story { get; set; }
        internal bool Invites => passengerInvite && Story;

        [Header("Driving Assist")]
        [Tooltip("Global grip multiplier (1.0 = authentic RBR tarmac/offroad).")]
        [Range(0.5f, 1.5f)] public float gripScale = 1f;

        [Header("State (read-only)")]
        public int currentGear = 1; // 0 = neutral, 1+ = gear
        public float engineRpm;
        public float speedKmh;
        public float wheelSpeedKmh;

        // ---- Rich telemetry for CarAudio & HUD ----
        public float ThrottleLoad => drivetrain.EffectiveThrottleLoad;
        public float TurboBoost => drivetrain.TurboBoost;
        public bool IsRevLimiting => drivetrain.IsRevLimiting;
        public bool IsShifting => drivetrain.IsShifting;
        public float ShiftCutPulse => drivetrain.ShiftCutPulse;
        public float MaxLateralSlip { get; private set; }
        public float MaxLongitudinalSlip { get; private set; }
        public float MaxCombinedSlip { get; private set; }
        public float TireSquealIntensity { get; private set; }
        public float BumpStopImpact { get; private set; }
        public int GroundedWheelCount { get; private set; }
        public RbrSurfaceType CurrentSurface { get; private set; } = RbrSurfaceType.Tarmac;
        /// <summary>Self-aligning torque at the steering rack (Nm). Feed this to FFB.</summary>
        public float SteeringRackTorqueNm { get; private set; }
        /// <summary>Current camera view index (0 = chase, 1 = bonnet, 2 = bumper, 3 = cockpit, 4 = swingman).</summary>
        public int CameraViewIndex { get; private set; }
        internal void SetCameraView(RbrControlsConfig.CameraView view) => CameraViewIndex = (int)view;
        /// <summary>True when look-left or look-right is active.</summary>
        public bool IsLookingAside { get; private set; }
        /// <summary>Look angle: -1 = full left, 0 = forward, 1 = full right.</summary>
        public float LookAngle { get; private set; }
        /// <summary>True if ABS is actively intervening.</summary>
        public bool AbsActive { get; private set; }
        /// <summary>True if traction control is cutting throttle.</summary>
        public bool TcActive { get; private set; }
        /// <summary>True if stability control is applying corrective brakes.</summary>
        public bool EscActive { get; private set; }

        struct WheelState
        {
            public Vector3 mountLocal;
            public float radius;
            public float inertia;
            public float springStiffness;
            public float helperStiffness;
            public float helperMinLength;
            public float dampingBump;
            public float dampingRebound;
            public float bumpEngagePos;
            public float bumpRubberStiffness;
            public float staticCompression;
            public float preloadForce;

            // Dynamic state
            public bool grounded;
            public float compression;
            public float prevCompression;
            public float omega;        // rad/s
            public float spinAngleDeg; // visual wheel spin
            public float steerAngleDeg;
            public Vector3 hitPoint;
            public Vector3 hitNormal;
            public float hitDistToGround;
            public RbrSurfaceType surface;
            public RbrTireForces lastForces;
        }

        Rigidbody rb;
        readonly RbrDrivetrain drivetrain = new RbrDrivetrain();
        readonly RbrControlUnit controlUnit = new RbrControlUnit();
        readonly WheelState[] ws = new WheelState[4];
        readonly float[] wheelOmegas = new float[4];
        readonly float[] wheelDriveTorques = new float[4];
        /// <summary>Signed total torque at the four wheels, after gearing and driveline losses.</summary>
        public float AudiDriveTorqueNm => wheelDriveTorques[0] + wheelDriveTorques[1]
            + wheelDriveTorques[2] + wheelDriveTorques[3];
        /// <summary>Compression from full droop in millimetres, indexed FL, FR, RL, RR.</summary>
        public float AudiSuspensionMm(int index) => index >= 0 && index < ws.Length ? ws[index].compression * 1000f : 0f;
        readonly RaycastHit[] castBuffer = new RaycastHit[16];

        float radiusScale = 1f;
        float wheelbase = 2.52f;
        float trackWidth = 1.46f;
        float frontArbStiffness = 8000f;
        float rearArbStiffness = 12000f;

        // RBR input smoothing state
        float smoothedSteer;
        float smoothedThrottle;
        float smoothedBrake;
        float smoothedClutch;
        float smoothedHandbrake;
        float shiftCooldownTimer;
        public float ForceFeedback { get; private set; }
        float lastSteer, enginePhase;
        float tractionScale = 1f;
        float escLeft, escRight;
        bool initialized;

        /// <summary>Every car in the scene, parked ones too. Searching the scene for them costs more as buildings break into pieces.</summary>
        public static readonly System.Collections.Generic.List<RallyCar> All = new System.Collections.Generic.List<RallyCar>();

        void Awake() => All.Add(this);
        void OnDestroy()
        {
            All.Remove(this);
            if (cabMesh) Destroy(cabMesh);
            if (cabGlass) Destroy(cabGlass);
            if (cabInterior) Destroy(cabInterior);
        }

        Vector3? driverHip;
        Mesh cabMesh;
        Material cabGlass, cabInterior;
        internal Vector3 DriverHip => driverHip ??= PrepareCab();

        float? roofOverSeat;
        /// <summary>Height in the car of the roof over the seats; infinity in an open one.</summary>
        internal float RoofOverSeat => roofOverSeat ??= MeasureRoof();

        float MeasureRoof()
        {
            var seat = DriverHip;
            var model = transform.Find("Model");
            // The parked cars' meshes cannot be read; their height is the top of the roof.
            if (parkedCarIndex >= 0) return (model ? model.localPosition.y : -RallyCarSpawner.RideHeight) + vehicleBounds.y - .06f;
            if (name.Contains("Jeep")) return float.PositiveInfinity;             // open; the roll bar is no roof
            float roof = float.PositiveInfinity;
            foreach (var filter in (model ? model : transform).GetComponentsInChildren<MeshFilter>())
            {
                var mesh = filter.sharedMesh;
                if (!mesh || !mesh.isReadable) continue;
                var vertices = mesh.vertices;
                var local = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (int i = 0; i < vertices.Length; ++i) vertices[i] = local.MultiplyPoint3x4(vertices[i]);
                var tris = mesh.triangles;
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = vertices[tris[i]], b = vertices[tris[i + 1]], c = vertices[tris[i + 2]];
                    float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                    if (Mathf.Abs(det) < 1e-6f) continue;
                    // straight up from just behind the hips, where the head is
                    float x = seat.x, z = seat.z - .06f;
                    float u = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / det;
                    float v = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / det;
                    if (u < 0 || v < 0 || u + v > 1) continue;
                    float y = u * a.y + v * b.y + (1 - u - v) * c.y;
                    if (y > seat.y + .55f) roof = Mathf.Min(roof, y);
                }
            }
            return float.IsPositiveInfinity(roof)
                ? (model ? model.localPosition.y : -RallyCarSpawner.RideHeight) + vehicleBounds.y - .06f
                : roof;
        }

        Vector3 PrepareCab()
        {
            var model = transform.Find("Model");
            if (TryGetComponent<AudiE2>(out _))
                return (model ? model.localPosition : Vector3.down * RallyCarSpawner.RideHeight) + new Vector3(-.365f, .48f, -.25f);
            var anchor = model ? model.Find("Seat") : null;
            var shader = Shader.Find("CRBoom/Room Glass");
            if (shader)
            {
                cabGlass = new Material(shader);
                foreach (var part in (model ? model : transform).GetComponentsInChildren<MeshRenderer>())
                {
                    if (!anchor && parkedCarIndex < 0 && model && part.name == "Body")
                    {
                        OpenRallyWindows(part, model);
                        continue;
                    }
                    var mats = part.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < mats.Length; ++i)
                        if (part.name == "Glass" || part.name == "Cabin" || (mats[i] && mats[i].name.Contains("Glass")))
                        {
                            mats[i] = cabGlass;
                            changed = true;
                        }
                    if (changed) part.sharedMaterials = mats;
                }
            }
            // Campaign Jeeps and the municipal pickup carry authored hip sockets.
            if (anchor) return transform.InverseTransformPoint(anchor.position);
            Vector3 floor = model ? model.localPosition : Vector3.down * RallyCarSpawner.RideHeight;
            if (parkedCarIndex >= 0)
                return floor + new Vector3(-vehicleBounds.x * .22f, vehicleBounds.y - .92f, parkedModelId == 2 ? .37f : -.11f);
            return floor + new Vector3(-.36f, .48f, -.25f);
        }

        // The Impreza's windows are painted on its livery: their outlines there, in pixels of 2048 from the top left. Every colour of the car shares them.
        static readonly Vector2[][] Panes =
        {
            Pane(760,800, 850,793, 925,790, 942,795, 951,812, 955,860, 957,930, 953,1000, 945,1050, 936,1090, 925,1112, 905,1132, 872,1165, 850,1165, 790,1145, 731,1130, 731,1080, 734,1030, 740,960, 742,900, 747,850),   // windscreen
            Pane(1221,1601, 1260,1590, 1310,1572, 1360,1560, 1385,1560, 1405,1570, 1415,1590, 1421,1640, 1425,1720, 1426,1800, 1424,1860, 1420,1910, 1410,1932, 1390,1943, 1360,1942, 1300,1928, 1225,1908, 1219,1850, 1217,1750, 1218,1680),   // rear
            Pane(553,1456, 755,1452, 751,1560, 748,1574, 690,1573, 650,1568, 610,1552, 570,1525, 545,1500, 535,1478),
            Pane(790,1448, 1018,1443, 1015,1470, 1000,1500, 975,1525, 950,1548, 925,1562, 900,1570, 785,1578),
            Pane(478,1730, 480,1685, 520,1662, 560,1645, 610,1635, 694,1635, 699,1690, 697,1735, 665,1785, 590,1785),
            Pane(730,1640, 780,1644, 820,1652, 850,1663, 875,1680, 895,1705, 915,1735, 940,1775, 945,1788, 735,1782),
            // Bits of the windscreen, and one of a side window, that are painted elsewhere on the sheet
            Pane(1630,1308, 1659,1287, 1693,1288, 1693,1338, 1660,1342),
            Pane(1672,518, 1719,518, 1764,537, 1727,546, 1696,554),
            Pane(1707,356, 1745,356, 1732,411, 1715,389),
            Pane(1767,1772, 1789,1740, 1789,1814),
            Pane(921,1878, 959,1878, 983,1888, 947,1893),
            Pane(974,1008, 989,984, 989,1019, 975,1034),
            Pane(401,40, 414,34, 497,34, 493,54, 446,66, 414,70, 401,56),
        };
        static Vector2[] Pane(params float[] at)
        {
            var p = new Vector2[at.Length / 2];
            for (int i = 0; i < p.Length; i++) p[i] = new Vector2(at[2 * i] / 2048, 1 - at[2 * i + 1] / 2048);
            // Only the outer hull: the cut goes side by side, and a corner that dips inwards would leave slivers of painted glass in the pane
            System.Array.Sort(p, (a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var hull = new System.Collections.Generic.List<Vector2>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                foreach (var q in p)
                {
                    while (hull.Count >= start + 2 && Bend(hull[^2], hull[^1], q) <= 0) hull.RemoveAt(hull.Count - 1);
                    hull.Add(q);
                }
                hull.RemoveAt(hull.Count - 1);
                System.Array.Reverse(p);
            }
            return hull.ToArray();
            static float Bend(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        }

        struct Corner
        {
            public Vector3 at, normal; public Vector4 tangent; public Vector2 uv; public int index;   // -1: not in the mesh yet
            public static Corner Between(Corner a, Corner b, float t) => new()
            {
                at = Vector3.Lerp(a.at, b.at, t), normal = Vector3.Lerp(a.normal, b.normal, t).normalized,
                tangent = Vector4.Lerp(a.tangent, b.tangent, t), uv = Vector2.Lerp(a.uv, b.uv, t), index = -1
            };
        }

        // Cuts the body along those outlines, so that each pane ends exactly where its painted frame begins
        void OpenRallyWindows(MeshRenderer part, Transform model)
        {
            var filter = part.GetComponent<MeshFilter>();
            if (!filter || !filter.sharedMesh || !filter.sharedMesh.isReadable) return;
            var source = filter.sharedMesh;
            var at = new System.Collections.Generic.List<Vector3>(source.vertices);
            var normals = new System.Collections.Generic.List<Vector3>(source.normals);
            var tangents = new System.Collections.Generic.List<Vector4>(source.tangents);
            var uvs = new System.Collections.Generic.List<Vector2>(source.uv);
            if (uvs.Count != at.Count || normals.Count != at.Count) return;
            bool bent = tangents.Count == at.Count;
            var local = model.worldToLocalMatrix * part.transform.localToWorldMatrix;
            var panes = new System.Collections.Generic.List<int>();
            Corner Get(int i) => new() { at = at[i], normal = normals[i], tangent = bent ? tangents[i] : default, uv = uvs[i], index = i };
            int Put(Corner c)
            {
                if (c.index >= 0) return c.index;
                at.Add(c.at); normals.Add(c.normal); uvs.Add(c.uv);
                if (bent) tangents.Add(c.tangent);
                return at.Count - 1;
            }
            void Fill(System.Collections.Generic.List<Corner> shape, System.Collections.Generic.List<int> into)
            {
                if (shape.Count < 3) return;
                int first = Put(shape[0]), last = Put(shape[1]);
                for (int i = 2; i < shape.Count; i++)
                {
                    int next = Put(shape[i]);
                    into.Add(first); into.Add(last); into.Add(next);
                    last = next;
                }
            }
            cabMesh = Instantiate(source);
            var liner = new System.Collections.Generic.List<int>();
            var innerVert = new System.Collections.Generic.Dictionary<int, int>();
            int InnerCopy(int idx)
            {
                if (innerVert.TryGetValue(idx, out int cached)) return cached;
                at.Add(at[idx] - normals[idx] * .012f);
                normals.Add(-normals[idx]);
                uvs.Add(uvs[idx]);
                if (bent) tangents.Add(tangents[idx]);
                int madeIdx = at.Count - 1;
                innerVert[idx] = madeIdx;
                return madeIdx;
            }
            var made = new System.Collections.Generic.List<int>[source.subMeshCount];
            for (int slot = 0; slot < source.subMeshCount; ++slot)
            {
                var tris = source.GetTriangles(slot);
                var solid = made[slot] = new System.Collections.Generic.List<int>(tris.Length);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Corner a = Get(tris[i]), b = Get(tris[i + 1]), c = Get(tris[i + 2]);
                    var p = local.MultiplyPoint3x4((a.at + b.at + c.at) / 3f);
                    Vector2[] over = null;
                    if (p.y > .8f && p.y < 1.45f && p.z > -1.8f && p.z < 1.2f && Mathf.Abs(p.x) < .9f)
                    {
                        Vector2 low = Vector2.Min(a.uv, Vector2.Min(b.uv, c.uv)), high = Vector2.Max(a.uv, Vector2.Max(b.uv, c.uv));
                        foreach (var pane in Panes)
                        {
                            Vector2 from = pane[0], to = pane[0];
                            foreach (var q in pane) { from = Vector2.Min(from, q); to = Vector2.Max(to, q); }
                            if (low.x < to.x && high.x > from.x && low.y < to.y && high.y > from.y) { over = pane; break; }
                        }
                    }
                    if (over == null)
                    {
                        solid.Add(tris[i]); solid.Add(tris[i + 1]); solid.Add(tris[i + 2]);
                        int ia = InnerCopy(tris[i]), ib = InnerCopy(tris[i + 1]), ic = InnerCopy(tris[i + 2]);
                        liner.Add(ic); liner.Add(ib); liner.Add(ia);
                        continue;
                    }
                    // What lies outside each side of the outline stays body; what is left over is glass
                    float turn = 0;
                    for (int k = 0; k < over.Length; k++) { Vector2 q = over[k], r = over[(k + 1) % over.Length]; turn += q.x * r.y - r.x * q.y; }
                    var shape = new System.Collections.Generic.List<Corner> { a, b, c };
                    for (int k = 0; k < over.Length && shape.Count > 0; k++)
                    {
                        Vector2 q = over[k], way = over[(k + 1) % over.Length] - q;
                        float Side(Corner v) => (way.x * (v.uv.y - q.y) - way.y * (v.uv.x - q.x)) * Mathf.Sign(turn);
                        var inside = new System.Collections.Generic.List<Corner>();
                        var outside = new System.Collections.Generic.List<Corner>();
                        for (int n = 0; n < shape.Count; n++)
                        {
                            Corner v = shape[n], w = shape[(n + 1) % shape.Count];
                            float d = Side(v), e = Side(w);
                            (d >= 0 ? inside : outside).Add(v);
                            if (d >= 0 == e >= 0) continue;
                            var cut = Corner.Between(v, w, d / (d - e));
                            inside.Add(cut); outside.Add(cut);
                        }
                        Fill(outside, solid);
                        shape = inside;
                    }
                    Fill(shape, panes);
                }
            }
            if (!cabInterior)
            {
                var std = Shader.Find("Standard");
                cabInterior = new Material(std ? std : cabGlass.shader) { color = new Color(.08f, .085f, .095f) };
                if (cabInterior.HasProperty("_Glossiness")) cabInterior.SetFloat("_Glossiness", .15f);
                if (cabInterior.HasProperty("_Metallic")) cabInterior.SetFloat("_Metallic", .05f);
            }
            if (at.Count > 65000) cabMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            cabMesh.Clear();
            cabMesh.SetVertices(at);
            cabMesh.SetNormals(normals);
            if (bent) cabMesh.SetTangents(tangents);
            cabMesh.SetUVs(0, uvs);
            cabMesh.subMeshCount = source.subMeshCount + 2;
            for (int slot = 0; slot < source.subMeshCount; slot++) cabMesh.SetTriangles(made[slot], slot, false);
            cabMesh.SetTriangles(panes, source.subMeshCount, false);
            cabMesh.SetTriangles(liner, source.subMeshCount + 1, false);
            cabMesh.RecalculateBounds();
            var mats = part.sharedMaterials;
            System.Array.Resize(ref mats, cabMesh.subMeshCount);
            mats[source.subMeshCount] = cabGlass;
            mats[source.subMeshCount + 1] = cabInterior;
            filter.sharedMesh = cabMesh;
            part.sharedMaterials = mats;
            BuildRallyCabin(model);
        }

        // Opaque floorpan, bulkheads, console, and bucket seats so clear windows never show the road underneath
        void BuildRallyCabin(Transform model)
        {
            if (model.Find("CabinInterior")) return;
            var root = new GameObject("CabinInterior").transform;
            root.SetParent(model, false);
            void Slab(string name, Vector3 pos, Vector3 scale, Quaternion rot = default)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = name;
                Destroy(g.GetComponent<Collider>());
                g.transform.SetParent(root, false);
                g.transform.localPosition = pos;
                g.transform.localRotation = rot == default ? Quaternion.identity : rot;
                g.transform.localScale = scale;
                var mr = g.GetComponent<MeshRenderer>();
                mr.sharedMaterial = cabInterior;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            Slab("Floorpan", new Vector3(0, .28f, -.15f), new Vector3(1.32f, .06f, 2.15f));
            Slab("FirewallDash", new Vector3(0, .68f, .64f), new Vector3(1.30f, .48f, .38f));
            Slab("RearBulkhead", new Vector3(0, .72f, -1.08f), new Vector3(1.28f, .54f, .44f));
            Slab("CenterTunnel", new Vector3(0, .44f, -.10f), new Vector3(.20f, .30f, 1.45f));
            foreach (float x in new[] { -.36f, .36f })
            {
                Slab(x < 0 ? "SeatCushion_L" : "SeatCushion_R", new Vector3(x, .42f, -.22f), new Vector3(.44f, .12f, .46f));
                Slab(x < 0 ? "SeatBack_L" : "SeatBack_R", new Vector3(x, .76f, -.46f), new Vector3(.44f, .62f, .10f), Quaternion.Euler(-12f, 0, 0));
            }
        }

        void Start()
        {
            InitializePhysics();
        }

        void InitializePhysics()
        {
            if (initialized && rb != null) return;
            rb = GetComponent<Rigidbody>();
            if (!GetComponent<CarRam>()) gameObject.AddComponent<CarRam>();

            float mass = physics?.body?.massKg > 100f ? physics.body.massKg : 1431f;
            rb.mass = mass;
            rb.sleepThreshold = 0f;
            rb.linearDamping = 0f;
            rb.angularDamping = 0.05f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            // True RBR inertia tensor: RBR (X lateral/pitch, Y longitudinal/roll, Z vertical/yaw) -> Unity (X pitch, Y yaw, Z roll)
            if (physics?.body != null)
            {
                var d = physics.body.inertiaDiagonal;
                if (d.x > 0f && d.y > 0f && d.z > 0f)
                {
                    rb.inertiaTensor = new Vector3(1f / d.x, 1f / d.z, 1f / d.y);
                    rb.inertiaTensorRotation = Quaternion.identity;
                }
            }

            // Compute wheel hardpoints from existing WheelCollider transforms (and disable WheelCollider so it doesn't fight our solver)
            float dataRadius = physics != null ? physics.WheelRadiusM : 0.315f;
            float wheelRadius = modelWheelRadius > 0f ? modelWheelRadius : dataRadius;
            radiusScale = wheelRadius / Mathf.Max(dataRadius, 0.1f);

            float frontZ = 0f, rearZ = 0f, leftX = 0f, rightX = 0f;
            for (int i = 0; i < 4; i++)
            {
                Vector3 mountLocal;
                float r = wheelRadius;
                if (i < wheels.Length && wheels[i] != null)
                {
                    mountLocal = transform.InverseTransformPoint(wheels[i].transform.position);
                    if (modelWheelRadius <= 0f && wheels[i].radius > 0.05f) r = wheels[i].radius;
                    wheels[i].enabled = false;
                }
                else
                {
                    float x = (i % 2 == 0 ? -0.73f : 0.73f);
                    float z = (i < 2 ? 1.26f : -1.26f);
                    mountLocal = new Vector3(x, 0.10f, z);
                }

                if (i < 2) frontZ += mountLocal.z * 0.5f;
                else rearZ += mountLocal.z * 0.5f;
                if (i % 2 == 0) leftX += mountLocal.x * 0.5f;
                else rightX += mountLocal.x * 0.5f;

                ws[i].mountLocal = mountLocal;
                ws[i].radius = r;
            }

            wheelbase = Mathf.Max(Mathf.Abs(frontZ - rearZ), 1.5f);
            trackWidth = Mathf.Max(Mathf.Abs(rightX - leftX), 1.0f);

            // Set RBR Center of Mass: ~55% front weight distribution, low CoG (~0.34m above ground)
            float midZ = 0.5f * (frontZ + rearZ);
            float frontBiasZ = midZ + wheelbase * 0.05f;
            if (physics?.body?.frontWeightFraction > 0f)
                frontBiasZ = Mathf.Lerp(rearZ, frontZ, physics.body.frontWeightFraction);
            rb.centerOfMass = new Vector3(0f, cogHeightOffset, frontBiasZ);

            // Calculate static corner weights from CoG position
            float g = Mathf.Abs(Physics.gravity.y);
            float distToRear = Mathf.Clamp(frontBiasZ - rearZ, 0.2f * wheelbase, 0.8f * wheelbase);
            float frontWeightFrac = distToRear / wheelbase;
            float frontCornerWeight = mass * g * frontWeightFrac * 0.5f;
            float rearCornerWeight = mass * g * (1f - frontWeightFrac) * 0.5f;

            // ARBs from default setup
            if (physics?.defaultSetup != null)
            {
                if (physics.defaultSetup.frontArb > 0f) frontArbStiffness = physics.defaultSetup.frontArb;
                if (physics.defaultSetup.rearArb > 0f) rearArbStiffness = physics.defaultSetup.rearArb;
            }

            // Populate per-corner RBR suspension & wheel inertia parameters
            const float SettledHubY = -0.026f;
            for (int i = 0; i < 4; i++)
            {
                var corner = physics?.wheels?.GetCorner(i);
                var sp = physics?.springDamperDefaults?.GetCorner(i);

                float invM = corner != null && corner.inverseMass > 0f ? corner.inverseMass : 0.045f;
                float wMass = Mathf.Clamp(1f / invM, 14f, 35f);
                ws[i].inertia = Mathf.Max(0.5f * wMass * ws[i].radius * ws[i].radius, 0.75f);

                ws[i].springStiffness = sp != null && sp.springStiffness > 1000f ? sp.springStiffness : (i < 2 ? 52400f : 42400f);
                ws[i].helperStiffness = sp != null && sp.helperSpringStiffness > 1000f ? sp.helperSpringStiffness : (i < 2 ? 39300f : 31800f);
                ws[i].helperMinLength = sp != null && sp.helperSpringMinLength > 0.005f ? sp.helperSpringMinLength : 0.032f;
                ws[i].dampingBump = sp != null && sp.dampingBump > 100f ? sp.dampingBump : (i < 2 ? 5900f : 4800f);
                ws[i].dampingRebound = sp != null && sp.dampingRebound > 100f ? sp.dampingRebound : (i < 2 ? 6360f : 5170f);

                // Bump stop engages ~5.5cm above settled ride height
                float hubDropAtRest = Mathf.Clamp(ws[i].mountLocal.y - SettledHubY, 0.06f, MaxSuspensionTravel - 0.06f);
                ws[i].staticCompression = MaxSuspensionTravel - hubDropAtRest;
                ws[i].bumpEngagePos = Mathf.Min(ws[i].staticCompression + 0.055f, MaxSuspensionTravel - 0.02f);
                ws[i].bumpRubberStiffness = corner?.springDamper != null && corner.springDamper.bumpRubberStiffness > 1000f
                    ? Mathf.Min(corner.springDamper.bumpRubberStiffness, 180000f)
                    : 160000f;

                // Spring perch preload so car settles cleanly at SettledHubY under 9.81 m/s^2 gravity
                float rawAtStatic = EvalDualRateSpring(ws[i], ws[i].staticCompression);
                float targetStaticWeight = i < 2 ? frontCornerWeight : rearCornerWeight;
                ws[i].preloadForce = targetStaticWeight - rawAtStatic;
                ws[i].compression = ws[i].staticCompression;
                ws[i].prevCompression = ws[i].staticCompression;
            }

            drivetrain.Initialize(physics, radiusScale);
            if (controls == null) controls = Resources.Load<RbrControlsConfig>("RbrControls");
            CameraViewIndex = controls != null ? (int)controls.cameraView : 0;
            controlUnit.Initialize(physics, controls);
            currentGear = drivetrain.CurrentGear;
            engineRpm = drivetrain.EngineRpm;
            initialized = true;
        }

        static float EvalDualRateSpring(in WheelState w, float comp)
        {
            if (comp <= 0f) return 0f;
            float kSeries = (w.springStiffness * w.helperStiffness) / (w.springStiffness + w.helperStiffness);
            if (comp <= w.helperMinLength) return comp * kSeries;
            return w.helperMinLength * kSeries + (comp - w.helperMinLength) * w.springStiffness;
        }

        void Update()
        {
            if (!playerControl || Replica || ScriptedInput != null) return;
            if (AlliantTower.GameMenu.Open || AlliantTower.GameHUD.BlocksGameplay)
            {
                throttle = steer = handbrake = clutch = 0f;
                brake = 0.5f;
                return;
            }

            var cfg = controls;
            bool manual = cfg != null && cfg.IsManualShift;
            float dt = Time.deltaTime;

            // ── Steering ───────────────────────────────────────
            float rawSteer = Input.GetAxisRaw(cfg != null ? cfg.steerAxis : "Horizontal");
            float speedK = rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;
            float processedSteer = RbrInputProcessor.ProcessSteering(
                rawSteer,
                cfg != null ? cfg.steerDeadZone : 0.02f,
                cfg != null ? cfg.steerSaturation : 0.98f,
                cfg != null ? cfg.steerLinearity : 0.35f,
                cfg != null ? cfg.steerSpeedSensitivity : 0.70f,
                speedK,
                dt,
                ref smoothedSteer,
                cfg != null ? cfg.steerSpeed : 12f);

            // Keyboard assist (speed-sensitive + countersteer) — layered on top of linearity
            bool useKeyboardAssist = cfg == null || cfg.keyboardAssist;
            if (useKeyboardAssist)
            {
                float speedScale = Mathf.Lerp(1f, 0.24f, Mathf.Clamp01(speedK / 160f));
                float assistAngleDeg = 0f;
                Vector3 localVel = transform.InverseTransformDirection(rb != null ? rb.linearVelocity : Vector3.zero);
                if (localVel.z > 5f)
                {
                    float bodySlipDeg = Mathf.Atan2(localVel.x, localVel.z) * Mathf.Rad2Deg;
                    if (Mathf.Abs(bodySlipDeg) > 4f)
                    {
                        float maxLockDeg = physics != null ? physics.MaxSteeringDeg : 57f;
                        assistAngleDeg = Mathf.Clamp(bodySlipDeg * 0.42f, -maxLockDeg * 0.55f, maxLockDeg * 0.55f);
                    }
                }
                steer = processedSteer * speedScale + (assistAngleDeg / Mathf.Max(physics != null ? physics.MaxSteeringDeg : 57f, 1f));
                steer = Mathf.Clamp(steer, -1f, 1f);
            }
            else
            {
                steer = processedSteer;
            }

            // ── Throttle & Brake ───────────────────────────────
            float fwdSpeed = rb != null ? Vector3.Dot(rb.linearVelocity, transform.forward) : 0f;
            bool hasBrakeAxis = cfg != null && cfg.HasBrakeAxis;
            bool hasThrottleAxis = cfg != null && !string.IsNullOrEmpty(cfg.throttleAxis);

            if (hasBrakeAxis)
            {
                // Separate throttle and brake axes (pedal set / wheel)
                float rawThrottle = hasThrottleAxis ? Input.GetAxisRaw(cfg.throttleAxis) : Input.GetAxisRaw("Vertical");
                float rawBrake = Input.GetAxisRaw(cfg.brakeAxis);

                throttle = RbrInputProcessor.ProcessPedal(
                    rawThrottle, cfg.throttleDeadZone, cfg.throttleSaturation,
                    cfg.throttleRate, dt, ref smoothedThrottle, cfg.throttleInvert);

                brake = RbrInputProcessor.ProcessPedal(
                    rawBrake, cfg.brakeDeadZone, cfg.brakeSaturation,
                    cfg.brakeRate, dt, ref smoothedBrake);

                if (!manual && Mathf.Abs(fwdSpeed) < 1.2f && Input.GetKeyDown(cfg.shiftDownKey)) reverse = !reverse;

            }
            else
            {
                // Combined throttle/brake axis (keyboard / gamepad trigger)
                string tAxis = cfg != null && !string.IsNullOrEmpty(cfg.throttleAxis)
                    ? cfg.throttleAxis : "Vertical";
                float rawCombined = Input.GetAxisRaw(tAxis);
                if (cfg != null && cfg.throttleInvert) rawCombined = -rawCombined;

                bool pedalReverse = reverse;
                var (t, b) = RbrInputProcessor.ProcessCombinedPedal(
                    rawCombined,
                    cfg != null ? cfg.throttleDeadZone : 0.03f,
                    cfg != null ? cfg.brakeDeadZone : 0.03f,
                    fwdSpeed,
                    ref pedalReverse);
                if (!manual) reverse = pedalReverse;
                else
                {
                    t = Mathf.Max(0f, rawCombined);
                    b = Mathf.Max(0f, -rawCombined);
                }

                throttle = RbrInputProcessor.ProcessPedal(
                    t, manual ? cfg.throttleDeadZone : 0f, cfg != null ? cfg.throttleSaturation : 0.98f, cfg != null ? cfg.throttleRate : 8f, dt, ref smoothedThrottle);

                // Brake from combined axis OR dedicated brake key
                float brakeFromKey = Input.GetKey(cfg != null ? cfg.brakeKey : KeyCode.Space) ? 1f : 0f;
                float rawB = Mathf.Max(b, brakeFromKey);
                brake = RbrInputProcessor.ProcessPedal(
                    rawB, manual ? cfg.brakeDeadZone : 0f, cfg != null ? cfg.brakeSaturation : 0.98f, cfg != null ? cfg.brakeRate : 14f, dt, ref smoothedBrake);
            }

            // ── Clutch ─────────────────────────────────────────
            bool autoClutch = cfg == null || cfg.autoClutch;
            if (!autoClutch)
            {
                float rawClutch = 0f;
                if (cfg.HasClutchAxis)
                    rawClutch = Input.GetAxisRaw(cfg.clutchAxis);
                else if (Input.GetKey(cfg.clutchKey))
                    rawClutch = 0f; // Button pressed = clutch in (disengaged)
                else
                    rawClutch = 1f; // Button not pressed = clutch out (engaged)

                clutch = RbrInputProcessor.ProcessClutch(
                    rawClutch, cfg.clutchDeadZone, cfg.clutchBitePoint, cfg.clutchSlip, dt, ref smoothedClutch, cfg.clutchSaturation, cfg.clutchRate);
            }
            else
            {
                clutch = 1f; // Auto-clutch: always engaged (drivetrain handles slip internally)
                smoothedClutch = 1f;
            }

            // ── Handbrake ──────────────────────────────────────
            float rawHb = 0f;
            if (cfg != null && cfg.HasHandbrakeAxis)
                rawHb = Input.GetAxisRaw(cfg.handbrakeAxis);
            else if (Input.GetKey(cfg != null ? cfg.handbrakeKey : KeyCode.LeftShift))
                rawHb = 1f;

            handbrake = RbrInputProcessor.ProcessPedal(
                rawHb, cfg != null ? cfg.handbrakeDeadZone : 0.05f,
                cfg != null ? cfg.handbrakeSaturation : 0.98f, cfg != null ? cfg.handbrakeRate : 0f, dt, ref smoothedHandbrake);

            // ── Shifting ───────────────────────────────────────
            var shiftMode = cfg != null ? cfg.shiftMode : RbrControlsConfig.ShiftMode.Auto;
            shiftCooldownTimer -= dt;
            if (shiftCooldownTimer <= 0f && !drivetrain.IsShifting && cfg != null)
            {
                if (shiftMode == RbrControlsConfig.ShiftMode.HPattern && (autoClutch || clutch < 0.5f))
                {
                    for (int g = 0; g < (cfg.hPatternKeys?.Length ?? 0) && g <= drivetrain.GearCount; g++)
                    {
                        if (cfg.hPatternKeys[g] == KeyCode.None || !Input.GetKeyDown(cfg.hPatternKeys[g])) continue;
                        if ((g == 0 || reverse) && Mathf.Abs(fwdSpeed) > 1.2f) break;
                        reverse = g == 0;
                        requestedGear = Mathf.Max(1, g);
                        shiftCooldownTimer = cfg.shiftCooldown;
                        break;
                    }
                }
                else if (shiftMode == RbrControlsConfig.ShiftMode.Sequential || shiftMode == RbrControlsConfig.ShiftMode.SemiAuto || shiftMode == RbrControlsConfig.ShiftMode.Auto)
                {
                    if (Input.GetKeyDown(cfg.shiftUpKey))
                    {
                        if (reverse) reverse = false;
                        else shiftUp = true;
                        shiftCooldownTimer = cfg.shiftCooldown;
                    }
                    else if (Input.GetKeyDown(cfg.shiftDownKey))
                    {
                        if (manual && drivetrain.CurrentGear <= 1 && Mathf.Abs(fwdSpeed) < 1.2f) reverse = true;
                        else shiftDown = true;
                        shiftCooldownTimer = cfg.shiftCooldown;
                    }
                }
            }

            // Neutral key
            if (cfg != null && cfg.neutralKey != KeyCode.None && Input.GetKeyDown(cfg.neutralKey))
            {
                // Put in neutral by shifting to 0
                reverse = false;
                requestedGear = 0;
            }

            // ── Camera ─────────────────────────────────────────
            if (Input.GetKeyDown(cfg != null ? cfg.cameraCycleKey : KeyCode.C))
            {
                CameraViewIndex = (CameraViewIndex + 1) % 5;
            }

            // Look left/right
            IsLookingAside = false;
            LookAngle = 0f;
            if (cfg != null)
            {
                if (cfg.lookLeftKey != KeyCode.None && Input.GetKey(cfg.lookLeftKey))
                { IsLookingAside = true; LookAngle = -1f; }
                if (cfg.lookRightKey != KeyCode.None && Input.GetKey(cfg.lookRightKey))
                { IsLookingAside = true; LookAngle = 1f; }
                if (cfg.lookBackKey != KeyCode.None && Input.GetKey(cfg.lookBackKey))
                { IsLookingAside = true; LookAngle = 0f; /* signal for 180 */ }
            }

            else
            {
                LookAngle = Input.GetKey(KeyCode.Q) ? -1f : Input.GetKey(KeyCode.V) ? 1f : 0f;
                IsLookingAside = LookAngle != 0f || Input.GetKey(KeyCode.B);
            }

            // Car reset
            if (Input.GetKeyDown(cfg != null ? cfg.resetCarKey : KeyCode.R))
                recover = true;
        }

        void RecoverCar()
        {
            var t = transform;
            t.SetPositionAndRotation(t.position + Vector3.up * 1.2f, Quaternion.Euler(0, t.eulerAngles.y, 0));
            if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            ResetState();
        }

        RamLanding pendingLanding;
        internal bool ramProtected;
        Vector3 beforeContact;
        float ramCooldown;

        public static void RamExempt(RallyCar car, bool exempt)
        {
            if (!car) return;
            car.ramProtected = exempt;
            if (exempt && car.TryGetComponent(out RamLanding landing)) landing.Disarm();
        }

        internal static void RamDamage(Vector3 point, float reach = 7f, float damage = 480f)
        {
            // Use the rocket's structural damage without its player splash or mission detonator.
            foreach (var col in Physics.OverlapSphere(point, reach))
                if (col.enabled && col.TryGetComponent(out AlliantTower.BreakableBuilding building))
                {
                    building.Prepare();
                    if (!building.Ready) building.Hit(point, reach, damage, 13f);
                }
            AlliantTower.Explosive.Damage(point, reach, damage, 13f, null);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.45f, point);
            if (GameAudio.Instance) GameAudio.Instance.Rubble(point, 18000f);
        }

        void OnCollisionEnter(Collision hit)
        {
            if (Replica || SessionManager.IsReplica || !rb || ramProtected || hit.contactCount == 0 ||
                Time.time < ramCooldown || beforeContact.sqrMagnitude < 1f) return;
            var contact = hit.GetContact(0);
            Vector3 direction = -contact.normal;
            if (Mathf.Abs(direction.y) > .65f) return;
            direction.y = 0;
            direction.Normalize();
            float closing = Mathf.Abs(Vector3.Dot(hit.relativeVelocity, direction));
            float into = Vector3.Dot(beforeContact, direction);
            if (closing < 10f || into < 5f)
            {
                if (!hit.rigidbody && closing >= .8f && into >= .5f && ParkedCarManager.Instance)
                {
                    Vector3 nudge = direction * Mathf.Clamp(closing * 0.9f, 1.5f, 8f);
                    if (ParkedCarManager.Instance.Ram(hit.collider, contact.point, nudge, arm: false))
                        ramCooldown = Time.time + .25f;
                }
                return;
            }
            Vector3 launch = direction * Mathf.Clamp(closing, 15f, 35f)
                           + Vector3.up * Mathf.Clamp(closing * .8f, 13f, 23f);
            if (hit.rigidbody)
            {
                if (!hit.rigidbody.TryGetComponent(out RallyCar target) || target.ramProtected ||
                    hit.rigidbody.isKinematic || Time.time < target.ramCooldown ||
                    into < -Vector3.Dot(target.beforeContact, direction)) return;
                target.ramCooldown = Time.time + 1f;
                target.DebrisStrike(480f);
                hit.rigidbody.linearVelocity = launch;
                hit.rigidbody.angularVelocity = Vector3.Cross(Vector3.up, direction) * 5f;
                target.pendingLanding = RamLanding.Arm(hit.rigidbody.gameObject);
            }
            else if (!ParkedCarManager.Instance ||
                     !ParkedCarManager.Instance.Ram(hit.collider, contact.point, launch)) return;
            ramCooldown = Time.time + .35f;
            RamDamage(contact.point);
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.RallyCar);
#endif
            beforeContact = rb ? rb.linearVelocity : Vector3.zero;
            if (Replica) return;
            if (!initialized) InitializePhysics();
            if (physics == null || rb == null) return;

            ++simulationTick;
            var command = ReadCommand();
            Simulate(command, Time.fixedDeltaTime);
        }

        void Simulate(in VehicleCommand command, float fullDt)
        {
            ApplyCommand(command);
            float subDt = fullDt / Substeps;

            // Sync manual/auto shift requests and gear state with drivetrain
            drivetrain.Reverse = reverse;

            // Auto-shift evaluation from RBR ControlUnit (NGP per-gear RPM thresholds)
            var shiftMode = controls != null ? controls.shiftMode : RbrControlsConfig.ShiftMode.Auto;
            bool autoGears = Story || shiftMode == RbrControlsConfig.ShiftMode.Auto ||
                             shiftMode == RbrControlsConfig.ShiftMode.SemiAuto;
            AbsActive = TcActive = EscActive = false;
            if (autoGears && drivetrain.CurrentGear == 0 && throttle > 0.05f) drivetrain.SelectGear(1);
            if (occupied && autoGears && !shiftUp && !shiftDown && shiftCooldownTimer <= 0f)
            {
                Vector3 autoLocalVel = transform.InverseTransformDirection(rb.linearVelocity);
                float autoBodySlipDeg = autoLocalVel.z > 2.5f
                    ? Mathf.Atan2(autoLocalVel.x, autoLocalVel.z) * Mathf.Rad2Deg
                    : 0f;
                int speedMatchedGear = drivetrain.FindBestDownshiftGear(
                    drivetrain.CurrentGear,
                    rb.linearVelocity.magnitude,
                    ws[0].radius,
                    controlUnit.GearUpshiftRpm);

                int autoTarget = controlUnit.EvaluateAutoShift(
                    drivetrain.EngineRpm, throttle, drivetrain.CurrentGear,
                    drivetrain.GearCount, reverse, drivetrain.IsShifting, fullDt,
                    brake, handbrake, MaxLongitudinalSlip, autoBodySlipDeg, speedMatchedGear);
                if (autoTarget == drivetrain.CurrentGear + 1) shiftUp = true;
                else if (autoTarget == drivetrain.CurrentGear - 1) shiftDown = true;
                else if (autoTarget > 0 && autoTarget != drivetrain.CurrentGear) drivetrain.SelectGear(autoTarget);
            }

            if (shiftUp) drivetrain.RequestShiftUp();
            if (shiftDown) drivetrain.RequestShiftDown();
            shiftUp = false;
            shiftDown = false;

            // Left-foot braking detection (RBR safety: cuts throttle if both pedals pressed)
            float demand = occupied && !controlUnit.DetectLeftFootBraking(throttle, brake) ? throttle * (1f - .65f * DebrisDamage) : 0f;

            demand *= power;
            if (topSpeed > 0) demand *= Mathf.Clamp01((topSpeed - rb.linearVelocity.magnitude) / 1.5f);

            Vector3 bodyVel = rb.linearVelocity;
            Vector3 bodyAngVel = rb.angularVelocity;
            float kmh = bodyVel.magnitude * 3.6f;

            if (!occupied)
            {
                throttle = steer = handbrake = 0f;
                reverse = false;
                brake = kmh < 5f ? 1f : 0.12f;
            }

            // ---- Steering (with Ackermann) ----
            // steer is already fully processed by RbrInputProcessor in Update()
            // (dead zone → saturation → linearity → speed sensitivity → keyboard assist)
            float maxLockDeg = physics.MaxSteeringDeg;
            float centerSteerDeg = Mathf.Clamp(steer * maxLockDeg + steeringPullDeg, -maxLockDeg, maxLockDeg);
            ApplyAckermann(centerSteerDeg, out ws[0].steerAngleDeg, out ws[1].steerAngleDeg);
            ws[2].steerAngleDeg = 0f;
            ws[3].steerAngleDeg = 0f;

            // ---- SphereCast wheel ground contact once per FixedUpdate (geometry doesn't change within substeps) ----
            int groundedCount = 0;
            RbrSurfaceType dominantSurface = RbrSurfaceType.Tarmac;
            Vector3 up = transform.up;
            for (int i = 0; i < 4; i++)
            {
                Vector3 mountWorld = transform.TransformPoint(ws[i].mountLocal);
                float castRadius = ws[i].radius * 0.38f;
                const float StartMargin = 0.06f;
                Vector3 origin = mountWorld + up * (castRadius + StartMargin);
                float castLen = StartMargin + MaxSuspensionTravel + ws[i].radius;

                bool hitFound = false;
                float bestDist = float.MaxValue;
                RaycastHit bestHit = default;

                int n = Physics.SphereCastNonAlloc(origin, castRadius, -up, castBuffer, castLen, Player.World, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n; k++)
                {
                    var h = castBuffer[k];
                    if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
                    if (h.distance <= 0f) continue;
                    if (h.distance < bestDist)
                    {
                        bestDist = h.distance;
                        bestHit = h;
                        hitFound = true;
                    }
                }

                ws[i].grounded = hitFound;
                if (hitFound)
                {
                    // The suspension can catch a landing before the chassis makes contact.
                    if (pendingLanding && rb.linearVelocity.y < -2f &&
                        pendingLanding.Land(bestHit.collider, bestHit.point)) pendingLanding = null;
                    groundedCount++;
                    ws[i].hitPoint = bestHit.point;
                    ws[i].hitNormal = bestHit.normal;
                    ws[i].hitDistToGround = Mathf.Max(0f, bestDist - StartMargin);
                    ws[i].surface = RbrTireModel.DetectSurface(bestHit.collider);
                    dominantSurface = ws[i].surface;
                }
                else
                {
                    ws[i].hitDistToGround = MaxSuspensionTravel + ws[i].radius;
                    ws[i].surface = RbrSurfaceType.Tarmac;
                }
            }
            GroundedWheelCount = groundedCount;
            CurrentSurface = dominantSurface;

            // ---- Brake torque per corner (hydraulic pressure * piston area * r_eff * mu_pad) ----
            float frontBrakeNm = 0f, rearBrakeNm = 0f, handbrakeNm = 0f;
            if (brake > 0.001f)
            {
                float pF = physics.defaultSetup?.brakePressureFront > 0f ? physics.defaultSetup.brakePressureFront : 6620000f;
                float pR = physics.defaultSetup?.brakePressureRear > 0f ? physics.defaultSetup.brakePressureRear : 3720000f;
                float aF = physics.brakes?.frontCorner?.pistonArea > 0f ? physics.brakes.frontCorner.pistonArea : 0.004959f;
                float aR = physics.brakes?.rearCorner?.pistonArea > 0f ? physics.brakes.rearCorner.pistonArea : 0.003177f;
                float rF = physics.brakes?.frontCorner?.radiusEff > 0f ? physics.brakes.frontCorner.radiusEff : 0.127f;
                float rR = physics.brakes?.rearCorner?.radiusEff > 0f ? physics.brakes.rearCorner.radiusEff : 0.127f;
                float muPad = physics.brakes?.cofMid > 0.1f ? physics.brakes.cofMid : 0.445f;
                // Two pads per caliper (inner + outer), scaled by model wheel radius
                frontBrakeNm = pF * brake * aF * rF * muPad * 2f * radiusScale;
                rearBrakeNm = pR * brake * aR * rR * muPad * 2f * radiusScale;
            }
            if (handbrake > 0.001f)
            {
                float hbP = physics.drivetrain?.maxHandbrakePressure > 0f ? physics.drivetrain.maxHandbrakePressure : 10800000f;
                handbrakeNm = hbP * handbrake * 0.003177f * 0.127f * 0.445f * 2.2f * radiusScale;
            }

            // ---- 200 Hz Substepped Solver ----
            Vector3 comWorld = rb.worldCenterOfMass;
            Vector3 invInertiaLocal = new Vector3(
                1f / Mathf.Max(rb.inertiaTensor.x, 1f),
                1f / Mathf.Max(rb.inertiaTensor.y, 1f),
                1f / Mathf.Max(rb.inertiaTensor.z, 1f));
            float invMass = 1f / Mathf.Max(rb.mass, 100f);

            Vector3 totalImpulse = Vector3.zero;
            Vector3 totalAngularImpulse = Vector3.zero;
            float peakBumpImpact = 0f;
            float peakLatSlip = 0f, peakLongSlip = 0f, peakCombined = 0f;
            float accumSqueal = 0f;

            Vector3 fwd = transform.forward;
            Vector3 right = transform.right;

            for (int step = 0; step < Substeps; step++)
            {
                // 1. Update suspension compressions (integrating vertical body motion across substeps)
                float[] cornerNormalForce = new float[4];
                for (int i = 0; i < 4; i++)
                {
                    ws[i].prevCompression = ws[i].compression;
                    if (ws[i].grounded)
                    {
                        // Predict slight vertical displacement during substeps from bodyVel & bodyAngVel
                        Vector3 mountWorld = transform.TransformPoint(ws[i].mountLocal);
                        Vector3 rCom = mountWorld - comWorld;
                        Vector3 ptVel = bodyVel + Vector3.Cross(bodyAngVel, rCom);
                        float hubDrop = ws[i].hitDistToGround - ws[i].radius;
                        float baseComp = Mathf.Clamp(MaxSuspensionTravel - hubDrop, 0f, MaxSuspensionTravel);
                        if (step == 0)
                            ws[i].compression = baseComp;
                        else
                            ws[i].compression = Mathf.Clamp(ws[i].compression - Vector3.Dot(ptVel, up) * subDt, 0f, MaxSuspensionTravel);
                    }
                    else
                    {
                        // Unloaded wheel smoothly extends to full droop
                        ws[i].compression = Mathf.MoveTowards(ws[i].compression, 0f, 1.8f * subDt);
                    }
                }

                // 2. Anti-Roll Bars (front & rear)
                float frontArbForce = (ws[0].compression - ws[1].compression) * frontArbStiffness;
                float rearArbForce = (ws[2].compression - ws[3].compression) * rearArbStiffness;

                // 3. Suspension vertical forces (dual-rate spring + preload + asymmetric damper + bump stop + ARB)
                Vector3 stepForce = Vector3.zero;
                Vector3 stepTorque = Vector3.zero;

                for (int i = 0; i < 4; i++)
                {
                    if (!ws[i].grounded)
                    {
                        cornerNormalForce[i] = 0f;
                        continue;
                    }

                    Vector3 mountWorld = transform.TransformPoint(ws[i].mountLocal);
                    Vector3 rMount = mountWorld - comWorld;
                    Vector3 ptVel = bodyVel + Vector3.Cross(bodyAngVel, rMount);

                    // Compression velocity (positive = compressing upward into chassis)
                    float compVel = -Vector3.Dot(ptVel, up);

                    float fSpring = EvalDualRateSpring(ws[i], ws[i].compression) + ws[i].preloadForce;

                    // Progressive bump rubber stop
                    float fBump = 0f;
                    if (ws[i].compression > ws[i].bumpEngagePos)
                    {
                        float over = ws[i].compression - ws[i].bumpEngagePos;
                        fBump = over * ws[i].bumpRubberStiffness;
                        if (compVel > 0.6f)
                            peakBumpImpact = Mathf.Max(peakBumpImpact, Mathf.Clamp01((compVel - 0.6f) / 4.5f) * Mathf.Clamp01(over / 0.04f));
                    }

                    // Asymmetric bump/rebound damping
                    float dampCoeff = compVel >= 0f ? ws[i].dampingBump : ws[i].dampingRebound;
                    float fDamp = compVel * dampCoeff;

                    // ARB contribution (+ on more compressed wheel, - on less compressed wheel)
                    float fArb = i switch
                    {
                        0 => frontArbForce,
                        1 => -frontArbForce,
                        2 => rearArbForce,
                        _ => -rearArbForce
                    };

                    // Tire can only push UP on the car, never pull it into the road
                    float fz = Mathf.Max(0f, fSpring + fBump + fDamp + fArb);
                    // Safety clamp against extreme penetration spikes
                    fz = Mathf.Min(fz, rb.mass * 35f);
                    cornerNormalForce[i] = fz;

                    // Apply suspension push along road normal (blended with strut axis)
                    Vector3 suspForce = ws[i].hitNormal * fz;
                    stepForce += suspForce;
                    stepTorque += Vector3.Cross(rMount, suspForce);
                }

                // 4. Drivetrain substep (flywheel, clutch, gearbox, 3 differentials)
                for (int i = 0; i < 4; i++) wheelOmegas[i] = ws[i].omega;
                float fwdSpeed = Vector3.Dot(bodyVel, fwd);
                drivetrain.Step(subDt, occupied, false, demand * tractionScale, brake,
                    handbrake, fwdSpeed, wheelOmegas, wheelDriveTorques,
                    controls != null && !controls.autoClutch && !Story ? clutch : -1f,
                    controlUnit.GetCenterDiffLockFromMap(kmh), controls != null && controls.overrideCarSetup ? controls : null,
                    controlUnit.CenterDiffHandbrakeRelease);

                // 5. Combined-slip Pacejka Tire Forces + Wheel Spin Integration
                float stepSquealSum = 0f, stepSquealMax = 0f;
                for (int i = 0; i < 4; i++)
                {
                    float cornerBrakeNm = (i < 2 ? frontBrakeNm : rearBrakeNm + handbrakeNm);
                    if (i < 2) cornerBrakeNm += (i == 0 ? escLeft : escRight) * 2000f * radiusScale;

                    if (ws[i].grounded && cornerNormalForce[i] > 1f)
                    {
                        // Wheel coordinate frame projected onto road surface
                        Quaternion steerRot = Quaternion.AngleAxis(ws[i].steerAngleDeg, up);
                        Vector3 wFwd = Vector3.ProjectOnPlane(steerRot * fwd, ws[i].hitNormal).normalized;
                        Vector3 wRight = Vector3.Cross(ws[i].hitNormal, wFwd).normalized;

                        // Force application point: contact patch raised slightly to geometric roll center
                        Vector3 appPoint = ws[i].hitPoint + up * RollCenterOffset;
                        Vector3 rTire = appPoint - comWorld;
                        Vector3 contactVel = bodyVel + Vector3.Cross(bodyAngVel, rTire);

                        float vLong = Vector3.Dot(contactVel, wFwd);
                        float vLat = Vector3.Dot(contactVel, wRight);

                        var tf = RbrTireModel.ComputeForces(
                            cornerNormalForce[i], vLong, vLat, ws[i].omega, ws[i].radius, ws[i].surface, gripScale);
                        ws[i].lastForces = tf;

                        Vector3 tireForceWorld = wFwd * tf.longitudinalN + wRight * tf.lateralN;
                        stepForce += tireForceWorld;
                        stepTorque += Vector3.Cross(rTire, tireForceWorld);

                        // Integrate wheel spin: drive torque minus road reaction torque, then clamped braking
                        float reactionTorque = tf.longitudinalN * ws[i].radius;
                        ws[i].omega += ((wheelDriveTorques[i] - reactionTorque) / ws[i].inertia) * subDt;
                        if (cornerBrakeNm > 0f)
                        {
                            if (controls != null && controls.absLevel > 0 && kmh > 6f && tf.slipRatio * Mathf.Sign(fwdSpeed) < 0f)
                            {
                                float parking = i < 2 ? 0f : handbrakeNm;
                                float service = cornerBrakeNm - parking;
                                float mod = RbrInputProcessor.ApplyAbs(service, tf.slipRatio, ws[i].omega, controls.absLevel);
                                AbsActive |= mod < service;
                                cornerBrakeNm = mod + parking;
                            }
                            float brakeDecel = (cornerBrakeNm / ws[i].inertia) * subDt;
                            ws[i].omega = Mathf.MoveTowards(ws[i].omega, 0f, brakeDecel);
                        }

                        // Track slip & physical contact-patch sliding intensity for audio
                        if (Mathf.Abs(vLong) > 1.5f || Mathf.Abs(vLat) > 1.0f || Mathf.Abs(ws[i].omega * ws[i].radius) > 2.5f)
                        {
                            peakLatSlip = Mathf.Max(peakLatSlip, Mathf.Abs(Mathf.Tan(tf.slipAngleRad)));
                            peakLongSlip = Mathf.Max(peakLongSlip, Mathf.Abs(tf.slipRatio));
                            peakCombined = Mathf.Max(peakCombined, tf.combinedSlip);
                        }

                        // Real tire squeal only happens when a loaded tire actually slides past peak grip
                        float loadFactor = Mathf.Clamp01((cornerNormalForce[i] - 900f) / 2600f);
                        if (loadFactor > 0f)
                        {
                            float latSlide = Mathf.Abs(vLat);
                            float slipDeg = Mathf.Abs(tf.slipAngleRad) * Mathf.Rad2Deg;
                            float latSqueal = slipDeg > 10.5f ? Mathf.InverseLerp(2.4f, 8.2f, latSlide) : 0f;

                            float longSlide = Mathf.Abs(ws[i].omega * ws[i].radius - vLong);
                            float longSqueal = Mathf.Abs(tf.slipRatio) > 0.30f ? Mathf.InverseLerp(4.0f, 11.0f, longSlide) : 0f;

                            float wSqueal = Mathf.Max(latSqueal, longSqueal) * loadFactor;
                            stepSquealSum += wSqueal;
                            if (wSqueal > stepSquealMax) stepSquealMax = wSqueal;
                        }
                    }
                    else
                    {
                        // Airborne wheel spins freely under engine/brake/bearing drag
                        ws[i].lastForces = default;
                        float bearingDrag = ws[i].omega * 0.25f;
                        ws[i].omega += ((wheelDriveTorques[i] - bearingDrag) / ws[i].inertia) * subDt;
                        if (cornerBrakeNm > 0f)
                            ws[i].omega = Mathf.MoveTowards(ws[i].omega, 0f, (cornerBrakeNm / ws[i].inertia) * subDt);
                    }

                    ws[i].omega = Mathf.Clamp(ws[i].omega, -220f, 320f);
                    ws[i].spinAngleDeg = (ws[i].spinAngleDeg + ws[i].omega * Mathf.Rad2Deg * subDt) % 360f;
                }
                accumSqueal += (stepSquealSum * 0.25f) * 0.55f + stepSquealMax * 0.45f;

                // 5b. Driving Assists (ABS, Traction Control, Stability Control)

                int tcLevel = controls != null ? controls.tcLevel : 0;
                int escLevel = controls != null ? controls.escLevel : 0;

                tractionScale = 1f;
                if (tcLevel > 0 && demand > 0.1f)

                {
                    float maxDriveSlip = 0f;
                    for (int i = 0; i < 4; i++)
                    {
                        if (!ws[i].grounded) continue;
                        bool isDriven = physics.drivetrain.IsAwd ||
                            (physics.drivetrain.IsFwd && i < 2) ||
                            (physics.drivetrain.IsRwd && i >= 2);
                        if (isDriven)
                            maxDriveSlip = Mathf.Max(maxDriveSlip, ws[i].lastForces.slipRatio * (reverse ? -1f : 1f));
                    }
                    tractionScale = RbrInputProcessor.ApplyTractionControl(demand, maxDriveSlip, tcLevel) / demand;
                    TcActive |= tractionScale < 0.99f;

                }

                // Stability Control: apply corrective brake to outer front wheel on oversteer
                escLeft = escRight = 0f;
                if (escLevel > 0 && occupied && fwdSpeed > 3f)

                {
                    Vector3 localVel = transform.InverseTransformDirection(bodyVel);
                    float bodySlipDeg = localVel.z > 3f ? Mathf.Atan2(localVel.x, localVel.z) * Mathf.Rad2Deg : 0f;
                    float yawRate = Vector3.Dot(bodyAngVel, transform.up);
                    float avgSteerDeg = (ws[0].steerAngleDeg + ws[1].steerAngleDeg) * 0.5f;

                    var escBrakes = RbrInputProcessor.ApplyStabilityControl(
                        bodySlipDeg, yawRate, avgSteerDeg, kmh, escLevel);
                    float escSum = escBrakes.fl + escBrakes.fr + escBrakes.rl + escBrakes.rr;
                    if (escSum > 0.02f)
                    {
                        EscActive = true;
                        escLeft = escBrakes.fl;
                        escRight = escBrakes.fr;

                    }
                }

                // Steering rack torque for FFB (self-aligning torque from front lateral forces)
                SteeringRackTorqueNm = 0f;
                float rackRatio = physics.steering?.rackRatio ?? -0.053f;
                float trailEstimate = 0.028f; // mechanical + pneumatic trail ~28mm for rally tire
                for (int i = 0; i < 2; i++) // front wheels only
                {
                    if (ws[i].grounded)
                    {
                        // Self-aligning torque = lateral force × trail
                        float sat = Mathf.Abs(ws[i].lastForces.lateralN) * trailEstimate;
                        // Sign: torque tries to center the wheel
                        float slipSign = Mathf.Sign(ws[i].lastForces.slipAngleRad);
                        SteeringRackTorqueNm += sat * slipSign * Mathf.Abs(rackRatio);
                    }
                }
                // FFB sensitivity scaling from car physics
                float ffbSens = (physics.ffbSensitivity > 10f ? physics.ffbSensitivity : 115f) / 115f;
                SteeringRackTorqueNm *= ffbSens;

                // 6. Directional Aerodynamic Drag & Downforce (never artificially damps vertical gravity freefall)
                float cdA = (physics.body?.dragCoefficient ?? 0.456f) * (physics.body?.frontalAreaM2 ?? 2.018f);
                float vFwd = Vector3.Dot(bodyVel, fwd);
                float vSide = Vector3.Dot(bodyVel, right);
                Vector3 aeroDrag = -fwd * (0.5f * AirDensity * cdA * Mathf.Abs(vFwd) * vFwd)
                                   - right * (0.5f * AirDensity * (cdA * 0.6f) * Mathf.Abs(vSide) * vSide);
                stepForce += aeroDrag;

                // Aero downforce if defined on this car (e.g. WRC2003 S9)
                if (physics.aero != null && vFwd > 5f)
                {
                    float speedSqRatio = (vFwd * vFwd) / (50f * 50f); // reference speed ~180 km/h
                    if (physics.aero.frontDownforceN > 0f)
                    {
                        Vector3 fDown = -up * (physics.aero.frontDownforceN * speedSqRatio * frontAeroScale);
                        Vector3 frontAxle = transform.TransformPoint(new Vector3(0f, 0.2f, wheelbase * 0.5f));
                        stepForce += fDown;
                        stepTorque += Vector3.Cross(frontAxle - comWorld, fDown);
                    }
                    if (physics.aero.rearDownforceN > 0f)
                    {
                        Vector3 rDown = -up * (physics.aero.rearDownforceN * speedSqRatio * rearAeroScale);
                        Vector3 rearAxle = transform.TransformPoint(new Vector3(0f, 0.2f, -wheelbase * 0.5f));
                        stepForce += rDown;
                        stepTorque += Vector3.Cross(rearAxle - comWorld, rDown);
                    }
                }

                // Predict body velocity/angular velocity for next substep (includes gravity so damping sees true fall speed)
                Vector3 stepImpulse = stepForce * subDt;
                Vector3 stepAngImpulse = stepTorque * subDt;

                bodyVel += stepImpulse * invMass + Physics.gravity * subDt;
                Vector3 localAngImp = transform.InverseTransformDirection(stepAngImpulse);
                Vector3 localAngDelta = Vector3.Scale(localAngImp, invInertiaLocal);
                bodyAngVel += transform.TransformDirection(localAngDelta);

                totalImpulse += stepImpulse;
                totalAngularImpulse += stepAngImpulse;
            }

            // Commit accumulated substep impulses to Unity Rigidbody (gravity is already applied by PhysX)
            rb.AddForce(totalImpulse, ForceMode.Impulse);
            rb.AddTorque(totalAngularImpulse, ForceMode.Impulse);

            // Publish telemetry
            currentGear = drivetrain.CurrentGear;
            engineRpm = drivetrain.EngineRpm;
            speedKmh = rb.linearVelocity.magnitude * 3.6f;

            float avgWheelLin = 0f;
            for (int i = 0; i < 4; i++) avgWheelLin += Mathf.Abs(ws[i].omega * ws[i].radius);
            wheelSpeedKmh = (avgWheelLin * 0.25f) * 3.6f;

            MaxLateralSlip = peakLatSlip;
            MaxLongitudinalSlip = peakLongSlip;
            MaxCombinedSlip = peakCombined;
            TireSquealIntensity = Mathf.Clamp01(accumSqueal / Substeps);
            BumpStopImpact = peakBumpImpact;
            float rate = (steer - lastSteer) / fullDt;
            lastSteer = steer;
            enginePhase = Mathf.Repeat(enginePhase + engineRpm * fullDt * Mathf.PI / 30f, 2f * Mathf.PI);
            var feedback = controls;
            ForceFeedback = 0f;
            if (occupied && playerControl && feedback != null)
            {
                float torque = SteeringRackTorqueNm * feedback.ffbSelfAligningTorque / 12f
                    - Mathf.Clamp(rate, -1f, 1f) * feedback.ffbWheelFriction
                    - rate * feedback.ffbDamper * 0.1f
                    - steer * Mathf.InverseLerp(0.93f, 1f, Mathf.Abs(steer)) * feedback.ffbSoftLock
                    + peakBumpImpact * feedback.ffbSuspension * Mathf.Sin(Time.fixedTime * 95f)
                    + Mathf.Sin(enginePhase) * feedback.ffbEngineVibration * 0.08f
                    + Mathf.Clamp01(peakLongSlip) * feedback.ffbSlipEffect * Mathf.Sin(Time.fixedTime * 75f) * 0.25f;
                ForceFeedback = Mathf.Clamp(torque * feedback.ffbStrength, -1f, 1f);
            }

            // Sync visual wheel meshes
            SyncWheelMeshes();
        }

        void ApplyAckermann(float steerDeg, out float leftDeg, out float rightDeg)
        {
            if (Mathf.Abs(steerDeg) < 0.25f)
            {
                leftDeg = rightDeg = steerDeg;
                return;
            }
            float rad = Mathf.Abs(steerDeg) * Mathf.Deg2Rad;
            float turnRadius = wheelbase / Mathf.Max(Mathf.Tan(rad), 0.001f);
            float innerDeg = Mathf.Atan(wheelbase / Mathf.Max(turnRadius - trackWidth * 0.5f, 0.4f)) * Mathf.Rad2Deg;
            float outerDeg = Mathf.Atan(wheelbase / (turnRadius + trackWidth * 0.5f)) * Mathf.Rad2Deg;
            if (steerDeg > 0f) { leftDeg = outerDeg; rightDeg = innerDeg; }
            else { leftDeg = -innerDeg; rightDeg = -outerDeg; }
        }

        void SyncWheelMeshes()
        {
            for (int i = 0; i < 4 && i < wheelMeshes.Length; i++)
            {
                if (wheelMeshes[i] == null) continue;
                float hubDrop = MaxSuspensionTravel - ws[i].compression;
                Vector3 localHub = ws[i].mountLocal - Vector3.up * hubDrop;
                wheelMeshes[i].position = transform.TransformPoint(localHub);
                wheelMeshes[i].rotation = transform.rotation * Quaternion.Euler(ws[i].spinAngleDeg, ws[i].steerAngleDeg, 0f);
            }
        }

        public void ResetState()
        {
            ramCooldown = 0;
            if (TryGetComponent(out RamLanding landing)) landing.Disarm();
            requestedGear = -1;
            recover = false;
            DebrisDamage = 0f;
            Recovered?.Invoke();
            reverse = shiftUp = shiftDown = false;
            tractionScale = 1f;
            escLeft = escRight = smoothedThrottle = smoothedBrake = smoothedHandbrake = 0f;
            drivetrain.ResetToIdle();
            for (int i = 0; i < 4; i++)
            {
                ws[i].omega = 0f;
                wheelDriveTorques[i] = 0f;
                ws[i].compression = ws[i].staticCompression;
                ws[i].prevCompression = ws[i].staticCompression;
            }
            smoothedSteer = 0f;
        }

        void OnValidate()
        {
            if (physics != null && TryGetComponent(out Rigidbody r))
                r.mass = physics.body?.massKg ?? 1431f;
        }
    }

    sealed class RamLanding : MonoBehaviour
    {
        internal static readonly System.Collections.Generic.List<RamLanding> Flying = new();
        float launched;
        bool armed, blown;                                                        // blown: thrown by a blast, so only a building counts as a landing

        internal static RamLanding Arm(GameObject car)
        {
            if (!car.TryGetComponent(out RamLanding strike)) strike = car.AddComponent<RamLanding>();
            strike.launched = Time.time;
            strike.blown = false;
            if (!strike.armed) Flying.Add(strike);
            strike.armed = true;
            return strike;
        }

        /// <summary>A blast threw this one. It breaks the first building it runs into, and nothing where it merely comes down.</summary>
        internal static void ArmBlown(GameObject car) => Arm(car).blown = true;

        const float BlownSpeed = 6f, BlownReach = 4f, BlownDamage = 420f;         // m/s into the wall; m; less than a rocket

        void Smash(Collision hit)
        {
            if (Time.time - launched < .05f || hit.relativeVelocity.magnitude < BlownSpeed || SessionManager.IsReplica) return;
            var surface = hit.collider;
            bool whole = surface.TryGetComponent(out AlliantTower.BreakableBuilding _);
            if (!whole && !(surface.TryGetComponent(out AlliantTower.Piece piece) && !piece.IsBroken)) return;
            Disarm();
            RallyCar.RamDamage(hit.GetContact(0).point, BlownReach, BlownDamage);
        }

        internal void Disarm()
        {
            if (armed) Flying.Remove(this);
            armed = false;
        }

        void Update()
        {
            if (armed && Time.time - launched > 8f) Disarm();
        }
        void OnDisable() => Disarm();

        void OnCollisionEnter(Collision hit)
        {
            if (hit.contactCount == 0) return;
            if (blown && armed) Smash(hit);
            else Land(hit.collider, hit.GetContact(0).point);
        }

        internal bool Land(Collider surface, Vector3 point)
        {
            if (!armed) return true;
            if (Time.time - launched < .12f) return false;
            Disarm();
            if (Time.time - launched > 8f || SessionManager.IsReplica) return true;
            if (surface.attachedRigidbody)
            {
                if (surface.attachedRigidbody.TryGetComponent(out RallyCar other) && !other.ramProtected)
                    other.DebrisStrike(480f);
            }
            else if (ParkedCarManager.Instance)
                ParkedCarManager.Instance.Ram(surface, point, Vector3.up * 8f, false);
            RallyCar.RamDamage(point);
            return true;
        }
    }
}
