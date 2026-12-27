using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Builds and caches per-model CarPhysicsData ScriptableObjects for promoted parked cars
    /// by cloning the loaded rally template and overriding mass, inertia, drivetrain, gearing,
    /// torque curve, springs/dampers, and brake pressure from ParkedCarManager.CarSpec.
    /// </summary>
    public static class ParkedCarPhysics
    {
        static CarPhysicsData[] cache;

        public static CarPhysicsData Get(int modelId, CarPhysicsData template)
        {
            int count = ParkedCarManager.ModelCount;
            if (cache == null || cache.Length != count) cache = new CarPhysicsData[count];
            int idx = Mathf.Clamp(modelId, 0, count - 1);
            if (cache[idx]) return cache[idx];

            if (!template) template = Resources.Load<CarPhysicsData>("Subaru Impreza GC8 555 GrpA");
            if (!template)
            {
                Debug.LogWarning("[ParkedCarPhysics] No CarPhysicsData template found; using bare defaults.");
                return null;
            }

            var data = ScriptableObject.CreateInstance<CarPhysicsData>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(template), data);
            data.hideFlags = HideFlags.HideAndDontSave;

            ref readonly var spec = ref ParkedCarManager.GetSpec(idx);
            data.name = $"ParkedPhysics_{idx:D2}_{spec.Name}";
            data.carName = spec.Name;
            data.carId = $"parked_{idx:D2}";

            float mass = Mathf.Max(spec.Mass, 800f);
            float w = spec.Width, h = spec.Height, l = spec.Length;

            // Body: mass, drag, solid-box inertia diagonal in RBR axis order (X=pitch, Y=roll, Z=yaw)
            data.body ??= new CarPhysicsData.BodyData();
            data.body.massKg = mass;
            data.body.inverseMass = 1f / mass;
            data.body.frontalAreaM2 = w * h * 0.80f;
            data.body.dragCoefficient = spec.DragCoeff > 0.1f ? spec.DragCoeff : 0.34f;
            float iPitch = mass * (h * h + l * l) / 12f;
            float iRoll = mass * (w * w + h * h) / 12f;
            float iYaw = mass * (w * w + l * l) / 12f;
            data.body.inertiaDiagonal = new Vector3(1f / iPitch, 1f / iRoll, 1f / iYaw);

            // Engine & torque curve
            data.engine ??= new CarPhysicsData.EngineData();
            float rpmLimit = Mathf.Max(spec.RpmLimit, 3200f);
            float idleRpm = spec.Voice == CarAudio.EngineVoice.ElectricEV ? 200f : 750f;
            data.engine.turbo = 0;
            data.engine.idleRpm = idleRpm;
            data.engine.rpmLimit = rpmLimit;
            data.engine.maxTorqueNm = Mathf.Max(spec.MaxTorqueNm, 150f);
            data.engine.engineBrakeCoefficient = spec.Voice == CarAudio.EngineVoice.ElectricEV ? 12f : 16f;
            data.engine.torqueCut = 0.35f;
            data.engine.torqueCurveNgp = BuildTorqueCurve(spec.Voice, rpmLimit);

            // Drivetrain layout & gearing (note: RbrDrivetrain treats gear index 11 as finalDrive = 1f / ratio)
            data.drivetrain ??= new CarPhysicsData.DrivetrainData();
            data.drivetrain.decoded ??= new CarPhysicsData.DecodedDrivetrain();
            data.drivetrain.decoded.driveTrain = spec.Layout switch
            {
                ParkedCarManager.DriveLayout.Fwd => "FWD",
                ParkedCarManager.DriveLayout.Rwd => "RWD",
                _ => "AWD_50_50"
            };
            data.drivetrain.decoded.centerDiff = spec.Layout == ParkedCarManager.DriveLayout.Awd ? "viscous_coupling" : "none";
            data.drivetrain.decoded.frontDiff = "open";
            data.drivetrain.decoded.rearDiff = "open";
            data.drivetrain.drivetrainLossNgp = spec.Voice == CarAudio.EngineVoice.ElectricEV ? 6 : 12;

            float finalDrive = spec.Voice == CarAudio.EngineVoice.ElectricEV ? 8.8f : 3.85f;
            if (spec.Voice == CarAudio.EngineVoice.ElectricEV)
            {
                data.drivetrain.numberOfGears = 2;
                data.drivetrain.gearRatios = new[]
                {
                    new CarPhysicsData.GearRatio { index = 1, ratio = 1.00f, reverse = true },
                    new CarPhysicsData.GearRatio { index = 3, ratio = 1.00f, reverse = false },
                    new CarPhysicsData.GearRatio { index = 4, ratio = 0.72f, reverse = false },
                    new CarPhysicsData.GearRatio { index = 11, ratio = 1f / finalDrive, reverse = false },
                };
            }
            else
            {
                data.drivetrain.numberOfGears = 6;
                data.drivetrain.gearRatios = new[]
                {
                    new CarPhysicsData.GearRatio { index = 1, ratio = 3.10f, reverse = true },
                    new CarPhysicsData.GearRatio { index = 3, ratio = 3.40f, reverse = false },
                    new CarPhysicsData.GearRatio { index = 4, ratio = 2.05f, reverse = false },
                    new CarPhysicsData.GearRatio { index = 5, ratio = 1.38f, reverse = false },
                    new CarPhysicsData.GearRatio { index = 6, ratio = 1.03f, reverse = false },
                    new CarPhysicsData.GearRatio { index = 7, ratio = 0.82f, reverse = false },
                    new CarPhysicsData.GearRatio { index = 8, ratio = 0.68f, reverse = false },
                    new CarPhysicsData.GearRatio { index = 11, ratio = 1f / finalDrive, reverse = false },
                };
            }

            // ControlUnit shift schedule scaled to rpmLimit
            data.drivetrain.controlUnit ??= new CarPhysicsData.ControlUnitData();
            data.drivetrain.controlUnit.rpmLimit = rpmLimit;
            data.drivetrain.controlUnit.gearUpshiftRpm = new float[7];
            data.drivetrain.controlUnit.gearDownshiftRpm = new float[7];
            for (int i = 0; i < 7; i++)
            {
                data.drivetrain.controlUnit.gearUpshiftRpm[i] = rpmLimit * 0.85f;
                data.drivetrain.controlUnit.gearDownshiftRpm[i] = rpmLimit * 0.38f;
            }

            // Differentials & brakes scaled to mass
            data.differentials ??= new CarPhysicsData.DifferentialData();
            data.differentials.front ??= new CarPhysicsData.DiffSpec();
            data.differentials.rear ??= new CarPhysicsData.DiffSpec();
            data.differentials.center ??= new CarPhysicsData.DiffSpec();
            data.differentials.front.lockPctMax = spec.Layout == ParkedCarManager.DriveLayout.Awd ? 25f : 15f;
            data.differentials.rear.lockPctMax = spec.Layout == ParkedCarManager.DriveLayout.Rwd ? 30f : 15f;
            data.differentials.center.lockPctMax = spec.Layout == ParkedCarManager.DriveLayout.Awd ? 55f : 0f;

            data.defaultSetup ??= new CarPhysicsData.SetupDefaults();
            float massScale = mass / 1431f;
            data.defaultSetup.frontDiffTorque = 18f;
            data.defaultSetup.rearDiffTorque = spec.Layout == ParkedCarManager.DriveLayout.Rwd ? 35f : 15f;
            data.defaultSetup.brakePressureFront *= massScale;
            data.defaultSetup.brakePressureRear *= massScale;
            data.defaultSetup.frontArb = 6500f * massScale;
            data.defaultSetup.rearArb = 5800f * massScale;

            // Wheels & mass-scaled springs/dampers so heavy trucks don't collapse and light cars stay planted
            data.wheels ??= new CarPhysicsData.WheelSetup();
            data.wheels.effectiveRadius = spec.WheelRadius > 0.15f ? spec.WheelRadius : 0.33f;

            float frontBias = spec.Layout == ParkedCarManager.DriveLayout.Fwd ? 0.57f : 0.53f;
            float fCornerMass = mass * frontBias * 0.5f;
            float rCornerMass = mass * (1f - frontBias) * 0.5f;
            float freq = spec.RideFreqHz > 0.8f ? spec.RideFreqHz : 1.55f;
            float omega = 2f * Mathf.PI * freq;

            data.springDamperDefaults ??= new CarPhysicsData.SpringDamperDefaults();
            data.springDamperDefaults.lf = BuildCornerSpring(fCornerMass, omega);
            data.springDamperDefaults.rf = BuildCornerSpring(fCornerMass, omega);
            data.springDamperDefaults.lb = BuildCornerSpring(rCornerMass, omega * 1.04f);
            data.springDamperDefaults.rb = BuildCornerSpring(rCornerMass, omega * 1.04f);

            // Civilian cars have no rally wing downforce
            data.aero ??= new CarPhysicsData.AeroData();
            data.aero.frontDownforceN = 0f;
            data.aero.rearDownforceN = 0f;

            cache[idx] = data;
            return data;
        }

        static CarPhysicsData.CornerSpring BuildCornerSpring(float cornerMass, float omega)
        {
            float k = cornerMass * omega * omega;
            float cCrit = 2f * Mathf.Sqrt(k * cornerMass);
            float c = cCrit * 0.40f;
            return new CarPhysicsData.CornerSpring
            {
                springLength = 0.24f,
                springStiffness = k,
                helperSpringMinLength = 0.030f,
                helperSpringLength = 0.060f,
                helperSpringStiffness = k * 0.75f,
                dampingBump = c * 0.85f,
                dampingRebound = c * 1.15f,
                bumpHighSpeedBreak = 0.12f,
                dampingBumpHighSpeed = c * 0.55f,
            };
        }

        static CarPhysicsData.TorquePoint[] BuildTorqueCurve(CarAudio.EngineVoice voice, float rpmLimit)
        {
            const int n = 16;
            var pts = new CarPhysicsData.TorquePoint[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                float rpm = t * rpmLimit;
                float ratio;
                if (voice == CarAudio.EngineVoice.ElectricEV)
                {
                    ratio = t < 0.55f ? 1.00f : Mathf.Lerp(1.00f, 0.48f, (t - 0.55f) / 0.45f);
                }
                else if (voice == CarAudio.EngineVoice.TruckDiesel)
                {
                    ratio = t < 0.15f ? Mathf.Lerp(0.50f, 0.90f, t / 0.15f)
                          : t < 0.45f ? Mathf.Lerp(0.90f, 1.00f, (t - 0.15f) / 0.30f)
                          : Mathf.Lerp(1.00f, 0.62f, (t - 0.45f) / 0.55f);
                }
                else if (voice == CarAudio.EngineVoice.TruckV8)
                {
                    ratio = t < 0.20f ? Mathf.Lerp(0.65f, 0.94f, t / 0.20f)
                          : t < 0.58f ? Mathf.Lerp(0.94f, 1.00f, (t - 0.20f) / 0.38f)
                          : Mathf.Lerp(1.00f, 0.74f, (t - 0.58f) / 0.42f);
                }
                else if (voice == CarAudio.EngineVoice.MuscleV8)
                {
                    ratio = t < 0.25f ? Mathf.Lerp(0.62f, 0.90f, t / 0.25f)
                          : t < 0.68f ? Mathf.Lerp(0.90f, 1.00f, (t - 0.25f) / 0.43f)
                          : Mathf.Lerp(1.00f, 0.86f, (t - 0.68f) / 0.32f);
                }
                else
                {
                    // Smooth naturally aspirated street I4/V6 curve
                    ratio = t < 0.30f ? Mathf.Lerp(0.52f, 0.85f, t / 0.30f)
                          : t < 0.68f ? Mathf.Lerp(0.85f, 1.00f, (t - 0.30f) / 0.38f)
                          : Mathf.Lerp(1.00f, 0.82f, (t - 0.68f) / 0.32f);
                }
                pts[i] = new CarPhysicsData.TorquePoint { rpm = rpm, nmRatio = ratio };
            }
            return pts;
        }
    }
}
