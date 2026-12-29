using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Looks over the player's right shoulder. It moves the fly rig, so camera shake and the ears on it keep working.</summary>
    [DefaultExecutionOrder(50)]
    public class PlayerCamera : MonoBehaviour
    {
        public float distance = 3.2f, height = 1.47f, shoulder = .5f, lookSpeed = 2.2f;

        const float Thickness = .25f;
        const float FirstPersonSnap = 0.75f, MinThirdPerson = 1.15f, MaxDistance = 6.5f, FirstPersonHeight = 1.56f, WheelStep = 0.84f;

        public bool FirstPerson { get; private set; }
        public bool WantsFirstPerson => targetDistance <= 0f;

        internal void SetFirstPersonMode(bool on)
        {
            if (on) { targetDistance = 0f; userDistance = 0f; }
            else if (targetDistance < FirstPersonSnap) { targetDistance = distance; userDistance = distance; }
        }

        public float Yaw { get; set; }
        public float Pitch { get; set; } = 8;
        /// <summary>How far in front of the camera he is: a charge never sticks to something behind his back.</summary>
        // A remote eye is already at the avatar, without a chase-camera offset.
        public float Reach => player && player.IsLocal ? cameraReach : 0f;
        float cameraReach;

        public float zoomDistance = 1.5f, zoomView = .55f;                        // while aiming: m behind him, and the share of the usual field of view
        /// <summary>Weapons sets this while he takes aim.</summary>
        public bool Zoomed { get; set; }
        /// <summary>Where the view is from and which way it points, without the shaking.</summary>
        public Vector3 Eye => player.Flying ? player.FlightPosition : player.IsLocal ? player.fly.transform.position : player.Position + Vector3.up * height;
        public Vector3 Look => player.IsLocal ? player.fly.transform.forward : Quaternion.Euler(Pitch, Yaw, 0) * Vector3.forward;

        Camera lens;
        float usualView, zoom, tumbleView, targetDistance, userDistance;

        Player player;
        Vector3 pivot;

        void Awake()
        {
            player = GetComponent<Player>();
            Yaw = transform.eulerAngles.y;
            pivot = transform.position + Vector3.up * height;
            targetDistance = userDistance = cameraReach = distance;
            if (!player.IsLocal) return;
            lens = player.fly.GetComponentInChildren<Camera>();
            usualView = lens.fieldOfView;
        }

        void OnDisable()
        {
            zoom = 0;
            FirstPerson = false;
            if (player && player.IsLocal) player.SetFirstPerson(false);
            if (lens && player && player.IsLocal) lens.fieldOfView = usualView;
        }

        public void Face(float yaw)
        {
            Yaw = yaw;
            Pitch = 8;
            pivot = transform.position + Vector3.up * height;
        }

        void Update()
        {
            var look = player.Command.LookDelta;
            float turn = lookSpeed * Mathf.Lerp(1, zoomView, zoom);
            Yaw += look.x * turn;
            Pitch = Mathf.Clamp(Pitch - look.y * turn, -70, 89);

            if (player.IsLocal && player.keyboard && !GameMenu.Open && !GameHUD.BlocksGameplay && !player.Flying && player.Now == Player.State.OnFoot)
            {
                float wheel = Input.mouseScrollDelta.y;
                if (wheel > 0f)
                {
                    if (targetDistance > 0f)
                    {
                        targetDistance *= Mathf.Pow(WheelStep, wheel);
                        if (targetDistance < FirstPersonSnap) targetDistance = 0f;
                    }
                }
                else if (wheel < 0f)
                {
                    if (targetDistance < FirstPersonSnap) targetDistance = MinThirdPerson;
                    else targetDistance = Mathf.Clamp(targetDistance * Mathf.Pow(WheelStep, wheel), MinThirdPerson, MaxDistance);
                }
            }
        }

        void LateUpdate()
        {
            if (!player.IsLocal) return;
            bool down = player.Now == Player.State.Down;
            bool splatted = player.Now == Player.State.Splatted;
            zoom = Mathf.MoveTowards(zoom, Zoomed && !down && !splatted ? 1 : 0, Time.deltaTime * 6);
            lens.fieldOfView = usualView * Mathf.Lerp(1, zoomView, zoom);
            tumbleView = Mathf.MoveTowards(tumbleView, (player.Tumbling || player.Latched) ? 1 : 0, Time.deltaTime * 4);

            userDistance = Mathf.Lerp(userDistance, targetDistance, 1f - Mathf.Exp(-14f * Time.deltaTime));
            if (targetDistance <= 0f && userDistance < 0.05f) userDistance = 0f;
            bool canFp = !Campaign.Watching && !down && !splatted && tumbleView < 0.1f && !player.Flying && player.Now == Player.State.OnFoot;
            float fp = canFp ? Mathf.InverseLerp(FirstPersonSnap, 0.05f, userDistance) : 0f;
            FirstPerson = canFp && userDistance < 0.25f;
            player.SetFirstPerson(FirstPerson);

            float standHeight = Mathf.Lerp(height, FirstPersonHeight, fp);
            Vector3 at = player.Position + Vector3.up * (player.Boned ? 1.1f : splatted ? 0.45f : down ? .7f * (1 - tumbleView) : standHeight);
            // Sideways at once, up and down softly: kerbs and rubble should not jolt the view
            float soft = 1 - Mathf.Exp(-14 * Time.deltaTime);
            bool far = down || splatted || new Vector2(at.x - pivot.x, at.z - pivot.z).sqrMagnitude > .25f;
            pivot = far ? Vector3.Lerp(pivot, at, soft) : new Vector3(at.x, Mathf.Lerp(pivot.y, at.y, soft), at.z);

            var turn = Quaternion.Euler(Pitch, Yaw, 0);
            // Centre the sight over the feet when looking straight down, splatted, or zoomed into first person.
            float offset = (splatted ? 0f : shoulder * Mathf.InverseLerp(89, 65, Pitch) * (1 - tumbleView)) * (1f - fp);
            Vector3 side = pivot + turn * Vector3.right * Free(pivot, turn * Vector3.right, offset);
            float baseDist = splatted ? distance + 0.8f : Mathf.Lerp(userDistance, distance, tumbleView) + 1.4f * tumbleView;
            float wantDist = FirstPerson ? 0f : Mathf.Lerp(baseDist, Mathf.Min(baseDist, zoomDistance), zoom);
            float room = wantDist > 0.001f ? Free(side, turn * Vector3.back, wantDist) : 0f;
            cameraReach = room < Reach ? room : Mathf.Lerp(Reach, room, 1 - Mathf.Exp(-5 * Time.deltaTime));   // in at once, out slowly
            if (FirstPerson) cameraReach = 0f;
            player.fly.transform.SetPositionAndRotation(side + turn * Vector3.back * Reach, turn);
        }

        static float Free(Vector3 from, Vector3 way, float want) =>
            Physics.SphereCast(from, Thickness, way, out var hit, want, Player.World, QueryTriggerInteraction.Ignore) ? hit.distance : want;
    }
}
