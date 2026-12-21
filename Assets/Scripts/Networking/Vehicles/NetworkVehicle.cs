using System;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    // Run after the solver so each command corresponds to exactly one fixed step.
    [DefaultExecutionOrder(200)]
    public sealed class NetworkVehicle : MonoBehaviour
    {
        readonly string InputMessage = SessionManager.Channel("cr.car.input"), SnapshotMessage = SessionManager.Channel("cr.car.state"),
            SeatMessage = SessionManager.Channel("cr.car.seat");
        const ulong Empty = ulong.MaxValue;
        public static NetworkVehicle Instance { get; private set; }
        public static bool IsClientReplica => Instance && Instance.net && Instance.net.IsListening && !Instance.net.IsServer;
        public static int Id(RallyCar car) => Instance && car ? Array.FindIndex(Instance.cars, c => c.Car == car) + 1 : 0;
        public static RallyCar Find(int id) => Instance && id > 0 && id <= Instance.cars.Length ? Instance.cars[id - 1].Car : null;

        public Func<uint, VehicleCommand> ScriptedInput;
        public float LastPredictionError { get; private set; }
        public uint CommandsAccepted { get; private set; }
        public uint SnapshotsReceived { get; private set; }

        // Both endpoints run the same build. Send fixed-size, unmanaged fields only.
        struct InputPacket : INetworkSerializeByMemcpy
        {
            public int Id;
            public uint SeatTick;
            public VehicleCommand Command;
        }

        struct StatePacket : INetworkSerializeByMemcpy
        {
            public uint SeatTick;
            public VehicleSnapshot State;
        }

        struct SeatPacket : INetworkSerializeByMemcpy
        {
            public int Id;
            public uint Tick;
            public ulong Driver;
        }

        struct Prediction
        {
            public uint Sequence;
            public Vector3 Position;
            public Quaternion Rotation;
        }

        sealed class Slot
        {
            public RallyCar Car;
            public Rigidbody Body;
            public int Id;
            public ulong Driver = Empty;
            public uint SeatTick, LastSequence, LastSnapshot;
            public VehicleCommand Input;
            public float LastInputTime, NextRecovery, NextShift;
            public readonly Prediction[] History = new Prediction[128];
            public VehicleSnapshot From, To;
            public float Received, Duration;
            public bool Local => Driver != Empty && PlayerRegistry.LocalPlayer && PlayerRegistry.LocalPlayer.PlayerId == Driver;

            public VehicleCommand Consume(uint tick)
            {
                if (Time.fixedTime - LastInputTime > .3f || Driver == Empty)
                    return new VehicleCommand { Brake = .5f, Gear = -1, Tick = tick, Sequence = LastSequence };
                var command = Input;
                Input.Gear = -1;
                Input.ShiftUp = Input.ShiftDown = Input.Recover = false;
                Input.ShiftCooldown = Mathf.Max(0, NextShift - Time.fixedTime);
                return command;
            }
        }

        NetworkManager net;
        Slot[] cars = Array.Empty<Slot>();
        uint tick;
        bool exercise, travelled, exited;
        float exerciseStart = -1;
        Slot testCar;
        ulong testDriver = Empty;
        Vector3 testStart;

        public void Initialize(NetworkManager manager)
        {
            net = manager;
            Instance = this;
            exercise = Array.IndexOf(Environment.GetCommandLineArgs(), "-crDriveExercise") >= 0;
            if (exercise && !net.IsServer)
                ScriptedInput = _ => new VehicleCommand { Gear = -1, Clutch = 1, Throttle = .85f };
            cars = FindObjectsByType<RallyCar>()
                .OrderBy(car => car.name, StringComparer.Ordinal)
                .Select((car, i) => new Slot { Car = car, Body = car.GetComponent<Rigidbody>(), Id = i + 1 }).ToArray();
            if (!net.IsServer && PlayerRegistry.LocalPlayer && PlayerRegistry.LocalPlayer.Car)
                PlayerRegistry.LocalPlayer.SetSeat(null);
            foreach (var slot in cars)
            {
                if (net.IsServer) slot.Car.CommandSource = slot.Consume;
                else SetReplica(slot, true);
            }
            var messages = net.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(InputMessage, OnInput);
            messages.RegisterNamedMessageHandler(SnapshotMessage, OnSnapshot);
            messages.RegisterNamedMessageHandler(SeatMessage, OnSeat);
        }

        static void SetReplica(Slot slot, bool replica)
        {
            slot.Car.Replica = replica;
            slot.Body.isKinematic = replica;
            if (replica) slot.Car.playerControl = false;
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            if (net && net.CustomMessagingManager != null)
            {
                net.CustomMessagingManager.UnregisterNamedMessageHandler(InputMessage);
                net.CustomMessagingManager.UnregisterNamedMessageHandler(SnapshotMessage);
                net.CustomMessagingManager.UnregisterNamedMessageHandler(SeatMessage);
            }
            foreach (var slot in cars)
            {
                if (!slot.Car) continue;
                slot.Car.CommandSource = slot.Car.ScriptedInput = null;
                SetReplica(slot, false);
                slot.Car.occupied = PlayerRegistry.LocalPlayer && PlayerRegistry.LocalPlayer.Car == slot.Car;
            }
        }

        void FixedUpdate()
        {
            if (!net || !net.IsListening || net.ShutdownInProgress || !net.IsConnectedClient) return;
            tick++;
            foreach (var slot in cars)
            {
                if (net.IsServer) UpdateSeat(slot);
                else
                {
                    ApplySeat(slot);
                    if (slot.Local) SendInput(slot);
                    else if (slot.LastSnapshot != 0) Interpolate(slot);
                }
                slot.Car.ScriptedInput = slot.Local ? ScriptedInput : null;
            }
            if (net.IsServer && tick % 5 is 0 or 2) SendStates();
            if (exercise && !exited) ExerciseDrive();
        }

        void ExerciseDrive()
        {
            if (net.IsServer && testDriver == Empty)
            {
                if (net.ConnectedClientsIds.Count < 2) return;
                testDriver = net.ConnectedClientsIds.Where(id => id != NetworkManager.ServerClientId).Min();
                exerciseStart = Time.unscaledTime;
            }
            if (net.IsServer && Time.unscaledTime - exerciseStart < 6f) return;
            if (testCar == null)
            {
                foreach (var slot in cars)
                {
                    if (slot.Driver == Empty || (net.IsServer && slot.Driver != testDriver)) continue;
                    testDriver = slot.Driver;
                    testCar = slot;
                    testStart = slot.Body.position;
                    Debug.Log($"CRNET car seated driver={testDriver} car={slot.Id}");
                    return;
                }
                if (!net.IsServer) return;
                var player = PlayerRegistry.LookupPlayer(testDriver);
                if (!player || player.Now != Player.State.OnFoot) return;
                foreach (var slot in cars)
                {
                    if (slot.Car.occupied || slot.Body.linearVelocity.sqrMagnitude > 1f) continue;
                    var door = slot.Body.position + slot.Body.rotation * new Vector3(-2.2f, 1, 0);
                    if (!Player.Ground(door, 4f, out var feet) || !Player.Clear(feet)) continue;
                    player.GetComponent<PlayerWalk>().Place(feet + Vector3.up * .05f, Vector3.zero, feet);
                    player.UseCar();
                    if (player.Now == Player.State.GettingIn) return;
                }
                return;
            }
            string role = net.IsServer ? "server" : testDriver == net.LocalClientId ? "driver" : "observer";
            if (testCar.Driver != testDriver)
            {
                exited = true;
                if (travelled) Debug.Log($"CRNET car exit {role} driver={testDriver}");
                return;
            }
            float distance = Vector3.ProjectOnPlane(testCar.Body.position - testStart, Vector3.up).magnitude;
            if (!travelled && distance >= 2f && (net.IsServer ? CommandsAccepted >= 5 : SnapshotsReceived >= 5))
            {
                travelled = true;
                Debug.Log($"CRNET car moved {role} driver={testDriver} distance={distance:F2} commands={CommandsAccepted} snapshots={SnapshotsReceived}");
            }
            if (net.IsServer && travelled && distance >= 10f)
            {
                var driver = PlayerRegistry.LookupPlayer(testDriver);
                if (driver && driver.Car == testCar.Car) driver.UseCar();
            }
        }

        void UpdateSeat(Slot slot)
        {
            ulong driver = Empty;
            foreach (var player in PlayerRegistry.ConnectedPlayers)
                if (player && player.Car == slot.Car && player.Now == Player.State.InCar)
                {
                    driver = player.PlayerId;
                    break;
                }
            if (slot.Driver == driver) return;
            slot.Driver = driver;
            slot.SeatTick = tick;
            slot.LastSequence = 0;
            slot.LastInputTime = float.NegativeInfinity;
            slot.Input = new VehicleCommand { Gear = -1 };
            slot.Car.occupied = driver != Empty;
            using var writer = new FastBufferWriter(64, Allocator.Temp);
            writer.WriteValueSafe(new SeatPacket { Id = slot.Id, Tick = tick, Driver = driver });
            foreach (var client in net.ConnectedClientsIds)
                if (client != NetworkManager.ServerClientId)
                    net.CustomMessagingManager.SendNamedMessage(SeatMessage, client, writer, NetworkDelivery.ReliableSequenced);
        }

        void OnSeat(ulong sender, FastBufferReader reader)
        {
            if (net.IsServer || sender != NetworkManager.ServerClientId ||
                !reader.TryBeginRead(FastBufferWriter.GetWriteSize<SeatPacket>())) return;
            reader.ReadValueSafe(out SeatPacket packet);
            if (packet.Id > 0 && packet.Id <= cars.Length)
                ChangeSeat(cars[packet.Id - 1], packet.Tick, packet.Driver);
        }

        static void ChangeSeat(Slot slot, uint seatTick, ulong driver)
        {
            if (seatTick <= slot.SeatTick) return;
            var previous = slot.Driver == Empty ? null : PlayerRegistry.LookupPlayer(slot.Driver);
            if (previous && previous.Car == slot.Car) previous.SetSeat(null);
            slot.SeatTick = seatTick;
            slot.Driver = driver;
            slot.LastSnapshot = 0;
            Array.Clear(slot.History, 0, slot.History.Length);
            ApplySeat(slot);
        }

        static void ApplySeat(Slot slot)
        {
            var player = slot.Driver == Empty ? null : PlayerRegistry.LookupPlayer(slot.Driver);
            if (player && player.Car != slot.Car) player.SetSeat(slot.Car);
            slot.Car.occupied = slot.Driver != Empty;
            if (slot.Car.Replica == slot.Local) SetReplica(slot, !slot.Local);
        }

        void SendInput(Slot slot)
        {
            var command = slot.Car.LastCommand;
            if (command.Sequence == 0) return;
            slot.History[command.Sequence % 128] = new Prediction {
                Sequence = command.Sequence, Position = slot.Body.position, Rotation = slot.Body.rotation
            };
            using var writer = new FastBufferWriter(128, Allocator.Temp);
            writer.WriteValueSafe(new InputPacket { Id = slot.Id, SeatTick = slot.SeatTick, Command = command });
            net.CustomMessagingManager.SendNamedMessage(InputMessage, NetworkManager.ServerClientId, writer,
                NetworkDelivery.UnreliableSequenced);
        }

        static bool Pedal(float value) => value >= 0 && value <= 1;

        void OnInput(ulong sender, FastBufferReader reader)
        {
            if (!net.IsServer || sender == NetworkManager.ServerClientId ||
                !reader.TryBeginRead(FastBufferWriter.GetWriteSize<InputPacket>())) return;
            reader.ReadValueSafe(out InputPacket packet);
            if (packet.Id <= 0 || packet.Id > cars.Length) return;
            var slot = cars[packet.Id - 1];
            var player = PlayerRegistry.LookupPlayer(sender);
            if (slot.Driver != sender || packet.SeatTick != slot.SeatTick || !player ||
                player.Eliminated || player.Car != slot.Car || player.Now != Player.State.InCar || player.Flying) return;
            var cmd = packet.Command;
            if (cmd.Sequence <= slot.LastSequence || cmd.Tick != cmd.Sequence || !(Mathf.Abs(cmd.Steering) <= 1) ||
                !Pedal(cmd.Throttle) || !Pedal(cmd.Brake) || !Pedal(cmd.Clutch) || !Pedal(cmd.Handbrake) ||
                cmd.Gear < -1 || cmd.Gear > slot.Car.GearCount) return;
            if (cmd.Reverse != slot.Car.reverse &&
                Mathf.Abs(Vector3.Dot(slot.Body.linearVelocity, slot.Car.transform.forward)) > 1.5f)
                cmd.Reverse = slot.Car.reverse;
            if (Time.fixedTime < slot.NextShift || slot.Car.IsShifting)
            {
                cmd.ShiftUp = slot.Input.ShiftUp;
                cmd.ShiftDown = slot.Input.ShiftDown;
                cmd.Gear = slot.Input.Gear;
            }
            else if (cmd.ShiftUp || cmd.ShiftDown || cmd.Gear >= 0)
            {
                if (cmd.Gear >= 0) cmd.ShiftUp = cmd.ShiftDown = false;
                if (cmd.ShiftUp) cmd.ShiftDown = false;
                slot.NextShift = Time.fixedTime + (slot.Car.controls ? slot.Car.controls.shiftCooldown : .18f);
            }
            cmd.ShiftCooldown = Mathf.Max(0, slot.NextShift - Time.fixedTime);
            cmd.Recover &= Time.fixedTime >= slot.NextRecovery;
            if (cmd.Recover) slot.NextRecovery = Time.fixedTime + 2f;
            cmd.Recover |= slot.Input.Recover;
            slot.Input = cmd;
            slot.LastInputTime = Time.fixedTime;
            slot.LastSequence = cmd.Sequence;
            CommandsAccepted++;
        }

        void SendStates()
        {
            foreach (var client in net.ConnectedClientsIds)
            {
                if (client == NetworkManager.ServerClientId) continue;
                var player = PlayerRegistry.LookupPlayer(client);
                using var writer = new FastBufferWriter(1024, Allocator.Temp);
                foreach (var slot in cars)
                {
                    if (slot.Driver != client && player && tick % 10 != 0 &&
                        (player.Position - slot.Body.position).sqrMagnitude > 512f * 512f) continue;
                    if (writer.Length + FastBufferWriter.GetWriteSize<StatePacket>() > writer.Capacity)
                    {
                        net.CustomMessagingManager.SendNamedMessage(SnapshotMessage, client, writer, NetworkDelivery.UnreliableSequenced);
                        writer.Seek(0);
                        writer.Truncate();
                    }
                    var state = slot.Car.CaptureSnapshot((uint)slot.Id, tick, slot.Driver);
                    state.Occupied = slot.Driver != Empty;
                    writer.WriteValueSafe(new StatePacket { SeatTick = slot.SeatTick, State = state });
                }
                if (writer.Length > 0)
                    net.CustomMessagingManager.SendNamedMessage(SnapshotMessage, client, writer, NetworkDelivery.UnreliableSequenced);
            }
        }

        void OnSnapshot(ulong sender, FastBufferReader reader)
        {
            if (net.IsServer || sender != NetworkManager.ServerClientId) return;
            while (reader.TryBeginRead(FastBufferWriter.GetWriteSize<StatePacket>()))
            {
                reader.ReadValueSafe(out StatePacket packet);
                var state = packet.State;
                if (state.VehicleId == 0 || state.VehicleId > cars.Length) return;
                var slot = cars[state.VehicleId - 1];
                if (packet.SeatTick < slot.SeatTick || state.HostTick <= slot.LastSnapshot) continue;
                ChangeSeat(slot, packet.SeatTick, state.DriverId);
                bool first = slot.LastSnapshot == 0;
                if (first || (slot.Body.position - state.Position).sqrMagnitude > 625f)
                    slot.Car.RestoreSnapshot(state);
                else if (slot.Local) Reconcile(slot, state);
                slot.From = slot.To;
                slot.From.Position = slot.Body.position;
                slot.From.Rotation = slot.Body.rotation;
                slot.To = state;
                slot.Duration = first ? .02f : Mathf.Clamp((state.HostTick - slot.LastSnapshot) * .02f, .04f, .2f);
                slot.Received = Time.fixedTime;
                slot.LastSnapshot = state.HostTick;
                SnapshotsReceived++;
            }
        }

        static void Interpolate(Slot slot)
        {
            var state = slot.To;
            float t = Mathf.Clamp01((Time.fixedTime - slot.Received) / slot.Duration);
            state.Position = Vector3.Lerp(slot.From.Position, state.Position, t);
            state.Rotation = Quaternion.Slerp(slot.From.Rotation, state.Rotation, t);
            state.Compression = Vector4.Lerp(slot.From.Compression, state.Compression, t);
            state.SteeringDegrees = Vector4.Lerp(slot.From.SteeringDegrees, state.SteeringDegrees, t);
            for (int i = 0; i < 4; i++)
                state.SpinDegrees[i] = Mathf.LerpAngle(slot.From.SpinDegrees[i], state.SpinDegrees[i], t);
            slot.Car.RestoreSnapshot(state);
        }

        void Reconcile(Slot slot, VehicleSnapshot state)
        {
            uint ack = state.AcknowledgedSequence;
            var predicted = slot.History[ack % 128];
            if (ack == 0 || predicted.Sequence != ack)
            {
                if ((state.Position - slot.Body.position).sqrMagnitude > 100f)
                    slot.Car.RestoreSnapshot(state);
                return;
            }
            var error = state.Position - predicted.Position;
            LastPredictionError = error.magnitude;
            var correction = state.Rotation * Quaternion.Inverse(predicted.Rotation);
            if (LastPredictionError > 3f || Quaternion.Angle(state.Rotation, predicted.Rotation) > 35f)
            {
                slot.Car.RestoreSnapshot(state);
                Array.Clear(slot.History, 0, slot.History.Length);
                return;
            }
            // Correct only the drift at the acknowledged tick. Preserve movement
            // already predicted since then, including inputs still in flight.
            var offset = error * .25f;
            var turn = Quaternion.Slerp(Quaternion.identity, correction, .25f);
            slot.Body.position += offset;
            slot.Body.rotation = turn * slot.Body.rotation;
            for (int i = 0; i < slot.History.Length; i++)
            {
                if (slot.History[i].Sequence <= ack) continue;
                slot.History[i].Position += offset;
                slot.History[i].Rotation = turn * slot.History[i].Rotation;
            }
        }
    }
}
