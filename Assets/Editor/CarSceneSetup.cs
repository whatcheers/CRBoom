using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CedarRally.EditorTools
{
    public static class CarSceneSetup
    {
        const string CarName = "Subaru Impreza GC8 555 GrpA";
        const string MatDir = "Assets/Generated/Car";
        const string ModelDir = "Assets/Impreza555";      // without it you get the placeholder box car

        const float CarSpacing = 80;

        // The other cars get the same paint job in another color. White has no hue, so it is marked by -1
        static readonly (string name, float hue)[] Paints = { ("Blue", 0), ("Red", 0), ("White", -1), ("Green", .37f), ("Orange", .07f), ("Purple", .78f), ("Yellow", .15f), ("Cyan", .51f) };

        [MenuItem("Tools/Cedar Rally/Add Cars And Player")]
        public static void AddCarsAndPlayer()
        {
            var scene = EditorSceneManager.OpenScene(AlliantTower.EditorTools.DowntownSceneBuilder.ScenePath);
            foreach (var old in Object.FindObjectsByType<RallyCar>(FindObjectsInactive.Include)) Object.DestroyImmediate(old.gameObject);
            foreach (var old in Object.FindObjectsByType<CarChaseCamera>(FindObjectsInactive.Include)) Object.DestroyImmediate(old.gameObject);
            foreach (var old in Object.FindObjectsByType<Player>(FindObjectsInactive.Include)) Object.DestroyImmediate(old.gameObject);

            var fly = Object.FindAnyObjectByType<AlliantTower.FlyCamera>();
            Physics.SyncTransforms();
            Vector3 start = fly.transform.position;
            float yaw = fly.transform.eulerAngles.y;

            var data = LoadData();
            if (data != null)
            {
                var first = AddCar(data, 0);
                typeof(RallyCar).GetMethod("Start", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(first, null);
                var spots = FindRoad(start, first, Paints.Length);
                if (spots.Count < Paints.Length) throw new System.Exception($"Only {spots.Count} of {Paints.Length} drivable road spots found near {start}");
                for (int i = 0; i < spots.Count; i++)
                {
                    var car = i == 0 ? first : AddCar(data, i);
                    car.transform.SetPositionAndRotation(spots[i].pos + Vector3.up * (RallyCarSpawner.RideHeight + 0.15f), Quaternion.Euler(0, spots[i].yaw, 0));
                    Debug.Log($"{car.name} at {spots[i].pos}, yaw {spots[i].yaw}");
                }
                // By the driver's door of the nearest one
                yaw = spots[0].yaw;
                start = spots[0].pos + Vector3.up * 1.7f;
            }
            else Debug.LogWarning("No car data in Assets/CarPhysics, so there are no cars: only the player was added.");

            var mode = new GameObject("Drive Mode").AddComponent<CarChaseCamera>();
            mode.fly = fly;
            mode.enabled = false;

            var player = PlayerSetup.Build();
            Physics.SyncTransforms();
            Vector3 feet = default;
            bool room = false;
            foreach (var offset in new[] { new Vector3(-2.2f, 0, -1.2f), new Vector3(-2.2f, 0, 0), new Vector3(-2.8f, 0, -.6f), new Vector3(2.2f, 0, -1.2f), new Vector3(0, 0, -4) })
                if (room = Player.Ground(start + Quaternion.Euler(0, yaw, 0) * offset, 4, out feet) && Player.Clear(feet)) break;
            if (!room) throw new System.Exception("No room for the player near " + start);
            player.transform.SetPositionAndRotation(feet + Vector3.up * .05f, Quaternion.Euler(0, yaw, 0));
            player.fly = fly;
            player.chase = mode;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("Player added to " + scene.path + " at " + player.transform.position);
        }

        static CarPhysicsData LoadData()
        {
            string path = $"Assets/CarPhysics/Resources/{CarName}.asset";
            var data = AssetDatabase.LoadAssetAtPath<CarPhysicsData>(path);
            if (data == null && Directory.Exists("Assets/CarPhysics")) { CarPhysicsImporter.ImportAll(); data = AssetDatabase.LoadAssetAtPath<CarPhysicsData>(path); }
            return data;
        }

        static RallyCar AddCar(CarPhysicsData data, int paint)
        {
            var (name, hue) = Paints[paint];
            var model = LoadModel();
            GameObject car;
            if (model != null)
            {
                if (paint > 0)
                {
                    var body = Repaint(name, hue);
                    foreach (var r in model.GetComponentsInChildren<MeshRenderer>())
                        r.sharedMaterials = System.Array.ConvertAll(r.sharedMaterials, m => m && m.name == "Body" ? body : m);
                }
                car = RallyCarSpawner.BuildFromModel(data, model);
            }
            else car = RallyCarSpawner.Build(data, Mat(paint == 0 ? "Body" : "Body" + name, paint == 0 ? new Color(.10f, .22f, .62f) : hue < 0 ? new Color(.85f, .85f, .85f) : Color.HSVToRGB(hue, .85f, .6f), .6f),
                Mat("Glass", new Color(.07f, .09f, .11f), .8f), Mat("Tyre", new Color(.04f, .04f, .04f), .1f));
            car.name = "Rally Car " + name;
            return car.GetComponent<RallyCar>();
        }

        // A copy of the body texture with its blues turned into another color. It is kept next to the original
        static Material Repaint(string name, float hue)
        {
            string path = $"{ModelDir}/Impreza555_Body_{name}.png";
            if (!File.Exists(path))
            {
                var t = new Texture2D(2, 2);
                t.LoadImage(File.ReadAllBytes(ModelDir + "/Impreza555_Body.png"));
                var px = t.GetPixels();
                for (int i = 0; i < px.Length; i++)
                {
                    Color.RGBToHSV(px[i], out float h, out float s, out float v);
                    float blue = Mathf.InverseLerp(.44f, .5f, h) * Mathf.InverseLerp(.76f, .7f, h) * Mathf.InverseLerp(.2f, .45f, s);
                    if (blue <= 0) continue;
                    var to = hue < 0 ? Color.HSVToRGB(h, s * .06f, Mathf.Pow(v, .45f)) : Color.HSVToRGB(Mathf.Repeat(hue + (h - .6f) * .25f, 1), s, v);
                    px[i] = Color.Lerp(px[i], to, blue);
                }
                t.SetPixels(px);
                File.WriteAllBytes(path, t.EncodeToPNG());
                Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(path);
            }
            var m = Mat("Body" + name, Color.white, .62f, ModelDir);
            m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            return m;
        }

        // A loose copy of the car model with its materials on, or null if the model is not in the project
        static GameObject LoadModel()
        {
            string path = ModelDir + "/Impreza555.fbx";
            if (AssetImporter.GetAtPath(path) is not ModelImporter mi) return null;
            mi.isReadable = true;      // collision shapes are built from it
            mi.importAnimation = false;
            mi.animationType = ModelImporterAnimationType.None;
            var body = Mat("Body", Color.white, .62f, ModelDir);
            body.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(ModelDir + "/Impreza555_Body.png");
            var rim = Mat("Rim", new Color(.80f, .58f, .20f), .62f, ModelDir);
            rim.SetFloat("_Metallic", .85f);
            void Use(string name, Material m) => mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), m);
            Use("Impreza_Body", body);
            Use("Impreza_Rim", rim);
            Use("Impreza_Tyre", Mat("Tyre", new Color(.06f, .06f, .065f), .25f, ModelDir));
            Use("Impreza_WheelWell", Mat("WheelWell", new Color(.03f, .03f, .03f), .1f, ModelDir));
            mi.SaveAndReimport();
            return Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        }

        // Collect flat road spots with a clear run ahead, nearest first, then keep the ones the car can really drive away from, spaced apart
        static System.Collections.Generic.List<(Vector3 pos, float yaw)> FindRoad(Vector3 around, RallyCar car, int wanted)
        {
            var found = new System.Collections.Generic.List<(Vector3 pos, float yaw)>();
            var cands = new System.Collections.Generic.List<(float d, Vector3 pos, float yaw)>();
            for (float dx = -400; dx <= 400; dx += 4)
            for (float dz = -400; dz <= 400; dz += 4)
            for (int k = 0; k < 24; k++)
            {
                float yaw = k * 15f;
                var p = around + new Vector3(dx, 0, dz);
                if (!Ground(p + Vector3.up * 80, out var h0) || !h0.collider.name.Contains("Road")) continue;
                var rot = Quaternion.Euler(0, yaw, 0);
                bool ok = true; float lo = float.MaxValue, hi = float.MinValue;
                foreach (float lx in new[] { -1f, 0, 1f })
                foreach (float lz in new[] { -2.4f, -1.2f, 0, 1.2f, 2.4f, 6f, 12f, 20f, 30f })
                {
                    var q = p + rot * new Vector3(lx, 0, lz);
                    if (!Ground(q + Vector3.up * 80, out var h) || !h.collider.name.Contains("Road")) { ok = false; break; }
                    if (lz <= 2.4f) { lo = Mathf.Min(lo, h.point.y); hi = Mathf.Max(hi, h.point.y); }
                    else if (Mathf.Abs(h.point.y - h0.point.y) > 0.6f) { ok = false; break; }
                }
                if (!ok || hi - lo > 0.12f) continue;
                var centre = new Vector3(h0.point.x, h0.point.y + 1.0f, h0.point.z);
                if (Physics.CheckBox(centre, new Vector3(1.1f, 0.45f, 2.6f), rot, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Physics.BoxCast(centre, new Vector3(1.2f, 0.4f, 0.1f), rot * Vector3.forward, out _, rot, 30f, ~0, QueryTriggerInteraction.Ignore)) continue;
                cands.Add((dx * dx + dz * dz, h0.point, yaw));
            }
            cands.Sort((x, y) => x.d.CompareTo(y.d));
            Debug.Log(cands.Count + " road candidates");
            int tries = 0;
            foreach (var (_, pos, yaw) in cands)
            {
                if (found.Count == wanted || tries == 150) break;
                if (found.Exists(f => Vector3.Distance(f.pos, pos) < CarSpacing)) continue;
                tries++;
                float moved = Trial(car, pos, yaw);
                Debug.Log($"candidate {tries} at {pos} yaw {yaw}: drove {moved:F1} m in 3 s");
                if (moved > 20f) found.Add((pos, yaw));
            }
            return found;
        }

        // Put the car at a spot, drive flat out for 3 s with the physics stepped by hand, report distance covered
        static float Trial(RallyCar car, Vector3 pos, float yaw)
        {
            var t = car.transform;
            var rb = car.GetComponent<Rigidbody>();
            t.SetPositionAndRotation(pos + Vector3.up * (RallyCarSpawner.RideHeight + 0.15f), Quaternion.Euler(0, yaw, 0));
            rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            car.playerControl = false; car.throttle = 0; car.brake = 0; car.steer = 0; car.currentGear = 1;
            var fixedUpdate = typeof(RallyCar).GetMethod("FixedUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var old = Physics.simulationMode; Physics.simulationMode = SimulationMode.Script;
            Physics.SyncTransforms();
            float dt = Time.fixedDeltaTime;
            for (int i = 0; i < (int)(1.5f / dt); i++) { fixedUpdate.Invoke(car, null); Physics.Simulate(dt); }
            // Leaning at rest means a wheel found a gap in the road surface
            if (Vector3.Angle(t.up, Vector3.up) > 3f) { Physics.simulationMode = old; return 0; }
            Vector3 p0 = t.position; car.throttle = 1;
            for (int i = 0; i < (int)(3f / dt); i++) { fixedUpdate.Invoke(car, null); Physics.Simulate(dt); }
            Physics.simulationMode = old;
            float moved = Vector3.Distance(p0, t.position);
            car.throttle = 0; car.currentGear = 1;
            return moved;
        }

        static bool Ground(Vector3 from, out RaycastHit hit)
        {
            // Highest surface that is road/ground, skipping rooftops: ray from well above, take first hit
            return Physics.Raycast(from, Vector3.down, out hit, 200, ~0, QueryTriggerInteraction.Ignore);
        }

        static Material Mat(string name, Color c, float gloss, string dir = MatDir)
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string path = $"{dir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
            m.color = c;
            m.SetFloat("_Glossiness", gloss);
            EditorUtility.SetDirty(m);
            return m;
        }

        // For batchmode: Unity -executeMethod CedarRally.EditorTools.CarSceneSetup.Batch
        public static void Batch()
        {
            try { AddCarsAndPlayer(); }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); return; }
            EditorApplication.Exit(0);
        }
    }
}
