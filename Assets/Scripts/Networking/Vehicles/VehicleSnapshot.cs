using UnityEngine;

namespace CedarRally
{
    public struct PowertrainSnapshot
    {
        public byte Phase;
        public int CurrentGear, targetGear;
        public bool Reverse, IsRevLimiting, revCutActive;
        public float EngineOmega, ClutchEngagement, TurboBoost, ShiftCutPulse, EffectiveThrottleLoad;
        public float shiftTimer, autoShiftCooldown, revLimitClock, blipTimer;
    }

    public struct VehicleSnapshot
    {
        public uint VehicleId, HostTick, AcknowledgedSequence;
        public ulong DriverId;
        public bool Occupied;
        public Vector3 Position, Velocity, AngularVelocity;
        public Quaternion Rotation;
        public PowertrainSnapshot Powertrain;
        public Vector4 Omega, Compression, PreviousCompression, SpinDegrees, SteeringDegrees;
        public float Damage, TractionScale, EscLeft, EscRight, LongitudinalSlip, AutoCooldown, ShiftCooldown;
    }

    public partial class RallyCar
    {
        public VehicleSnapshot CaptureSnapshot(uint vehicleId, uint hostTick, ulong driverId)
        {
            if (!initialized) InitializePhysics();
            var state = new VehicleSnapshot
            {
                VehicleId = vehicleId, HostTick = hostTick, DriverId = driverId, Occupied = occupied,
                AcknowledgedSequence = LastCommand.Sequence,
                Position = rb.position, Rotation = rb.rotation,
                Velocity = rb.linearVelocity, AngularVelocity = rb.angularVelocity,
                Powertrain = drivetrain.CaptureState(), AutoCooldown = controlUnit.autoShiftCooldown,
                ShiftCooldown = shiftCooldownTimer, Damage = DebrisDamage, TractionScale = tractionScale,
                EscLeft = escLeft, EscRight = escRight, LongitudinalSlip = MaxLongitudinalSlip
            };
            for (int i = 0; i < 4; i++)
            {
                state.Omega[i] = ws[i].omega;
                state.Compression[i] = ws[i].compression;
                state.PreviousCompression[i] = ws[i].prevCompression;
                state.SpinDegrees[i] = ws[i].spinAngleDeg;
                state.SteeringDegrees[i] = ws[i].steerAngleDeg;
            }
            return state;
        }

        // Restore authoritative physics, leaving local input smoothing and camera state intact.
        public void RestoreSnapshot(in VehicleSnapshot state)
        {
            if (!initialized) InitializePhysics();
            rb.position = state.Position;
            rb.rotation = state.Rotation;
            if (!rb.isKinematic)
            {
                rb.linearVelocity = state.Velocity;
                rb.angularVelocity = state.AngularVelocity;
            }
            occupied = state.Occupied;
            drivetrain.RestoreState(state.Powertrain);
            controlUnit.autoShiftCooldown = state.AutoCooldown;
            shiftCooldownTimer = state.ShiftCooldown;
            reverse = drivetrain.Reverse;
            currentGear = drivetrain.CurrentGear;
            engineRpm = drivetrain.EngineRpm;
            speedKmh = state.Velocity.magnitude * 3.6f;
            DebrisDamage = state.Damage;
            tractionScale = state.TractionScale;
            escLeft = state.EscLeft;
            escRight = state.EscRight;
            MaxLongitudinalSlip = state.LongitudinalSlip;
            wheelSpeedKmh = 0f;
            for (int i = 0; i < 4; i++)
            {
                ws[i].omega = state.Omega[i];
                ws[i].compression = state.Compression[i];
                ws[i].prevCompression = state.PreviousCompression[i];
                ws[i].spinAngleDeg = state.SpinDegrees[i];
                ws[i].steerAngleDeg = state.SteeringDegrees[i];
                wheelSpeedKmh += Mathf.Abs(ws[i].omega * ws[i].radius) * .9f;
            }
            SyncWheelMeshes();
        }
    }
}
