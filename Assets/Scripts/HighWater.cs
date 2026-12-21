using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    [DefaultExecutionOrder(150)]
    public sealed partial class HighWater : MonoBehaviour
    {
        struct Survivor : INetworkSerializeByMemcpy
        {
            public ulong id;
            public float wet, entered;
            public byte status;
        }

        static HighWater current;
        static int previous = -1;
        readonly Dictionary<ulong, Survivor> people = new();
        readonly List<ulong> gone = new();
        NetworkManager net;
        FloodWorld world;
        string channel;
        float start, nextSend, last;
        int target = -1;
        bool replica;
        public static bool Active => current && current.isActiveAndEnabled;
        public static float Height { get; private set; }
        public static float Elapsed { get; private set; }
        public static Vector3 Roof { get; private set; }
        public static bool Finished { get; private set; }
        public static int Rescued { get; private set; }
        public static int Total => Active ? current.people.Count : 0;
        public static byte Status(ulong id) => Active && current.people.TryGetValue(id, out var p) ? p.status : (byte)0;
        public static float Wet(ulong id) => Active && current.people.TryGetValue(id, out var p) ? p.wet : 0;

        internal void Initialize(NetworkManager manager)
        {
            current = this;
            net = manager;
            replica = net && !net.IsServer;
            channel = SessionManager.Channel("cr.flood");
            start = SessionManager.Clock;
            exercise = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-crFloodExercise") >= 0;
            due = Time.realtimeSinceStartup + 3;
            Elapsed = 0;
            Finished = false;
            Rescued = 0;
            Roof = Vector3.zero;
            world = gameObject.AddComponent<FloodWorld>();
            Height = world.Level(0);
            if (replica) net.CustomMessagingManager.RegisterNamedMessageHandler(channel, Receive);
            gameObject.AddComponent<FloodView>();
            Debug.Log("HIGH WATER starting " + (replica ? "client" : net ? "host" : "solo"));
        }

        void OnDisable()
        {
            if (replica && net && net.CustomMessagingManager != null)
                net.CustomMessagingManager.UnregisterNamedMessageHandler(channel);
            if (current == this) current = null;
        }

        void LateUpdate()
        {
            if (net && !net.IsListening) return;
            if (exercise && Time.realtimeSinceStartup >= due) Exercise();
            if (replica) return;
            float now = SessionManager.Clock;
            if (!Finished) Advance(now);
            // Repeat even after completion for peers still loading the city.
            if (net && now >= nextSend)
            {
                nextSend = now + (Finished ? .5f : .05f);
                Send();
            }
        }

        void Advance(float now)
        {
            Elapsed = Mathf.Clamp(now - start, last, 390);
            Height = world.Level(Elapsed);
            world.Tick(Elapsed, target);
            if (Elapsed >= 300 && (target < 0 || !world.Viable(target)))
            {
                Roof = world.SelectRoof(previous, out target);
                if (target >= 0)
                {
                    previous = target;
                    Debug.Log($"HIGH WATER rescue {target} at {Roof}");
                }
            }

            gone.Clear();
            gone.AddRange(people.Keys);
            int alive = 0;
            Rescued = 0;
            foreach (ulong id in FloodPlayers.Ids)
            {
                gone.Remove(id);
                bool known = people.TryGetValue(id, out var p);
                p.id = id;
                if (p.status == 0)
                {
                    Vector3 pos = FloodPlayers.Position(id);
                    Vector3 delta = pos - Roof;
                    bool submerged = Elapsed >= 30 && pos.y <= Height && !FloodPlayers.SafeGrip(id);
                    if (!submerged || !known || p.entered == 0) p.entered = submerged ? Elapsed : 0;
                    p.wet = submerged ? Elapsed - p.entered : 0;
                    if (p.wet >= 2) p.status = 1;
                    else if (Elapsed >= 390) p.status = 3;
                    else if (Elapsed >= 360 && target >= 0 && delta.y >= -.35f && delta.y <= 9 &&
                             delta.x * delta.x + delta.z * delta.z <= 16) p.status = 2;
                    if (p.status != 0) Debug.Log($"HIGH WATER P{id} outcome={p.status} time={Elapsed:F2}");
                }
                people[id] = p;
                if (p.status == 0) alive++;
                if (p.status == 2) Rescued++;
            }
            foreach (var id in gone) people.Remove(id);
            last = Elapsed;
            Finished = alive == 0 && people.Count > 0;
            if (Finished) world.ShowWarning(Vector3.zero);
            if (Finished) Debug.Log($"HIGH WATER finished rescued={Rescued}/{Total}");
        }

        void Send()
        {
            using var w = new FastBufferWriter(512, Allocator.Temp);
            w.WriteValueSafe(Elapsed);
            w.WriteValueSafe(Height);
            w.WriteValueSafe(Roof);
            w.WriteValueSafe(world.Warning);
            w.WriteValueSafe(Finished);
            w.WriteValueSafe(people.Count);
            foreach (var p in people.Values) w.WriteValueSafe(p);
            foreach (var id in net.ConnectedClientsIds)
                if (id != 0) net.CustomMessagingManager.SendNamedMessage(channel, id, w, NetworkDelivery.UnreliableSequenced);
        }

        void Receive(ulong sender, FastBufferReader r)
        {
            if (sender != NetworkManager.ServerClientId) return;
            r.ReadValueSafe(out float elapsed);
            r.ReadValueSafe(out float height);
            r.ReadValueSafe(out Vector3 roof);
            r.ReadValueSafe(out Vector3 warning);
            r.ReadValueSafe(out bool done);
            r.ReadValueSafe(out int count);
            if (elapsed < Elapsed || count < 0 || count > 8) return;
            Elapsed = elapsed;
            Height = height;
            Roof = roof;
            world.ShowWarning(warning);
            if (done && !Finished) Debug.Log($"HIGH WATER client finished time={elapsed:F2}");
            Finished = done;
            people.Clear();
            Rescued = 0;
            for (int i = 0; i < count; i++)
            {
                r.ReadValueSafe(out Survivor p);
                people[p.id] = p;
                if (p.status == 2) Rescued++;
            }
        }
    }
}
