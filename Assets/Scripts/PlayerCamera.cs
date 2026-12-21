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
        float usualView, zoom, tumbleView;

        Player player;
        Vector3 pivot;

        void Awake()
        {
            player = GetComponent<Player>();
            Yaw = transform.eulerAngles.y;
            pivot = transform.position + Vector3.up * height;
            cameraReach = distance;
            if (!player.IsLocal) return;
            lens = player.fly.GetComponentInChildren<Camera>();
            usualView = lens.fieldOfView;
        }

        void OnDisable()
        {
            zoom = 0;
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
        }

        Player watching;

        Player Subject()
        {
            if (!player.Eliminated || HighWater.Status(player.PlayerId) == 1 && player.OutSeconds < 1.4f)
                return player;
            bool cycle = !GameMenu.Open && Input.GetKeyDown(KeyCode.Space);
            if (!cycle && watching && !watching.Eliminated) return watching;
            Player first = null, next = null;
            foreach (var other in PlayerRegistry.ConnectedPlayers)
            {
                if (!other || other.Eliminated) continue;
                if (!first || other.PlayerId < first.PlayerId) first = other;
                if (watching && other.PlayerId > watching.PlayerId && (!next || other.PlayerId < next.PlayerId))
                    next = other;
            }
            watching = next ? next : first;
            return watching ? watching : player;
        }

        void LateUpdate()
        {
            if (!player.IsLocal) return;
            var subject = Subject();
            if (subject != player)
            {
                Yaw = subject.transform.eulerAngles.y;
                Pitch = 14;
            }
            bool down = subject.Now == Player.State.Down;
            bool splatted = subject.Now == Player.State.Splatted;
            zoom = Mathf.MoveTowards(zoom, Zoomed && !down && !splatted ? 1 : 0, Time.deltaTime * 6);
            lens.fieldOfView = usualView * Mathf.Lerp(1, zoomView, zoom);
            tumbleView = Mathf.MoveTowards(tumbleView, (player.Tumbling || player.Latched) ? 1 : 0, Time.deltaTime * 4);
            Vector3 at = subject.Position + Vector3.up * (splatted ? 0.45f : down ? .7f * (1 - tumbleView) : height);
            // Sideways at once, up and down softly: kerbs and rubble should not jolt the view
            float soft = 1 - Mathf.Exp(-14 * Time.deltaTime);
            bool far = down || splatted || new Vector2(at.x - pivot.x, at.z - pivot.z).sqrMagnitude > .25f;
            pivot = far ? Vector3.Lerp(pivot, at, soft) : new Vector3(at.x, Mathf.Lerp(pivot.y, at.y, soft), at.z);

            var turn = Quaternion.Euler(Pitch, Yaw, 0);
            // Centre the sight over the feet when looking straight down or splatted.
            float offset = splatted ? 0f : shoulder * Mathf.InverseLerp(89, 65, Pitch) * (1 - tumbleView);
            Vector3 side = pivot + turn * Vector3.right * Free(pivot, turn * Vector3.right, offset);
            float baseDist = splatted ? distance + 0.8f : distance + 1.4f * tumbleView;
            float room = Free(side, turn * Vector3.back, Mathf.Lerp(baseDist, zoomDistance, zoom));
            cameraReach = room < Reach ? room : Mathf.Lerp(Reach, room, 1 - Mathf.Exp(-5 * Time.deltaTime));   // in at once, out slowly
            player.fly.transform.SetPositionAndRotation(side + turn * Vector3.back * Reach, turn);
        }

        static float Free(Vector3 from, Vector3 way, float want) =>
            Physics.SphereCast(from, Thickness, way, out var hit, want, Player.World, QueryTriggerInteraction.Ignore) ? hit.distance : want;
    }
}
