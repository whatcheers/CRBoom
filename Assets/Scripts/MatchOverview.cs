using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// When a match ends the view pulls back over the city, so everybody can look round at what they did to it, and then comes back.
    /// It lies over whatever camera is in use. Each machine does this for itself.
    /// </summary>
    [DefaultExecutionOrder(55)]                                                   // after the player's and the car's camera
    public sealed class MatchOverview : MonoBehaviour
    {
        public const float Lasts = 15f;
        const float Out = 2.5f, Back = 1.2f;                                      // s
        const float Drift = 5f, Pan = 90f;                                        // degrees a second until the mouse moves; m a second
        const float Nearest = 50f, Farthest = 420f, Clearance = 8f;               // m

        static MatchOverview current;
        Vector3 focus, hits;
        int count;
        float yaw, pitch, distance, left, share;
        bool on, was, touched;

        /// <summary>The city is on show and nobody has the controls.</summary>
        public static bool Active => current && current.on;
        public static float Left => Active ? Mathf.Max(0, current.left) : 0;

        void OnEnable() => current = this;
        void OnDisable() { if (current == this) current = null; }

        /// <summary>Something blew up here: that is where to look.</summary>
        internal static void Note(Vector3 at)
        {
            if (!current || !Match.Active) return;
            current.hits += at;
            current.count++;
        }

        void Update()
        {
            bool over = Match.Over;
            if (over && !was) Begin();
            if (Match.Active && !over && was) { on = false; share = 0; hits = Vector3.zero; count = 0; }
            was = over;
            if (!on) return;
            left -= Time.unscaledDeltaTime;
            if (left <= 0 || !GameMenu.Open && Input.GetKeyDown(KeyCode.Space)) { on = false; return; }
            if (GameMenu.Open) return;
            var input = LocalPlayerInput.Read(0);
            if (input.LookDelta.sqrMagnitude > .01f) touched = true;
            yaw += input.LookDelta.x * 2.2f + (touched ? 0 : Drift * Time.unscaledDeltaTime);
            pitch = Mathf.Clamp(pitch - input.LookDelta.y * 2.2f, 12, 88);
            distance = Mathf.Clamp(distance * Mathf.Pow(.88f, Input.mouseScrollDelta.y), Nearest, Farthest);
            Vector3 move = Quaternion.Euler(0, yaw, 0) * new Vector3(input.Move.x, 0, input.Move.y);
            focus = PlayableArea.Clamp(focus + move * (Pan * (input.Run ? 2 : 1) * Time.unscaledDeltaTime), 5);
        }

        void Begin()
        {
            var me = Player.Instance;
            if (!me || !me.fly || me.Flying) return;
            focus = count > 0 ? hits / count : me.DowntownStart;
            focus.y = me.DowntownStart.y;
            yaw = me.fly.transform.eulerAngles.y;
            pitch = 38;
            distance = 230;
            left = Lasts + Out;
            touched = false;
            on = true;
        }

        void LateUpdate()
        {
            var me = Player.Instance;
            share = Mathf.MoveTowards(share, on ? 1 : 0, Time.unscaledDeltaTime / (on ? Out : Back));
            if (share <= 0 || !me || !me.fly) return;
            var rig = me.fly.transform;
            var turn = Quaternion.Euler(pitch, yaw, 0);
            Vector3 at = focus + turn * Vector3.back * distance;
            // Over whatever stands there
            if (Physics.Raycast(new Vector3(at.x, 400, at.z), Vector3.down, out var roof, 420, Player.World, QueryTriggerInteraction.Ignore))
                at.y = Mathf.Max(at.y, roof.point.y + Clearance);
            float k = Mathf.SmoothStep(0, 1, share);
            Vector3 way = Vector3.Lerp(rig.position, at, k) + Vector3.up * (Mathf.Sin(k * Mathf.PI) * 40);   // up first, over the roofs
            rig.SetPositionAndRotation(way, Quaternion.Slerp(rig.rotation, turn, k));
        }
    }
}
