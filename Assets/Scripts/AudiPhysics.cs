using UnityEngine;
using static CedarRally.CarPhysicsData;

namespace CedarRally
{
    /// <summary>1985 Sport Quattro S1 E2. One independent runtime setup per car.</summary>
    public static class AudiPhysics
    {
        // FIA B-264 pp. 79, 40 and 99 establish ratios, final drive option
        // and displacement. Mass is provisional. Dynamics below are tuning estimates,
        // including the full-boost envelope (~500 hp at 7000 rpm).
        public static CarPhysicsData Create()
        {
            var car = ScriptableObject.CreateInstance<CarPhysicsData>();
            car.name = car.carName = "Audi Sport Quattro S1 E2";
            car.carId = "audi_s1_e2";
            car.body = new BodyData
            {
                massKg = 1090f, inverseMass = 1f / 1090f, frontWeightFraction = .52f,
                inertiaDiagonal = new Vector3(1f / 1450f, 1f / 435f, 1f / 1580f),
                frontalAreaM2 = 2.02f, dragCoefficient = .54f
            };
            car.engine = new EngineData
            {
                cylinderCount = 5, displacementPerCylinderM3 = .00211f / 5f,
                turbo = 1, boostTorqueFraction = .60f,
                idleRpm = 1050f, rpmLimit = 8000f, maxTorqueNm = PeakTorque,
                engineBrakeCoefficient = 35f, torqueCut = .89f,
                torqueCurveNgp = new[]
                {
                    Point(0, 145), Point(800, 300), Point(1050, 335), Point(1500, 375),
                    Point(2000, 411), Point(2500, 455), Point(3000, 492), Point(3500, 515),
                    Point(4000, 536), Point(4700, 550), Point(5500, 544), Point(6250, 527),
                    Point(7000, 508), Point(7500, 466), Point(8000, 410), Point(9000, 0)
                }
            };
            car.drivetrain = new DrivetrainData
            {
                decoded = new DecodedDrivetrain { driveTrain = "AWD" },
                numberOfGears = 6, drivetrainLossNgp = 14,
                engineInertia = .11f, gearboxInertiaIn = .028f,
                maxHandbrakePressure = 6400000f,
                shift = new ShiftData { engageTime = .105f, disengageTime = .05f, latency = .18f },
                // The NGP reader uses slots 3..8 and *reciprocal* final drive in slot 11.
                gearRatios = new[]
                {
                    new GearRatio { index = 1, reverse = true, ratio = 3.455f },
                    Gear(3, 3.500f), Gear(4, 2.273f), Gear(5, 1.706f),
                    Gear(6, 1.318f), Gear(7, 1.040f), Gear(8, .889f), Gear(11, 7f / 34f)
                },
                controlUnit = new ControlUnitData
                {
                    gearUpshiftRpm = new[] { 7700f, 7600f, 7550f, 7500f, 7450f, 0f, 0f },
                    gearDownshiftRpm = new[] { 0f, 3600f, 4150f, 4380f, 4500f, 4650f, 0f }
                }
            };
            car.differentials = new DifferentialData
            {
                front = new DiffSpec { lockPctMax = 35f }, rear = new DiffSpec { lockPctMax = 65f },
                center = new DiffSpec { lockPctMax = 100f }
            };
            car.defaultSetup = new SetupDefaults
            {
                frontDiffTorque = 65f, rearDiffTorque = 105f, frontArb = 13500f, rearArb = 15800f,
                brakePressureFront = 5650000f, brakePressureRear = 4780000f
            };
            // B-264 pp. 8-9 basic 295 mm discs, 195 mm inner diameter.
            car.brakes = new BrakeData
            {
                cofMid = .445f,
                frontCorner = new BrakeCorner { radiusEff = .1225f, pistonArea = .002677f },
                rearCorner = new BrakeCorner { radiusEff = .1225f, pistonArea = .001583f }
            };
            car.steering = new SteeringData { maxLockRad = 39f * Mathf.Deg2Rad, rackRatio = -.052f };
            car.aero = new AeroData { frontDownforceN = 480f, rearDownforceN = 760f };
            car.springDamperDefaults = new SpringDamperDefaults
            {
                lf = Spring(true), rf = Spring(true), lb = Spring(false), rb = Spring(false)
            };
            car.wheels = new WheelSetup
            {
                effectiveRadius = .32f, lf = Wheel(), rf = Wheel(), lb = Wheel(), rb = Wheel()
            };
            return car;
        }

        const float PeakTorque = 550f;
        static TorquePoint Point(float rpm, float nm) => new() { rpm = rpm, nmRatio = nm / PeakTorque };
        static GearRatio Gear(int index, float ratio) => new() { index = index, ratio = ratio };
        static WheelCorner Wheel() => new()
        {
            inverseMass = 1f / 19f, springDamper = new SpringHardpoint { bumpRubberStiffness = 155000f }
        };
        static CornerSpring Spring(bool front) => new()
        {
            springStiffness = front ? 44500f : 41000f,
            helperSpringStiffness = front ? 31000f : 28800f,
            helperSpringMinLength = .032f,
            dampingBump = front ? 3820f : 3490f,
            dampingRebound = front ? 4890f : 4580f
        };
    }
}
