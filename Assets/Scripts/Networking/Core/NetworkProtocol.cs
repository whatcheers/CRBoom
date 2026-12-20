using System;
using System.Text;

namespace CedarRally
{
    public static class NetworkProtocol
    {
        public const int Revision = 4;
        public const ushort Port = 7777;
        public const int TickRate = 50;

        public static byte[] Hello(string version, string city, string physics)
        {
            if (string.IsNullOrEmpty(city) || string.IsNullOrEmpty(physics))
                throw new InvalidOperationException("Missing build fingerprints. Rebuild downtown.");
            return Encoding.UTF8.GetBytes($"{Revision}\n{version}\n{city}\n{physics}");
        }

        public static string Reject(byte[] expected, byte[] received, int connected, int limit)
        {
            if (received == null || received.Length > 512) return "Invalid handshake";
            var local = Encoding.UTF8.GetString(expected).Split('\n');
            var remote = Encoding.UTF8.GetString(received).Split('\n');
            if (remote.Length != 4) return "Invalid handshake";
            if (local[0] != remote[0]) return "Network protocol mismatch";
            if (local[1] != remote[1]) return "Game version mismatch";
            if (local[2] != remote[2]) return "City content mismatch";
            if (local[3] != remote[3]) return "Vehicle physics mismatch";
            return connected >= limit ? "Session full" : null;
        }
    }
}
