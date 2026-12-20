using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace CedarRally
{
    /// <summary>Finds hosts on the local network. Browsers broadcast a question, hosts answer the sender only.</summary>
    public sealed class LanDiscovery : IDisposable
    {
        // Each host uses a pair of ports: the game on the first, discovery answers on the next one up.
        // Several hosts can then run on one PC. 7777/7778 is always tried first.
        const int Pairs = 4;
        const uint Magic = 0x44425243;                                            // "CRBD"
        const int QuerySize = 256;                                                // never smaller than an answer, so it cannot amplify a flood
        public struct Reply
        {
            public ulong host;
            public string address, build, name;
            public ushort port;
            public int players, limit;
            public uint nonce;
        }

        readonly Socket socket;
        readonly byte[] buffer = new byte[512];
        readonly ulong id;

        LanDiscovery(int port)
        {
            id = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { Blocking = false, EnableBroadcast = true };
            try { socket.Bind(new IPEndPoint(IPAddress.Any, port)); }
            catch { socket.Dispose(); throw; }
        }

        public static LanDiscovery Host(ushort game) => new(game + 1);

        /// <summary>The first game port whose pair is free on this PC, or 0 when all are taken.</summary>
        public static ushort FreePort()
        {
            for (int i = 0; i < Pairs; i++)
            {
                int port = NetworkProtocol.Port + i * 2;
                try
                {
                    using var game = new LanDiscovery(port);
                    using var answers = new LanDiscovery(port + 1);
                    return (ushort)port;
                }
                catch (SocketException) { }                                       // another program has it
            }
            return 0;
        }

        public static LanDiscovery Browser() => new(0);
        public void Dispose() => socket.Dispose();

        /// <summary>Server names come from other people, so keep them short and free of markup and control characters.</summary>
        public static string Clean(string text, int max = 40)
        {
            var b = new StringBuilder();
            foreach (char c in text ?? "")
            {
                if (b.Length == max) break;
                if (!char.IsControl(c) && !char.IsSurrogate(c) && c != '<' && c != '>') b.Append(c);
            }
            return b.ToString().Trim();
        }

        public void Ask(uint nonce)
        {
            var packet = new byte[QuerySize];
            using (var w = new BinaryWriter(new MemoryStream(packet)))
            {
                w.Write(Magic); w.Write((byte)1); w.Write(nonce);
            }
            foreach (var target in Targets())
                for (int i = 0; i < Pairs; i++)
                {
                    try { socket.SendTo(packet, new IPEndPoint(target, NetworkProtocol.Port + i * 2 + 1)); }
                    catch (SocketException) { }                                   // an adapter without a route is not an error
                }
        }

        static HashSet<IPAddress> Targets()
        {
            var all = new HashSet<IPAddress> { IPAddress.Loopback, IPAddress.Broadcast };
            try
            {
                // Windows sends 255.255.255.255 through one adapter only, so also ask each subnet directly.
                foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var info in adapter.GetIPProperties().UnicastAddresses)
                    {
                        if (info.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(info.Address)) continue;
                        byte[] ip = info.Address.GetAddressBytes(), mask = info.IPv4Mask.GetAddressBytes();
                        if (mask[0] == 0) continue;
                        for (int i = 0; i < 4; i++) ip[i] |= (byte)~mask[i];
                        all.Add(new IPAddress(ip));
                    }
                }
            }
            catch (Exception e) when (e is NetworkInformationException or NotImplementedException or NullReferenceException) { }
            return all;
        }

        bool Next(out int size, out EndPoint from)
        {
            from = new IPEndPoint(IPAddress.Any, 0);
            size = 0;
            try
            {
                if (socket.Available == 0) return false;
                size = socket.ReceiveFrom(buffer, ref from);
            }
            catch (SocketException) { size = 0; }                                 // Windows reports "nobody on that port" here
            return true;
        }

        public void Answer(string build, string name, int players, int limit)
        {
            for (int n = 0; n < 32 && Next(out int size, out var from); n++)
            {
                if (size != QuerySize || BitConverter.ToUInt32(buffer, 0) != Magic || buffer[4] != 1) continue;
                uint nonce = BitConverter.ToUInt32(buffer, 5);
                var stream = new MemoryStream();
                using var w = new BinaryWriter(stream);
                w.Write(Magic); w.Write((byte)2); w.Write(nonce); w.Write(id);
                w.Write((byte)players); w.Write((byte)limit);
                w.Write(build); w.Write(Clean(name));
                try { socket.SendTo(stream.GetBuffer(), (int)stream.Length, SocketFlags.None, from); }
                catch (SocketException) { }
            }
        }

        public void Collect(Action<Reply> found)
        {
            for (int n = 0; n < 64 && Next(out int size, out var from); n++)
            {
                if (size < 21 || BitConverter.ToUInt32(buffer, 0) != Magic || buffer[4] != 2) continue;
                Reply reply;
                try
                {
                    using var r = new BinaryReader(new MemoryStream(buffer, 5, size - 5));
                    reply = new Reply { nonce = r.ReadUInt32(), host = r.ReadUInt64(), players = r.ReadByte(), limit = r.ReadByte(),
                        build = Clean(r.ReadString()), name = Clean(r.ReadString()), address = ((IPEndPoint)from).Address.ToString(),
                        port = (ushort)(((IPEndPoint)from).Port - 1) };
                }
                catch (Exception e) when (e is IOException or FormatException or ArgumentException) { continue; }
                found(reply);
            }
        }
    }
}
