using System.Collections.Generic;
using AlliantTower;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>Flock cameras on street poles (Resources/flock_cameras.json). Each turns after the local player while it can see him.
    /// Nothing is networked: every client watches, and loses, its own.</summary>
    public sealed class FlockCameras : MonoBehaviour
    {
        public const float Reach = 40;
        const float Look = .25f, Turning = 70;                                    // s between one camera's looks; degrees a second, as at City Hall
        const float Mount = 3.35f, Stretch = 1.04f, Tall = 3.95f;                 // m: camera on the pole, pole made longer to meet its bracket, top of the panel
        const float Lies = 24, Mass = 90;                                         // s a wreck stays; kg

        /// <summary>One camera on its pole.</summary>
        public sealed class Unit
        {
            public Transform Root { get; internal set; }
            public Transform Head { get; internal set; }
            public bool Watching { get; internal set; }
            public bool Broken { get; internal set; }
            /// <summary>The way it looks when no one is there.</summary>
            public float Yaw { get; internal set; }
            public Vector3 Eye => Head.position;
            /// <summary>Where its pole stands, knocked down or not.</summary>
            public Vector3 Home => home;
            public Vector3 Front => -(Head.rotation * Quaternion.Inverse(rest) * Vector3.forward);
            internal Quaternion rest;
            internal Vector3 home;
            internal BoxCollider box;
            internal MeshRenderer seen;
            internal bool turning;
            internal float gone;
            internal bool wall, extra;                                            // screwed to a building, no pole; only here for one mission
            internal Vector3 holds;                                               // where it is fixed to it
            internal float size = 1;
            /// <summary>Has the load been in its picture, and for how long now.</summary>
            public bool Reported { get; set; }
            public float InView { get; set; }
            internal bool held;
            internal void Hold(Vector3 at) { holds = at; held = true; }
        }

        [System.Serializable] class Spot { public float x, y, z, yaw; public string mount; }
        [System.Serializable] class Spots { public Spot[] cameras; }

        public static FlockCameras Instance { get; private set; }
        readonly List<Unit> units = new();
        public IReadOnlyList<Unit> All => units;

        Mesh stand, headMesh, arm;
        Material[] standMats, headMats, darkMats, armMats;
        Material armPaint;
        Vector3 headAt;
        Quaternion headRest;
        readonly RaycastHit[] hits = new RaycastHit[16];
        float due;
        int next, wait;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (Instance) return;
            Instance = new GameObject("Flock cameras").AddComponent<FlockCameras>();
            DontDestroyOnLoad(Instance.gameObject);
        }

        void OnEnable() => SceneManager.sceneLoaded += Loaded;
        void OnDisable() => SceneManager.sceneLoaded -= Loaded;
        void Awake() => wait = 2;

        void Loaded(Scene s, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            Clear();
            wait = 2;                                                             // the new city's colliders first
        }

        void Clear()
        {
            foreach (var u in units) if (u.Root) Destroy(u.Root.gameObject);
            units.Clear();
        }

        // ---------------------------------------------------------------- building them
        void Build()
        {
            var list = Resources.Load<TextAsset>("flock_cameras");
            if (!list || !stand && !Shapes()) return;
            Physics.SyncTransforms();
            foreach (var spot in JsonUtility.FromJson<Spots>(list.text).cameras)
                Stand(Ground(new Vector3(spot.x, spot.y, spot.z)), spot.yaw);
        }

        // On a pole, or without one on a wall
        Unit Stand(Vector3 at, float yaw, bool wall = false, float size = 1)
        {
            {
                var root = new GameObject($"Flock camera {units.Count + 1:00}").transform;
                root.SetParent(transform, false);
                // Turned round, as the props out of this file are
                root.SetPositionAndRotation(at, Quaternion.Euler(0, yaw + 180, 0));
                root.localScale = Vector3.one * size;
                var head = new GameObject("Head").transform;
                head.SetParent(root, false);
                head.localPosition = headAt;
                head.localRotation = headRest;
                var u = new Unit { Root = root, Head = head, Yaw = yaw, rest = headRest, home = root.position, wall = wall, size = size };
                var body = Draw(root, wall ? arm : stand, wall ? armMats : standMats);
                u.seen = Draw(head, headMesh, headMats);
                u.box = root.gameObject.AddComponent<BoxCollider>();
                u.box.center = new Vector3(0, Tall / 2, 0);
                u.box.size = new Vector3(.16f, Tall, .16f);
                if (wall) { u.box.center = headAt; u.box.size = Vector3.one * .45f; }
                var far = root.gameObject.AddComponent<LODGroup>();
                far.SetLODs(new[] { new LOD(wall ? .003f : .012f, new Renderer[] { body, u.seen }) });
                far.RecalculateBounds();
                units.Add(u);
                return u;
            }
        }

        /// <summary>A mission's own cameras, a comical number of them: every spot of the list on a building becomes a cluster. Gone again with RemoveExtra.</summary>
        public int AddExtra(string resource)
        {
            RemoveExtra();
            if (wait > 0) { wait = 0; Clear(); Build(); }
            var list = Resources.Load<TextAsset>(resource);
            if (!list || !stand && !Shapes()) { Debug.LogError("FLOCK no list " + resource); return 0; }
            Physics.SyncTransforms();
            int before = units.Count;
            foreach (var spot in JsonUtility.FromJson<Spots>(list.text).cameras)
            {
                var at = new Vector3(spot.x, spot.y, spot.z);
                Vector3 front = Quaternion.Euler(0, spot.yaw, 0) * Vector3.forward, along = Vector3.Cross(Vector3.up, front);
                if (spot.mount == "pole") { New(Ground(at), spot.yaw); continue; }
                bool roof = spot.mount == "roof";
                foreach (var (side, up) in roof ? RoofCluster : WallCluster)
                {
                    Vector3 p = at + along * side + Vector3.up * up;
                    if (roof)
                    {
                        p -= front * .7f;
                        if (!Physics.Raycast(p + Vector3.up * 12, Vector3.down, out var top, 24, Player.World, QueryTriggerInteraction.Ignore) || !OnBuilding(top.collider) || top.normal.y < .7f) continue;
                        New(top.point, spot.yaw)?.Hold(top.point);
                    }
                    else
                    {
                        if (!Physics.Raycast(p + front * 4, -front, out var face, 9, Player.World, QueryTriggerInteraction.Ignore) || !OnBuilding(face.collider)) continue;
                        // The camera half a metre off the wall: its root hangs below it, where the foot of the pole would be
                        var u = New(face.point + front * .55f - Quaternion.Euler(0, spot.yaw + 180, 0) * headAt * WallSize, spot.yaw, true);
                        if (u == null) continue;
                        u.Hold(face.point);
                        var bar = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                        Destroy(bar.GetComponent<Collider>());
                        bar.name = "Bracket";
                        bar.SetPositionAndRotation(face.point + front * .24f, Quaternion.LookRotation(front));
                        bar.localScale = new Vector3(.09f, .09f, .52f);
                        bar.SetParent(u.Root, true);
                        armPaint ??= new Material(Shader.Find("Standard")) { color = new Color(.12f, .13f, .14f), enableInstancing = true };
                        bar.GetComponent<MeshRenderer>().sharedMaterial = armPaint;
                    }
                }
            }
            return units.Count - before;

            Unit New(Vector3 p, float yaw, bool wall = false)
            {
                foreach (var other in units) if ((other.home - p).sqrMagnitude < .6f) return null;
                var u = Stand(p, yaw, wall, wall ? WallSize : 1);
                u.extra = true;
                return u;
            }
        }

        const float WallSize = 1.5f;
        static readonly (float side, float up)[] WallCluster = { (0, 0), (-1.5f, .5f), (1.5f, .5f), (0, 1.5f) }, RoofCluster = { (0, 0), (-1.8f, 0), (1.8f, 0) };
        static bool OnBuilding(Collider c) => c.GetComponentInParent<BreakableBuilding>() || c.GetComponent<Piece>();

        /// <summary>All of them, or only those farther than this from a place, where nobody sees them go.</summary>
        public void RemoveExtra(Vector3 from = default, float farther = -1)
        {
            bool Goes(Unit u) => u.extra && (farther < 0 || (u.home - from).sqrMagnitude > farther * farther);
            foreach (var u in units) if (Goes(u) && u.Root) Destroy(u.Root.gameObject);
            units.RemoveAll(Goes);
            next = 0;
        }

        static MeshRenderer Draw(Transform on, Mesh mesh, Material[] with)
        {
            on.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = on.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterials = with;
            return r;
        }

        /// <summary>The street under a spot: not a car on it, not a deck over it.</summary>
        static Vector3 Ground(Vector3 at)
        {
            float best = float.MinValue, low = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(at + Vector3.up * 30, Vector3.down, 80, Player.World, QueryTriggerInteraction.Ignore))
            {
                if (hit.rigidbody || hit.collider.GetComponent<Piece>() || hit.collider.name == "Debris floor") continue;
                low = Mathf.Min(low, hit.point.y);
                if (hit.point.y <= at.y + .6f) best = Mathf.Max(best, hit.point.y);
            }
            if (best > float.MinValue) at.y = best;
            else if (low < float.MaxValue) at.y = low;
            return at;
        }

        // The City Hall pole and camera, baked into two meshes that all of them share
        bool Shapes()
        {
            var file = Resources.Load<GameObject>("Campaign/story_props2");
            var pole = file ? file.transform.Find("FlockPole") : null;
            var camera = file ? file.transform.Find("FlockCamera") : null;
            var head = camera ? StoryStage.Find(camera, "Head") : null;
            var mount = pole ? StoryStage.Find(pole, "CameraMount") : null;
            if (!head || !mount) { Debug.LogError("FLOCK no pole or camera in story_props2"); return false; }

            // A part's own place and turn are dropped when it is stood somewhere; its size is kept
            Matrix4x4 From(Transform part, Transform t) => Matrix4x4.Scale(part.lossyScale) * part.worldToLocalMatrix * t.localToWorldMatrix;

            Vector3 bracket = From(pole, mount).MultiplyPoint3x4(Vector3.zero);
            bracket.y = Mount;
            var lift = Matrix4x4.Translate(bracket);
            headAt = lift.MultiplyPoint3x4(From(camera, head).MultiplyPoint3x4(Vector3.zero));
            headRest = Quaternion.Inverse(camera.rotation) * head.rotation;
            var intoHead = Matrix4x4.TRS(headAt, headRest, Vector3.one).inverse;

            var copies = new Dictionary<Material, Material>();
            Material glow = null;
            Material Copy(Material m, bool lamp)
            {
                if (copies.TryGetValue(m, out var made)) return made;
                made = new Material(m) { enableInstancing = true };
                if (lamp)
                {
                    var orange = new Color(1, .5f, .08f);
                    made.color = orange;
                    made.EnableKeyword("_EMISSION");
                    made.SetColor("_EmissionColor", orange * 2);
                    glow = made;
                }
                return copies[m] = made;
            }

            var still = new Dictionary<Material, List<CombineInstance>>();
            var turns = new Dictionary<Material, List<CombineInstance>>();
            var alone = new Dictionary<Material, List<CombineInstance>>();
            void Take(Transform t, Matrix4x4 to, Dictionary<Material, List<CombineInstance>> into)
            {
                if (t.name.StartsWith("COL_") || !t.TryGetComponent(out MeshFilter f) || !t.TryGetComponent(out MeshRenderer r)) return;
                var mats = r.sharedMaterials;
                for (int i = 0; i < f.sharedMesh.subMeshCount; i++)
                {
                    var m = Copy(mats[Mathf.Min(i, mats.Length - 1)], t.name == "Light");
                    if (!into.TryGetValue(m, out var list)) into[m] = list = new List<CombineInstance>();
                    list.Add(new CombineInstance { mesh = f.sharedMesh, subMeshIndex = i, transform = to });
                }
            }
            foreach (var t in pole.GetComponentsInChildren<Transform>(true)) Take(t, Matrix4x4.Scale(new Vector3(1, Stretch, 1)) * From(pole, t), still);
            foreach (var t in camera.GetComponentsInChildren<Transform>(true))
                if (t.IsChildOf(head)) Take(t, intoHead * lift * From(camera, t), turns);
                else { Take(t, lift * From(camera, t), still); Take(t, lift * From(camera, t), alone); }

            stand = Joined(still, "Flock pole", out standMats);
            arm = Joined(alone, "Flock arm", out armMats);
            headMesh = Joined(turns, "Flock head", out headMats);
            var dark = new Material(glow ? glow : headMats[0]) { color = new Color(.05f, .06f, .08f) };
            dark.DisableKeyword("_EMISSION");
            darkMats = (Material[])headMats.Clone();
            for (int i = 0; i < darkMats.Length; i++) if (darkMats[i] == glow) darkMats[i] = dark;
            return true;
        }

        static Mesh Joined(Dictionary<Material, List<CombineInstance>> by, string name, out Material[] mats)
        {
            mats = new Material[by.Count];
            var subs = new CombineInstance[by.Count];
            int n = 0;
            foreach (var pair in by)
            {
                var one = new Mesh();
                one.CombineMeshes(pair.Value.ToArray(), true, true);
                subs[n] = new CombineInstance { mesh = one, transform = Matrix4x4.identity };
                mats[n++] = pair.Key;
            }
            var mesh = new Mesh { name = name };
            mesh.CombineMeshes(subs, false, false);
            foreach (var s in subs) Destroy(s.mesh);
            return mesh;
        }

        // ---------------------------------------------------------------- watching
        void Update()
        {
            if (wait > 0) { if (--wait == 0) { Clear(); Build(); } return; }
            foreach (var u in units)
                if (u.gone > 0 && Time.time > u.gone) { u.gone = 0; u.Root.gameObject.SetActive(false); }
            var player = Player.Instance;
            if (!player || units.Count == 0) return;
            due = Mathf.Min(due + Time.deltaTime * units.Count / Look, units.Count);      // a few each frame, all of them every Look
            Vector3 at = Aim(player);
            for (; due >= 1; due--)
            {
                var u = units[next = (next + 1) % units.Count];
                if (u.Broken) continue;
                if (u.held && !Physics.CheckSphere(u.holds, .6f, Player.World, QueryTriggerInteraction.Ignore)) { Break(u, Vector3.down); continue; }   // its wall is gone
                u.Watching = (at - u.Eye).sqrMagnitude < Reach * Reach && Sees(u, at);
                if (u.Watching) u.turning = true;
            }
        }

        static Vector3 Aim(Player p) => p.Now == Player.State.InCar ? p.Position + Vector3.up * .8f : Match.Middle(p);

        /// <summary>Nothing but cars between the camera and that spot.</summary>
        public bool Sees(Unit u, Vector3 at)
        {
            Vector3 way = at - u.Eye;
            float far = way.magnitude;
            if (far < 1) return true;
            way /= far;
            int n = Physics.RaycastNonAlloc(u.Eye + way * .35f, way, hits, far - .6f, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var hit = hits[i];
                if (hit.collider == u.box || hit.rigidbody && hit.rigidbody.TryGetComponent(out RallyCar _)) continue;
                return false;
            }
            return true;
        }

        void LateUpdate()
        {
            var player = Player.Instance;
            foreach (var u in units)
            {
                if (u.Broken || !u.turning) continue;
                var want = u.Root.rotation * u.rest;
                if (u.Watching && player)
                {
                    // The model's front is its local back
                    Vector3 to = Aim(player) - u.Head.position;
                    if (to.sqrMagnitude > .01f) want = Quaternion.LookRotation(-to, Vector3.up) * u.rest;
                }
                u.Head.rotation = Quaternion.RotateTowards(u.Head.rotation, want, Turning * Time.deltaTime);
                if (!u.Watching && Quaternion.Angle(u.Head.rotation, want) < .1f) u.turning = false;
            }
        }

        // ---------------------------------------------------------------- knocked down
        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.FlockCameras);
