using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Drive mode: the walk-through camera chases the rally car. Tab switches between driving and the free-fly camera. R resets the car upright.
    /// </summary>
    public class CarChaseCamera : MonoBehaviour
    {
        public RallyCar car;
        public AlliantTower.FlyCamera fly;
        public bool driving = true;
        public float distance = 7.5f, height = 2.6f, follow = 5f;

        Vector3 lookAt;

        void Start() { Apply(); }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Tab)) { driving = !driving; Apply(); }
            if (driving && Input.GetKeyDown(KeyCode.R) && car != null)
            {
                var t = car.transform;
                t.SetPositionAndRotation(t.position + Vector3.up * 1.5f, Quaternion.Euler(0, t.eulerAngles.y, 0));
                var rb = car.GetComponent<Rigidbody>();
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }

        void Apply()
        {
            if (car != null) { car.playerControl = driving; if (!driving) { car.throttle = 0; car.steer = 0; car.brake = 1; car.handbrake = 0; car.reverse = false; } }
            if (fly != null)
            {
                bool was = fly.enabled;
                fly.enabled = !driving;
                if (!driving && !was) fly.SendMessage("Start");     // re-read yaw/pitch from where the chase camera left it
            }
        }

        void LateUpdate()
        {
            if (!driving || car == null || fly == null) return;
            var t = car.transform;
            var rb = car.GetComponent<Rigidbody>();
            // Swing behind the direction of travel when moving fast, behind the nose when slow
            Vector3 dir = t.forward;
            Vector3 v = rb.linearVelocity; v.y = 0;
            if (v.magnitude > 6f && Vector3.Dot(v.normalized, t.forward) > 0) dir = Vector3.Slerp(t.forward, v.normalized, 0.5f);
            Vector3 want = t.position - dir * distance + Vector3.up * height;
            lookAt = Vector3.Lerp(lookAt == Vector3.zero ? t.position : lookAt, t.position + Vector3.up * 1f + dir * 3f, Time.deltaTime * follow * 2f);
            var cam = fly.transform;
            cam.position = Vector3.Lerp(cam.position, want, 1f - Mathf.Exp(-follow * Time.deltaTime));
            cam.rotation = Quaternion.LookRotation(lookAt - cam.position);
        }
    }
}
