using System;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Car physics data imported from Richard Burns Rally NGP .lsp files.
    /// All values in SI units unless noted.
    /// </summary>
    [CreateAssetMenu(menuName = "Cedar Rally/Car Physics", fileName = "CarPhysics")]
    public class CarPhysicsData : ScriptableObject
    {
        public string carName;
        public string carId;

        public BodyData body;
        public EngineData engine;
        public DrivetrainData drivetrain;
        public DifferentialData differentials;
        public BrakeData brakes;
        public SteeringData steering;
        public AeroData aero;
        public SetupDefaults defaultSetup;
        public SpringDamperDefaults springDamperDefaults;
        public WheelSetup wheels;
        public float ffbSensitivity;

        [Serializable]
        public class BodyData
        {
            public float massKg;
            public float frontWeightFraction;
            public float inverseMass;
            public Vector3 cog;
            public Vector3 inertiaDiagonal;
            public float frontalAreaM2;
            public float dragCoefficient;
        }

        [Serializable]
        public class EngineData
        {
            public int typeNgp;
            public int turbo;
            public int cylinderCount = 4;
            // Zero keeps imported full-load curves independent of transient turbo state.
            public float boostTorqueFraction;
            public float displacementPerCylinderM3;
            public float rpmLimit;
            public float idleRpm;
            public float maxTorqueNm;
            public float engineBrakeCoefficient;
            public float engineMassKg;
            public float torqueCut;
            public TorquePoint[] torqueCurveNgp;  // 16-point NGP curve
            public TorquePoint[] torqueCurve;      // 20-point reference curve
            public CoolingData cooling;

            /// <summary>Total displacement in liters.</summary>
            public float DisplacementL => displacementPerCylinderM3 * (cylinderCount > 0 ? cylinderCount : 4) * 1000f;
        }

        [Serializable]
        public class TorquePoint
        {
            public float rpm;
            public float nmRatio;
        }

        [Serializable]
        public class CoolingData
        {
            public float heatTransferCoefficient;
            public float coolantDuctArea;
            public float thermostatTempK;
            public float waterPumpFlowRate;
            public float radiatorArea;
            public float oilCapacityL;
            public float baseAirCooling;
            public float velocityAirCooling;
        }

        [Serializable]
        public class DrivetrainData
        {
            public int driveType;
            public int featuresNgp;
            public int drivetrainLossNgp;
            public int numberOfGears;
            public float engineInertia;
            public float gearboxInertiaIn;
            public float gearboxInertiaOut;
            public float maxHandbrakePressure;
            public GearRatio[] gearRatios;
            public ShiftData shift;
            public DecodedDrivetrain decoded;
            public ControlUnitData controlUnit;

            /// <summary>True if AWD.</summary>
            public bool IsAwd => decoded?.driveTrain?.Contains("AWD") ?? false;
            /// <summary>True if RWD.</summary>
            public bool IsRwd => decoded?.driveTrain?.Contains("RWD") ?? false;
            /// <summary>True if FWD.</summary>
            public bool IsFwd => decoded?.driveTrain?.Contains("FWD") ?? false;
        }

        /// <summary>
        /// RBR NGP ControlUnit data — governs auto-shift RPM thresholds, center-diff handbrake
        /// release, left-foot braking detection, and speed-sensitive diff lock mapping.
        /// Parsed from the raw .lsp ControlUnit + ControlOptions sections.
        /// </summary>
        [Serializable]
        public class ControlUnitData
        {
            public bool centerDiffHandbrakeRelease = true;
            public float leftFootBrakeThreshold;
            public float rpmLimit = 8000f;
            public float[] gearUpshiftRpm = new float[7];   // index 0 = 1→2 upshift RPM, etc.
            public float[] gearDownshiftRpm = new float[7]; // index 0 = 2→1 downshift RPM, etc.
            public float[] diffLockMap;                      // lock_pct vs speed buckets
            public float diffLockSpeedMax = 70f;             // km/h at end of diff lock map
            public float diffLockRangeMin;
            public float diffLockRangeMax = 1f;
            public float diffLockRangeStep = 0.05f;
        }

        [Serializable]
        public class DecodedDrivetrain
        {
            public int raw;
            public string driveTrain;
            public string centerDiff;
            public string frontDiff;
            public string rearDiff;
        }

        [Serializable]
        public class GearRatio
        {
            public int index;
            public int pinionTeeth;
            public int gearTeeth;
            public float ratio;
            public bool reverse;
        }

        [Serializable]
        public class ShiftData
        {
            public float engageTime;
            public float disengageTime;
            public float latency;
        }

        [Serializable]
        public class DifferentialData
        {
            public DiffSpec center;
            public DiffSpec front;
            public DiffSpec rear;
        }

        [Serializable]
        public class DiffSpec
        {
            public string type;
            public float torqueMax;
            public float torqueMin;
            public float torqueStep;
            public float lockPctMin;
            public float lockPctMax;
        }

        [Serializable]
        public class BrakeData
        {
            public BrakeCorner frontCorner;
            public BrakeCorner rearCorner;
            public float frontPressureMax;
            public float rearPressureMax;
            public float frontPistonArea;
            public float frontRadiusEff;
            public float rearPistonArea;
            public float rearRadiusEff;
            public float velSlopeFront;
            public float velSlopeRear;
            public float tempThresholdLow;
            public float tempThresholdMid;
            public float tempThresholdHigh;
            public float wearThresholdTemp;
            public float wearFactor;
            public float forceWearFactor;
            public float cofLow;
            public float cofMid;
            public float cofHigh;
            public float cofWorn;
            public float wearLimit;
        }

        [Serializable]
        public class BrakeCorner
        {
            public float massKg;
            public float convFactor;
            public float layerMassPct;
            public float radiusEff;
            public float specHeat;
            public float heatAbsRatio;
            public float plateArea;
            public float ventArea;
            public float intConvec;
            public float pistonArea;
        }

        [Serializable]
        public class SteeringData
        {
            public float maxLockRad;
            public float rackRatio;
        }

        [Serializable]
        public class AeroData
        {
            public float frontDownforceN;
            public float rearDownforceN;
        }

        [Serializable]
        public class SetupDefaults
        {
            public float steeringLock;
            public float frontArb;
            public float rearArb;
            public float frontDiffTorque;
            public float centerDiffTorque;
            public float rearDiffTorque;
            public float brakePressureFront;
            public float brakePressureRear;
            public float handbrakePct;
            public float tirePressurePa;
        }

        [Serializable]
        public class SpringDamperDefaults
        {
            public CornerSpring lf;
            public CornerSpring rf;
            public CornerSpring lb;
            public CornerSpring rb;

            public CornerSpring GetCorner(int i) => i switch
            {
                0 => lf, 1 => rf, 2 => lb, 3 => rb,
                _ => lf
            };
        }

        [Serializable]
        public class CornerSpring
        {
            public float springLength;
            public float springStiffness;
            public float helperSpringMinLength;
            public float helperSpringLength;
            public float helperSpringStiffness;
            public float dampingBump;
            public float dampingRebound;
            public float bumpHighSpeedBreak;
            public float dampingBumpHighSpeed;
        }

        [Serializable]
        public class WheelSetup
        {
            public float effectiveRadius;
            public WheelCorner lf;
            public WheelCorner rf;
            public WheelCorner lb;
            public WheelCorner rb;

            public WheelCorner GetCorner(int i) => i switch
            {
                0 => lf, 1 => rf, 2 => lb, 3 => rb,
                _ => lf
            };
        }

        [Serializable]
        public class WheelCorner
        {
            public float inverseMass;
            public int isSteered;
            public Vector3 driveAxleJointPos;
            public Vector3 steeringAxis;
            public float wishboneLength;
            public Vector3 jointMount;
            public Vector3 jointAxis;
            public Vector3 steeringMount;
            public Vector3 strutRodMount;
            public Vector3 strutHubPoint;
            public Vector3 strutHubAxis;
            public float strutDimX;
            public float strutDimZ;
            public float wishboneSign;
            public float steeringSign;
            public int antiRollBarId;
            public int antiRollBarSlot;
            public float bumpStopRebound;
            public Vector3 posOffset;
            public TireData tire;
            public SpringHardpoint springDamper;
        }

        [Serializable]
        public class TireData
        {
            public float carcassRadius;
            public float treadDepth;
            public float carcassWidth;
            public float treadWidth;
            public float sidewallHeight;
            public float hubOffset;
            public float performance;
        }

        [Serializable]
        public class SpringHardpoint
        {
            public float innerBumpRubberPos;
            public float outerBumpRubberPos;
            public float dampingBumpRubber;
            public float bumpRubberStiffness;
            public float droopStiffness;
        }

        // ---- Computed helpers ----

        /// <summary>Wheel radius in meters (for Unity WheelCollider).</summary>
        public float WheelRadiusM => wheels?.effectiveRadius ?? 0.315f;

        /// <summary>Max steering angle in degrees.</summary>
        public float MaxSteeringDeg => (steering?.maxLockRad ?? 0.9f) * Mathf.Rad2Deg;

        /// <summary>Get torque at a given RPM (normalized 0-1 ratio of max torque).</summary>
        public float GetTorqueRatio(float rpm)
        {
            var curve = engine?.torqueCurveNgp;
            if (curve == null || curve.Length < 2) return 0f;

            for (int i = 0; i < curve.Length - 1; i++)
            {
                if (rpm >= curve[i].rpm && rpm <= curve[i + 1].rpm)
                {
                    float t = Mathf.InverseLerp(curve[i].rpm, curve[i + 1].rpm, rpm);
                    return Mathf.Lerp(curve[i].nmRatio, curve[i + 1].nmRatio, t);
                }
            }
            return 0f;
        }

        /// <summary>Get forward gear ratios (excluding reverse).</summary>
        public float[] GetForwardGears()
        {
            var gears = drivetrain?.gearRatios;
            if (gears == null) return new float[0];
            var forward = new System.Collections.Generic.List<float>();
            foreach (var g in gears)
                if (!g.reverse && g.ratio > 0)
                    forward.Add(g.ratio);
            return forward.ToArray();
        }
    }
}
