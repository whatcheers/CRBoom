using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Looks over the player's right shoulder. It moves the fly rig, so camera shake and the ears on it keep working.</summary>
    [DefaultExecutionOrder(50)]
    public class PlayerCamera : MonoBehaviour
    {
        public float distance = 3.2f, height = 1.55f, shoulder = .5f, lookSpeed = 2.2f;

        const float Thickness = .25f;

        public float Yaw { get; set; }
        public float Pitch { get; set; } = 8;
        /// <summary>How far in front of the camera he is: a charge never sticks to something behind his back.</summary>
        public float Reach { get; private set; }

        Player player;
        Vector3 pivot;

        void Awake()
        {
            player = GetComponent<Player>();
            Yaw = transform.eulerAngles.y;
            pivot = transform.position + Vector3.up * height;
            Reach = distance;
        }

        public void Face(float yaw)
        {
            Yaw = yaw;
            Pitch = 8;
            pivot = transform.position + Vector3.up * height;
        }

        void Update()
        {
            if (GameMenu.Open || !player.keyboard) return;
            Yaw += Input.GetAxisRaw("Mouse X") * lookSpeed;
            Pitch = Mathf.Clamp(Pitch - Input.GetAxisRaw("Mouse Y") * lookSpeed, -70, 75);
        }

        void LateUpdate()
        {
            bool down = player.Now == Player.State.Down;
            Vector3 at = player.Position + Vector3.up * (down ? .7f : height);
            // Sideways at once, up and down softly: kerbs and rubble should not jolt the view
            float soft = 1 - Mathf.Exp(-14 * Time.deltaTime);
            bool far = down || new Vector2(at.x - pivot.x, at.z - pivot.z).sqrMagnitude > .25f;
            pivot = far ? Vector3.Lerp(pivot, at, soft) : new Vector3(at.x, Mathf.Lerp(pivot.y, at.y, soft), at.z);

            var turn = Quaternion.Euler(Pitch, Yaw, 0);
            Vector3 side = pivot + turn * Vector3.right * Free(pivot, turn * Vector3.right, shoulder);
            float room = Free(side, turn * Vector3.back, distance);
            Reach = room < Reach ? room : Mathf.Lerp(Reach, room, 1 - Mathf.Exp(-5 * Time.deltaTime));   // in at once, out slowly
            player.fly.transform.SetPositionAndRotation(side + turn * Vector3.back * Reach, turn);
        }

        static float Free(Vector3 from, Vector3 way, float want) =>
            Physics.SphereCast(from, Thickness, way, out var hit, want, Player.World, QueryTriggerInteraction.Ignore) ? hit.distance : want;
    }
}
