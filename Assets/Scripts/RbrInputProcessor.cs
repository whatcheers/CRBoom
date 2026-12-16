using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Applies Richard Burns Rally-style input processing to raw axis values.
    /// Handles dead zones, saturation, linearity curves, speed sensitivity, rate limiting,
    /// and progressive pedal/clutch behavior. Pure functions — no MonoBehaviour dependency.
    /// </summary>
    public static class RbrInputProcessor
    {
        /// <summary>
        /// Process a steering axis value through RBR's pipeline:
        /// dead zone → saturation → linearity curve → speed sensitivity.
        /// Returns processed steer (-1 to 1) and the raw speed-scaled max lock fraction.
        /// </summary>
        public static float ProcessSteering(
            float raw,
            float deadZone,
            float saturation,
            float linearity,
            float speedSensitivity,
            float speedKmh,
            float dt,
            ref float smoothedSteer,
            float steerSpeed)
        {
            // 1. Dead zone
            float absRaw = Mathf.Abs(raw);
            if (absRaw < deadZone) raw = 0f;
            else raw = Mathf.Sign(raw) * Mathf.InverseLerp(deadZone, saturation, absRaw);

            // 2. Linearity curve (RBR-style S-curve)
            // linearity=0 → linear, linearity=1 → strong cubic curve
            float sign = Mathf.Sign(raw);
            float abs = Mathf.Abs(raw);
            float curved = Mathf.Lerp(abs, abs * abs * abs, linearity);
            float processed = sign * curved;

            // 3. Speed sensitivity: reduce max lock at speed
            // At 160 km/h, lock is reduced by speedSensitivity fraction
            float speedScale = 1f - speedSensitivity * Mathf.Clamp01(speedKmh / 160f);

            // 4. Steering speed (rate limit toward target)
            if (steerSpeed > 0.01f && dt > 0f)
                smoothedSteer = Mathf.MoveTowards(smoothedSteer, processed * speedScale, steerSpeed * dt);
            else
                smoothedSteer = processed * speedScale;

            return smoothedSteer;
        }

        /// <summary>
        /// Process a pedal axis (throttle/brake/clutch) through dead zone → saturation → rate limiting.
        /// </summary>
        public static float ProcessPedal(
            float raw,
            float deadZone,
            float saturation,
            float rateLimit,
            float dt,
            ref float smoothed,
            bool invert = false)
        {
            if (invert) raw = -raw;

            float absRaw = Mathf.Abs(raw);
            if (absRaw < deadZone) raw = 0f;
            else raw = Mathf.Sign(raw) * Mathf.InverseLerp(deadZone, saturation, absRaw);

            raw = Mathf.Clamp01(raw);

            if (rateLimit > 0.01f && dt > 0f)
            {
                float rate = rateLimit * dt;
                smoothed = Mathf.MoveTowards(smoothed, raw, rate);
                return smoothed;
            }

            return raw;
        }

        /// <summary>
        /// Process clutch pedal with bite-point modeling.
        /// Returns clutch engagement 0-1 where 0=disengaged and 1=fully locked.
        /// Below bitePoint: fully disengaged. Above bitePoint: ramps from slip to lock.
        /// </summary>
        public static float ProcessClutch(
            float raw,
            float deadZone,
            float bitePoint,
            float slip,
            float dt,
            ref float smoothedClutch, float saturation = 0.98f, float rate = 10f)
        {
            // Raw clutch: 0 = pedal down (disengaged), 1 = pedal up (engaged)
            float absRaw = Mathf.Abs(raw);
            if (absRaw < deadZone) raw = 0f;
            else raw = Mathf.InverseLerp(deadZone, saturation, absRaw);
            raw = Mathf.Clamp01(raw);

            // Smooth
            smoothedClutch = rate > 0 ? Mathf.MoveTowards(smoothedClutch, raw, rate * dt) : raw;

            // Bite point mapping: below bitePoint → disengaged, above → progressive lock
            if (smoothedClutch < bitePoint) return 0f;

            float pastBite = (smoothedClutch - bitePoint) / (1f - bitePoint);
            // slip controls how soft the engagement is: slip=0 → instant lock, slip=1 → very soft
            float slipWindow = Mathf.Lerp(0.05f, 0.50f, slip);
            return Mathf.Clamp01(pastBite / slipWindow);
        }

        /// <summary>
        /// Apply RBR steering linearity curve to a raw -1..1 input (no speed/smoothing).
        /// Used for FFB and other direct steering consumers.
        /// </summary>
        public static float ApplySteeringLinearity(float raw, float deadZone, float saturation, float linearity)
        {
            float absRaw = Mathf.Abs(raw);
            if (absRaw < deadZone) return 0f;
            float sign = Mathf.Sign(raw);
            float abs = Mathf.InverseLerp(deadZone, saturation, absRaw);
            float curved = Mathf.Lerp(abs, abs * abs * abs, linearity);
            return sign * curved;
        }

        /// <summary>
        /// RBR-style combined throttle/brake from a single axis (keyboard-style).
        /// Positive = throttle, negative = brake. Returns (throttle, brake).
        /// </summary>
        public static (float throttle, float brake) ProcessCombinedPedal(
            float raw,
            float throttleDeadZone,
            float brakeDeadZone,
            float forwardSpeedMs,
            ref bool reverse)
        {
            float throttle = 0f;
            float brake = 0f;

            if (raw > throttleDeadZone)
            {
                throttle = Mathf.InverseLerp(throttleDeadZone, 0.98f, raw);
                reverse = false;
            }
            else if (raw < -brakeDeadZone)
            {
                float negRaw = -raw;
                float brakeInput = Mathf.InverseLerp(brakeDeadZone, 0.98f, negRaw);
                // If moving forward, negative axis = brake. If nearly stopped, negative = reverse.
                if (forwardSpeedMs < 1.2f)
                {
                    reverse = true;
                    throttle = brakeInput;
                }
                else
                {
                    brake = brakeInput;
                    reverse = false;
                }
            }
            else
            {
                reverse = false;
            }

            return (throttle, brake);
        }

        /// <summary>
        /// RBR ABS simulation. Given current wheel slip and brake pressure, returns modulated brake pressure.
        /// Level 0 = off, 1 = low (pulses near lockup), 2 = high (actively prevents lockup).
        /// </summary>
        public static float ApplyAbs(
            float brakeInput,
            float slipRatio,
            float wheelOmega,
            int absLevel)
        {
            if (absLevel <= 0) return brakeInput;
            if (brakeInput < 0.05f) return 0f;

            float absSlip = Mathf.Abs(slipRatio);
            float absOmega = Mathf.Abs(wheelOmega);

            if (absLevel == 1)
            {
                // Low ABS: pulses when wheel nearly locks (slip > 0.85)
                if (absSlip > 0.85f && absOmega < 3f)
                    return brakeInput * 0.35f; // Release pressure
                return brakeInput;
            }

            // High ABS: actively modulates to keep slip around 0.15-0.20 (peak braking)
            if (absSlip > 0.22f)
                return Mathf.Max(0.15f, brakeInput * (1f - (absSlip - 0.22f) * 4f));
            if (absSlip < 0.10f && brakeInput < 0.95f)
                return Mathf.Min(1f, brakeInput + 0.08f); // Reapply pressure

            return brakeInput;
        }

        /// <summary>
        /// RBR Traction Control. Given drive wheel slip, returns throttle cut fraction (0-1).
        /// </summary>
        public static float ApplyTractionControl(
            float throttle,
            float driveSlipRatio,
            int tcLevel)
        {
            if (tcLevel <= 0) return throttle;
            if (throttle < 0.1f) return throttle;

            float absSlip = Mathf.Abs(driveSlipRatio);

            if (tcLevel == 1)
            {
                // Low TC: cuts throttle at severe wheelspin
                if (absSlip > 0.65f)
                    return throttle * Mathf.Lerp(0.6f, 0.2f, (absSlip - 0.65f) / 0.35f);
                return throttle;
            }

            // High TC: progressive cut starting at moderate slip
            if (absSlip > 0.25f)
                return throttle * Mathf.Lerp(0.8f, 0.15f, (absSlip - 0.25f) / 0.5f);
            return throttle;
        }

        /// <summary>
        /// RBR Stability Control. Detects oversteer and returns brake pressure to apply to the outer front wheel.
        /// Returns (frontLeftBrakeAdd, frontRightBrakeAdd, rearLeftBrakeAdd, rearRightBrakeAdd).
        /// </summary>
        public static (float fl, float fr, float rl, float rr) ApplyStabilityControl(
            float bodySlipAngleDeg,
            float yawRateRad,
            float steerAngleDeg,
            float speedKmh,
            int escLevel)
        {
            if (escLevel <= 0 || speedKmh < 15f) return default;

            // Desired yaw rate from steering angle and speed (simple bicycle model)
            float wheelbase = 2.52f;
            float speedMs = speedKmh / 3.6f;
            float desiredYawRate = (steerAngleDeg * Mathf.Deg2Rad * speedMs) / wheelbase;

            float yawError = yawRateRad - desiredYawRate;
            float slipError = bodySlipAngleDeg;

            float correction = 0f;

            if (escLevel == 1)
            {
                // Low ESC: only intervenes on severe oversteer
                if (Mathf.Abs(slipError) > 18f)
                    correction = Mathf.Clamp01((Mathf.Abs(slipError) - 18f) / 20f) * 0.5f;
            }
            else
            {
                // High ESC: progressive intervention
                float slipCorrection = Mathf.Clamp01((Mathf.Abs(slipError) - 8f) / 15f);
                float yawCorrection = Mathf.Clamp01(Mathf.Abs(yawError) * 2f);
                correction = Mathf.Max(slipCorrection, yawCorrection) * 0.65f;
            }

            if (correction < 0.02f) return default;

            // Oversteer (sliding out): brake the outer front wheel to pull the nose back
            if (slipError > 0f)
                return (0f, correction, 0f, 0f); // Brake front-right
            else
                return (correction, 0f, 0f, 0f); // Brake front-left
        }
    }
}
