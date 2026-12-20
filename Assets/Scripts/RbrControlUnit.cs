using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Richard Burns Rally NGP ControlUnit logic.
    /// Implements per-gear auto-shift RPM thresholds, center-diff handbrake release,
    /// left-foot braking detection, and speed-sensitive differential lock mapping —
    /// all driven by the CarPhysicsData that was reverse-engineered from NGP .lsp files.
    /// </summary>
    public class RbrControlUnit
    {
        /// <summary>Per-gear upshift RPM (index 0 = 1st→2nd, etc.). 0 means no auto upshift for that gear.</summary>
        public float[] GearUpshiftRpm;
        /// <summary>Per-gear downshift RPM (index 0 = 2nd→1st, etc.). 0 means no auto downshift for that gear.</summary>
        public float[] GearDownshiftRpm;
        /// <summary>Whether pulling handbrake disconnects the center diff (Group A / WRC hydraulic handbrake).</summary>
        public bool CenterDiffHandbrakeRelease = true;
        /// <summary>Brake pressure threshold (0-1) above which left-foot braking is detected and throttle is cut.</summary>
        public float LeftFootBrakeThreshold;
        /// <summary>Engine RPM limit (hard cut).</summary>
        public float RpmLimit = 8000f;

        // Speed-sensitive center diff lock map
        float[] diffLockMap;
        float diffLockSpeedMax = 70f; // km/h at which diff lock map ends

        internal float autoShiftCooldown;

        public RbrControlUnit()
        {
            GearUpshiftRpm = new float[7];
            GearDownshiftRpm = new float[7];
            diffLockMap = new float[0];
        }

        /// <summary>
        /// Initialize from CarPhysicsData. Pulls the NGP ControlUnit parameters that were
        /// reverse-engineered from the .lsp files (ControlUnit + ControlOptions sections).
        /// </summary>
        public void Initialize(CarPhysicsData physics, RbrControlsConfig controls)
        {
            if (physics?.drivetrain?.controlUnit?.gearUpshiftRpm is float[] shifts && shifts.Length == 7 && shifts[0] > 0f)
            {
                var cu = physics.drivetrain.controlUnit;
                CenterDiffHandbrakeRelease = cu.centerDiffHandbrakeRelease;
                LeftFootBrakeThreshold = cu.leftFootBrakeThreshold;
                RpmLimit = cu.rpmLimit > 3000f ? cu.rpmLimit : 8000f;

                // Per-gear auto-shift RPMs from NGP data
                if (cu.gearUpshiftRpm != null && cu.gearUpshiftRpm.Length == 7)
                    GearUpshiftRpm = (float[])cu.gearUpshiftRpm.Clone();
                if (cu.gearDownshiftRpm != null && cu.gearDownshiftRpm.Length == 7)
                    GearDownshiftRpm = (float[])cu.gearDownshiftRpm.Clone();

                // Diff lock map
                if (cu.diffLockMap != null && cu.diffLockMap.Length > 0)
                    diffLockMap = (float[])cu.diffLockMap.Clone();
                if (cu.diffLockSpeedMax > 0f)
                    diffLockSpeedMax = cu.diffLockSpeedMax;
            }
            else
            {
                // Sensible defaults when NGP ControlUnit data is absent
                RpmLimit = physics?.engine?.rpmLimit > 3000f ? physics.engine.rpmLimit : 8000f;
                CenterDiffHandbrakeRelease = true;
                LeftFootBrakeThreshold = 0f;

                // Default auto-shift RPMs based on RBR conventions
                GearUpshiftRpm = new[] { 7000f, 6800f, 6700f, 6700f, 6700f, 6700f, 0f };
                GearDownshiftRpm = new[] { 0f, 4340f, 4960f, 5140f, 5370f, 5550f, 0f };
            }

            // Override from player controls config
            if (controls != null && controls.overrideCarSetup)
            {
                CenterDiffHandbrakeRelease = controls.centerDiffHandbrakeRelease;
                LeftFootBrakeThreshold = controls.leftFootBrakeThreshold;
            }
        }

        /// <summary>
        /// Evaluate whether an automatic shift should occur.
        /// Returns the target gear (0 = no shift requested).
        /// Call once per FixedUpdate before the drivetrain step.
        /// Supports rally TCU behavior: throttle kickdown, speed-matched multi-gear downshifts
        /// under braking/handbrake, and upshift hold during wheelspin or active slides.
        /// </summary>
        public int EvaluateAutoShift(
            float engineRpm,
            float throttle,
            int currentGear,
            int gearCount,
            bool reverse,
            bool isShifting,
            float dt,
            float brake = 0f,
            float handbrake = 0f,
            float maxLongSlip = 0f,
            float bodySlipDeg = 0f,
            int speedMatchedGear = 0)
        {
            bool aggressiveDecel = handbrake > 0.15f || brake > 0.35f;
            if (aggressiveDecel && autoShiftCooldown > 0.10f)
                autoShiftCooldown = 0.10f;

            if (autoShiftCooldown > 0f)
            {
                autoShiftCooldown -= dt;
                return 0;
            }
            if (isShifting || reverse || currentGear <= 0 || currentGear > gearCount)
                return 0;

            int gearIdx = currentGear - 1; // 0-based for arrays

            // Upshift check — hold gear during handbrake, active drift/powerslide, or heavy wheelspin
            bool holdGearForSlide = handbrake > 0.10f
                || Mathf.Abs(bodySlipDeg) > 12f
                || maxLongSlip > 0.28f;

            if (!holdGearForSlide && gearIdx < GearUpshiftRpm.Length - 1 && GearUpshiftRpm[gearIdx] > 100f)
            {
                if (engineRpm >= GearUpshiftRpm[gearIdx] && currentGear < gearCount)
                {
                    autoShiftCooldown = 0.38f;
                    return currentGear + 1;
                }
            }

            // Direct speed-matched downshift under handbrake (even if front wheelspin keeps engineRpm high)
            if (handbrake > 0.15f && speedMatchedGear > 0 && speedMatchedGear < currentGear)
            {
                autoShiftCooldown = 0.14f;
                return speedMatchedGear;
            }

            // Downshift check (works at all throttle levels so flooring it at corner exit kicks down)
            if (gearIdx < GearDownshiftRpm.Length && GearDownshiftRpm[gearIdx] > 100f)
            {
                if (engineRpm <= GearDownshiftRpm[gearIdx] && currentGear > 1)
                {
                    // Jump directly to the speed-matched gear if we scrubbed multiple gears (e.g. 5th -> 2nd)
                    int target = (speedMatchedGear > 0 && speedMatchedGear < currentGear)
                        ? speedMatchedGear
                        : currentGear - 1;
                    autoShiftCooldown = aggressiveDecel || throttle > 0.75f ? 0.14f : 0.35f;
                    return target;
                }
            }

            return 0;
        }

        /// <summary>
        /// Evaluate center differential lock fraction based on vehicle speed.
        /// Uses the NGP diff lock map (lock_pct vs speed in km/h).
        /// Returns 0-1 where 1 = fully locked center diff.
        /// </summary>
        public float GetCenterDiffLockFromMap(float speedKmh)
        {
            if (diffLockMap == null || diffLockMap.Length < 2)
                return 1f; // Preserve mechanical locking without a map.

            float speedFrac = Mathf.Clamp01(speedKmh / diffLockSpeedMax);
            int bucketCount = diffLockMap.Length - 1;
            float bucketFloat = speedFrac * bucketCount;
            int bucketLo = Mathf.Clamp(Mathf.FloorToInt(bucketFloat), 0, bucketCount);
            int bucketHi = Mathf.Clamp(bucketLo + 1, 0, bucketCount);
            float t = bucketFloat - bucketLo;

            return Mathf.Lerp(diffLockMap[bucketLo], diffLockMap[bucketHi], t);
        }

        /// <summary>
        /// Detect left-foot braking: brake applied while throttle is also applied.
        /// Returns true if LFB is detected and throttle should be cut.
        /// </summary>
        public bool DetectLeftFootBraking(float throttle, float brake)
        {
            if (LeftFootBrakeThreshold <= 0f) return false;
            return throttle > 0.1f && brake > LeftFootBrakeThreshold;
        }
    }
}
