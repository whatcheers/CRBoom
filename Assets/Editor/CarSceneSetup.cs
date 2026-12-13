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
        const string ModelDir = "Assets/Impreza555";      // not in the public repo: without it you get the placeholder box car

        [MenuItem("Tools/Cedar Rally/Add Car To Scene")]
        public static void AddCar()
        {
            var scene = EditorSceneManager.OpenScene(AlliantTower.EditorTools.DowntownSceneBuilder.ScenePath);
            foreach (var old in Object.FindObjectsByType<RallyCar>(FindObjectsInactive.Include)) Object.DestroyImmediate(old.gameObject);
            foreach (var old in Object.FindObjectsByType<CarChaseCamera>(FindObjectsInactive.Include)) Object.DestroyImmediate(old.gameObject);

            var data = AssetDatabase.LoadAssetAtPath<CarPhysicsData>($"Assets/CarPhysics/Resources/{CarName}.asset");
            if (data == null) { CarPhysicsImporter.ImportAll(); data = AssetDatabase.LoadAssetAtPath<CarPhysicsData>($"Assets/CarPhysics/Resources/{CarName}.asset"); }
            if (data == null) throw new System.Exception("No car physics asset for " + CarName);

            var fly = Object.FindAnyObjectByType<AlliantTower.FlyCamera>();
            var model = LoadModel();
            var car = model != null ? RallyCarSpawner.BuildFromModel(data, model) : RallyCarSpawner.Build(data,
                Mat("Body", new Color(.10f, .22f, .62f), .6f), Mat("Glass", new Color(.07f, .09f, .11f), .8f), Mat("Tyre", new Color(.04f, .04f, .04f), .1f));

            // Start on a flat, clear stretch of road near where the walk-through starts
            Physics.SyncTransforms();
            Vector3 start = fly.transform.position;
            var rallyCar = car.GetComponent<RallyCar>();
            typeof(RallyCar).GetMethod("Start", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(rallyCar, null);
            if (!FindRoad(start, rallyCar, out Vector3 pos, out float yaw)) throw new System.Exception("No drivable road found near " + start);
            car.transform.position = pos + Vector3.up * (RallyCarSpawner.RideHeight + 0.15f);
            car.transform.rotation = Quaternion.Euler(0, yaw, 0);
            Debug.Log($"Road spot found at {pos}, yaw {yaw}");

            var mode = new GameObject("Drive Mode").AddComponent<CarChaseCamera>();
            mode.car = car.GetComponent<RallyCar>();
            mode.fly = fly;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("Car added to " + scene.path + " at " + car.transform.position);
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

        // Collect flat road spots with a clear run ahead, nearest first, then keep the first one the car can really drive away from
        static bool FindRoad(Vector3 around, RallyCar car, out Vector3 best, out float bestYaw)
        {
            best = default; bestYaw = 0;
            var cands = new System.Collections.Generic.List<(float d, Vector3 pos, float yaw)>();
            for (float dx = -250; dx <= 250; dx += 4)
            for (float dz = -250; dz <= 250; dz += 4)
            for (int k = 0; k < 4; k++)
            {
                float yaw = k * 90f;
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
            for (int i = 0; i < cands.Count && i < 40; i++)
            {
                float moved = Trial(car, cands[i].pos, cands[i].yaw);
                Debug.Log($"candidate {i} at {cands[i].pos} yaw {cands[i].yaw}: drove {moved:F1} m in 3 s");
                if (moved > 20f) { best = cands[i].pos; bestYaw = cands[i].yaw; return true; }
            }
            return false;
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
            try { CarPhysicsImporter.ImportAll(); AddCar(); }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); return; }
            EditorApplication.Exit(0);
        }
    }
}
