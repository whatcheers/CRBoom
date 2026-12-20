using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Steamworks;
using Steamworks.Data;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    public sealed class SteamTransport : NetworkTransport, ISocketManager, IConnectionManager
    {
        internal SteamId Host;
        internal Func<ulong, bool> Admit;
        public override ulong ServerClientId => 0;
        SocketManager server;
        ConnectionManager client;
        readonly Dictionary<ulong, Connection> peers = new();
        readonly Dictionary<ulong, int> sequences = new();
        readonly Queue<(NetworkEvent kind, ulong id, byte[] data, int length)> events = new();
        readonly List<(Connection connection, ulong id, float until)> knocking = new();
        byte[] borrowed;
        int sent;
        const int Header = 5;

        public override void Initialize(NetworkManager networkManager = null) { }
        public override bool StartServer()
        {
            server = SteamNetworkingSockets.CreateRelaySocket(0, this);
            return server != null && (uint)server.Socket != 0;
        }
        public override bool StartClient()
        {
            client = SteamNetworkingSockets.ConnectRelay(Host, 0, this);
            return client != null && client.Connection.Id != 0;
        }

        public void OnConnecting(Connection c, ConnectionInfo info)
        {
            ulong id = info.Identity.SteamId;
            if (server == null || peers.ContainsKey(id)) c.Close();
            else if (Admit(id)) c.Accept();
            else knocking.Add((c, id, Time.realtimeSinceStartup + 5));
        }

        // The relay can be quicker than Steam's news that this player joined the lobby.
        void AnswerDoor()
        {
            for (int i = knocking.Count - 1; i >= 0; i--)
            {
                var (c, id, until) = knocking[i];
                bool admitted = !peers.ContainsKey(id) && Admit(id);
                if (!admitted && Time.realtimeSinceStartup < until) continue;
                knocking.RemoveAt(i);
                if (admitted) c.Accept();
                else c.Close();
            }
        }
        public void OnConnected(Connection c, ConnectionInfo info)
        {
            ulong id = info.Identity.SteamId;
            if (server == null || peers.ContainsKey(id) || !Admit(id)) { c.Close(); return; }
            Connect(id, c);
        }
        public void OnDisconnected(Connection c, ConnectionInfo info)
        {
            ulong id = info.Identity.SteamId;
            knocking.RemoveAll(k => k.connection == c);
            if (peers.TryGetValue(id, out var existing) && existing == c) Drop(id);
            c.Close();
        }
        public void OnConnecting(ConnectionInfo info) { }
        public void OnConnected(ConnectionInfo info) { if (client != null) Connect(0, client.Connection); }
        public void OnDisconnected(ConnectionInfo info) { if (client != null) { DisconnectLocalClient(); Drop(0); } }

        void Connect(ulong id, Connection c)
        {
            peers[id] = c;
            events.Enqueue((NetworkEvent.Connect, id, null, 0));
        }
        void Drop(ulong id)
        {
            peers.Remove(id);
            sequences.Remove(id);
            events.Enqueue((NetworkEvent.Disconnect, id, null, 0));
        }

        public override void Send(ulong clientId, ArraySegment<byte> payload, NetworkDelivery networkDelivery)
        {
            if (!peers.TryGetValue(clientId, out var connection)) return;
            bool sequenced = networkDelivery == NetworkDelivery.UnreliableSequenced;
            bool reliable = !sequenced && networkDelivery != NetworkDelivery.Unreliable;
            int size = payload.Count + Header;
            var data = ArrayPool<byte>.Shared.Rent(size);
            try
            {
                data[0] = sequenced ? (byte)1 : (byte)0;
                BitConverter.TryWriteBytes(data.AsSpan(1), sequenced ? ++sent : 0);
                Buffer.BlockCopy(payload.Array, payload.Offset, data, Header, payload.Count);
                var result = connection.SendMessage(data, 0, size,
                    reliable ? SendType.Reliable : SendType.Unreliable | SendType.NoNagle);
                if (reliable && result != Result.OK)
                {
                    connection.Close();
                    Drop(clientId);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(data); }
        }

        public void OnMessage(Connection c, NetIdentity sender, IntPtr data, int size, long number, long time, int channel)
        {
            ulong id = sender.SteamId;
            if (peers.TryGetValue(id, out var peer) && peer == c) Receive(id, data, size);
        }
        public void OnMessage(IntPtr data, int size, long number, long time, int channel)
        {
            if (peers.ContainsKey(0)) Receive(0, data, size);
        }
        void Receive(ulong id, IntPtr data, int size)
        {
            if (size <= Header || size > 524288) return;
            if (Marshal.ReadByte(data) == 1)
            {
                int sequence = Marshal.ReadInt32(data, 1);
                if (sequences.TryGetValue(id, out int last) && unchecked(sequence - last) <= 0) return;
                sequences[id] = sequence;
            }
            var bytes = ArrayPool<byte>.Shared.Rent(size - Header);
            Marshal.Copy(data + Header, bytes, 0, size - Header);
            events.Enqueue((NetworkEvent.Data, id, bytes, size - Header));
        }

        void Release()
        {
            if (borrowed != null) ArrayPool<byte>.Shared.Return(borrowed);
            borrowed = null;
        }

        public override NetworkEvent PollEvent(out ulong clientId, out ArraySegment<byte> payload, out float receiveTime)
        {
            Release();
            if (knocking.Count > 0) AnswerDoor();
            if (events.Count == 0)
            {
                server?.Receive(32, false);
                client?.Receive(32, false);
            }
            receiveTime = Time.realtimeSinceStartup;
            clientId = 0;
            payload = default;
            if (events.Count == 0) return NetworkEvent.Nothing;
            var next = events.Dequeue();
            clientId = next.id;
            borrowed = next.data;
            if (borrowed != null) payload = new ArraySegment<byte>(borrowed, 0, next.length);
            return next.kind;
        }

        public override ulong GetCurrentRtt(ulong clientId) =>
            peers.TryGetValue(clientId, out var c) ? (ulong)Math.Max(0, c.QuickStatus().Ping) : 0;
        public override void DisconnectRemoteClient(ulong clientId)
        {
            if (!peers.TryGetValue(clientId, out var c)) return;
            c.Close(true);
            Drop(clientId);
        }
        public override void DisconnectLocalClient()
        {
            var closing = client;
            client = null;
            closing?.Close();
            peers.Remove(0);
        }
        public override void Shutdown()
        {
            DisconnectLocalClient();
            foreach (var c in peers.Values) c.Close();
            peers.Clear();
            foreach (var k in knocking) k.connection.Close();
            knocking.Clear();
            sequences.Clear();
            server?.Close();
            server = null;
            Release();
            while (events.Count > 0)
            {
                borrowed = events.Dequeue().data;
                Release();
            }
        }
    }
}


