using System.Collections.Generic;
using AlliantTower;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    public sealed class MultiplayerHUD : MonoBehaviour
    {
        readonly string Channel = SessionManager.Channel("cr.travel");
        static MultiplayerHUD active;
        NetworkManager net;
        readonly Dictionary<ulong, float> lastTravel = new();
        string notice;
        float until;
        GUIStyle label;
        readonly HashSet<ulong> present = new();
        readonly List<ulong> departed = new();
        static string NameOf(ulong id) => id == 0 ? "Host" : $"Player {id + 1}";
        static Color Tint(ulong id) => Color.HSVToRGB((id * .618034f + .47f) % 1, .62f, 1);
        static Vector3 Location(Player p) => p.Flying ? p.FlightPosition : p.Position;
        static string Activity(Player p) => p.Flying ? "Flying" : p.Car ? "Driving" :
            p.Now == Player.State.Artillery ? "Artillery" : p.Tumbling ? "Tumbling" :
            p.Now == Player.State.Down ? "Recovering" : p.Climbing ? "Climbing" : "On foot";

        public void Initialize(NetworkManager manager)
        {
            active = this;
            net = manager;
            net.CustomMessagingManager.RegisterNamedMessageHandler(Channel, Travel);
        }

        void OnDestroy()
        {
            if (active == this) active = null;
            if (net) net.CustomMessagingManager?.UnregisterNamedMessageHandler(Channel);
        }

        void Notify(string text)
        {
            notice = text;
            until = Time.unscaledTime + 3;
        }

        void Update()
        {
            if (!net || !net.IsConnectedClient) return;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
                if (p && !p.IsLocal && present.Add(p.PlayerId)) Notify(NameOf(p.PlayerId) + " joined");
            departed.Clear();
            foreach (var id in present) if (!PlayerRegistry.LookupPlayer(id)) departed.Add(id);
            foreach (var id in departed)
            {
                present.Remove(id);
                lastTravel.Remove(id);
                Notify(NameOf(id) + " left");
            }
        }

        public static bool Request(Vector3 at, float yaw)
        {
            if (!active || !active.net || !active.net.IsConnectedClient || !SessionManager.AllowTravel) return false;
            using var writer = new FastBufferWriter(16, Allocator.Temp);
            writer.WriteValueSafe(new Vector3(at.x, yaw, at.z));
            active.net.CustomMessagingManager.SendNamedMessage(active.Channel, NetworkManager.ServerClientId, writer);
            return true;
        }

        void Travel(ulong sender, FastBufferReader reader)
        {
            if (reader.Length - reader.Position != 12) return;
            reader.ReadValueSafe(out Vector3 target);
            if (!net.IsServer)
            {
                if (sender != NetworkManager.ServerClientId) return;
                if (!float.IsFinite(target.y)) { Notify("No safe landing or travel disabled"); return; }
                NetworkPlayer.ResetPrediction();
                var local = Player.Instance;
                if (!local) return;
                if (local.Flying) local.fly.transform.position = target;
                else if (!local.Car) local.GetComponent<PlayerCamera>().Face(target.y);
                Notify("Travel confirmed");
                return;
            }
            var p = PlayerRegistry.LookupPlayer(sender);
            if (!p || (lastTravel.TryGetValue(sender, out float last) && Time.unscaledTime - last < .5f)) return;
            lastTravel[sender] = Time.unscaledTime;
            float yaw = target.y;
            target.y = 0;
            bool ok = SessionManager.AllowTravel && Mathf.Abs(yaw) <= 360 && Mathf.Abs(target.x) <= 3000 &&
                Mathf.Abs(target.z) <= 3000 && PlayableArea.Contains(target) && p.TryTeleportTo(target, yaw, true);
            var answer = ok ? p.Flying ? p.FlightPosition : new Vector3(0, yaw, 0) : new Vector3(0, float.NaN, 0);
            using var writer = new FastBufferWriter(16, Allocator.Temp);
            writer.WriteValueSafe(answer);
            net.CustomMessagingManager.SendNamedMessage(Channel, sender, writer);
        }

        void Tag(Rect rect, string text, Color color)
        {
            label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 12, fontStyle = FontStyle.Bold };
            Color old = GUI.color;
            GUI.color = new Color(.035f, .055f, .08f, .88f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
            label.normal.textColor = color;
            GUI.Label(rect, text, label);
        }

        public static void Map(Rect area, Rect world, bool names)
        {
            if (!active || !active.net || !active.net.IsConnectedClient || Event.current.type != EventType.Repaint) return;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p || p.IsLocal) continue;
                var at = Location(p);
                if (!world.Contains(new Vector2(at.x, at.z))) continue;
                float x = area.x + (at.x - world.x) / world.width * area.width;
                float y = area.yMax - (at.z - world.y) / world.height * area.height;
                Color old = GUI.color;
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(x-5,y-5,10,10), Texture2D.whiteTexture);
                GUI.color = Tint(p.PlayerId);
                GUI.DrawTexture(new Rect(x-3,y-3,6,6), Texture2D.whiteTexture);
                GUI.color = old;
                if (names) active.Tag(new Rect(Mathf.Clamp(x-39,area.x,area.xMax-78),Mathf.Clamp(y-24,area.y,area.yMax-18),78,18),NameOf(p.PlayerId),Tint(p.PlayerId));
            }
        }

        public static void Draw(Camera camera, float w, float h)
        {
            if (!active || !active.net || !active.net.IsConnectedClient || !camera || Event.current.type != EventType.Repaint) return;
            var manager = active.net;
            ulong ping = manager.IsServer ? 0 : manager.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId);
            string status = manager.IsServer ? "HOST" : ping > 180 ? $"HIGH PING  {ping} ms" : $"{ping} ms";
            active.Tag(new Rect(w-194,220,180,22), $"{PlayerRegistry.PlayersById.Count} PLAYERS    {status}", ping > 180 ? Color.yellow : Color.white);
            if (Time.unscaledTime < active.until) active.Tag(new Rect(w/2-130,85,260,24),active.notice,Color.white);
            int row = 0;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p || p.IsLocal) continue;
                var at = Location(p);
                var color = Tint(p.PlayerId);
                string text = NameOf(p.PlayerId) + "   " + Activity(p);
                if (Input.GetKey(KeyCode.F2))
                    active.Tag(new Rect(w-234,246 + 23 * row++,220,21), $"{text}   {at.x:F0}, {at.z:F0}",color);
                if ((camera.transform.position - at).sqrMagnitude > 22500) continue;
                var point = camera.WorldToViewportPoint(at + Vector3.up * 2.25f);
                if (point.z <= 0 || point.x < 0 || point.x > 1 || point.y < 0 || point.y > 1) continue;
                active.Tag(new Rect(point.x*w-76,(1-point.y)*h-20,152,20),text,color);
            }
        }
    }
}
