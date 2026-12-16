#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CedarRally.EditorTools
{
    /// <summary>
    /// Headless RBR/NGP physics benchmark & regression verifier.
    /// Run via menu "Tools/Cedar Rally/Verify RBR Physics" or batchmode:
    ///   Unity -batchmode -nographics -quit -projectPath ... -executeMethod CedarRally.EditorTools.RbrPhysicsVerifier.RunBatch
    /// </summary>
    public static class RbrPhysicsVerifier
    {
        const string CarAssetPath = "Assets/CarPhysics/Resources/Subaru Impreza GC8 555 GrpA.asset";

        [MenuItem("Tools/Cedar Rally/Verify RBR Physics")]
        public static void RunInteractive()
        {
            bool ok = RunSuite();
            Debug.Log(ok ? "[RbrPhysicsVerifier] ALL CHECKS PASSED" : "[RbrPhysicsVerifier] SOME CHECKS FAILED");
        }

        public static void RunBatch()
        {
            bool ok = false;
            try { ok = RunSuite(); }
            catch (Exception e) { Debug.LogException(e); ok = false; }
            EditorApplication.Exit(ok ? 0 : 1);
        }

        public static void PrepareControls()
        {
            const string path = "Assets/CarPhysics/Resources/RbrControls.asset";
            if (!AssetDatabase.LoadAssetAtPath<RbrControlsConfig>(path))
            {
                AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<RbrControlsConfig>(), path);
                AssetDatabase.SaveAssets();
            }
            RunBatch();
        }

        static bool VerifyControls(CarPhysicsData data)
        {
            var unit = new RbrControlUnit();
            unit.Initialize(data, null);
            bool ok = unit.EvaluateAutoShift(6999, 1, 1, 6, false, false, .02f) == 0
                && unit.EvaluateAutoShift(7000, 1, 1, 6, false, false, .02f) == 2;
            var down = new RbrControlUnit();
            down.Initialize(data, null);
            ok &= down.EvaluateAutoShift(4339, 0, 2, 6, false, false, .02f) == 1;
            // Full-throttle kickdown from 5th -> 2nd when speed-matched gear is 2
            var kick = new RbrControlUnit();
            kick.Initialize(data, null);
            ok &= kick.EvaluateAutoShift(2500, 1f, 5, 6, false, false, .02f, speedMatchedGear: 2) == 2;
            // Handbrake drops from 5th -> 2nd even when engineRpm is high from front wheelspin
            var hb = new RbrControlUnit();
            hb.Initialize(data, null);
            ok &= hb.EvaluateAutoShift(6500, 0.8f, 5, 6, false, false, .02f, handbrake: 1f, speedMatchedGear: 2) == 2;
            // Hold gear during active drift / wheelspin (no premature upshift mid-slide)
            var hold = new RbrControlUnit();
            hold.Initialize(data, null);
            ok &= hold.EvaluateAutoShift(7200, 1f, 2, 6, false, false, .02f, bodySlipDeg: 22f) == 0
                && hold.EvaluateAutoShift(7200, 1f, 2, 6, false, false, .02f, maxLongSlip: 0.45f) == 0;
            var drive = new RbrDrivetrain();
            drive.Initialize(data, 1f);
            drive.SelectGear(4);
            var wheels = new float[4];
            var torque = new float[4];
            for (int i = 0; i < 100; i++)
                drive.Step(.005f, true, false, 1, 0, 0, 0, wheels, torque, 0);
            ok &= drive.CurrentGear == 4 && drive.ClutchEngagement == 0 && Array.TrueForAll(torque, t => t == 0);
            ok &= RbrInputProcessor.ApplyAbs(500, -1, 0, 2) < 500
                && RbrInputProcessor.ApplyTractionControl(1, 1, 2) < 1
                && RbrInputProcessor.ApplyStabilityControl(-25, 1, 0, 80, 2).fl > 0;
            Debug.Log("[Control checks] " + (ok ? "PASS" : "FAIL"));
            return ok;
        }

        static bool RunSuite()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var data = AssetDatabase.LoadAssetAtPath<CarPhysicsData>(CarAssetPath);
            if (data == null)
            {
                Debug.LogError("[RbrPhysicsVerifier] Missing car physics asset at " + CarAssetPath);
                return false;
            }
            var oldMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;

            bool allOk = VerifyControls(data);
            try
            {
                // Flat tarmac test plane
                var road = GameObject.CreatePrimitive(PrimitiveType.Cube);
                road.name = "Road_TestTrack";
                road.transform.position = new Vector3(0f, -0.5f, 0f);
                road.transform.localScale = new Vector3(2000f, 1f, 2000f);

                var carGo = RallyCarSpawner.Build(data, null, null, null);
                var car = carGo.GetComponent<RallyCar>();
                var rb = carGo.GetComponent<Rigidbody>();
                car.playerControl = false;
                car.occupied = true;
                car.controls = null; // Built-in controls default to automatic shifts.

                var startMi = typeof(RallyCar).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
                var fixedMi = typeof(RallyCar).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
                startMi.Invoke(car, null);

                float dt = Time.fixedDeltaTime;

                void Step(int frames)
                {
                    for (int i = 0; i < frames; i++)
                    {
                        fixedMi.Invoke(car, null);
                        Physics.Simulate(dt);
                    }
                }

                void Place(Vector3 pos, float yaw = 0f)
                {
                    carGo.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    car.throttle = 0f; car.brake = 0f; car.steer = 0f; car.handbrake = 0f; car.reverse = false;
                    car.ResetState();
                    Physics.SyncTransforms();
                }

                // 1. Static Equilibrium
                Place(new Vector3(0f, 0.36f, 0f));
                Step((int)(2.0f / dt));
                float settledY = carGo.transform.position.y;
                float tiltDeg = Vector3.Angle(carGo.transform.up, Vector3.up);
                float driftSpeed = rb.linearVelocity.magnitude;
                bool eqOk = settledY > 0.25f && settledY < 0.45f && tiltDeg < 1.5f && driftSpeed < 0.15f && car.GroundedWheelCount == 4;
                Debug.Log($"[Check 1 - Equilibrium] y={settledY:F3}m, tilt={tiltDeg:F2}deg, v={driftSpeed:F3}m/s, grounded={car.GroundedWheelCount} -> {(eqOk ? "PASS" : "FAIL")}");
                allOk &= eqOk;

                // 2. Gravity Freefall & Planted Landing (2.0m drop -> expected ~0.64s to touch)
                Place(new Vector3(0f, 2.34f, 0f));
                float touchTime = -1f;
                float maxReboundY = 0f;
                bool touched = false;
                for (int i = 0; i < (int)(2.5f / dt); i++)
                {
                    fixedMi.Invoke(car, null);
                    Physics.Simulate(dt);
                    float t = (i + 1) * dt;
                    if (!touched && car.GroundedWheelCount > 0)
                    {
                        touched = true;
                        touchTime = t;
                    }
                    else if (touched && t > touchTime + 0.15f)
                    {
                        maxReboundY = Mathf.Max(maxReboundY, carGo.transform.position.y);
                    }
                }
                float landedTilt = Vector3.Angle(carGo.transform.up, Vector3.up);
                bool gravOk = touchTime > 0.52f && touchTime < 0.72f && maxReboundY < 0.75f && landedTilt < 5f;
                Debug.Log($"[Check 2 - Gravity/Landing] touchTime={touchTime:F3}s (theory ~0.60-0.64s), maxReboundY={maxReboundY:F3}m, landedTilt={landedTilt:F2}deg -> {(gravOk ? "PASS" : "FAIL")}");
                allOk &= gravOk;

                // 3. 0-100 km/h Acceleration & Smooth Flywheel RPM (no instant 4500 snap on frame 1)
                Place(new Vector3(0f, settledY, 0f));
                Step((int)(0.5f / dt));
                car.throttle = 1f;
                float rpmAfter1Frame = 0f;
                float timeTo100 = -1f;
                float maxSpeed = 0f;
                int maxGear = 1;
                float maxStraightSqueal = 0f;
                for (int i = 0; i < (int)(8.0f / dt); i++)
                {
                    fixedMi.Invoke(car, null);
                    Physics.Simulate(dt);
                    if (i == 0) rpmAfter1Frame = car.engineRpm;
                    maxSpeed = Mathf.Max(maxSpeed, car.speedKmh);
                    maxGear = Mathf.Max(maxGear, car.currentGear);
                    maxStraightSqueal = Mathf.Max(maxStraightSqueal, car.TireSquealIntensity);
                    if (timeTo100 < 0f && car.speedKmh >= 100f) timeTo100 = (i + 1) * dt;
                }
                bool accelOk = rpmAfter1Frame < 2600f && timeTo100 > 3.2f && timeTo100 < 6.2f && maxGear >= 3 && maxStraightSqueal < 0.05f;
                Debug.Log($"[Check 3 - 0-100 Accel] rpmFrame1={rpmAfter1Frame:F0}, 0-100km/h={timeTo100:F2}s, maxSpeed={maxSpeed:F1}km/h, maxGear={maxGear}, straightSqueal={maxStraightSqueal:F3} -> {(accelOk ? "PASS" : "FAIL")}");
                allOk &= accelOk;

                // 4. 100-0 km/h Braking Distance (from ~100 km/h)
                float brakeStartZ = carGo.transform.position.z;
                float startV = rb.linearVelocity.magnitude;
                car.throttle = 0f;
                car.brake = 1f;
                float stopTime = -1f;
                for (int i = 0; i < (int)(6.0f / dt); i++)
                {
                    fixedMi.Invoke(car, null);
                    Physics.Simulate(dt);
                    if (stopTime < 0f && rb.linearVelocity.magnitude < 0.35f) stopTime = (i + 1) * dt;
                }
                float brakeDist = carGo.transform.position.z - brakeStartZ;
                float decelG = (startV * startV) / (2f * Mathf.Max(brakeDist, 0.1f) * 9.81f);
                bool brakeOk = stopTime > 0f && decelG > 0.75f && decelG < 1.35f && rb.linearVelocity.magnitude < 0.25f;
                Debug.Log($"[Check 4 - Braking] from {startV * 3.6f:F1}km/h in {brakeDist:F1}m ({stopTime:F2}s, avg {decelG:F2}G) -> {(brakeOk ? "PASS" : "FAIL")}");
                allOk &= brakeOk;

                // 5. Lateral Grip & Handbrake Rotation (verify realistic ~1.0-1.2G, not 2.64G)
                Place(new Vector3(0f, settledY, 0f));
                Step((int)(0.4f / dt));
                rb.linearVelocity = Vector3.forward * 22f; // ~79 km/h
                car.throttle = 0.55f;
                car.steer = 0.65f;
                float peakLatG = 0f;
                for (int i = 0; i < (int)(2.0f / dt); i++)
                {
                    Vector3 vBefore = rb.linearVelocity;
                    fixedMi.Invoke(car, null);
                    Physics.Simulate(dt);
                    Vector3 a = (rb.linearVelocity - vBefore) / dt;
                    float latG = Mathf.Abs(Vector3.Dot(a, carGo.transform.right)) / 9.81f;
                    if (i > 10) peakLatG = Mathf.Max(peakLatG, latG);
                }
                float yawBeforeHb = carGo.transform.eulerAngles.y;
                car.throttle = 0f;
                car.handbrake = 1f;
                car.steer = 1f;
                float peakDriftSqueal = 0f;
                for (int i = 0; i < (int)(0.6f / dt); i++)
                {
                    fixedMi.Invoke(car, null);
                    Physics.Simulate(dt);
                    peakDriftSqueal = Mathf.Max(peakDriftSqueal, car.TireSquealIntensity);
                }
                float yawDeltaHb = Mathf.Abs(Mathf.DeltaAngle(yawBeforeHb, carGo.transform.eulerAngles.y));
                bool cornerOk = peakLatG > 0.70f && peakLatG < 1.45f && yawDeltaHb > 12f && peakDriftSqueal > 0.25f && Vector3.Angle(carGo.transform.up, Vector3.up) < 25f;
                Debug.Log($"[Check 5 - Cornering/Handbrake] peakLatG={peakLatG:F2}G, handbrakeYaw={yawDeltaHb:F1}deg, driftSqueal={peakDriftSqueal:F2} -> {(cornerOk ? "PASS" : "FAIL")}");
                allOk &= cornerOk;
            }
            finally
            {
                Physics.simulationMode = oldMode;
            }
            return allOk;
        }
    }
}
#endif
