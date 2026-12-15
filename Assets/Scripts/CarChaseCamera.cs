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

        void Update()
        {
            if (AlliantTower.GameMenu.Open || AlliantTower.GameHUD.BlocksGameplay) return;
            if (Input.GetKeyDown(KeyCode.R) && car != null)
            {
                var t = car.transform;
                t.SetPositionAndRotation(t.position + Vector3.up * 1.2f, Quaternion.Euler(0, t.eulerAngles.y, 0));
                var rb = car.GetComponent<Rigidbody>();
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                car.ResetState();
            }
        }

        void LateUpdate()
        {
            if (car == null || fly == null) return;
            float dt = Time.deltaTime;
            var t = car.transform;
            var rb = car.GetComponent<Rigidbody>();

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
            float dynDist = distance + Mathf.Clamp01(speed / 45f) * 1.1f;
            Vector3 want = t.position - smoothDir * dynDist + Vector3.up * height;

            var cam = fly.transform;
            Vector3 cur = cam.position;
            float horizAlpha = 1f - Mathf.Exp(-follow * 1.25f * dt);
            float vertAlpha = 1f - Mathf.Exp(-verticalFollow * dt);

            cam.position = new Vector3(
                Mathf.Lerp(cur.x, want.x, horizAlpha),
                Mathf.Lerp(cur.y, want.y, vertAlpha),
                Mathf.Lerp(cur.z, want.z, horizAlpha));

            Vector3 wantLook = t.position + Vector3.up * 0.95f + smoothDir * 3.5f;
            lookAt = lookAt == Vector3.zero
                ? wantLook
                : Vector3.Lerp(lookAt, wantLook, 1f - Mathf.Exp(-14f * dt));
            cam.rotation = Quaternion.LookRotation(lookAt - cam.position);
        }
    }
}
