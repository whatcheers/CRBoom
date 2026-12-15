using UnityEngine;

namespace CedarRally
{
    public enum RbrSurfaceType
    {
        Tarmac,
        Gravel,
        Grass
    }

    public struct RbrTireForces
    {
        public float longitudinalN;
        public float lateralN;
        public float slipRatio;
        public float slipAngleRad;
        public float combinedSlip; // normalized: 1.0 = peak grip
        public float effectiveMu;
    }

    /// <summary>
    /// Combined-slip Pacejka Magic Formula tire model calibrated for Richard Burns Rally (NGP) tires.
    /// Models friction-ellipse coupling between longitudinal and lateral slip, vertical load sensitivity,
    /// low-speed relaxation/damping to eliminate standstill jitter, and surface grip variation.
    /// </summary>
    public static class RbrTireModel
    {
        const float NominalLoadN = 3500f;
        const float LoadSensitivityExp = -0.10f;
        const float LowSpeedThreshold = 1.5f;

        struct SurfaceParams
        {
            public float baseMu;
            public float peakSlipRatio;
            public float peakSlipAngle; // tan(alpha) at peak
            public float pacejkaB;
            public float pacejkaC;
            public float pacejkaE;
            public float rollingResistance;
        }

        // Dry city tarmac (RBR Group A tarmac tire: ~1.10-1.15G peak, crisp turn-in, progressive breakaway)
        static readonly SurfaceParams TarmacParams = new SurfaceParams
        {
            baseMu = 1.12f,
            peakSlipRatio = 0.11f,
            peakSlipAngle = 0.145f, // ~8.2 deg
            pacejkaB = 1.60f,
            pacejkaC = 1.55f,
            pacejkaE = 0.25f,
            rollingResistance = 0.014f
        };

        // Loose gravel / dirt shoulder
        static readonly SurfaceParams GravelParams = new SurfaceParams
        {
            baseMu = 0.78f,
            peakSlipRatio = 0.18f,
            peakSlipAngle = 0.24f, // ~13.5 deg
            pacejkaB = 1.45f,
            pacejkaC = 1.40f,
            pacejkaE = 0.15f,
            rollingResistance = 0.030f
        };

        // Park grass / soft terrain
        static readonly SurfaceParams GrassParams = new SurfaceParams
        {
            baseMu = 0.68f,
            peakSlipRatio = 0.20f,
            peakSlipAngle = 0.27f, // ~15 deg
            pacejkaB = 1.40f,
            pacejkaC = 1.35f,
            pacejkaE = 0.10f,
            rollingResistance = 0.040f
        };

        public static RbrSurfaceType DetectSurface(Collider col)
        {
            if (col == null) return RbrSurfaceType.Tarmac;
            string n = col.name;
            if (string.IsNullOrEmpty(n)) return RbrSurfaceType.Tarmac;
            // Fast case-insensitive checks without allocations where possible
            if (n.IndexOf("Road", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Street", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Asphalt", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Bridge", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Slab", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Sidewalk", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Parking", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return RbrSurfaceType.Tarmac;

            if (n.IndexOf("Grass", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Park", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Lawn", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return RbrSurfaceType.Grass;

            if (n.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Ground", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Dirt", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Gravel", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return RbrSurfaceType.Gravel;

            return RbrSurfaceType.Tarmac;
        }

        public static float GetSurfaceBaseMu(RbrSurfaceType surface) => surface switch
        {
            RbrSurfaceType.Gravel => GravelParams.baseMu,
            RbrSurfaceType.Grass => GrassParams.baseMu,
            _ => TarmacParams.baseMu
        };

        /// <summary>
        /// Compute combined longitudinal and lateral tire forces in the wheel's local horizontal plane.
        /// vLong: wheel hub velocity along wheel forward (m/s)
        /// vLat: wheel hub velocity along wheel right (m/s)
        /// wheelOmega: wheel spin angular velocity (rad/s), positive = rolling forward
        /// </summary>
        public static RbrTireForces ComputeForces(
            float loadN,
            float vLong,
            float vLat,
            float wheelOmega,
            float wheelRadius,
            RbrSurfaceType surface,
            float gripScale = 1f)
        {
            RbrTireForces result = default;
            if (loadN <= 1f || wheelRadius <= 0.01f) return result;

            SurfaceParams p = surface switch
            {
                RbrSurfaceType.Gravel => GravelParams,
                RbrSurfaceType.Grass => GrassParams,
                _ => TarmacParams
            };

            // Load sensitivity: heavier vertical load slightly lowers peak friction coefficient
            // (this is what makes weight transfer & anti-roll bars meaningfully shift handling balance)
            float loadRatio = Mathf.Max(loadN / NominalLoadN, 0.15f);
            float mu = p.baseMu * gripScale * Mathf.Clamp(Mathf.Pow(loadRatio, LoadSensitivityExp), 0.78f, 1.24f);
            result.effectiveMu = mu;

            float wheelLinVel = wheelOmega * wheelRadius;
            float vLongAbs = Mathf.Abs(vLong);
            float vWheelAbs = Mathf.Abs(wheelLinVel);

            // Regularized slip ratio & slip angle (prevents divide-by-zero & sign-flip chatter at standstill)
            float vRefLong = Mathf.Max(vLongAbs, vWheelAbs, LowSpeedThreshold);
            float slipRatio = Mathf.Clamp((wheelLinVel - vLong) / vRefLong, -4f, 4f);

            float vRefLat = Mathf.Max(vLongAbs, LowSpeedThreshold);
            float tanAlpha = Mathf.Clamp(-vLat / vRefLat, -4f, 4f);

            result.slipRatio = slipRatio;
            result.slipAngleRad = Mathf.Atan(tanAlpha);

            // Combined normalized slip (friction ellipse)
            float sx = slipRatio / p.peakSlipRatio;
            float sy = tanAlpha / p.peakSlipAngle;
            float combined = Mathf.Sqrt(sx * sx + sy * sy);
            result.combinedSlip = combined;

            float maxGripN = mu * loadN;

            if (combined > 1e-5f)
            {
                float bx = p.pacejkaB * combined;
                float curve = Mathf.Sin(p.pacejkaC * Mathf.Atan(bx - p.pacejkaE * (bx - Mathf.Atan(bx))));
                float totalForce = maxGripN * Mathf.Clamp01(Mathf.Abs(curve));

                // Direction from normalized slip components
                float invC = 1f / combined;
                result.longitudinalN = totalForce * (sx * invC);
                result.lateralN = totalForce * (sy * invC);
            }

            // Smooth low-speed lateral damping so parked/creeping car doesn't slowly slide sideways on slight slopes
            if (vLongAbs < LowSpeedThreshold)
            {
                float lowBlend = 1f - (vLongAbs / LowSpeedThreshold);
                float extraLatDamp = Mathf.Clamp(-vLat * loadN * 0.45f * lowBlend, -maxGripN * 0.85f, maxGripN * 0.85f);
                result.lateralN = Mathf.Clamp(result.lateralN + extraLatDamp, -maxGripN, maxGripN);
            }

            // Rolling resistance opposing wheel forward motion
            if (vLongAbs > 0.01f)
            {
                float rrRamp = Mathf.Clamp01(vLongAbs / 0.5f);
                result.longitudinalN -= Mathf.Sign(vLong) * p.rollingResistance * loadN * rrRamp;
            }

            return result;
        }
    }
}
