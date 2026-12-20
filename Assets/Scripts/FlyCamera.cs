using UnityEngine;

namespace AlliantTower
{
    public class FlyCamera : MonoBehaviour
    {
        public float speed = 25f, fastSpeed = 80f, lookSpeed = 2.5f;

        float yaw, pitch;

        void Start()
        {
            yaw = transform.eulerAngles.y;
            pitch = Mathf.DeltaAngle(0, transform.eulerAngles.x);
        }

        void Update()
        {
            if (GameMenu.Open || GameHUD.BlocksGameplay) return;
            if (Input.GetMouseButton(1))
            {
                yaw += Input.GetAxisRaw("Mouse X") * lookSpeed;
                pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * lookSpeed, -89f, 89f);
                transform.rotation = Quaternion.Euler(pitch, yaw, 0);
            }
            var move = new Vector3(Key(KeyCode.D) - Key(KeyCode.A), Key(KeyCode.E) - Key(KeyCode.Q), Key(KeyCode.W) - Key(KeyCode.S));
            float s = Input.GetKey(KeyCode.LeftShift) ? fastSpeed : speed;
            Vector3 p = transform.position + transform.rotation * move.normalized * (s * Time.unscaledDeltaTime);
            p.y = Mathf.Max(p.y, 1.7f);
            if (PlayableArea.Active) p = PlayableArea.Clamp(p, .5f);
            transform.position = p;
        }

        static float Key(KeyCode k) => Input.GetKey(k) ? 1f : 0f;
    }
}