#endif
            for (int c = 0; c < RallyCar.All.Count; c++)
            {
                var car = RallyCar.All[c];
                if (!car || !car.gameObject.activeInHierarchy || !car.TryGetComponent(out Rigidbody body)) continue;
                Vector3 vel = body.linearVelocity;
                float speed = new Vector2(vel.x, vel.z).magnitude;
                if (speed < 2.2f) continue;                                       // slower than that it only stops against the pole
                Vector3 half = car.vehicleBounds / 2;
                float ahead = speed * Time.fixedDeltaTime * 2 + .25f;             // before the collider is touched
                foreach (var u in units)
                {
                    if (u.Broken || u.wall) continue;
                    Vector3 to = u.Root.position - body.position;
                    if (Mathf.Abs(to.x) > 8 || Mathf.Abs(to.z) > 8 || Mathf.Abs(to.y) > 2.6f) continue;
                    Vector3 local = Quaternion.Inverse(body.rotation) * to;
                    if (Mathf.Abs(local.x) > half.x + ahead || Mathf.Abs(local.z) > half.z + ahead) continue;
                    Break(u, vel * 1.15f + Vector3.up * Mathf.Clamp(speed * .22f, 2, 6.5f));
                    body.linearVelocity -= new Vector3(vel.x, 0, vel.z) / speed * Mathf.Min(2.8f, speed * .45f);
                    if (CameraShake.Instance) CameraShake.Instance.Shake(.22f, u.Root.position);
                    if (GameAudio.Instance) GameAudio.Instance.Rubble(u.Root.position, 500 * speed);
                }
            }
        }

        /// <summary>Takes down what a blast reaches, as far as it takes down a street light.</summary>
        public static void Blast(Vector3 centre, float radius, float push)
        {
            if (!Instance) return;
            float reach = radius * 1.45f;
            foreach (var u in Instance.units)
            {
                if (u.Broken) continue;
                Vector3 near = u.Root.position;
                near.y = Mathf.Clamp(centre.y, near.y, near.y + Tall);
                if (u.wall) near = u.Eye;
                Vector3 away = near - centre;
                float d = away.magnitude;
                if (d > reach) continue;
                Instance.Break(u, ((d > .1f ? away / d : Vector3.forward) + Vector3.up * .65f) * (push * .9f * (1 - d / reach)));
            }
        }

        /// <summary>A camera that was knocked down is on its pole again.</summary>
        public void StandUp(Unit u)
        {
            if (!u.Root) return;
            if (u.held && !Physics.CheckSphere(u.holds, .6f, Player.World, QueryTriggerInteraction.Ignore)) return;   // nothing left to hang it on
            if (u.Root.TryGetComponent(out Rigidbody body)) DestroyImmediate(body);   // it may be shot down again in this same frame
            u.Root.gameObject.SetActive(true);
            u.Root.SetPositionAndRotation(u.home, Quaternion.Euler(0, u.Yaw + 180, 0));
            u.Head.localRotation = u.rest;
            u.seen.sharedMaterials = headMats;
            u.Broken = u.Watching = u.turning = u.Reported = false;
            u.InView = u.gone = 0;
        }

        /// <summary>Its lamp goes off and on: it has noticed something.</summary>
        public System.Collections.IEnumerator Blink(Unit u, float seconds)
        {
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                if (!u.Root || !u.seen) yield break;
                if (!u.Broken) u.seen.sharedMaterials = t % .42f < .22f ? darkMats : headMats;
                yield return null;
            }
            if (u.Root && u.seen && !u.Broken) u.seen.sharedMaterials = headMats;
        }

        void Break(Unit u, Vector3 launch)
        {
            u.Broken = true;
            u.Watching = u.turning = false;
            u.seen.sharedMaterials = darkMats;
            u.gone = Time.time + Lies;
            var body = u.Root.gameObject.AddComponent<Rigidbody>();
            body.mass = Mass;
            body.linearVelocity = launch;
            Vector3 way = launch.sqrMagnitude > 1e-4f ? launch.normalized : Vector3.forward;
            body.angularVelocity = Vector3.Cross(Vector3.up, way) * 3 + Random.insideUnitSphere * 2;
        }
    }
}
