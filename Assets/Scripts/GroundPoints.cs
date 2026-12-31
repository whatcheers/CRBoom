using System;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// Points around a building in few bytes: the lowest corner as three floats, then each point as three whole
    /// numbers of centimetres from there. Reaches 655 m, wider than any building.
    /// </summary>
    public static class GroundPoints
    {
        const float Step = .01f;
        const int Head = 12, Each = 6;

        public static byte[] Pack(Vector3[] points)
        {
            if (points == null || points.Length == 0) return Array.Empty<byte>();
            Vector3 low = points[0], high = low;
            foreach (var p in points) { low = Vector3.Min(low, p); high = Vector3.Max(high, p); }
            var size = high - low;
            if (Mathf.Max(size.x, size.y, size.z) > ushort.MaxValue * Step) throw new ArgumentException($"Ground points spread over {size}, too wide to pack");
            var bytes = new byte[Head + points.Length * Each];
            for (int a = 0; a < 3; a++) BitConverter.GetBytes(low[a]).CopyTo(bytes, a * 4);
            for (int i = 0; i < points.Length; i++)
                for (int a = 0; a < 3; a++)
                {
                    int n = Mathf.RoundToInt((points[i][a] - low[a]) / Step), at = Head + i * Each + a * 2;
                    bytes[at] = (byte)n;
                    bytes[at + 1] = (byte)(n >> 8);
                }
            return bytes;
        }

        public static Vector3[] Unpack(byte[] bytes)
        {
            if (bytes == null || bytes.Length < Head + Each) return null;
            var low = new Vector3(BitConverter.ToSingle(bytes, 0), BitConverter.ToSingle(bytes, 4), BitConverter.ToSingle(bytes, 8));
            var points = new Vector3[(bytes.Length - Head) / Each];
            for (int i = 0; i < points.Length; i++)
                for (int a = 0; a < 3; a++) points[i][a] = low[a] + BitConverter.ToUInt16(bytes, Head + i * Each + a * 2) * Step;
            return points;
        }
    }
}
