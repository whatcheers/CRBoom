using System;
using AlliantTower;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    // The host runs the normal PlayerWalk solver. Clients keep their local solver
    // live and display the other rigs from a short history of host samples.
    [DefaultExecutionOrder(90)]
    public sealed class NetworkPlayer : MonoBehaviour
    {
        readonly string Move = SessionManager.Channel("cr.move"), Use = SessionManager.Channel("cr.use"),
            State = SessionManager.Channel("cr.people");
        static NetworkPlayer current;
        public static bool Client => current && current.net && !current.net.IsServer;
        public static bool Exercise => current && current.exercise;
        public static Func<PlayerCommand, PlayerCommand> ExerciseInput;
        NetworkManager net;
        CustomMessagingManager messages;
        bool exercise, exerciseStarted, jumped, tumbled;
        float started, nextSnapshot, nextInput;
        uint tick, received, corrected;
        bool anchored;
        Player.State previousMode;
        readonly Dictionary<ulong, Track> peers = new();
        readonly List<ulong> stale = new();
        readonly PlayerCommandBuffer inputs = new();
        readonly Vector3[] predicted = new Vector3[128];
        readonly uint[] sequences = new uint[128];
        readonly Dictionary<ulong, Vector3> starts = new();
        readonly HashSet<ulong> logged = new();

        struct InputFrame : INetworkSerializeByMemcpy
        {
            public uint sequence;
            public Vector2 move;
            public Vector3 flight;
            public float yaw, pitch;
            public byte flags;
        }

        struct Sample : INetworkSerializeByMemcpy
        {
            public ulong id;
            public uint ack;
            public Vector3 at, speed, spin, flight;
            public Quaternion turn;
            public float yaw, pitch;
            public byte flags, mode;
        }

        sealed class Track
        {
            public Player player;
            public uint tick, lastInput;
            public float lastUse = -1;
            public Sample previous, latest;
            public float arrival;
            public bool initialized;
        }

        public static void ResetPrediction()
        {
            if (current) current.anchored = false;
        }

        public void Initialize(NetworkManager manager)
        {
            net = manager;
            messages = net.CustomMessagingManager;
            current = this;
            started = Time.unscaledTime;
            exercise = Array.IndexOf(Environment.GetCommandLineArgs(), "-crExercise") >= 0;
            messages.RegisterNamedMessageHandler(Move, ReceiveMove);
            messages.RegisterNamedMessageHandler(Use, ReceiveUse);
            messages.RegisterNamedMessageHandler(State, ReceivePeople);
            net.OnClientConnectedCallback += Joined;
            net.OnClientDisconnectCallback += Left;
            if (net.IsConnectedClient || net.IsHost) Joined(net.LocalClientId);
            if (net.IsServer) foreach (var id in net.ConnectedClientsIds) Joined(id);
        }

        void Joined(ulong id)
        {
            if (id == net.LocalClientId)
            {
                PlayerRegistry.Bind(Player.Instance, id, true);
                return;
            }
            if (net.IsServer) Spawn(id, SafeSpawn(id));
        }

        static Vector3 SafeSpawn(ulong id)
        {
            var origin = Player.Instance.DowntownStart;
            float baseAngle = (id % 8) * 45f;
            for (int ring = 1; ring <= 4; ring++)
            {
                float radius = ring * 1.15f;
                for (int step = 0; step < 8; step++)
                {
                    float a = (baseAngle + step * 45f) * Mathf.Deg2Rad;
                    var candidate = origin + new Vector3(Mathf.Cos(a) * radius, 1.5f, Mathf.Sin(a) * radius);
                    if (Player.Ground(candidate, 3f, out var feet) && Mathf.Abs(feet.y - origin.y) < 1.2f && Player.Clear(feet))
                        return feet + Vector3.up * .05f;
                }
            }
            return origin;
        }

        Track Spawn(ulong id, Vector3 at)
        {
            if (peers.TryGetValue(id, out var known)) return known;
            var p = Instantiate(Player.Template, at, Player.Template.transform.rotation);
            p.name = "Player " + id;
            p.keyboard = false;
            p.Replica = !net.IsServer;
            PlayerRegistry.Bind(p, id, false);
            p.gameObject.SetActive(true);
            var track = new Track { player = p };
            peers.Add(id, track);
            return track;
        }

        void Left(ulong id)
        {
            if (!peers.Remove(id, out var track)) return;
            starts.Remove(id);
            logged.Remove(id);
            if (!track.player) return;
            PlayerRegistry.Remove(track.player);
            Destroy(track.player.gameObject);
        }

        void OnDestroy()
        {
            if (net)
            {
                net.OnClientConnectedCallback -= Joined;
                net.OnClientDisconnectCallback -= Left;
                if (net.CustomMessagingManager == messages && messages != null)
                {
                    messages.UnregisterNamedMessageHandler(Move);
                    messages.UnregisterNamedMessageHandler(Use);
                    messages.UnregisterNamedMessageHandler(State);
                }
            }
            foreach (var id in new List<ulong>(peers.Keys)) Left(id);
            if (current == this)
            {
                if (Player.Instance) PlayerRegistry.Bind(Player.Instance, 0, true);
                current = null;
                ExerciseInput = null;
            }
        }

        internal static PlayerCommand Filter(PlayerCommand command)
        {
            if (!Exercise || !current.net || !current.net.IsConnectedClient) return command;
            if (!current.exerciseStarted)
            {
                current.exerciseStarted = true;
                current.started = Time.unscaledTime;
            }
            float elapsed = Time.unscaledTime - current.started;
            if (elapsed < 4)
            {
                command.Move = Vector2.up;
                command.Run = true;
                if (!current.jumped && elapsed > 1) command.Jump = current.jumped = true;
                if (!current.tumbled && elapsed > 1.25f) command.Tumble = current.tumbled = true;
            }
            return ExerciseInput?.Invoke(command) ?? command;
        }

        void LateUpdate()
        {
            if (!net || !net.IsListening || net.ShutdownInProgress || !net.IsConnectedClient || !Player.Instance) return;
            float now = Time.unscaledTime;
            if (net.IsServer)
            {
                if (now >= nextSnapshot)
                {
                    nextSnapshot = Mathf.Max(now + .001f, nextSnapshot + .05f);
                    Broadcast();
                }
                return;
            }
            var p = Player.Instance;
            var cmd = p.Command;
            inputs.Push(cmd, now);
            if (cmd.Use && !p.Flying)
            {
                using var use = new FastBufferWriter(4, Allocator.Temp);
                use.WriteValueSafe(cmd.Sequence);
                messages.SendNamedMessage(Use, NetworkManager.ServerClientId, use, NetworkDelivery.ReliableSequenced);
            }
            if (now >= nextInput)
            {
                nextInput = Mathf.Max(now + .001f, nextInput + .02f);
                SendInput(p, inputs.Take(now));
            }
            foreach (var track in peers.Values)
            {
                if (!track.initialized) continue;
                var sample = track.latest;
                float t = Mathf.Clamp01((now - track.arrival) / .05f);
                if (sample.mode == track.previous.mode && (sample.at - track.previous.at).sqrMagnitude < 100)
                {
                    sample.at = Vector3.Lerp(track.previous.at, sample.at, t);
                    sample.turn = Quaternion.Slerp(track.previous.turn, sample.turn, t);
                }
                Apply(track.player, sample);
                Evidence(track.player, "observer");
            }
        }

        void SendInput(Player p, PlayerCommand c)
        {
            var camera = p.GetComponent<PlayerCamera>();
            var frame = new InputFrame
            {
                sequence = c.Sequence, move = p.Flying ? Vector2.zero : c.Move,
                yaw = p.Flying ? p.fly.transform.eulerAngles.y : camera.Yaw,
                pitch = p.Flying ? Mathf.DeltaAngle(0, p.fly.transform.eulerAngles.x) : camera.Pitch,
                flight = p.Flying ? p.FlightPosition : Vector3.zero,
                flags = (byte)((c.Run ? 1 : 0) | (c.Jump && !p.Flying ? 2 : 0) | (c.Climb ? 4 : 0) |
                    (c.Tumble ? 8 : 0) | (c.Zoom ? 16 : 0) | (p.Loadout && p.Loadout.IsHolstered ? 32 : 0) |
                    (p.Loadout && p.Loadout.Now == Weapon.Rockets ? 64 : 0) | (p.Flying ? 128 : 0))
            };
            sequences[c.Sequence % 128] = c.Sequence;
            predicted[c.Sequence % 128] = p.Position;
            using var writer = new FastBufferWriter(64, Allocator.Temp);
            writer.WriteValueSafe(frame);
            messages.SendNamedMessage(Move, NetworkManager.ServerClientId, writer, NetworkDelivery.UnreliableSequenced);
        }

        void ReceiveMove(ulong sender, FastBufferReader reader)
        {
            if (!net.IsServer || !peers.TryGetValue(sender, out var t) ||
                reader.Length - reader.Position != UnsafeUtility.SizeOf<InputFrame>()) return;
            reader.ReadValueSafe(out InputFrame frame);
            if (unchecked((int)(frame.sequence - t.lastInput)) <= 0 || !(frame.move.sqrMagnitude <= 2.01f) ||
                !(Mathf.Abs(frame.yaw) <= 1000000 && Mathf.Abs(frame.pitch) <= 90)) return;
            t.lastInput = frame.sequence;
            var p = t.player;
            if (p.Eliminated) return;
            var camera = p.GetComponent<PlayerCamera>();
            camera.Yaw = frame.yaw;
            camera.Pitch = frame.pitch;
            bool flight = (frame.flags & 128) != 0 && SessionManager.AllowFlight && p.Now != Player.State.Artillery;
            if (flight && (!(frame.flight.sqrMagnitude < 25000000f) || frame.flight.y < 0 ||
                !PlayableArea.Contains(frame.flight))) return;
            p.SetFlight(flight, frame.flight);
            if (p.Loadout && !p.Climbing)
                p.Loadout.RestoreSelection((frame.flags & 64) != 0 ? Weapon.Rockets : Weapon.Charges, (frame.flags & 32) != 0);
            p.ApplyCommand(new PlayerCommand
            {
                Sequence = frame.sequence, Move = frame.move, Run = (frame.flags & 1) != 0,
                Jump = (frame.flags & 2) != 0, Climb = (frame.flags & 4) != 0,
                Tumble = (frame.flags & 8) != 0, Zoom = (frame.flags & 16) != 0
            });
        }

        void ReceiveUse(ulong sender, FastBufferReader reader)
        {
            if (!net.IsServer || !peers.TryGetValue(sender, out var t) || !t.player.Loadout ||
                reader.Length - reader.Position != 4 || Time.unscaledTime - t.lastUse < .12f) return;
            t.lastUse = Time.unscaledTime;
            if (!t.player.Flying) t.player.UseCar();
        }

        void Broadcast()
        {
            using var writer = new FastBufferWriter(1024, Allocator.Temp);
            writer.WriteValueSafe(++tick);
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p) continue;
                Evidence(p, "server");
                var walk = p.GetComponent<PlayerWalk>();
                var cam = p.GetComponent<PlayerCamera>();
                var hips = p.Now == Player.State.Down ? p.GetComponent<PlayerRagdoll>().HipsBody : null;
                var sample = new Sample
                {
                    id = p.PlayerId, ack = p.Command.Sequence, mode = (byte)p.Now,
                    at = p.Position,
                    turn = hips ? hips.rotation : p.Now == Player.State.Splatted ? Quaternion.FromToRotation(Vector3.up, p.SplatNormal) * p.transform.rotation : p.transform.rotation,
                    flight = p.Flying ? p.FlightPosition : Vector3.zero,
                    yaw = cam.Yaw, pitch = cam.Pitch, speed = hips ? hips.linearVelocity : walk.Velocity,
                    spin = hips ? hips.angularVelocity : Vector3.zero,
                    flags = (byte)((walk.Grounded ? 1 : 0) | (p.Climbing ? 2 : 0) |
                        (p.Loadout && p.Loadout.IsHolstered ? 4 : 0) | (p.Loadout && p.Loadout.Now == Weapon.Rockets ? 8 : 0) | (p.Flying ? 16 : 0))
                };
                writer.WriteValueSafe(sample);
            }
            foreach (var id in net.ConnectedClientsIds)
                if (id != net.LocalClientId) messages.SendNamedMessage(State, id, writer, NetworkDelivery.UnreliableSequenced);
        }

        void ReceivePeople(ulong sender, FastBufferReader reader)
        {
            if (net.IsServer || sender != NetworkManager.ServerClientId || reader.Length - reader.Position < 4) return;
            reader.ReadValueSafe(out uint serial);
            if (unchecked((int)(serial - received)) <= 0) return;
            received = serial;
            while (reader.Length - reader.Position >= UnsafeUtility.SizeOf<Sample>())
            {
                reader.ReadValueSafe(out Sample sample);
                if (sample.id == net.LocalClientId) { Apply(Player.Instance, sample); continue; }
                var t = Spawn(sample.id, sample.at);
                t.tick = serial;
                t.previous = t.initialized ? t.latest : sample;
                t.latest = sample;
                t.initialized = true;
                t.arrival = Time.unscaledTime;
            }
            stale.Clear();
            foreach (var entry in peers) if (entry.Value.tick != serial) stale.Add(entry.Key);
            foreach (var id in stale) Left(id);
        }

        void Apply(Player p, Sample s)
        {
            if (p.Eliminated) return;
            var mode = (Player.State)s.mode;
            p.SetFlight((s.flags & 16) != 0, s.flight);
            if (p.IsLocal && mode == Player.State.InCar) anchored = false;
            if (mode == Player.State.InCar || p.Car) return; // Vehicle snapshots handle seat changes.
            if (mode == Player.State.Artillery || p.Now == Player.State.Artillery)
            {
                p.SetArtillery(mode == Player.State.Artillery);
                if (mode == Player.State.Artillery) return;
            }
            var rag = p.GetComponent<PlayerRagdoll>();
            var walk = p.GetComponent<PlayerWalk>();
            if (mode == Player.State.Splatted)
            {
                if (p.IsLocal) previousMode = mode;
                if (p.Now != Player.State.Splatted) p.ApplyReplicaSplat(s.at, s.turn);
                return;
            }
            if (p.Now == Player.State.Splatted)
            {
                p.EndReplicaSplat(s.at);
                if (p.IsLocal) anchored = false;
            }
            if (mode == Player.State.Down)
            {
                if (p.IsLocal) previousMode = mode;
                if (p.Now != Player.State.Down) p.Knock(s.speed);
                rag.Correct(s.at, s.turn, s.speed, s.spin);
                return;
            }
            if (p.Now == Player.State.Down)
            {
                // His own tumble runs ahead of the host. Give the host time to agree before standing him up again.
                if (p.IsLocal && previousMode != Player.State.Down && rag.SinceFall < 1) return;
                if (p.IsLocal && (s.at - p.Position).sqrMagnitude < 100) rag.GetUp(s.at);   // farther: he died and came back elsewhere
                else
                {
                    rag.ResetStanding();
                    p.StandUp(s.at);
                }
            }
            if (p.IsLocal)
            {
                if (!anchored || previousMode == Player.State.Down || previousMode == Player.State.Splatted)
                {
                    walk.Place(s.at, s.speed, (s.flags & 1) != 0 ? s.at : walk.Safe);
                    anchored = true;
                    // Samples sent before spawn or recovery refer to a different origin.
                    Array.Clear(sequences, 0, sequences.Length);
                }
                else if (s.ack != 0 && sequences[s.ack % 128] == s.ack && corrected != s.ack)
                {
                    var before = p.Position;
                    walk.Correct(s.at - predicted[s.ack % 128], s.speed);
                    var adjustment = p.Position - before;
                    // Later predictions include the same drift as this acknowledged sample.
                    for (int i = 0; i < sequences.Length; i++)
                        if (unchecked((int)(sequences[i] - s.ack)) > 0) predicted[i] += adjustment;
                    corrected = s.ack;
                }
                previousMode = mode;
                return;
            }
            var view = p.GetComponent<PlayerCamera>();
            view.Yaw = s.yaw;
            view.Pitch = s.pitch;
            if (p.Loadout) p.Loadout.RestoreSelection((s.flags & 8) != 0 ? Weapon.Rockets : Weapon.Charges, (s.flags & 4) != 0);
            walk.ReplicaPose(s.speed, (s.flags & 1) != 0, (s.flags & 2) != 0);
            p.transform.SetPositionAndRotation(s.at, s.turn);
        }

        void Evidence(Player p, string role)
        {
            if (!exercise || logged.Contains(p.PlayerId)) return;
            if (!starts.TryGetValue(p.PlayerId, out var start)) { starts[p.PlayerId] = p.Position; return; }
            float displacement = Vector3.Distance(p.Position, start);
            if (displacement < 1) return;
            logged.Add(p.PlayerId);
            Debug.Log($"CRNET {role} player={p.PlayerId} displacement={displacement:F2}");
        }
    }
}
