using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Rally car controller driven by RBR/NGP physics data.
    /// Uses Unity WheelColliders with parameters from CarPhysicsData.
    /// Attach to a GameObject with Rigidbody and 4 WheelColliders as children.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class RallyCar : MonoBehaviour
    {
        [Header("Physics Data")]
        public CarPhysicsData physics;

        [Header("Wheel Colliders (LF, RF, LR, RR)")]
        public WheelCollider[] wheels = new WheelCollider[4];
        public Transform[] wheelMeshes = new Transform[4];
        [Tooltip("Wheel radius of the car model in metres. 0 uses the physics data. Gearing and brakes are scaled to match, so performance stays the same.")]
        public float modelWheelRadius;

        [Header("Input")]
        public bool playerControl = true;
        [Tooltip("Someone is in it. An empty car has its engine off, rolls to a stop and holds the brake.")]
        public bool occupied = true;
        [Range(0f, 1f)] public float throttle;
        [Range(-1f, 1f)] public float steer;
        [Range(0f, 1f)] public float brake;
        [Range(0f, 1f)] public float handbrake;
        public bool shiftUp;
        public bool shiftDown;
        [Tooltip("Shift gears automatically. X/Z still shift by hand.")]
        public bool autoGears = true;
        public bool reverse;

        [Header("State (read-only)")]
        public int currentGear = 0; // 0 = neutral, 1+ = gear
        public float engineRpm;
        public float speedKmh;
        public float wheelSpeedKmh;

        Rigidbody rb;
        float[] gearRatios;
        float finalDrive = 4.1f;
        float radiusScale = 1f; // model wheel radius / data wheel radius
        float lastShiftTime;
        float clock;            // own clock so shifting works under any physics stepping
        const float ReverseRatio = 2.0f;

        void Start()
        {
            rb = GetComponent<Rigidbody>();
            if (!GetComponent<CarRam>()) gameObject.AddComponent<CarRam>();
            rb.mass = physics?.body?.massKg ?? 1400f;
            currentGear = 1;
            rb.sleepThreshold = 0f;   // a sleeping body ignores WheelCollider motor torque
            if (physics?.body != null)
            {
                // The data holds inverse inertia in RBR axes (x lateral, y longitudinal, z vertical): swizzle to Unity (x, y up, z forward)
                var d = physics.body.inertiaDiagonal;
                if (d.x > 0 && d.y > 0 && d.z > 0) { rb.inertiaTensor = new Vector3(1f / d.x, 1f / d.z, 1f / d.y); rb.inertiaTensorRotation = Quaternion.identity; }
            }

            if (physics != null)
            {
                float wheelRadius = modelWheelRadius > 0 ? modelWheelRadius : physics.WheelRadiusM;
                radiusScale = wheelRadius / physics.WheelRadiusM;

                // Apply wheel geometry
                for (int i = 0; i < 4 && i < wheels.Length; i++)
                {
                    if (wheels[i] == null) continue;
                    var wc = wheels[i];
                    wc.radius = wheelRadius;
                    wc.forceAppPointDistance = 0.3f;   // push near the centre of mass, not at road level: otherwise any hard turn rolls the car
                    float inv = physics.wheels?.GetCorner(i)?.inverseMass ?? 0.04f;
                    wc.mass = inv > 0 ? Mathf.Clamp(1f / inv, 12f, 40f) : 25f;

                    // Apply suspension from defaults
                    var spring = physics.springDamperDefaults?.GetCorner(i);
                    if (spring != null)
                    {
                        var susp = wc.suspensionDistance;
                        wc.suspensionDistance = 0.25f;
                        var ss = wc.suspensionSpring;
                        ss.spring = spring.springStiffness;
                        ss.damper = (spring.dampingBump + spring.dampingRebound) * 0.5f; // Unity's damper is symmetric
                        ss.targetPosition = 0.5f;
                        wc.suspensionSpring = ss;
                    }

                    // Forward friction (simplified Pacejka-like)
                    var ff = wc.forwardFriction;
                    ff.extremumSlip = 0.4f;
                    ff.extremumValue = 1.2f;
                    ff.asymptoteSlip = 0.8f;
                    ff.asymptoteValue = 1.0f;
                    ff.stiffness = 2.2f; // multiplier, not a force: Unity default is 1
                    wc.forwardFriction = ff;

                    // Sideways friction
                    var sf = wc.sidewaysFriction;
                    sf.extremumSlip = 0.2f;
                    sf.extremumValue = 1.1f;
                    sf.asymptoteSlip = 0.5f;
                    sf.asymptoteValue = 0.9f;
                    sf.stiffness = 2.4f;
                    wc.sidewaysFriction = sf;
                }

                // Gear table: entries 3..8 are the forward gears, 1 is reverse. Entries 9..12 hold final-drive options stored as 1/ratio (0.205 = 4.875:1).
                var fwd = new System.Collections.Generic.List<float>();
                if (physics.drivetrain?.gearRatios != null)
                {
                    foreach (var g in physics.drivetrain.gearRatios)
                    {
                        if (!g.reverse && g.index >= 3 && g.index <= 8 && g.ratio > 0) fwd.Add(g.ratio);
                        if (g.index == 11 && g.ratio > 0) finalDrive = 1f / g.ratio;   // middle option
                    }
                }
                gearRatios = fwd.Count > 0 ? fwd.ToArray() : new float[] { 2.9f, 2.1f, 1.7f, 1.4f, 1.2f, 1.0f };
            }
            else
            {
                // Fallback defaults
                gearRatios = new float[] { 2.9f, 2.1f, 1.7f, 1.4f, 1.2f, 1.0f };
            }
        }

        void Update()
        {
            if (!playerControl) return;
            if (AlliantTower.GameMenu.Open || AlliantTower.GameHUD.BlocksGameplay)
            {
                throttle = steer = handbrake = 0f;
                brake = 0.5f;
                return;
            }

            float v = Input.GetAxis("Vertical");
            float fwdSpeed = rb != null ? Vector3.Dot(rb.linearVelocity, transform.forward) : 0f;
            reverse = v < -0.01f && fwdSpeed < 1.5f;                       // S reverses once stopped, brakes while rolling forward
            throttle = reverse ? -v : Mathf.Max(0f, v);
            brake = Input.GetKey(KeyCode.Space) ? 1f : (v < -0.01f && !reverse ? -v : 0f);
            steer = Input.GetAxis("Horizontal");
            handbrake = Input.GetKey(KeyCode.LeftShift) ? 1f : 0f;

            if (Input.GetKeyDown(KeyCode.X)) shiftUp = true;
            if (Input.GetKeyDown(KeyCode.Z)) shiftDown = true;
        }

        void FixedUpdate()
        {
            if (physics == null) return;
            clock += Time.fixedDeltaTime;

            // Steering
            float kmh = rb.linearVelocity.magnitude * 3.6f;
            if (!occupied)
            {
                throttle = steer = handbrake = 0;
                reverse = false;
                brake = kmh < 5 ? 1 : .06f;
            }
            float steerAngle = steer * physics.MaxSteeringDeg * Mathf.Lerp(1f, 0.12f, Mathf.Clamp01(kmh / 140f)); // less lock at speed
            for (int i = 0; i < 2 && i < wheels.Length; i++)
            {
                if (wheels[i] != null) wheels[i].steerAngle = steerAngle;
            }

            // Engine RPM from wheel speed
            float avgWheelRpm = 0;
            int drivenWheels = 0;
            bool isAwd = physics.drivetrain?.IsAwd ?? false;
            bool isRwd = physics.drivetrain?.IsRwd ?? false;

            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                bool driven = isAwd || (isRwd && i >= 2) || (!isRwd && i < 2);
                if (driven) { avgWheelRpm += wheels[i].rpm; drivenWheels++; }
            }
            if (drivenWheels > 0) avgWheelRpm /= drivenWheels;

            // Gear ratio (a bigger wheel turns slower and needs more torque for the same push)
            float finalDrive = this.finalDrive * radiusScale;
            if (autoGears && currentGear == 0 && throttle > 0.05f) currentGear = 1;
            float gearRatio = currentGear > 0 && currentGear <= gearRatios.Length
                ? gearRatios[currentGear - 1] : 1f;
            if (reverse) gearRatio = ReverseRatio;
            engineRpm = Mathf.Abs(avgWheelRpm) * gearRatio * finalDrive;
            if (currentGear == 0 && !reverse) engineRpm = physics.engine?.idleRpm ?? 1000f;
            // Clutch slip: the engine can rev above what the wheels allow when pulling away
            float slipRpm = throttle * 4500f;
            if (engineRpm < slipRpm) engineRpm = slipRpm;

            // Clamp RPM
            float rpmLimit = physics.engine?.rpmLimit ?? 8000f;
            engineRpm = Mathf.Clamp(engineRpm, physics.engine?.idleRpm ?? 800f, rpmLimit * 1.1f);

            // Torque from curve
            float torqueRatio = physics.GetTorqueRatio(engineRpm);
            float maxTorque = physics.engine?.maxTorqueNm ?? 400f;
            float engineTorque = torqueRatio * maxTorque * throttle;
            if (engineRpm >= rpmLimit) engineTorque = 0f;                      // rev limiter
            if (currentGear == 0 && !reverse) engineTorque = 0f;
            if (clock - lastShiftTime < (physics.drivetrain?.shift?.latency ?? 0.14f)) engineTorque *= 1f - (physics.engine?.torqueCut ?? 0.5f);

            // Apply motor torque to driven wheels
            float motorTorquePerWheel = engineTorque * gearRatio * finalDrive * 0.9f / Mathf.Max(drivenWheels, 1) * (reverse ? -1f : 1f);
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                bool driven = isAwd || (isRwd && i >= 2) || (!isRwd && i < 2);
                wheels[i].motorTorque = driven ? motorTorquePerWheel : 0f;

                // Brakes
                float brakeTorque = 0;
                if (brake > 0)
                {
                    float brakePressure = i < 2
                        ? (physics.defaultSetup?.brakePressureFront ?? 6000000f)
                        : (physics.defaultSetup?.brakePressureRear ?? 3500000f);
                    // Convert to torque: F = P * A, T = F * r_eff * mu
                    float pistonArea = i < 2
                        ? (physics.brakes?.frontCorner?.pistonArea ?? 0.005f)
                        : (physics.brakes?.rearCorner?.pistonArea ?? 0.003f);
                    float radiusEff = i < 2
                        ? (physics.brakes?.frontCorner?.radiusEff ?? 0.15f)
                        : (physics.brakes?.rearCorner?.radiusEff ?? 0.13f);
                    brakeTorque = brakePressure * brake * pistonArea * radiusEff * 0.445f;
                }
                // Handbrake (rear only)
                if (handbrake > 0 && i >= 2)
                {
                    float hbPressure = physics.drivetrain?.maxHandbrakePressure ?? 10000000f;
                    brakeTorque += hbPressure * handbrake * 0.003f * 0.13f * 0.35f;
                }
                wheels[i].brakeTorque = brakeTorque * radiusScale;
            }

            // Shifting
            if (autoGears && currentGear > 0 && !reverse && clock - lastShiftTime > 0.4f)
            {
                if (engineRpm > rpmLimit * 0.93f && currentGear < gearRatios.Length) shiftUp = true;
                else if (engineRpm < rpmLimit * 0.38f && currentGear > 1) shiftDown = true;
            }
            if (clock - lastShiftTime > 0.3f)
            {
                if (shiftUp && currentGear < gearRatios.Length)
                {
                    currentGear++;
                    lastShiftTime = clock;
                }
                else if (shiftDown && currentGear > 0)
                {
                    currentGear--;
                    lastShiftTime = clock;
                }
            }
            shiftUp = false;
            shiftDown = false;

            // Aerodynamic drag: F = 0.5 * rho * Cd * A * v^2, opposite to velocity
            float cdA = (physics.body?.dragCoefficient ?? 0.4f) * (physics.body?.frontalAreaM2 ?? 2f);
            Vector3 vel = rb.linearVelocity;
            rb.AddForce(-0.5f * 1.2f * cdA * vel.magnitude * vel);

            // Speed
            speedKmh = kmh;

            // Sync wheel meshes
            for (int i = 0; i < wheels.Length && i < wheelMeshes.Length; i++)
            {
                if (wheels[i] == null || wheelMeshes[i] == null) continue;
                Vector3 pos; Quaternion rot;
                wheels[i].GetWorldPose(out pos, out rot);
                wheelMeshes[i].SetPositionAndRotation(pos, rot);
            }
        }

        void OnValidate()
        {
            if (physics != null && TryGetComponent(out Rigidbody r))
            {
                r.mass = physics.body?.massKg ?? 1400f;
            }
        }
    }
}
