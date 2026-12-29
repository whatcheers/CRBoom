using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Drive mode: the walk-through camera chases the car the player is in. Player switches it on and off. R resets the car upright.
    /// The mouse looks around, the wheel moves the view in and out. It turns back behind the car a moment after the mouse is let go.
    /// Uses tight vertical tracking so jumps, crests, and landings convey real RBR weight and gravity.
    /// </summary>
    public class CarChaseCamera : MonoBehaviour
    {
        public RallyCar car;
        /// <summary>He sits beside the driver: the view is from that seat, and stays where he turns it.</summary>
        [System.NonSerialized] public bool passenger;
        public AlliantTower.FlyCamera fly;
        public float distance = 6.2f, height = 2.15f, follow = 7.5f, verticalFollow = 16f;

        Vector3 lookAt;
        Vector3 smoothDir;

        const float LookSpeed = 2.2f, LookBackAfter = 2.5f, LookBackSpeed = 3;    // degrees a mouse step as on foot; s; m/s the car must do
        const float FirstPersonSnap = .42f, Nearest = .50f, Farthest = 4f, WheelStep = .86f, CockpitNearClip = .08f; // zoom: shares of the usual distance
        const float Lowest = 4, Highest = 80, UpMost = 55, Thick = .3f;           // degrees over the car, degrees up into the sky, m
        /// <summary>True when zoomed into first-person cockpit view.</summary>
        public bool FirstPerson { get; private set; }
        /// <summary>How far the mouse has turned the view away from the usual one, in degrees: x round the car, y over it.</summary>
        public Vector2 Turned { get; private set; }
        /// <summary>The distance as a share of the usual one.</summary>
        public float Zoom { get; private set; } = 1;
        float zoomTo = 1, lookedAt = -99;
        RbrControlsConfig.CameraView thirdPersonView = RbrControlsConfig.CameraView.Chase;
        bool? passengerFirstPerson;
        Vector3 basePos;                                                          // where the camera would be if the mouse had not moved
        bool started;
        static readonly RaycastHit[] behind = new RaycastHit[16];

        internal void SetPassengerFirstPerson(bool? on) => passengerFirstPerson = on;

        RbrControlsConfig.CameraView EffectiveView()
        {
            if (!car) return RbrControlsConfig.CameraView.Chase;
            if (passenger)
            {
                bool fp = passengerFirstPerson ?? !car.Story;
                return fp ? RbrControlsConfig.CameraView.Cockpit : RbrControlsConfig.CameraView.Chase;
            }
            return (RbrControlsConfig.CameraView)car.CameraViewIndex;
        }

        static Vector3 CockpitMount(RallyCar c, bool isPassenger)
        {
            if (c.TryGetComponent<AudiE2>(out var audi))
                return audi.Mount(RbrControlsConfig.CameraView.Cockpit, isPassenger);
            Vector3 hip = c.DriverHip;
            if (isPassenger) hip.x = -hip.x;
            bool impreza = c.parkedCarIndex < 0 && !c.transform.Find("Model/Seat");
            if (impreza)
                return new Vector3(hip.x, hip.y + 0.68f, hip.z + 0.34f);
            float eyeY = hip.y + 0.62f;
            float roof = c.RoofOverSeat;
            if (!float.IsPositiveInfinity(roof) && roof > hip.y + 0.72f)
                eyeY = Mathf.Min(eyeY, roof - 0.14f);
            return new Vector3(hip.x, eyeY, hip.z + 0.14f);
        }

        /// <summary>Mouse and wheel, or a test in their place.</summary>
        public void LookAround(Vector2 mouse, float wheel)
        {
            var view = EffectiveView();
            if (mouse != Vector2.zero)
            {
                float speed = LookSpeed * (view == RbrControlsConfig.CameraView.Cockpit ? 1f : Mathf.Min(1, Mathf.Lerp(.4f, 1, Zoom)));
                Turned = new Vector2(Mathf.DeltaAngle(0, Turned.x + mouse.x * speed), Mathf.Clamp(Turned.y - mouse.y * speed, -90, 80));
                lookedAt = Time.time;
            }
            if (wheel != 0f && car)
            {
                var player = Player.Instance;
                var pc = player ? player.GetComponent<PlayerCamera>() : null;
                if (view == RbrControlsConfig.CameraView.Chase || view == RbrControlsConfig.CameraView.Swingman)
                {
                    if (wheel > 0f)
                    {
                        zoomTo *= Mathf.Pow(WheelStep, wheel);
                        if (zoomTo < FirstPersonSnap)
                        {
                            thirdPersonView = view;
                            if (passenger) passengerFirstPerson = true;
                            else car.SetCameraView(RbrControlsConfig.CameraView.Cockpit);
                            zoomTo = Zoom = 1f;
                            if (pc) pc.SetFirstPersonMode(true);
                        }
                    }
                    else
                    {
                        zoomTo = Mathf.Clamp(zoomTo * Mathf.Pow(WheelStep, wheel), Nearest, Farthest);
                    }
                }
                else if (view == RbrControlsConfig.CameraView.Cockpit)
                {
                    if (wheel < 0f)
                    {
                        if (passenger) passengerFirstPerson = false;
                        else car.SetCameraView(thirdPersonView);
                        zoomTo = Zoom = Nearest;
                        if (pc) pc.SetFirstPersonMode(false);
                    }
                }
                else
                {
                    zoomTo = Mathf.Clamp(zoomTo * Mathf.Pow(WheelStep, wheel), Nearest, 1f);
                }
            }
        }

        void Update()
        {
            var player = Player.Instance;
            if (!car || !player || !player.keyboard || AlliantTower.GameMenu.Open || AlliantTower.GameHUD.BlocksGameplay) return;
            LookAround(player.Command.LookDelta, Input.mouseScrollDelta.y);
        }

        void OnEnable()
        {
            Turned = Vector2.zero;
            started = false;
            lookAt = Vector3.zero;
            smoothDir = Vector3.zero;
            thirdPersonView = RbrControlsConfig.CameraView.Chase;
            zoomTo = Zoom = 1f;
        }

        Camera lens;
        float originalFov, originalNearClip;
        int previousView = -1;
        bool previousLook;

        void OnDisable()
        {
            FirstPerson = false;
            passengerFirstPerson = null;
            var player = Player.Instance;
            if (player && player.IsLocal) player.SetFirstPerson(false);
            if (lens != null) { lens.fieldOfView = originalFov; lens.nearClipPlane = originalNearClip; }
            lens = null;
            previousView = -1;
        }

        void LateUpdate()
        {
            if (car == null || fly == null) return;
            float dt = Time.deltaTime;
            var t = car.transform;
            var rb = car.GetComponent<Rigidbody>();

            var cfg = car.controls;
            var cam = fly.transform;
            if (lens == null)
            {
                lens = fly.GetComponentInChildren<Camera>();
                if (lens != null) { originalFov = lens.fieldOfView; originalNearClip = lens.nearClipPlane; }
            }
            // Beside another player he looks out of the window; driven by the story he sees the drive
            var view = EffectiveView();
            int viewKey = (int)view;
            bool snap = previousView != viewKey || previousLook != car.IsLookingAside;
            if (snap && view == RbrControlsConfig.CameraView.Cockpit) zoomTo = Zoom = 1f;
            previousLook = car.IsLookingAside;
            previousView = viewKey;
            bool fp = !Campaign.Watching && view == RbrControlsConfig.CameraView.Cockpit;
            FirstPerson = fp;
            var localPlayer = Player.Instance;
            if (localPlayer && localPlayer.IsLocal) localPlayer.SetFirstPerson(fp);
            if (lens != null)
            {
                lens.fieldOfView = cfg != null ? cfg.fov : originalFov;
                lens.nearClipPlane = fp ? Mathf.Min(originalNearClip, CockpitNearClip) : originalNearClip;
            }
            Zoom = Mathf.Lerp(Zoom, zoomTo, 1 - Mathf.Exp(-12 * dt));
            if (!passenger && Time.time > lookedAt + LookBackAfter && rb.linearVelocity.sqrMagnitude > LookBackSpeed * LookBackSpeed)
                Turned *= Mathf.Exp(-3 * dt);
            float yaw = passenger || !car.IsLookingAside ? 0f : car.LookAngle == 0f ? 180f : car.LookAngle * 90f;
            Vector3 vb = car.vehicleBounds;
            float lenExtra = Mathf.Max(0f, vb.z - 4.35f);
            float hExtra = Mathf.Max(0f, vb.y - 1.40f);
            if (view != RbrControlsConfig.CameraView.Chase && view != RbrControlsConfig.CameraView.Swingman)
            {
                Vector3 mount;
                if (view == RbrControlsConfig.CameraView.Cockpit)
                    mount = CockpitMount(car, passenger);
                else if (car.TryGetComponent<AudiE2>(out var audi))
                    mount = audi.Mount(view, passenger);
                else if (view == RbrControlsConfig.CameraView.Bumper)
                    mount = new Vector3(0, 0.24f + hExtra * 0.12f, vb.z * 0.5f + 0.175f);
                else
                    mount = new Vector3(0, 0.86f + hExtra * 0.45f, vb.z * 0.22f);
                cam.SetPositionAndRotation(t.position + t.rotation * mount, t.rotation * Quaternion.Euler(Mathf.Clamp(3f + Turned.y, -80, 60), yaw + Turned.x, 0f));
                if (lens && view != RbrControlsConfig.CameraView.Cockpit) lens.fieldOfView *= Mathf.Clamp(Zoom, .35f, 1);
                started = false;
                return;
            }

            // Flatten forward direction so pitch on jumps/braking doesn't swing camera wildly
            Vector3 flatFwd = t.forward;
            flatFwd.y = 0f;
            if (flatFwd.sqrMagnitude < 1e-4f) flatFwd = Vector3.forward;
            flatFwd.Normalize();

            // Swing smoothly behind direction of travel when sliding/moving fast
            Vector3 v = rb.linearVelocity;
            Vector3 vFlat = new Vector3(v.x, 0f, v.z);
            float speed = vFlat.magnitude;
            Vector3 targetDir = flatFwd;
            if (speed > 4.5f && Vector3.Dot(vFlat.normalized, flatFwd) > 0.1f)
                targetDir = Vector3.Slerp(flatFwd, vFlat.normalized, Mathf.Clamp01((speed - 4.5f) / 14f) * 0.55f);

            if (smoothDir == Vector3.zero) smoothDir = targetDir;
            smoothDir = Vector3.Slerp(smoothDir, targetDir, 1f - Mathf.Exp(-follow * dt)).normalized;

            // Subtle speed pullback + vehicle-size scaling (zero change for Impreza baseline)
            Vector3 direction = Quaternion.AngleAxis(yaw, Vector3.up) * smoothDir;
            float lift = (cfg != null ? cfg.chaseHeight : height) + hExtra * 0.95f;
            if (view == RbrControlsConfig.CameraView.Swingman) lift += 3.5f;
            float dynDist = (cfg != null ? cfg.chaseDistance : distance) + lenExtra * 0.75f + hExtra * 0.5f + Mathf.Clamp01(speed / 45f) * 1.1f;
            Vector3 want = t.position - direction * dynDist + Vector3.up * lift;
            Vector3 aside = Vector3.zero;
            if (Campaign.Load && Campaign.Load.gameObject == car.gameObject)      // past the tall package, or he sees nothing of the road
            {
                aside = Vector3.Cross(Vector3.up, direction) * 2.6f;
                want += aside - direction * 2 + Vector3.up * .9f;
            }

            if (!started) { basePos = cam.position; started = true; }
            if (snap || car.IsLookingAside) basePos = want;
            Vector3 cur = basePos;
            float horizAlpha = 1f - Mathf.Exp(-follow * 1.25f * dt);
            float vertAlpha = 1f - Mathf.Exp(-verticalFollow * dt);

            basePos = new Vector3(
                Mathf.Lerp(cur.x, want.x, horizAlpha),
                Mathf.Lerp(cur.y, want.y, vertAlpha),
                Mathf.Lerp(cur.z, want.z, horizAlpha));

            float lookLift = 0.95f + hExtra * 0.55f;
            Vector3 wantLook = t.position + Vector3.up * lookLift + direction * 3.5f + aside * .8f;
            lookAt = snap || car.IsLookingAside || lookAt == Vector3.zero
                ? wantLook
                : Vector3.Lerp(lookAt, wantLook, 1f - Mathf.Exp(-14f * dt));
            var rotation = Quaternion.LookRotation(lookAt - basePos);

            // The mouse and the wheel turn all that round the car
            Vector3 middle = t.position + Vector3.up * lookLift;
            Vector3 off = Quaternion.AngleAxis(Turned.x, Vector3.up) * (basePos - middle);
            rotation = Quaternion.AngleAxis(Turned.x, Vector3.up) * rotation;
            float over = Mathf.Asin(Mathf.Clamp(off.y / Mathf.Max(off.magnitude, .01f), -1, 1)) * Mathf.Rad2Deg;
            float wanted = over + Turned.y, to = Turned.y == 0 ? over : Mathf.Clamp(wanted, Mathf.Min(over, Lowest), Mathf.Max(over, Highest));
            Vector3 right = Vector3.Cross(Vector3.up, new Vector3(-off.x, 0, -off.z)).normalized;
            var tilt = Quaternion.AngleAxis(to - over, right);
            off = tilt * off * Zoom;
            rotation = Quaternion.AngleAxis(Mathf.Clamp(wanted - to, -UpMost, 0), right) * tilt * rotation;   // no lower than the road: from there it looks up
            if (Turned.sqrMagnitude > 1 || Zoom > 1.05f) off = Free(middle, off);
            cam.SetPositionAndRotation(middle + off, rotation);
        }

        // Short of a wall or the ground between the car and the view
        Vector3 Free(Vector3 middle, Vector3 off)
        {
            float far = off.magnitude, free = far;
            int count = Physics.SphereCastNonAlloc(middle, Thick, off / far, behind, far, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (behind[i].distance > 0 && behind[i].distance < free && !behind[i].rigidbody) free = behind[i].distance;
            return off * (free / far);
        }
    }
}
