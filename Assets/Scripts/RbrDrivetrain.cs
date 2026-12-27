using System.Collections.Generic;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Richard Burns Rally (NGP) powertrain & 3-differential drivetrain simulation.
    /// Simulates flywheel inertia, 16-point NGP torque curve, engine braking, hard ignition-cut rev limiter,
    /// progressive clutch + shift latency/rev-matching, viscous center diff with handbrake decoupling,
    /// and mechanical front/rear LSDs.
    /// </summary>
    public class RbrDrivetrain
    {
        const float RpmToRad = Mathf.PI / 30f;
        const float RadToRpm = 30f / Mathf.PI;
        const float DefaultReverseRatio = 2.0f;

        enum ShiftPhase { None, Disengaging, Engaging }

        CarPhysicsData physics;
        float[] forwardGears;
        float reverseRatio = DefaultReverseRatio;
        float finalDrive = 4.1f;
        float radiusScale = 1f;

        // Core dynamic states
        public float EngineOmega { get; private set; }
        public float EngineRpm => EngineOmega * RadToRpm;
        public float ClutchEngagement { get; private set; }
        public float TurboBoost { get; private set; }
        public bool IsRevLimiting { get; private set; }
        public bool IsShifting => shiftPhase != ShiftPhase.None;
        public float ShiftCutPulse { get; private set; }
        public float EffectiveThrottleLoad { get; private set; }

        public int CurrentGear { get; set; } = 1; // 0 = neutral, 1..N = forward
        public bool Reverse { get; set; }

        ShiftPhase shiftPhase = ShiftPhase.None;
        int targetGear = 1;
        float shiftTimer;
        float autoShiftCooldown;
        float revLimitClock;
        bool revCutActive;
        float blipTimer;

        internal PowertrainSnapshot CaptureState() => new PowertrainSnapshot
        {
            Phase = (byte)shiftPhase,
            EngineOmega = this.EngineOmega,
            ClutchEngagement = this.ClutchEngagement,
            TurboBoost = this.TurboBoost,
            IsRevLimiting = this.IsRevLimiting,
            ShiftCutPulse = this.ShiftCutPulse,
            EffectiveThrottleLoad = this.EffectiveThrottleLoad,
            CurrentGear = this.CurrentGear,
            Reverse = this.Reverse,
            targetGear = this.targetGear,
            shiftTimer = this.shiftTimer,
            autoShiftCooldown = this.autoShiftCooldown,
            revLimitClock = this.revLimitClock,
            revCutActive = this.revCutActive,
            blipTimer = this.blipTimer,
        };

        internal void RestoreState(in PowertrainSnapshot state)
        {
            shiftPhase = (ShiftPhase)state.Phase;
            EngineOmega = state.EngineOmega;
            ClutchEngagement = state.ClutchEngagement;
            TurboBoost = state.TurboBoost;
            IsRevLimiting = state.IsRevLimiting;
            ShiftCutPulse = state.ShiftCutPulse;
            EffectiveThrottleLoad = state.EffectiveThrottleLoad;
            CurrentGear = state.CurrentGear;
            Reverse = state.Reverse;
            targetGear = state.targetGear;
            shiftTimer = state.shiftTimer;
            autoShiftCooldown = state.autoShiftCooldown;
            revLimitClock = state.revLimitClock;
            revCutActive = state.revCutActive;
            blipTimer = state.blipTimer;
        }

        // Cached parameters
        float idleRpm = 1000f;
        float rpmLimit = 8000f;
        float maxTorqueNm = 440f;
        float engineBrakeCoeff = 25f;
        float torqueCut = 0.5f;
        float engineInertia = 0.155f;
        float drivenWheelInertia;
        float drivetrainEfficiency = 0.88f;
        float engageTime = 0.08f;
        float disengageTime = 0.04f;
        float shiftLatency = 0.14f;

        // Differentials
        bool isAwd = true;
        bool isRwd;
        bool isFwd;
        float frontDiffPreload = 90f;
        float rearDiffPreload = 130f;
        float frontLockMax = 0.5f;
        float rearLockMax = 0.75f;
        float centerLockMax = 1.0f;

        public void Initialize(CarPhysicsData data, float wheelRadiusScale)
        {
            physics = data;
            drivenWheelInertia = 0f;
            if (data?.engine?.boostTorqueFraction > 0f && data.wheels?.lf?.inverseMass > 0f)
            {
                float radius = data.WheelRadiusM * wheelRadiusScale;
                drivenWheelInertia = 4f * Mathf.Max(.75f, .5f * radius * radius / data.wheels.lf.inverseMass);
            }
            radiusScale = Mathf.Max(wheelRadiusScale, 0.2f);

            var fwd = new List<float>();
            if (data?.drivetrain?.gearRatios != null)
            {
                foreach (var g in data.drivetrain.gearRatios)
                {
                    if (g.reverse && g.ratio > 0f) reverseRatio = g.ratio;
                    else if (!g.reverse && g.index >= 3 && g.index <= 8 && g.ratio > 0f) fwd.Add(g.ratio);
                    else if (g.index == 11 && g.ratio > 0f) finalDrive = 1f / g.ratio;
                }
            }
            forwardGears = fwd.Count > 0 ? fwd.ToArray() : new[] { 2.923f, 2.125f, 1.737f, 1.45f, 1.227f, 1.043f };

            if (data?.engine != null)
            {
                idleRpm = data.engine.idleRpm > 300f ? data.engine.idleRpm : 1000f;
                rpmLimit = data.engine.rpmLimit > 3000f ? data.engine.rpmLimit : 8000f;
                maxTorqueNm = data.engine.maxTorqueNm > 50f ? data.engine.maxTorqueNm : 440f;
                engineBrakeCoeff = data.engine.engineBrakeCoefficient > 0f ? data.engine.engineBrakeCoefficient : 25f;
                torqueCut = Mathf.Clamp01(data.engine.torqueCut > 0f ? data.engine.torqueCut : 0.5f);
            }

            if (data?.drivetrain != null)
            {
                float ei = data.drivetrain.engineInertia > 0.02f ? data.drivetrain.engineInertia : 0.13f;
                float gi = data.drivetrain.gearboxInertiaIn > 0f ? data.drivetrain.gearboxInertiaIn : 0.025f;
                engineInertia = ei + gi;
                drivetrainEfficiency = 1f - Mathf.Clamp(data.drivetrain.drivetrainLossNgp * 0.01f, 0.05f, 0.25f);
                if (data.drivetrain.shift != null)
                {
                    engageTime = Mathf.Max(data.drivetrain.shift.engageTime, 0.03f);
                    disengageTime = Mathf.Max(data.drivetrain.shift.disengageTime, 0.02f);
                    shiftLatency = Mathf.Max(data.drivetrain.shift.latency, 0.06f);
                }
                isAwd = data.drivetrain.IsAwd;
                isRwd = data.drivetrain.IsRwd;
                isFwd = data.drivetrain.IsFwd;
                if (!isAwd && !isRwd && !isFwd) isAwd = true;
            }

            if (data?.defaultSetup != null)
            {
                if (data.defaultSetup.frontDiffTorque > 0f) frontDiffPreload = data.defaultSetup.frontDiffTorque;
                if (data.defaultSetup.rearDiffTorque > 0f) rearDiffPreload = data.defaultSetup.rearDiffTorque;
            }
            if (data?.differentials != null)
            {
                if (data.differentials.front != null && data.differentials.front.lockPctMax > 0f)
                    frontLockMax = Mathf.Clamp01(data.differentials.front.lockPctMax * 0.01f);
                if (data.differentials.rear != null && data.differentials.rear.lockPctMax > 0f)
                    rearLockMax = Mathf.Clamp01(data.differentials.rear.lockPctMax * 0.01f);
                if (data.differentials.center != null && data.differentials.center.lockPctMax > 0f)
                    centerLockMax = Mathf.Clamp01(data.differentials.center.lockPctMax * 0.01f);
            }

            EngineOmega = idleRpm * RpmToRad;
            CurrentGear = 1;
            Reverse = false;
            shiftPhase = ShiftPhase.None;
            TurboBoost = 0f;
        }

        public void ResetToIdle()
        {
            CurrentGear = 1;
            Reverse = false;
            EngineOmega = idleRpm * RpmToRad;
            TurboBoost = 0f;
            shiftPhase = ShiftPhase.None;
            ShiftCutPulse = 0f;
            IsRevLimiting = false;
            revCutActive = false;
        }

        public int GearCount => forwardGears?.Length ?? 6;

        public float GetTotalRatioForGear(int gear)
        {
            float fd = finalDrive * radiusScale;
            if (gear <= 0 || forwardGears == null || forwardGears.Length == 0) return 0f;
            int idx = Mathf.Clamp(gear - 1, 0, forwardGears.Length - 1);
            return forwardGears[idx] * fd;
        }

        public float GetCurrentTotalRatio()
        {
            float fd = finalDrive * radiusScale;
            if (Reverse) return reverseRatio * fd;
            return GetTotalRatioForGear(CurrentGear);
        }

        /// <summary>
        /// Estimate steady-state engine RPM for a given forward gear at the specified ground speed.
        /// </summary>
        public float EstimateRpmForGear(int gear, float speedMs, float wheelRadiusM)
        {
            float ratio = GetTotalRatioForGear(gear);
            if (ratio <= 0f || wheelRadiusM <= 0.05f) return idleRpm;
            float wheelOmega = Mathf.Max(0f, speedMs) / wheelRadiusM;
            return wheelOmega * ratio * RadToRpm;
        }

        /// <summary>
        /// Find the lowest gear below currentGear whose speed-matched RPM stays safely inside the powerband
        /// (below 80% of that gear's upshift RPM) so corner-exit powerslides have room to rev.
        /// Returns 0 if no lower gear is appropriate.
        /// </summary>
        public int FindBestDownshiftGear(int currentGear, float speedMs, float wheelRadiusM, float[] gearUpshiftRpm)
        {
            if (currentGear <= 1 || forwardGears == null || forwardGears.Length == 0) return 0;
            int best = 0;
            for (int g = currentGear - 1; g >= 1; g--)
            {
                float estRpm = EstimateRpmForGear(g, speedMs, wheelRadiusM);
                float upshift = (gearUpshiftRpm != null && g - 1 < gearUpshiftRpm.Length && gearUpshiftRpm[g - 1] > 100f)
                    ? gearUpshiftRpm[g - 1]
                    : rpmLimit * 0.90f;
                if (estRpm <= upshift * 0.80f && estRpm <= rpmLimit * 0.78f)
                    best = g;
                else
                    break;
            }
            return best;
        }

        public void RequestShiftUp()
        {
            if (Reverse || shiftPhase != ShiftPhase.None) return;
            if (CurrentGear < GearCount) BeginShift(CurrentGear + 1, isDownshift: false);
        }

        public void RequestShiftDown()
        {
            if (Reverse || shiftPhase != ShiftPhase.None) return;
            if (CurrentGear > 1) BeginShift(CurrentGear - 1, isDownshift: true);
        }

        public void SelectGear(int gear)
        {
            if (IsShifting || gear < 0 || gear > GearCount || gear == CurrentGear) return;
            BeginShift(gear, gear < CurrentGear);
        }

        void BeginShift(int nextGear, bool isDownshift)
        {
            int gearJump = Mathf.Abs(nextGear - CurrentGear);
            targetGear = nextGear;
            shiftPhase = ShiftPhase.Disengaging;
            shiftTimer = 0f;
            autoShiftCooldown = 0.42f;
            if (!isDownshift) ShiftCutPulse = 1f;
            else blipTimer = gearJump > 1 ? 0.13f : 0.09f; // heel-toe / rev-match blip on downshift
        }

        /// <summary>
        /// Step the engine, clutch, gearbox, and 3 differentials for one physics substep.
        /// Writes per-wheel drive torques (N·m) into outWheelTorques[0..3] (LF, RF, LR, RR).
        /// </summary>
        public void Step(
            float dt,
            bool occupied,
            bool autoGears,
            float throttle,
            float brake,
            float handbrake,
            float forwardSpeedMs,
            float[] wheelOmegas,
            float[] outWheelTorques,
            float manualClutch = -1f, float centerMap = 1f, RbrControlsConfig config = null,
            bool centerDiffHandbrakeRelease = true)
        {
            outWheelTorques[0] = outWheelTorques[1] = outWheelTorques[2] = outWheelTorques[3] = 0f;

            if (autoShiftCooldown > 0f) autoShiftCooldown -= dt;
            if (ShiftCutPulse > 0f) ShiftCutPulse = Mathf.Max(0f, ShiftCutPulse - dt / Mathf.Max(shiftLatency, 0.08f));
            if (blipTimer > 0f) blipTimer = Mathf.Max(0f, blipTimer - dt);

            // Empty car: engine off, smoothly spin down
            if (!occupied)
            {
                EngineOmega = Mathf.MoveTowards(EngineOmega, 0f, 180f * dt);
                TurboBoost = Mathf.MoveTowards(TurboBoost, 0f, 3f * dt);
                ClutchEngagement = 0f;
                IsRevLimiting = false;
                EffectiveThrottleLoad = 0f;
                return;
            }

            if (autoGears && !Reverse && CurrentGear == 0 && throttle > 0.05f) CurrentGear = 1;

            // Advance shift state machine
            float shiftClutchMult = 1f;
            bool inShiftCut = false;
            if (shiftPhase == ShiftPhase.Disengaging)
            {
                shiftTimer += dt;
                shiftClutchMult = 1f - Mathf.Clamp01(shiftTimer / disengageTime);
                inShiftCut = true;
                if (shiftTimer >= disengageTime)
                {
                    CurrentGear = targetGear;
                    shiftPhase = ShiftPhase.Engaging;
                    shiftTimer = 0f;
                }
            }
            else if (shiftPhase == ShiftPhase.Engaging)
            {
                shiftTimer += dt;
                shiftClutchMult = Mathf.Clamp01(shiftTimer / engageTime);
                if (shiftTimer < shiftLatency - disengageTime) inShiftCut = true;
                if (shiftTimer >= engageTime)
                {
                    shiftPhase = ShiftPhase.None;
                    shiftClutchMult = 1f;
                }
            }

            // Compute driven wheel average omega
            float omegaFront = 0.5f * (wheelOmegas[0] + wheelOmegas[1]);
            float omegaRear = 0.5f * (wheelOmegas[2] + wheelOmegas[3]);
            bool hbCenterRelease = centerDiffHandbrakeRelease && handbrake > 0.15f;
            float drivenOmega;
            if (isAwd) drivenOmega = hbCenterRelease ? omegaFront : 0.5f * (omegaFront + omegaRear);
            else if (isRwd) drivenOmega = omegaRear;
            else drivenOmega = omegaFront;

            float totalRatio = GetCurrentTotalRatio();
            float signDir = Reverse ? -1f : 1f;
            float transOmega = Mathf.Max(0f, drivenOmega * signDir) * totalRatio;

            // Automatic gearbox shifting (with hysteresis and speed/RPM awareness)
            if (autoGears && !Reverse && shiftPhase == ShiftPhase.None && autoShiftCooldown <= 0f && CurrentGear > 0)
            {
                float rpm = EngineRpm;
                float transRpm = transOmega * RadToRpm;
                if (rpm > rpmLimit * 0.94f && transRpm > rpmLimit * 0.86f && CurrentGear < GearCount)
                    BeginShift(CurrentGear + 1, isDownshift: false);
                else if (transRpm < rpmLimit * 0.36f && CurrentGear > 1 && (throttle < 0.7f || forwardSpeedMs < 18f))
                    BeginShift(CurrentGear - 1, isDownshift: true);
            }

            // Progressive launch clutch (smoothly slips from standstill so flywheel builds RPM organically)
            float idleOmega = idleRpm * RpmToRad;
            float launchClutch;
            if (totalRatio <= 0.001f)
            {
                launchClutch = 0f;
            }
            else
            {
                // Full lock once transmission speed is above ~1.6x idle, progressive slip below that based on throttle & RPM
                float speedLock = Mathf.InverseLerp(idleOmega * 0.5f, idleOmega * 1.65f, transOmega);
                float rpmLaunch = Mathf.InverseLerp(idleOmega * 1.05f, idleOmega * 3.0f, EngineOmega) * Mathf.Clamp01(throttle * 1.6f);
                // If braking to a stop at very low speed, or pulling handbrake on RWD (prevents stalling & enables clutch-kick on release), open clutch
                bool hbClutchDip = handbrake > 0.25f && (isRwd || transOmega < idleOmega * 1.25f);
                float antiStall = ((brake > 0.25f && transOmega < idleOmega * 1.1f) || hbClutchDip) ? 0f : 1f;
                launchClutch = Mathf.Clamp01(Mathf.Max(speedLock, rpmLaunch) * antiStall);
            }

            ClutchEngagement = (manualClutch < 0f ? launchClutch : Mathf.Clamp01(manualClutch)) * shiftClutchMult;

            // Effective throttle (includes downshift rev-match blip, cut during upshift)
            float effThrottle = throttle;
            if (blipTimer > 0f && effThrottle < 0.55f) effThrottle = 0.55f;
            if (inShiftCut) effThrottle *= (1f - torqueCut);

            // Hard ignition-cut rev limiter (~20 Hz classic rally limiter)
            float curRpm = EngineRpm;
            if (curRpm >= rpmLimit)
            {
                IsRevLimiting = true;
                revLimitClock += dt;
                // 20 Hz pulse: 55% cut, 45% spark
                revCutActive = (revLimitClock % 0.050f) < 0.028f;
            }
            else if (curRpm < rpmLimit - 140f)
            {
                IsRevLimiting = false;
                revCutActive = false;
                revLimitClock = 0f;
            }

            // Engine combustion torque from 16-point NGP curve
            float torqueRatio = physics != null ? physics.GetTorqueRatio(curRpm) : 0.7f;
            float combustionTorque = revCutActive ? 0f : (torqueRatio * maxTorqueNm * effThrottle);

            // A full-boost torque envelope. Scale down while off boost, never add
            // boost on top of peak rated torque. Preserve turbine speed across shifts.
            if (physics?.engine?.boostTorqueFraction > 0f)
            {
                float exhaust = revCutActive ? 0f : Mathf.Clamp01(effThrottle) *
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2500f, 4650f, curRpm));
                float tau = exhaust > TurboBoost ? Mathf.Lerp(.52f, .24f, exhaust) : inShiftCut ? .55f : .21f;
                TurboBoost = Mathf.Lerp(TurboBoost, exhaust, 1f - Mathf.Exp(-dt / tau));
                combustionTorque *= 1f - physics.engine.boostTorqueFraction * (1f - TurboBoost);
            }
            else
            {
                // Imported NGP curves use boost only for audio.
                float targetBoost = (!revCutActive && effThrottle > 0.15f)
                    ? Mathf.InverseLerp(2200f, 4500f, curRpm) * effThrottle
                    : 0f;
                float boostRate = targetBoost > TurboBoost ? 3.5f : 5.5f;
                TurboBoost = Mathf.MoveTowards(TurboBoost, targetBoost, boostRate * dt);
            }

            // Engine braking on closed throttle + internal friction
            float rpmFrac = Mathf.Clamp01((curRpm - idleRpm) / Mathf.Max(rpmLimit - idleRpm, 1000f));
            float engineBrakeTorque = (1f - effThrottle) * engineBrakeCoeff * (0.25f + 1.35f * rpmFrac);
            // Mild internal viscous drag
            float internalFriction = 4f + 8f * rpmFrac;

            // Idle governor (keeps engine idling smoothly around idleRpm)
            float idleAssist = 0f;
            if (curRpm < idleRpm)
                idleAssist = Mathf.Clamp((idleRpm - curRpm) * 0.28f, 0f, maxTorqueNm * 0.35f);

            float netEngineTorque = combustionTorque + idleAssist - engineBrakeTorque - internalFriction;

            // Clutch torque transfer (damped spring-damper coupling between flywheel and transmission)
            float clutchTorque = 0f;
            if (ClutchEngagement > 0.001f && totalRatio > 0.001f)
            {
                float maxClutchCap = maxTorqueNm * 1.95f * ClutchEngagement;
                float omegaDiff = EngineOmega - transOmega;
                // Stiffness tuned for 200 Hz stability with engineInertia ~ 0.155
                float clutchStiffness = 14.0f * ClutchEngagement;
                if (drivenWheelInertia > 0f)
                {
                    // Short rally gears reflect very little wheel inertia to the
                    // clutch. Limit each impulse so it cannot reverse the slip.
                    float inverseLoad = totalRatio * totalRatio * drivetrainEfficiency / drivenWheelInertia;
                    if (hbCenterRelease) inverseLoad *= 1.3f;
                    clutchStiffness = Mathf.Min(clutchStiffness, 1f / (dt * (1f / engineInertia + inverseLoad)));
                }
                clutchTorque = Mathf.Clamp(omegaDiff * clutchStiffness, -maxClutchCap, maxClutchCap);
            }

            // Integrate flywheel angular velocity
            EngineOmega += ((netEngineTorque - clutchTorque) / engineInertia) * dt;
            EngineOmega = Mathf.Clamp(EngineOmega, idleOmega * 0.55f, rpmLimit * 1.03f * RpmToRad);

            EffectiveThrottleLoad = Mathf.Clamp01(effThrottle * (revCutActive ? 0.15f : 1f));

            // Distribute output torque through 3 differentials
            if (totalRatio <= 0.001f || Mathf.Abs(clutchTorque) < 1e-4f) return;

            float totalWheelTorque = clutchTorque * totalRatio * drivetrainEfficiency * signDir;

            float frontAxleTorque = 0f;
            float rearAxleTorque = 0f;

            if (isAwd)
            {
                if (hbCenterRelease)
                {
                    // Group A / WRC hydraulic handbrake disconnects rear axle from center diff
                    frontAxleTorque = totalWheelTorque * 0.65f;
                    rearAxleTorque = 0f;
                }
                else
                {
                    // Base 50/50 split + center viscous coupling transfer
                    frontAxleTorque = totalWheelTorque * 0.5f;
                    rearAxleTorque = totalWheelTorque * 0.5f;
                    float axleDelta = omegaFront - omegaRear;
                    float centerStrength = centerLockMax * Mathf.Clamp01(centerMap);
                    float maxCenterTransfer = Mathf.Abs(totalWheelTorque) * 0.45f * centerStrength + 180f * centerStrength;
                    float centerTransfer = Mathf.Clamp(axleDelta * 45f * centerStrength, -maxCenterTransfer, maxCenterTransfer);
                    frontAxleTorque -= centerTransfer;
                    rearAxleTorque += centerTransfer;
                }
            }
            else if (isRwd)
            {
                rearAxleTorque = totalWheelTorque;
            }
            else
            {
                frontAxleTorque = totalWheelTorque;
            }

            // Mechanical Front & Rear Limited-Slip Differentials (LSDs)
            DistributeAxleLsd(frontAxleTorque, wheelOmegas[0], wheelOmegas[1], config != null ? config.frontDiffPreload : frontDiffPreload, frontLockMax, out outWheelTorques[0], out outWheelTorques[1]);
            DistributeAxleLsd(rearAxleTorque, wheelOmegas[2], wheelOmegas[3], config != null ? config.rearDiffPreload : rearDiffPreload, rearLockMax, out outWheelTorques[2], out outWheelTorques[3]);
        }

        static void DistributeAxleLsd(
            float axleTorque,
            float omegaL,
            float omegaR,
            float preloadNm,
            float lockMaxFrac,
            out float torqueL,
            out float torqueR)
        {
            float half = axleTorque * 0.5f;
            float delta = omegaL - omegaR;
            // Mechanical LSD locks proportional to preload + applied torque
            float maxTransfer = preloadNm + Mathf.Abs(axleTorque) * lockMaxFrac * 0.5f;
            float transfer = Mathf.Clamp(delta * 28f, -maxTransfer, maxTransfer);
            // Slow down the faster (spinning) wheel and send torque to the slower (gripping) wheel
            torqueL = half - transfer;
            torqueR = half + transfer;
        }
    }
}
