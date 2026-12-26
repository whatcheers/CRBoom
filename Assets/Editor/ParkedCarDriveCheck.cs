using System;
using System.Collections.Generic;
using System.Reflection;
using AlliantTower;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CedarRally.EditorTools
{
    /// <summary>Automated headless check for all unlocked (Drivable=true) parked car models.</summary>
    public static class ParkedCarDriveCheck
    {
        [MenuItem("Tools/Cedar Rally/Check Drivable Parked Cars")]
        public static void Run()
        {
            var drivableModels = new List<int>();
            for (int m = 0; m < ParkedCarManager.ModelCount; m++)
                if (ParkedCarManager.GetSpec(m).Drivable) drivableModels.Add(m);
            if (drivableModels.Count == 0)
                throw new Exception("No parked car models marked Drivable=true.");

            // 1. Verify companion FBX meshes imported properly for every unlocked model
            var meshes = Resources.LoadAll<Mesh>("CityLife/parked_cars_drivable");
            if (meshes == null || meshes.Length < drivableModels.Count * 10)
                throw new Exception($"Expected >={drivableModels.Count * 10} meshes in Resources/CityLife/parked_cars_drivable.fbx, got {meshes?.Length ?? 0}");
            var meshNames = new HashSet<string>();
            foreach (var mesh in meshes) if (mesh) meshNames.Add(mesh.name);
            string[] parts =
            {
                "Chassis_Metal", "Chassis_Trim",
                "Wheel_FL_Metal", "Wheel_FL_Trim",
                "Wheel_FR_Metal", "Wheel_FR_Trim",
                "Wheel_RL_Metal", "Wheel_RL_Trim",
                "Wheel_RR_Metal", "Wheel_RR_Trim",
            };
            foreach (int m in drivableModels)
            {
                string p = $"Car_{m:D2}_";
                foreach (var part in parts)
                    if (!meshNames.Contains(p + part))
                        throw new Exception($"Missing mesh {p + part} in parked_cars_drivable.fbx");
            }
            Debug.Log($"[ParkedCarDriveCheck] PASS FBX meshes: {meshes.Length} loaded, all {drivableModels.Count * 10} parts present for models [{string.Join(",", drivableModels)}].");

            // 2. Verify ParkedCarPhysics factory for every unlocked model
            var template = AssetDatabase.LoadAssetAtPath<CarPhysicsData>("Assets/CarPhysics/Resources/Subaru Impreza GC8 555 GrpA.asset");
            if (!template) throw new Exception("Missing GC8 CarPhysicsData template");
            foreach (int m in drivableModels)
            {
                ref readonly var spec = ref ParkedCarManager.GetSpec(m);
                var phys = ParkedCarPhysics.Get(m, template);
                if (!phys) throw new Exception($"ParkedCarPhysics.Get({m}) returned null");
                if (Mathf.Abs(phys.body.massKg - spec.Mass) > 0.1f)
                    throw new Exception($"Model {m:D2} mass mismatch: {phys.body.massKg} vs {spec.Mass}");
                bool layoutOk = spec.Layout switch
                {
                    ParkedCarManager.DriveLayout.Fwd => phys.drivetrain.IsFwd,
                    ParkedCarManager.DriveLayout.Rwd => phys.drivetrain.IsRwd,
                    _ => phys.drivetrain.IsAwd
                };
                if (!layoutOk)
                    throw new Exception($"Model {m:D2} layout mismatch: expected {spec.Layout}, got {phys.drivetrain.decoded.driveTrain}");
                if (Mathf.Abs(phys.engine.rpmLimit - spec.RpmLimit) > 1f)
                    throw new Exception($"Model {m:D2} rpmLimit mismatch: {phys.engine.rpmLimit} vs {spec.RpmLimit}");
                if (phys.springDamperDefaults.lf.springStiffness < 10000f)
                    throw new Exception($"Model {m:D2} invalid spring stiffness: {phys.springDamperDefaults.lf.springStiffness}");
                Debug.Log($"[ParkedCarDriveCheck] PASS Physics[{m:D2} {spec.Name}]: mass={phys.body.massKg}kg, {phys.drivetrain.decoded.driveTrain}, torque={phys.engine.maxTorqueNm}Nm, rpmLimit={phys.engine.rpmLimit}, frontK={phys.springDamperDefaults.lf.springStiffness:F0}N/m");
            }

            // 3. Load Reduced DowntownWalk and test Flat guard -> promote -> settle -> drive -> demote for every unlocked model
            EditorSceneManager.OpenScene("Assets/Generated/Reduced/DowntownWalk.unity", OpenSceneMode.Single);
            var mgrGo = new GameObject("Parked Car Manager (Test)");
            var mgr = mgrGo.AddComponent<ParkedCarManager>();
            var startMethod = typeof(ParkedCarManager).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
            var awakeMethod = typeof(ParkedCarManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            awakeMethod?.Invoke(mgr, null);
            startMethod?.Invoke(mgr, null);

            var carsField = typeof(ParkedCarManager).GetField("cars", BindingFlags.Instance | BindingFlags.NonPublic);
            var carsArr = (Array)carsField.GetValue(mgr);
            var sampleCar = carsArr.GetValue(0);
            var midField = sampleCar.GetType().GetField("ModelId");
            var dispField = sampleCar.GetType().GetField("Displaced");
            var flatField = sampleCar.GetType().GetField("Flat");

            var refRally = UnityEngine.Object.FindAnyObjectByType<RallyCar>();
            if (!refRally) throw new Exception("No reference RallyCar in scene");
            Vector3 roadPos = refRally.transform.position - Vector3.up * (RallyCarSpawner.RideHeight + 0.15f);
            float roadYaw = refRally.transform.eulerAngles.y * Mathf.Deg2Rad;
            refRally.gameObject.SetActive(false);

            var fixedUpdate = typeof(RallyCar).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
            var rallyStart = typeof(RallyCar).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
            var oldMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            try
            {
                foreach (int m in drivableModels)
                {
                    ref readonly var spec = ref ParkedCarManager.GetSpec(m);
                    int testIdx = -1;
                    int flatTestIdx = -1;
                    for (int i = 0; i < carsArr.Length; i++)
                    {
                        var item = carsArr.GetValue(i);
                        if ((byte)midField.GetValue(item) != m || (bool)dispField.GetValue(item) || (bool)flatField.GetValue(item)) continue;
                        if (testIdx < 0) testIdx = i;
                        else { flatTestIdx = i; break; }
                    }
                    if (testIdx < 0) throw new Exception($"No intact Model {m:D2} ({spec.Name}) found in ParkedCarManager");

                    if (flatTestIdx >= 0)
                    {
                        var flatItem = carsArr.GetValue(flatTestIdx);
                        flatField.SetValue(flatItem, true);
                        carsArr.SetValue(flatItem, flatTestIdx);
                        if (mgr.PromoteToDrivable(flatTestIdx) != null)
                            throw new Exception($"Flat guard FAILED for Model {m:D2}: flattened car was promoted!");
                    }
                    Debug.Log($"[ParkedCarDriveCheck] PASS Flat guard[{m:D2} {spec.Name}]: flattened car refused promotion.");

                    int wreckedBefore = mgr.Wrecked;
                    float spawnLift = spec.WheelRadius + 0.066f;
                    var promoted = mgr.PromoteToDrivable(testIdx, roadPos + Vector3.up * spawnLift, roadYaw, fromNetwork: false);
                    if (!promoted) throw new Exception($"PromoteToDrivable({testIdx}) returned null for Model {m:D2}");
                    if (mgr.Wrecked != wreckedBefore) throw new Exception($"Promotion incremented Wrecked for Model {m:D2}: {wreckedBefore} -> {mgr.Wrecked}");
                    if (promoted.parkedCarIndex != testIdx || promoted.parkedModelId != m || promoted.label != spec.Name)
                        throw new Exception($"Metadata mismatch for Model {m:D2}: idx={promoted.parkedCarIndex} model={promoted.parkedModelId} label={promoted.label}");
                    for (int w = 0; w < 4; w++)
                        if (!promoted.wheelMeshes[w]) throw new Exception($"Missing wheelMesh[{w}] on promoted Model {m:D2}");

                    rallyStart?.Invoke(promoted, null);
                    var rb = promoted.GetComponent<Rigidbody>();
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    promoted.occupied = true;
                    promoted.playerControl = false;
                    promoted.throttle = 0f;
                    promoted.brake = 0f;
                    promoted.steer = 0f;
                    promoted.clutch = 1f;
                    promoted.currentGear = 1;

                    Physics.SyncTransforms();
                    float dt = Time.fixedDeltaTime;
                    float y0 = promoted.transform.position.y;
                    for (int i = 0; i < (int)(1.5f / dt); i++) { fixedUpdate?.Invoke(promoted, null); Physics.Simulate(dt); }

                    float tilt = Vector3.Angle(promoted.transform.up, Vector3.up);
                    float dy = Mathf.Abs(promoted.transform.position.y - y0);
                    if (tilt > 5f) throw new Exception($"Model {m:D2} tilted {tilt:F1} deg at rest");
                    if (dy > 0.8f) throw new Exception($"Model {m:D2} bounced/launched dy={dy:F2} m at rest");

                    Vector3 pStart = promoted.transform.position;
                    float qStart = promoted.wheelMeshes[0].localEulerAngles.x;
                    promoted.throttle = 1f;
                    for (int i = 0; i < (int)(3.0f / dt); i++) { fixedUpdate?.Invoke(promoted, null); Physics.Simulate(dt); }

                    float moved = Vector3.Distance(pStart, promoted.transform.position);
                    float qEnd = promoted.wheelMeshes[0].localEulerAngles.x;
                    if (moved < 12f) throw new Exception($"Model {m:D2} only moved {moved:F1} m in 3 s full throttle (expected >12 m)");
                    if (Mathf.Abs(Mathf.DeltaAngle(qStart, qEnd)) < 1f) throw new Exception($"Model {m:D2} wheel did not rotate ({qStart:F1}->{qEnd:F1})");
                    Debug.Log($"[ParkedCarDriveCheck] PASS Drive[{m:D2} {spec.Name}]: settled tilt={tilt:F2} deg dy={dy:F2} m, drove {moved:F1} m in 3s, wheelRot {qStart:F1}->{qEnd:F1}");

                    mgr.DemoteOrDestroyFromNetwork(testIdx, true, roadPos, roadYaw);
                    var after = carsArr.GetValue(testIdx);
                    if ((bool)dispField.GetValue(after)) throw new Exception($"Demotion failed for Model {m:D2}: Displaced still true");
                    var dirtyField = typeof(ParkedCarManager).GetField("dirtyPositions", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (dirtyField == null || !(bool)dirtyField.GetValue(mgr)) throw new Exception($"Restart-reset flag dirtyPositions not set on demote for Model {m:D2}");
                    Debug.Log($"[ParkedCarDriveCheck] PASS Demote[{m:D2} {spec.Name}]: returned cleanly to instanced parked pool (dirtyPositions=true).");
                }
            }
            finally
            {
                Physics.simulationMode = oldMode;
                UnityEngine.Object.DestroyImmediate(mgrGo);
            }
        }

        public static void Batch()
        {
            try
            {
                EditorTests.PlayerCommandChecks.Run();
                Debug.Log("[ParkedCarDriveCheck] PASS PlayerCommandChecks");
                WorldStateCheck.Run();
                Debug.Log("[ParkedCarDriveCheck] PASS WorldStateCheck");
                Run();
            }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); return; }
            EditorApplication.Exit(0);
        }
    }
}
