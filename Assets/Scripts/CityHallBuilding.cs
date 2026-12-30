using System;
using System.Collections.Generic;
using System.Linq;
using CedarRally;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// Replaces CRBoom's plain 160-vertex "Cedar Rapids City Hall" shell with the 4-floor
    /// limestone City Hall building from cityhall-interior/ (GitHub #38).
    /// Structure stays visible from across town; interior furniture and point lights load lazily
    /// by proximity with LOD proxies on high-poly chairs (Aeron/guest) to protect FPS (#31).
    /// </summary>
    public sealed class CityHallBuilding : MonoBehaviour
    {
        public static CityHallBuilding Instance { get; private set; }

        public const float FitYaw = 232.555f;
        public static readonly Vector2 OriginXZ = new(-111.090f, 31.837f);
        static readonly Vector3 SidewalkProbeXZ = new(-128.8f, 40f, 55.9f);
        const float FallbackSidewalkY = 0.507f;
        const float StepsRise = 1.05f;
        const float LoadDistance = 65f;
        const float UnloadDistance = 75f;
        const float LightReach = 26f;
        const float DoorReach = 1.8f;

        [Serializable] public class Part { public string mat; public float[] v; }
        [Serializable] public class Room { public string name, number; public int floor; public float x, z; public float[] poly; }
        [Serializable] public class DoorData { public float y, hx, hz, cx, cz, ox, oz, width; public string style; }
        [Serializable] public class Spot { public float x, y, z; public string kind; }
        [Serializable] public class PathData { public float[] p; }
        [Serializable] public class Mural { public string tex; public float x0, z0, x1, z1, y0, y1; }
        [Serializable] public class FloorData
        {
            public int floor;
            public float y, doorHeight;
            public Room[] rooms;
            public DoorData[] doors;
            public Spot[] lights;
            public Part[] parts;
            public PathData[] ways, rails, walks;
            public Mural[] murals;
            public Item[] items;
        }
        [Serializable] public class Item { public string k; public float x, y, z, a; }
        [Serializable] public class KindPart { public string mat; public float[] v, n; }
        [Serializable] public class Kind
        {
            public string name;
            public KindPart[] parts;
            public float[] boxes;
            [NonSerialized] public Mesh mesh, proxyMesh;
            [NonSerialized] public Material[] mats;
        }
        [Serializable] public class Kinds { public Kind[] kinds; }

        public sealed class Door
        {
            public Transform pivot;
            public Vector3 worldMid;
            public Quaternion shut, open;
            public float t;
            public int floor;
            public bool campaignDoor;
        }

        public readonly List<FloorData> floors = new();
        public readonly List<Door> doors = new();
        public readonly List<GameObject> floorRoots = new();
        public readonly List<GameObject> furnitureRoots = new();
        public readonly List<GameObject> basementBlockers = new();
        public readonly List<string> missingMaterials = new();
        public readonly List<string> loadedMurals = new();

        readonly bool[] furnitureBuilt = new bool[4];
        readonly Dictionary<string, Kind> kinds = new();
        readonly Dictionary<string, Material> matCache = new();
        readonly List<Light> lamps = new();
        readonly List<Mesh> ownedMeshes = new();
        readonly List<Material> ownedMats = new();

        Material fallbackMat, graphiteMat;
        bool campaignHold;
        bool interiorActive;
        Door campaignDoor;
        public Vector3 BuildingCenterWorld { get; private set; }
        public float RoofWorldY { get; private set; }
        public int LoadedFurnitureFloorCount => furnitureBuilt.Count(b => b);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatic() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Begin()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Install();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Install();

        public static CityHallBuilding Install()
        {
            if (SceneManager.GetActiveScene().name != "DowntownWalk") return null;
            if (Instance) return Instance;
            var existing = FindAnyObjectByType<CityHallBuilding>();
            if (existing) { Instance = existing; return existing; }
            return BuildInstance();
        }

        /// <summary>Editor/batch test helper that installs City Hall into the currently open scene.</summary>
        public static CityHallBuilding InstallForTest()
        {
            var existing = FindAnyObjectByType<CityHallBuilding>();
            if (existing) { Instance = existing; return existing; }
            return BuildInstance();
        }

        static CityHallBuilding BuildInstance()
        {
            var shell = FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include)
                .FirstOrDefault(b => b.name == "Cedar Rapids City Hall");
            if (!shell) return null;

            // Hide and lock the old 160-vertex shell so Campaign.CityHall.cs keeps a valid BreakableBuilding ref
            shell.sturdy = true;
            shell.whole = true;
            var sr = shell.GetComponent<MeshRenderer>();
            if (sr) sr.enabled = false;
            var sc = shell.GetComponent<MeshCollider>();
            if (sc) sc.enabled = false;
            if (shell.details) shell.details.enabled = false;
            if (shell.interior)
            {
                if (shell.interior.rooms) shell.interior.rooms.enabled = false;
                if (shell.interior.furniture) shell.interior.furniture.enabled = false;
            }

            float sidewalkY = FallbackSidewalkY;
            var hits = Physics.RaycastAll(SidewalkProbeXZ, Vector3.down, 80f, ~0, QueryTriggerInteraction.Ignore)
                .Where(h => !IsShellCollider(h.collider, shell))
                .OrderByDescending(h => h.point.y)
                .ToArray();
            if (hits.Length > 0) sidewalkY = hits[0].point.y;

            float originY = sidewalkY + StepsRise;
            var go = new GameObject("City Hall (4-floor)");
            var rot = Quaternion.Euler(0f, FitYaw, 0f);
            go.transform.SetPositionAndRotation(new Vector3(OriginXZ.x, originY, OriginXZ.y), rot);

            var hall = go.AddComponent<CityHallBuilding>();
            Instance = hall;
            hall.BuildStructure();
            hall.BuildingCenterWorld = go.transform.TransformPoint(new Vector3(29.9f, 5.5f, 13.4f));
            hall.RoofWorldY = originY + 13.282f;
            Physics.SyncTransforms();
            Debug.Log($"[CityHallBuilding] Installed at ({OriginXZ.x:F2}, {originY:F2}, {OriginXZ.y:F2}) yaw={FitYaw:F2} roofY={hall.RoofWorldY:F2} doors={hall.doors.Count} lights={hall.lamps.Count} murals={hall.loadedMurals.Count} missingMats={hall.missingMaterials.Count}");
            return hall;
        }

        static bool IsShellCollider(Collider c, BreakableBuilding shell)
        {
            if (c.transform.IsChildOf(shell.transform)) return true;
            if (shell.details && c.transform.IsChildOf(shell.details.transform)) return true;
            if (shell.interior && c.transform.IsChildOf(shell.interior.transform)) return true;
            return false;
        }

        /// <summary>True under the roof. The roof deck counts as outside.</summary>
        public bool Indoors(Vector3 world)
        {
            Vector3 p = transform.InverseTransformPoint(world);
            if (p.x < .3f || p.x > 59.4f || p.y < -3.3f || p.y > 12.9f) return false;
            // The two lower floors reach further back than the upper ones.
            return p.z > .5f && p.z < (p.y < 4.2f ? 29.9f : 26.5f);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            foreach (var m in ownedMeshes) if (m) Destroy(m);
            foreach (var mat in ownedMats) if (mat) Destroy(mat);
            ownedMeshes.Clear();
            ownedMats.Clear();
        }

        Material LoadMat(string name)
        {
            if (matCache.TryGetValue(name, out var cached)) return cached;
            var m = Resources.Load<Material>("CityHall/Materials/" + name);
            if (!m)
            {
                if (!missingMaterials.Contains(name)) missingMaterials.Add(name);
                if (!fallbackMat)
                {
                    fallbackMat = Resources.Load<Material>("CityHall/Materials/cream");
                    if (!fallbackMat)
                    {
                        fallbackMat = new Material(Shader.Find("Standard")) { color = new Color(0.84f, 0.81f, 0.74f) };
                        ownedMats.Add(fallbackMat);
                    }
                }
                m = fallbackMat;
            }
            matCache[name] = m;
            return m;
        }

        void BuildStructure()
        {
            graphiteMat = LoadMat("graphite");
            float bestDoorDist = float.MaxValue;
            Vector3 campaignLocalTarget = new(29.87f, 0f, 0.585f);

            for (int i = 0; i < 4; i++)
            {
                var asset = Resources.Load<TextAsset>("CityHall/floor" + i);
                if (!asset) { Debug.LogError($"[CityHallBuilding] Missing Resources/CityHall/floor{i}.json"); continue; }
                var f = JsonUtility.FromJson<FloorData>(asset.text);
                floors.Add(f);

                var fg = new GameObject($"Floor {i}").transform;
                fg.SetParent(transform, false);
                floorRoots.Add(fg.gameObject);

                if (f.parts != null)
                    foreach (var p in f.parts)
                        AddPart(fg, p);

                if (f.doors != null)
                    foreach (var d in f.doors)
                    {
                        var door = AddDoor(fg, f, d);
                        if (i == 1 && d.style == "entrance")
                        {
                            Vector3 midLocal = new((d.hx + d.cx) * 0.5f, d.y, (d.hz + d.cz) * 0.5f);
                            float dist = (midLocal - campaignLocalTarget).sqrMagnitude;
                            if (dist < bestDoorDist) { bestDoorDist = dist; campaignDoor = door; }
                        }
                    }

                var furnRoot = new GameObject("Furniture");
                furnRoot.transform.SetParent(fg, false);
                furnRoot.SetActive(false);
                furnitureRoots.Add(furnRoot);

                if (f.rails != null)
                    foreach (var r in f.rails)
                        if (r.p != null && r.p.Length >= 6)
                            AddRail(fg, P(r.p, 0), P(r.p, 1));

                if (f.murals != null)
                    foreach (var m in f.murals)
                        AddMural(fg, m);

                if (f.lights != null)
                {
                    var lampMat = LoadMat("lamp");
                    foreach (var s in f.lights)
                    {
                        var l = new GameObject("Light").AddComponent<Light>();
                        l.transform.SetParent(fg, false);
                        l.transform.localPosition = new Vector3(s.x, s.y - 0.55f, s.z);
                        l.type = LightType.Point;
                        l.range = s.kind == "chamber" ? 11f : 8f;
                        l.intensity = s.kind == "service" ? 0.8f : 1.05f;
                        l.color = new Color(1f, 0.95f, 0.87f);
                        l.shadows = LightShadows.None;
                        l.enabled = false;
                        lamps.Add(l);

                        var q = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        DestroyImmediate(q.GetComponent<Collider>());
                        q.name = "Lamp";
                        q.transform.SetParent(fg, false);
                        q.transform.localPosition = new Vector3(s.x, s.y - 0.012f, s.z);
                        q.transform.localScale = new Vector3(1.2f, 0.02f, 0.3f);
                        var qr = q.GetComponent<Renderer>();
                        qr.sharedMaterial = lampMat;
                        qr.shadowCastingMode = ShadowCastingMode.Off;
                    }
                }

                // Restroom reflection probes on open floors (1..3) so mirrors do not reflect the sky
                if (i >= 1 && f.rooms != null)
                    AddRestroomProbes(fg, f);
            }

            if (campaignDoor != null) campaignDoor.campaignDoor = true;
            AddBasementBlockers();
        }

        void AddBasementBlockers()
        {
            // Keep basement closed off until Mays Island Ground base collider is cut under City Hall.
            // Coordinates match floor0 upper flights (z=8.80..11.50, x=9.01 and x=50.75); ascending flights to F2 are at z=13.75.
            var parent = new GameObject("BasementBlockers").transform;
            parent.SetParent(transform, false);
            var spots = new[]
            {
                ("SE basement gate", new Vector3(8.90f, 1.0f, 9.60f), new Vector3(0.40f, 2.4f, 2.0f)),
                ("NW basement gate", new Vector3(50.85f, 1.0f, 9.60f), new Vector3(0.40f, 2.4f, 2.0f)),
            };
            foreach (var (name, pos, size) in spots)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = pos;
                var box = go.AddComponent<BoxCollider>();
                box.size = size;
                basementBlockers.Add(go);
            }
        }

        void AddRestroomProbes(Transform parent, FloorData f)
        {
            foreach (var r in f.rooms)
            {
                if (string.IsNullOrEmpty(r.name)) continue;
                string upper = r.name.ToUpperInvariant();
                if (!upper.Contains("MEN") && !upper.Contains("WOMEN") && !upper.Contains("TOILET") && !upper.Contains("FAMILY"))
                    continue;
                if (upper.Contains("LOCKER")) continue;
                var go = new GameObject($"RestroomProbe_{r.number}");
                go.transform.SetParent(parent, false);
                go.transform.localPosition = new Vector3(r.x, f.y + 1.5f, r.z);
                var probe = go.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Realtime;
                probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
                probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
                probe.resolution = 64;
                probe.boxProjection = true;
                probe.size = new Vector3(8f, 3.6f, 8f);
                probe.farClipPlane = 20f;
            }
        }

        static Vector3 P(float[] p, int i) => new(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]);

        void AddPart(Transform root, Part d)
        {
            if (d == null || d.v == null || d.v.Length < 9 || string.IsNullOrEmpty(d.mat)) return;
            bool loose = d.mat.EndsWith("!");
            string matName = loose ? d.mat.TrimEnd('!') : d.mat;
            if (matName == "grass") return;

            int n = d.v.Length / 3;
            var v = new Vector3[n];
            var uv = new Vector2[n];
            var nr = new Vector3[n];
            var tg = new Vector4[n];
            var t = new int[n];
            for (int i = 0; i < n; i++) { v[i] = P(d.v, i); t[i] = i; }
            for (int i = 0; i < n; i += 3)
            {
                var k = Vector3.Cross(v[i + 1] - v[i], v[i + 2] - v[i]).normalized;
                Vector3 side = Vector3.right, up = Vector3.forward;
                if (Mathf.Abs(k.y) < 0.7f) { side = Vector3.Cross(k, Vector3.up).normalized; up = Vector3.up; }
                for (int j = i; j < i + 3; j++)
                {
                    nr[j] = k;
                    uv[j] = new Vector2(Vector3.Dot(v[j], side), Vector3.Dot(v[j], up));
                    tg[j] = new Vector4(side.x, side.y, side.z, Vector3.Dot(Vector3.Cross(k, side), up) < 0 ? -1 : 1);
                }
            }
            var m = new Mesh { name = matName, indexFormat = IndexFormat.UInt32, vertices = v, normals = nr, tangents = tg, uv = uv, triangles = t };
            m.RecalculateBounds();
            ownedMeshes.Add(m);

            var g = new GameObject(matName);
            g.transform.SetParent(root, false);
            g.AddComponent<MeshFilter>().sharedMesh = m;
            var r = g.AddComponent<MeshRenderer>();
            r.sharedMaterial = LoadMat(matName);
            r.shadowCastingMode = matName == "glass" ? ShadowCastingMode.Off : ShadowCastingMode.TwoSided;

            if (!loose && matName != "bronze" && matName != "ceiling" && matName != "plaster" && matName != "leather" && matName != "gunmetal")
                g.AddComponent<MeshCollider>().sharedMesh = m;
        }

        void AddMural(Transform root, Mural d)
        {
            string matName = "mural_" + d.tex;
            var muralMat = Resources.Load<Material>("CityHall/Materials/" + matName);
            if (!muralMat) return; // gitignored in clean clones: skip cleanly without errors

            loadedMurals.Add(matName);
            Vector3 a = new(d.x0, d.y0, d.z0), b = new(d.x1, d.y0, d.z1), h = Vector3.up * (d.y1 - d.y0);
            var m = new Mesh
            {
                name = matName,
                vertices = new[] { a, a + h, b + h, b },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            m.RecalculateNormals();
            m.RecalculateBounds();
            ownedMeshes.Add(m);

            var g = new GameObject("Mural " + d.tex);
            g.transform.SetParent(root, false);
            g.AddComponent<MeshFilter>().sharedMesh = m;
            g.AddComponent<MeshRenderer>().sharedMaterial = muralMat;
            Block(g.transform, (a + b) * 0.5f + Vector3.down * 0.02f, b - a, new Vector3(0.08f, 0.1f, (b - a).magnitude), "mahogany");
        }

        GameObject Block(Transform p, Vector3 at, Vector3 along, Vector3 size, string mat)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(p, false);
            g.transform.localPosition = at;
            g.transform.localRotation = Quaternion.LookRotation(along);
            g.transform.localScale = size;
            g.GetComponent<Renderer>().sharedMaterial = LoadMat(mat);
            return g;
        }

        void AddRail(Transform p, Vector3 a, Vector3 b)
        {
            a.y += 0.92f; b.y += 0.92f;
            var g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            DestroyImmediate(g.GetComponent<Collider>());
            g.name = "Handrail";
            g.transform.SetParent(p, false);
            g.transform.localPosition = (a + b) * 0.5f;
            g.transform.localRotation = Quaternion.FromToRotation(Vector3.up, b - a);
            g.transform.localScale = new Vector3(0.045f, (b - a).magnitude * 0.5f, 0.045f);
            g.GetComponent<Renderer>().sharedMaterial = LoadMat("rail");
        }

        Door AddDoor(Transform root, FloorData f, DoorData d)
        {
            Vector3 h = new(d.hx, d.y, d.hz), c = new(d.cx, d.y, d.cz), o = new(d.ox, d.y, d.oz);
            var p = new GameObject("Door").transform;
            p.SetParent(root, false);
            p.localPosition = h;
            bool gate = d.style == "gate";
            float W = d.width - 0.02f, H = gate ? 0.86f : f.doorHeight - 0.03f, m = d.width * 0.5f;
            void B(float y, float z, float hh, float ww, string mat, float th = 0.045f)
                => Block(p, new Vector3(0f, y, z), Vector3.forward, new Vector3(th, hh, ww), mat);

            string wood = d.style == "entrance" ? "bronze" : "mahogany";
            if (gate)
            {
                B(H * 0.5f + 0.05f, m, H - 0.1f, W, "pew", 0.04f);
                B(H * 0.5f + 0.05f, m, H - 0.34f, W - 0.2f, "walnut", 0.055f);
            }
            else if (d.style == "solid" || W < 0.6f) B(H * 0.5f, m, H, W, "door");
            else
            {
                float s = 0.12f;
                B(H * 0.5f, 0.01f + s * 0.5f, H, s, wood);
                B(H * 0.5f, d.width - 0.01f - s * 0.5f, H, s, wood);
                float w = W - 2f * s;
                B(H - 0.07f, m, 0.14f, w, wood);
                B(0.92f, m, 0.15f, w, wood);
                B(0.14f, m, 0.28f, w, wood);
                B((H - 0.14f + 0.995f) * 0.5f, m, H - 0.14f - 0.995f, w, "glass", 0.01f);
                B((0.845f + 0.28f) * 0.5f, m, 0.565f, w, "glass", 0.01f);
            }
            if (!gate && d.style != "solid" && W >= 0.6f) B(0.13f, m, 0.2f, W - 0.06f, "brass", 0.049f);
            if (!gate)
                foreach (float s in new[] { -0.05f, 0.05f })
                    Block(p, new Vector3(s, 1.0f, d.width - 0.13f), Vector3.forward, new Vector3(0.03f, 0.03f, 0.13f), "brass");

            var door = new Door
            {
                pivot = p,
                worldMid = root.TransformPoint((h + c) * 0.5f),
                floor = f.floor,
                shut = Quaternion.LookRotation(c - h),
                open = Quaternion.LookRotation(o - h),
            };
            p.localRotation = door.shut;
            doors.Add(door);
            return door;
        }

        void EnsureFurnitureBuilt(int floorIndex)
        {
            if (floorIndex <= 0 || floorIndex >= floors.Count || furnitureBuilt[floorIndex]) return;
            furnitureBuilt[floorIndex] = true;
            var typesAsset = Resources.Load<TextAsset>("CityHall/types" + floorIndex);
            if (!typesAsset) return;

            var f = floors[floorIndex];
            var root = furnitureRoots[floorIndex].transform;
            foreach (var k in JsonUtility.FromJson<Kinds>(typesAsset.text).kinds)
            {
                if (kinds.ContainsKey(k.name)) continue;
                kinds[k.name] = k;

                int n = 0;
                foreach (var p in k.parts) n += p.v.Length / 3;
                var v = new Vector3[n];
                var nr = new Vector3[n];
                var uv = new Vector2[n];
                var tg = new Vector4[n];
                int o = 0;
                k.mats = new Material[k.parts.Length];
                var m = new Mesh { name = k.name, indexFormat = IndexFormat.UInt32 };
                foreach (var p in k.parts)
                {
                    for (int j = 0; j < p.v.Length / 3; j++, o++)
                    {
                        v[o] = P(p.v, j);
                        var q = nr[o] = P(p.n, j);
                        float X = Mathf.Abs(q.x), Y = Mathf.Abs(q.y), Z = Mathf.Abs(q.z);
                        if (Y >= X && Y >= Z) { uv[o] = new Vector2(v[o].x, v[o].z); tg[o] = new Vector4(1, 0, 0, -1); }
                        else if (X > Z) { uv[o] = new Vector2(v[o].z, v[o].y); tg[o] = new Vector4(0, 0, 1, -1); }
                        else { uv[o] = new Vector2(v[o].x, v[o].y); tg[o] = new Vector4(1, 0, 0, -1); }
                    }
                }
                m.vertices = v; m.normals = nr; m.uv = uv; m.tangents = tg; m.subMeshCount = k.parts.Length;
                o = 0;
                for (int s = 0; s < k.parts.Length; s++)
                {
                    var t = new int[k.parts[s].v.Length / 3];
                    for (int j = 0; j < t.Length; j++) t[j] = o++;
                    m.SetTriangles(t, s);
                    k.mats[s] = LoadMat(k.parts[s].mat);
                }
                m.RecalculateBounds();
                m.Optimize();
                k.mesh = m;
                ownedMeshes.Add(m);

                if (k.name == "aeron" || k.name == "guest")
                {
                    k.proxyMesh = BuildBoxProxyMesh(k.name + "_lod1", k.boxes);
                    ownedMeshes.Add(k.proxyMesh);
                }
            }

            if (f.items == null) return;
            foreach (var d in f.items)
            {
                if (!kinds.TryGetValue(d.k, out var k)) continue;
                var o = new GameObject(d.k);
                o.transform.SetParent(root, false);
                o.transform.localPosition = new Vector3(d.x, d.y, d.z);
                o.transform.localRotation = Quaternion.Euler(0f, d.a, 0f);

                if (k.proxyMesh)
                {
                    var lod0 = new GameObject("LOD0");
                    lod0.transform.SetParent(o.transform, false);
                    lod0.AddComponent<MeshFilter>().sharedMesh = k.mesh;
                    var r0 = lod0.AddComponent<MeshRenderer>();
                    r0.sharedMaterials = k.mats;

                    var lod1 = new GameObject("LOD1");
                    lod1.transform.SetParent(o.transform, false);
                    lod1.AddComponent<MeshFilter>().sharedMesh = k.proxyMesh;
                    var r1 = lod1.AddComponent<MeshRenderer>();
                    r1.sharedMaterial = graphiteMat;

                    var lod = o.AddComponent<LODGroup>();
                    lod.SetLODs(new[]
                    {
                        new LOD(0.08f, new Renderer[] { r0 }),
                        new LOD(0.02f, new Renderer[] { r1 }),
                    });
                    lod.RecalculateBounds();
                }
                else
                {
                    o.AddComponent<MeshFilter>().sharedMesh = k.mesh;
                    o.AddComponent<MeshRenderer>().sharedMaterials = k.mats;
                }

                if (k.boxes != null)
                {
                    for (int j = 0; j + 5 < k.boxes.Length; j += 6)
                    {
                        var b = o.AddComponent<BoxCollider>();
                        b.center = new Vector3(k.boxes[j], k.boxes[j + 1], k.boxes[j + 2]);
                        b.size = new Vector3(k.boxes[j + 3], k.boxes[j + 4], k.boxes[j + 5]);
                    }
                }
            }
        }

        static Mesh BuildBoxProxyMesh(string name, float[] boxes)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            if (boxes != null && boxes.Length >= 6)
            {
                for (int j = 0; j + 5 < boxes.Length; j += 6)
                    AddBox(verts, tris, new Vector3(boxes[j], boxes[j + 1], boxes[j + 2]), new Vector3(boxes[j + 3], boxes[j + 4], boxes[j + 5]));
            }
            else
            {
                AddBox(verts, tris, new Vector3(0f, 0.45f, 0f), new Vector3(0.55f, 0.9f, 0.55f));
            }
            var mesh = new Mesh { name = name, vertices = verts.ToArray(), triangles = tris.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static void AddBox(List<Vector3> v, List<int> t, Vector3 c, Vector3 s)
        {
            Vector3 h = s * 0.5f;
            int b = v.Count;
            v.Add(c + new Vector3(-h.x, -h.y, -h.z));
            v.Add(c + new Vector3( h.x, -h.y, -h.z));
            v.Add(c + new Vector3( h.x,  h.y, -h.z));
            v.Add(c + new Vector3(-h.x,  h.y, -h.z));
            v.Add(c + new Vector3(-h.x, -h.y,  h.z));
            v.Add(c + new Vector3( h.x, -h.y,  h.z));
            v.Add(c + new Vector3( h.x,  h.y,  h.z));
            v.Add(c + new Vector3(-h.x,  h.y,  h.z));
            int[] idx =
            {
                0,2,1, 0,3,2, // -Z
                5,7,4, 5,6,7, // +Z
                4,3,0, 4,7,3, // -X
                1,6,5, 1,2,6, // +X
                3,6,2, 3,7,6, // +Y
                4,1,5, 4,0,1  // -Y
            };
            for (int i = 0; i < idx.Length; i++) t.Add(b + idx[i]);
        }

        public int FloorAtLocalY(float localY)
        {
            int n = 0;
            for (int i = 1; i < floors.Count; i++)
                if (localY > floors[i].y - 0.9f) n = i;
            return n;
        }

        /// <summary>Holds the center front bronze entrance door open during the campaign opening beat.</summary>
        public void HoldCampaignDoor(bool held) => campaignHold = held;

        /// <summary>Applies proximity-based furniture loading and point light toggling for an explicit eye position.</summary>
        public void UpdateProximityForEye(Vector3 eyeWorld, bool forceImmediateDoors = false)
        {
            float dist = Vector3.Distance(eyeWorld, BuildingCenterWorld);
            if (!interiorActive && dist <= LoadDistance) interiorActive = true;
            else if (interiorActive && dist > UnloadDistance) interiorActive = false;

            if (!interiorActive)
            {
                for (int i = 0; i < furnitureRoots.Count; i++)
                    if (furnitureRoots[i].activeSelf) furnitureRoots[i].SetActive(false);
                foreach (var l in lamps) if (l && l.enabled) l.enabled = false;
                return;
            }

            Vector3 localEye = transform.InverseTransformPoint(eyeWorld);
            for (int i = 0; i < floors.Count; i++)
            {
                if (i == 0) { if (furnitureRoots[i].activeSelf) furnitureRoots[i].SetActive(false); continue; } // basement closed in pass 1
                float up = i < 3 ? floors[i + 1].y : 1e9f;
                bool show = localEye.y > floors[i].y - 1.6f && localEye.y < up + 1.3f;
                if (show && !furnitureBuilt[i]) EnsureFurnitureBuilt(i);
                if (furnitureRoots[i].activeSelf != show) furnitureRoots[i].SetActive(show);
            }

            float r2 = LightReach * LightReach;
            foreach (var l in lamps)
            {
                if (!l) continue;
                Vector3 v = l.transform.position - eyeWorld;
                bool on = v.y > -2.6f && v.y < 4.6f && v.x * v.x + v.z * v.z < r2;
                if (l.enabled != on) l.enabled = on;
            }

            if (forceImmediateDoors && campaignDoor != null)
            {
                campaignDoor.t = campaignHold ? 1f : 0f;
                campaignDoor.pivot.localRotation = Quaternion.Slerp(campaignDoor.shut, campaignDoor.open, campaignDoor.t);
            }
        }

        void Update()
        {
            Vector3 eye = Camera.main ? Camera.main.transform.position :
                (PlayerRegistry.LocalPlayer ? PlayerRegistry.LocalPlayer.Position + Vector3.up * 1.6f : Vector3.positiveInfinity);
            if (!float.IsInfinity(eye.x)) UpdateProximityForEye(eye);

            var players = PlayerRegistry.ConnectedPlayers;
            float r2 = DoorReach * DoorReach;
            foreach (var d in doors)
            {
                if (d.floor == 0) continue; // basement closed in pass 1
                bool wantOpen = d.campaignDoor && campaignHold;
                if (!wantOpen && players != null)
                {
                    foreach (var p in players)
                    {
                        if (!p) continue;
                        Vector3 v = p.Position - d.worldMid;
                        if (Mathf.Abs(v.y) >= 1.2f) continue;
                        v.y = 0f;
                        if (v.sqrMagnitude < r2) { wantOpen = true; break; }
                    }
                }
                float next = Mathf.MoveTowards(d.t, wantOpen ? 1f : 0f, Time.deltaTime * 2.6f);
                if (!Mathf.Approximately(next, d.t))
                {
                    d.t = next;
                    d.pivot.localRotation = Quaternion.Slerp(d.shut, d.open, Mathf.SmoothStep(0f, 1f, d.t));
                }
            }
        }
    }
}
