using System;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Complete Richard Burns Rally control configuration.
    /// Every option RBR exposes for steering, pedals, shifting, assists, FFB, diffs, and camera.
    /// Create via Assets > Create > Cedar Rally > RBR Controls Config.
    /// Assign to a RallyCar or a global RbrInputManager.
    /// </summary>
    [CreateAssetMenu(menuName = "Cedar Rally/RBR Controls Config", fileName = "RbrControls")]
    public class RbrControlsConfig : ScriptableObject
    {
        // ── Steering ───────────────────────────────────────────
        [Header("Steering")]
        [Tooltip("Axis name in Unity Input Manager (e.g. \"Horizontal\" for keyboard, \"Joy1 X\" for wheel).")]
        public string steerAxis = "Horizontal";
        [Tooltip("Inner dead zone. Input magnitude below this is treated as zero.")]
        [Range(0f, 0.30f)] public float steerDeadZone = 0.02f;
        [Tooltip("Saturation point. Input magnitude above this is clamped to 1.")]
        [Range(0.70f, 1f)] public float steerSaturation = 0.98f;
        [Tooltip("Linearity: 0 = fully linear (raw), 1 = strong S-curve (twitchy centre, slow extremes). RBR default ~0.35.")]
        [Range(0f, 1f)] public float steerLinearity = 0.35f;
        [Tooltip("Speed sensitivity: how much max lock reduces at speed. 0 = no reduction, 1 = full RBR reduction. At 160 km/h, lock = (1 - speedSens) * maxLock.")]
        [Range(0f, 1f)] public float steerSpeedSensitivity = 0.70f;
        [Tooltip("Steering speed (how fast the virtual wheel turns toward target). Higher = snappier. 0 = instant.")]
        [Range(0f, 30f)] public float steerSpeed = 12f;

        // ── Throttle ───────────────────────────────────────────
        [Header("Throttle")]
        [Tooltip("Axis name for throttle pedal.")]
        public string throttleAxis = "Vertical";
        [Range(0f, 0.30f)] public float throttleDeadZone = 0.03f;
        [Range(0.70f, 1f)] public float throttleSaturation = 0.98f;
        [Tooltip("How fast the throttle opens (0-1 per second). 0 = instant. RBR default ~8 for progressive feel.")]
        [Range(0f, 30f)] public float throttleRate = 8f;
        [Tooltip("Invert the throttle axis.")]
        public bool throttleInvert;

        // ── Brake ──────────────────────────────────────────────
        [Header("Brake")]
        [Tooltip("Axis name for brake pedal. If empty, brake is on a button or combined with throttle.")]
        public string brakeAxis = "";
        [Tooltip("Key for brake when no axis is assigned. Space = RBR default.")]
        public KeyCode brakeKey = KeyCode.Space;
        [Range(0f, 0.30f)] public float brakeDeadZone = 0.03f;
        [Range(0.70f, 1f)] public float brakeSaturation = 0.98f;
        [Tooltip("How fast brake pressure builds (0-1 per second). 0 = instant.")]
        [Range(0f, 30f)] public float brakeRate = 14f;

        // ── Clutch ─────────────────────────────────────────────
        [Header("Clutch")]
        [Tooltip("Auto-clutch: the game operates the clutch for you. Turn off for manual clutch with pedal/button.")]
        public bool autoClutch = true;
        [Tooltip("Axis name for clutch pedal.")]
        public string clutchAxis = "";
        [Range(0.7f, 1f)] public float clutchSaturation = 0.98f;
        [Range(0f, 30f)] public float clutchRate = 10f;
        [Tooltip("Key for clutch when no axis is assigned.")]
        public KeyCode clutchKey = KeyCode.LeftControl;
        [Range(0f, 0.30f)] public float clutchDeadZone = 0.05f;
        [Tooltip("Bite point: where the clutch starts engaging (0 = floor, 1 = fully released). RBR default ~0.45.")]
        [Range(0.05f, 0.95f)] public float clutchBitePoint = 0.45f;
        [Tooltip("How quickly the clutch engages past the bite point (0 = instant hard lock, 1 = very soft slip).")]
        [Range(0f, 1f)] public float clutchSlip = 0.25f;

        // ── Handbrake ──────────────────────────────────────────
        [Header("Handbrake")]
        [Tooltip("Axis name for handbrake (analogue). If empty, uses a button.")]
        public string handbrakeAxis = "";
        [Range(0.7f, 1f)] public float handbrakeSaturation = 0.98f;
        [Range(0f, 30f)] public float handbrakeRate;
        [Tooltip("Key for handbrake when no axis is assigned.")]
        public KeyCode handbrakeKey = KeyCode.LeftShift;
        [Range(0f, 0.30f)] public float handbrakeDeadZone = 0.05f;

        // ── Shifting ───────────────────────────────────────────
        public enum ShiftMode { Auto, SemiAuto, Sequential, HPattern }
        [Header("Shifting")]
        [Tooltip("Auto: fully automatic. SemiAuto: auto with manual override. Sequential: manual up/down. HPattern: manual with clutch + gear positions.")]
        public ShiftMode shiftMode = ShiftMode.Auto;
        [Tooltip("Shift up key (sequential mode).")]
        public KeyCode shiftUpKey = KeyCode.X;
        [Tooltip("Shift down key (sequential mode).")]
        public KeyCode shiftDownKey = KeyCode.Z;
        [Tooltip("Neutral key.")]
        public KeyCode neutralKey = KeyCode.N;
        [Tooltip("H-pattern gear keys (index 1-6 = gears 1-6, 0 = reverse). Leave unset for sequential-only.")]
        public KeyCode[] hPatternKeys = new[] { KeyCode.Keypad0, KeyCode.Keypad1, KeyCode.Keypad2, KeyCode.Keypad3, KeyCode.Keypad4, KeyCode.Keypad5, KeyCode.Keypad6 }; // [0]=R, [1]=1st, [2]=2nd, ...
        [Tooltip("Shift cooldown in seconds (prevents double-shifts).")]
        [Range(0.05f, 0.5f)] public float shiftCooldown = 0.18f;

        // ── Driving Assists ────────────────────────────────────
        [Header("Assists")]
        [Tooltip("ABS level: 0 = off, 1 = low (pulses at lockup), 2 = high (prevents lockup).")]
        [Range(0, 2)] public int absLevel = 0;
        [Tooltip("Traction Control: 0 = off, 1 = low, 2 = high. Cuts throttle when drive wheels spin.")]
        [Range(0, 2)] public int tcLevel = 0;
        [Tooltip("Stability Control: 0 = off, 1 = low, 2 = high. Applies selective braking to counter oversteer.")]
        [Range(0, 2)] public int escLevel = 0;
        [Tooltip("Keyboard assist: speed-sensitive steering + mild countersteer for WASD. Turn off for wheel.")]
        public bool keyboardAssist = true;

        // ── Differential Controls ──────────────────────────────
        [Header("Differential Mapping")]
        [Tooltip("Handbrake disconnects center diff (Group A/WRC style). When on, pulling handbrake sends torque only to front axle for tight hairpin rotation.")]
        public bool centerDiffHandbrakeRelease = true;
        [Tooltip("Use profile preloads, handbrake release and left-foot braking instead of the car setup.")]
        public bool overrideCarSetup;
        [Tooltip("Front diff preload (Nm). Maps to lock_pct via the diff torque range.")]
        [Range(0f, 300f)] public float frontDiffPreload = 90f;
        [Tooltip("Rear diff preload (Nm).")]
        [Range(0f, 300f)] public float rearDiffPreload = 130f;
        [Tooltip("Left-foot brake threshold: brake pressure above this while on throttle triggers LFB detection (disables throttle for safety). 0 = off.")]
        [Range(0f, 1f)] public float leftFootBrakeThreshold;

        // ── Force Feedback ─────────────────────────────────────
        [Header("Force Feedback")]
        [Tooltip("Master FFB strength. 0 = off.")]
        [Range(0f, 2f)] public float ffbStrength = 1f;
        [Tooltip("Self-aligning torque multiplier (forces wheel toward center).")]
        [Range(0f, 2f)] public float ffbSelfAligningTorque = 1f;
        [Tooltip("Wheel friction (constant drag on wheel rotation).")]
        [Range(0f, 1f)] public float ffbWheelFriction = 0.12f;
        [Tooltip("Damper (speed-proportional resistance).")]
        [Range(0f, 1f)] public float ffbDamper = 0.08f;
        [Tooltip("Suspension/road-bump forces through the wheel.")]
        [Range(0f, 1f)] public float ffbSuspension = 0.6f;
        [Tooltip("Engine vibration through the wheel.")]
        [Range(0f, 1f)] public float ffbEngineVibration = 0.25f;
        [Tooltip("Tire slip vibration (wheel judder under lockup/spin).")]
        [Range(0f, 1f)] public float ffbSlipEffect = 0.5f;
        [Tooltip("Soft lock: wheel resists turning past max steering angle.")]
        [Range(0f, 1f)] public float ffbSoftLock = 0.3f;

        // ── Camera ─────────────────────────────────────────────
        public enum CameraView { Chase, Bonnet, Bumper, Cockpit, Swingman }
        [Header("Camera")]
        [Tooltip("Default camera view.")]
        public CameraView cameraView = CameraView.Chase;
        [Tooltip("Key to cycle camera views.")]
        public KeyCode cameraCycleKey = KeyCode.C;
        [Tooltip("Look left key.")]
        public KeyCode lookLeftKey = KeyCode.Q;
        [Tooltip("Look right key.")]
        public KeyCode lookRightKey = KeyCode.V;
        [Tooltip("Look back key.")]
        public KeyCode lookBackKey = KeyCode.B;
        [Tooltip("Chase camera distance behind car.")]
        [Range(2f, 20f)] public float chaseDistance = 6.2f;
        [Tooltip("Chase camera height above car.")]
        [Range(0.5f, 6f)] public float chaseHeight = 2.15f;
        [Tooltip("Field of view.")]
        [Range(40f, 120f)] public float fov = 70f;

        // ── Car Reset ──────────────────────────────────────────
        [Header("Reset")]
        [Tooltip("Key to reset car upright.")]
        public KeyCode resetCarKey = KeyCode.R;

        // ── Lookup helpers ─────────────────────────────────────
        /// <summary>True if brake uses a dedicated axis rather than a button or combined throttle.</summary>
        public bool HasBrakeAxis => !string.IsNullOrEmpty(brakeAxis);
        /// <summary>True if clutch uses a dedicated axis.</summary>
        public bool HasClutchAxis => !string.IsNullOrEmpty(clutchAxis);
        /// <summary>True if handbrake uses a dedicated axis.</summary>
        public bool HasHandbrakeAxis => !string.IsNullOrEmpty(handbrakeAxis);
        /// <summary>True in any manual shift mode.</summary>
        public bool IsManualShift => shiftMode == ShiftMode.Sequential || shiftMode == ShiftMode.HPattern;
        /// <summary>True if manual shifting requires clutch.</summary>
        public bool RequiresClutch => shiftMode == ShiftMode.HPattern;
    }
}
