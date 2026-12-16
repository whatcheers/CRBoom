using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Drive mode: the walk-through camera chases the car the player is in. Player switches it on and off. R resets the car upright.
    /// Uses tight vertical tracking so jumps, crests, and landings convey real RBR weight and gravity.
    /// </summary>
    public class CarChaseCamera : MonoBehaviour
    {
        public RallyCar car;
        public AlliantTower.FlyCamera fly;
        public float distance = 6.2f, height = 2.15f, follow = 7.5f, verticalFollow = 16f;

        Vector3 lookAt;
        Vector3 smoothDir;

        void OnEnable()
        {
            lookAt = Vector3.zero;
            smoothDir = Vector3.zero;
        }

        Camera lens;
        float originalFov;
        int previousView = -1;
        bool previousLook;

        void OnDisable()
        {
            if (lens != null) lens.fieldOfView = originalFov;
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
            if (lens == null && fly.TryGetComponent(out lens)) originalFov = lens.fieldOfView;
            if (lens != null) lens.fieldOfView = cfg != null ? cfg.fov : originalFov;
            var view = (RbrControlsConfig.CameraView)car.CameraViewIndex;
            bool snap = previousView != car.CameraViewIndex || previousLook != car.IsLookingAside;
            previousLook = car.IsLookingAside;
            previousView = car.CameraViewIndex;
            float yaw = !car.IsLookingAside ? 0f : car.LookAngle == 0f ? 180f : car.LookAngle * 90f;
            if (view != RbrControlsConfig.CameraView.Chase && view != RbrControlsConfig.CameraView.Swingman)
            {
                Vector3 mount = view == RbrControlsConfig.CameraView.Bumper ? new Vector3(0, 0.24f, 2.35f)
                    : view == RbrControlsConfig.CameraView.Bonnet ? new Vector3(0, 0.86f, 0.95f)
                    : new Vector3(-0.32f, 0.94f, 0.18f);
                cam.SetPositionAndRotation(t.position + t.rotation * mount, t.rotation * Quaternion.Euler(3f, yaw, 0f));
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

            // Subtle speed pullback
            Vector3 direction = Quaternion.AngleAxis(yaw, Vector3.up) * smoothDir;
            float lift = cfg != null ? cfg.chaseHeight : height;
            if (view == RbrControlsConfig.CameraView.Swingman) lift += 3.5f;
            float dynDist = (cfg != null ? cfg.chaseDistance : distance) + Mathf.Clamp01(speed / 45f) * 1.1f;
            Vector3 want = t.position - direction * dynDist + Vector3.up * lift;

            if (snap || car.IsLookingAside) cam.position = want;
            Vector3 cur = cam.position;
            float horizAlpha = 1f - Mathf.Exp(-follow * 1.25f * dt);
            float vertAlpha = 1f - Mathf.Exp(-verticalFollow * dt);

            cam.position = new Vector3(
                Mathf.Lerp(cur.x, want.x, horizAlpha),
                Mathf.Lerp(cur.y, want.y, vertAlpha),
                Mathf.Lerp(cur.z, want.z, horizAlpha));

            Vector3 wantLook = t.position + Vector3.up * 0.95f + direction * 3.5f;
            lookAt = snap || car.IsLookingAside || lookAt == Vector3.zero
                ? wantLook
                : Vector3.Lerp(lookAt, wantLook, 1f - Mathf.Exp(-14f * dt));
            cam.rotation = Quaternion.LookRotation(lookAt - cam.position);
        }
    }
}
