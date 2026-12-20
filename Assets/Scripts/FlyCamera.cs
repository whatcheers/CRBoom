using UnityEngine;
using CedarRally;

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
            var player = PlayerRegistry.LocalPlayer;
            var command = player && player.fly == this ? player.Command : LocalPlayerInput.Read(0);
            if (command.Zoom)
            {
                yaw += command.LookDelta.x * lookSpeed;
                pitch = Mathf.Clamp(pitch - command.LookDelta.y * lookSpeed, -89f, 89f);
                transform.rotation = Quaternion.Euler(pitch, yaw, 0);
            }
            var move = new Vector3(command.Move.x, command.Lift, command.Move.y);
            float s = command.Run ? fastSpeed : speed;
            Vector3 p = transform.position + transform.rotation * move.normalized * (s * Time.unscaledDeltaTime);
            p.y = Mathf.Max(p.y, 1.7f);
            if (PlayableArea.Active) p = PlayableArea.Clamp(p, .5f);
            transform.position = p;
        }
    }
}
