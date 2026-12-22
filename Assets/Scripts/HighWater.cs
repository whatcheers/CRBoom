using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// The main game. Free play until somebody takes the first Season off a roof. That starts the flood: the water climbs,
    /// buildings fail, and at six minutes a helicopter takes whoever reaches it. Banked runs hold the water back a little.
    /// </summary>
    [DefaultExecutionOrder(150)]
    public sealed partial class HighWater : MonoBehaviour
    {
        struct Survivor : INetworkSerializeByMemcpy
        {
            public ulong id;
            public float wet, entered;
            public byte status, set;                                              // one bit for each season of the set being collected
            public ushort got, sets;
        }

        const float HoldPerPoint = .01f, MostPerRun = 10, SetHold = 10, MostHeld = 180;   // s of held water: a point, a run, all five seasons, a round
        const string BestKey = "Roof_Best";

        /// <summary>The flood game is put away for now: Match runs instead. Start with -crFlood to play it.</summary>
        public static readonly bool Wanted = System.Array.Exists(System.Environment.GetCommandLineArgs(), a => a is "-crFlood" or "-crFloodExercise");

        static HighWater current;
        static int previous = -1;
        readonly Dictionary<ulong, Survivor> people = new();
        readonly List<ulong> gone = new();
        NetworkManager net;
        FloodWorld world;
        string channel;
        float start, nextSend, last;
        int target = -1;
        bool replica, begun;
        float hold, heldSoFar, clock;
        Rooftops roofs;
        /// <summary>The flood has started.</summary>
        public static bool Active => current && current.begun && current.isActiveAndEnabled;
        /// <summary>The city has its Seasons, flooded or not.</summary>
        public static bool Exists => current;
        public static Rooftops Roofs => current ? current.roofs : null;
        public static float Held => Active ? current.hold : 0;
        public static int Got(ulong id) => current && current.people.TryGetValue(id, out var p) ? p.got : 0;
        public static int Set(ulong id) => current && current.people.TryGetValue(id, out var p) ? p.set : 0;
        public static int TeamGot { get { int n = 0; if (current) foreach (var p in current.people.Values) n += p.got; return n; } }
        /// <summary>What counts at the end: everything if you got out, half if not.</summary>
        public static int Kept(ulong id) => Status(id) == 2 ? Got(id) : Got(id) / 2;
        public static int Best => PlayerPrefs.GetInt(BestKey, 0);
        public static bool NewBest { get; private set; }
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
            clock = start;
            NewBest = false;
            roofs = gameObject.AddComponent<Rooftops>();
            roofs.Initialize(net);
            if (replica) net.CustomMessagingManager.RegisterNamedMessageHandler(channel, Receive);
            gameObject.AddComponent<FloodView>();
            Debug.Log("HIGH WATER ready " + (replica ? "client" : net ? "host" : "solo"));
            if (exercise && !replica) Begin();
        }

        void OnDisable()
        {
            if (replica && net && net.CustomMessagingManager != null)
                net.CustomMessagingManager.UnregisterNamedMessageHandler(channel);
            if (current == this) current = null;
        }

        void Begin()
        {
            begun = true;
            start = SessionManager.Clock;
            Debug.Log("HIGH WATER flood started");
        }

        /// <summary>Holds the water where it is for a banked run. Returns the seconds gained.</summary>
        internal static float HoldBack(int points) =>
            Active && !current.replica ? current.AddHold(Mathf.Min(MostPerRun, points * HoldPerPoint)) : 0;

        float AddHold(float seconds)
        {
            if (Finished || Elapsed >= 300) return 0;                             // too late: the helicopter is on its way
            seconds = Mathf.Max(0, Mathf.Min(seconds, MostHeld - heldSoFar));
            hold += seconds;
            heldSoFar += seconds;
            return seconds;
        }

        void Collect()
        {
            gone.Clear();
            foreach (ulong id in people.Keys) if (!PlayerRegistry.LookupPlayer(id)) gone.Add(id);
            foreach (ulong id in gone) people.Remove(id);
            foreach (ulong id in FloodPlayers.Ids)
            {
                var player = PlayerRegistry.LookupPlayer(id);
                if (PracticeBot.Is(player)) continue;
                people.TryGetValue(id, out var p);
                p.id = id;
                if (p.status == 0 && player && !player.Flying && player.Now != Player.State.Artillery
                    && roofs.Take(player.Now == Player.State.OnFoot ? player.Position + Vector3.up * .95f : player.Position, out int taken))
                {
                    p.got++;
                    p.set |= (byte)(1 << Rooftops.Season(taken));
                    if (!begun) Begin();
                    if (p.set == (1 << Rooftops.Seasons) - 1) { p.set = 0; p.sets++; AddHold(SetHold); }
                    Debug.Log($"HIGH WATER P{id} took {Rooftops.Names[Rooftops.Season(taken)]}, {p.got} in all");
                }
                people[id] = p;
            }
        }

        void Finish()
        {
            var id = FloodPlayers.LocalId;
            NewBest = Kept(id) > Best;
            if (!NewBest) return;
            PlayerPrefs.SetInt(BestKey, Kept(id));
            PlayerPrefs.Save();
        }

        void LateUpdate()
        {
            if (net && !net.IsListening) return;
            if (exercise && Time.realtimeSinceStartup >= due) Exercise();
            if (replica) return;
            float now = SessionManager.Clock;
            if (!Finished) Collect();
            float passed = now - clock;
            clock = now;
            if (begun && !Finished)
            {
                if (hold > 0 && Elapsed >= 30 && Elapsed < 300)                   // the street stays dry for the first half minute anyway
                {
                    float stopped = Mathf.Min(hold, passed);
                    hold -= stopped;
                    start += stopped;
                }
                Advance(now);
            }
            // Repeat even after completion for peers still loading the city.
            if (net && now >= nextSend)
            {
                nextSend = now + (Finished || !begun ? .5f : .05f);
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
                if (PracticeBot.Is(PlayerRegistry.LookupPlayer(id))) continue;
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
            if (Finished) { world.ShowWarning(Vector3.zero); Finish(); }
            if (Finished) Debug.Log($"HIGH WATER finished rescued={Rescued}/{Total}");
        }

        void Send()
        {
            using var w = new FastBufferWriter(512, Allocator.Temp);
            w.WriteValueSafe(begun);
            w.WriteValueSafe(hold);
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
            r.ReadValueSafe(out bool started);
            r.ReadValueSafe(out float holding);
            r.ReadValueSafe(out float elapsed);
            r.ReadValueSafe(out float height);
            r.ReadValueSafe(out Vector3 roof);
            r.ReadValueSafe(out Vector3 warning);
            r.ReadValueSafe(out bool done);
            r.ReadValueSafe(out int count);
            if (elapsed < Elapsed || count < 0 || count > 8) return;
            begun = started;
            hold = holding;
            Elapsed = elapsed;
            Height = height;
            Roof = roof;
            world.ShowWarning(warning);
            if (done && !Finished) Debug.Log($"HIGH WATER client finished time={elapsed:F2}");
            bool ended = done && !Finished;
            Finished = done;
            people.Clear();
            Rescued = 0;
            for (int i = 0; i < count; i++)
            {
                r.ReadValueSafe(out Survivor p);
                people[p.id] = p;
                if (p.status == 2) Rescued++;
            }
            if (ended) Finish();
        }
    }
}
