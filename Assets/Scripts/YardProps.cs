using System.Collections.Generic;
using System.Globalization;
using AlliantTower;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>What stands about in the yard of the Penford plant (tank cars, trailers, drums) and at the two ends of the delivery. Solid, and thrown by blasts.
    /// Models are Resources/Campaign/(set).fbx, places (set)_places.txt (name x z yaw), made by downtown-walk/campaign_dressing_staging and campaign_delivery_staging.</summary>
    public static class YardProps
    {
        const float Heaviest = 3000, Reach = 1.4f, Seen = .012f;                  // kg over which only a near blast moves it; blast radii; share of the screen
        static readonly Dictionary<string, float> Mass = new()
        {
            { "RailTankCar", 30000 }, { "SemiTrailer", 6500 }, { "PipeBridge", 4000 }, { "Forklift", 2600 }, { "BulkBagStack", 1900 }, { "Dumpster", 650 },
            { "SteamVent", 500 }, { "SteelDrumGroup", 420 }, { "ChainLinkGate", 160 }, { "SafetySignPost", 45 },
            { "DockCart", 90 }, { "PalletStack", 260 }, { "TrafficCone", 4 }, { "WheelStop", 110 }, { "ReceivingSign", 60 }, { "RopePost", 14 },
        };
        static readonly HashSet<string> Fixed = new() { "PipeBridge", "SteamVent", "ChainLinkGate", "SafetySignPost", "WheelStop", "ReceivingSign" };   // bolted down until something hits them
        static readonly HashSet<string> Painted = new() { "LoadingBay", "DropCarpet" };   // flat on the ground, nothing to bump into
        static readonly (string set, string root)[] Sets = { ("penford_yard", "Penford yard"), ("delivery_ends", "Delivery ends") };
        static readonly List<Rigidbody> all = new();
        public static int Count => all.Count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            SceneManager.sceneLoaded -= Loaded;
            SceneManager.sceneLoaded += Loaded;
            Loaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            all.Clear();
            if (scene.name != "DowntownWalk") return;
            Physics.SyncTransforms();
            Rubble.FillPenford();
            foreach (var (set, name) in Sets)
            {
                var list = Resources.Load<TextAsset>($"Campaign/{set}_places");
                var models = Resources.Load<GameObject>("Campaign/" + set);
                if (!list || !models) continue;
                var root = new GameObject(name).transform;
                foreach (var line in list.text.Split('\n'))
                {
                    var p = line.Split(' ');
                    var model = p.Length < 4 ? null : models.transform.Find(p[0]);
                    if (model) Stand(model.gameObject, root, F(p[1]), F(p[2]), F(p[3]));
                }
                Debug.Log($"[Yard] {name}: {root.childCount} props");
            }
        }

        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        static void Stand(GameObject model, Transform root, float x, float z, float yaw)
        {
            var go = Object.Instantiate(model, root);
            go.name = model.name;
            var mesh = go.GetComponent<MeshFilter>().sharedMesh.bounds;
            // Flat on the ground, whichever way it slopes
            var turn = Quaternion.Euler(0, yaw, 0);
            float w = Mathf.Max(.4f, mesh.extents.x * .8f), l = Mathf.Max(.4f, mesh.extents.z * .8f);
            var at = new Vector3(x, 0, z);
            Vector3 a = Places.Floor(at + turn * new Vector3(0, 0, l)), b = Places.Floor(at - turn * new Vector3(0, 0, l)),
                c = Places.Floor(at + turn * new Vector3(w, 0, 0)), d = Places.Floor(at - turn * new Vector3(w, 0, 0));
            Vector3 up = Vector3.Cross(a - b, c - d).normalized;
            if (up.y < .9965f && Mathf.Max(w, l) > 2 && go.name != "RailTankCar") { Object.Destroy(go); return; }   // nobody parks a trailer on a bank
            if (up.y < .97f) up = Vector3.up;
            at.y = (a.y + b.y + c.y + d.y) / 4 + .02f;
            go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(Vector3.ProjectOnPlane(turn * Vector3.forward, up), up));
            if (Painted.Contains(go.name)) return;
            var box = go.AddComponent<BoxCollider>();
            box.center = mesh.center;
            box.size = mesh.size;
            var body = go.AddComponent<Rigidbody>();
            body.mass = Mass.TryGetValue(go.name, out float kg) ? kg : 500;
            body.isKinematic = Fixed.Contains(go.name);
            body.Sleep();
            all.Add(body);
            var skin = go.GetComponent<MeshRenderer>();
            foreach (var m in skin.sharedMaterials) if (m) m.enableInstancing = true;
            var lod = go.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(Seen, new Renderer[] { skin }) });
            lod.RecalculateBounds();
        }

        /// <summary>Throws what is near.</summary>
        public static void Blast(Vector3 centre, float radius, float speed)
        {
            foreach (var body in all)
            {
                if (!body) continue;
                Vector3 to = body.worldCenterOfMass - centre;
                float near = 1 - Mathf.Sqrt(body.GetComponent<Collider>().bounds.SqrDistance(centre)) / (radius * Reach);
                if (near <= 0 || body.mass > Heaviest && near < .35f) continue;
                body.isKinematic = false;
                float share = near * Mathf.Clamp(Mathf.Pow(500 / body.mass, .35f), .2f, 1.2f);
                body.AddForce((to.normalized + Vector3.up * .55f) * (speed * share), ForceMode.VelocityChange);
                body.AddTorque(Vector3.Cross(Vector3.up, to).normalized * share * 2.5f, ForceMode.VelocityChange);
            }
        }
    }
}
