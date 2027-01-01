using System;
using UnityEngine;

namespace CedarRally
{
    // Iowa DNR depth estimates resampled offline in map metres, x east, z north.
    // The grid is a lookup table, not a claim of ten-metre survey accuracy.
    internal sealed class BedrockMap
    {
        const int Width = 1001, Height = 814;
        const float West = -2500, South = -5700, Spacing = 10;
        readonly ushort[] cm;
        internal readonly float MaxDepth;
        internal const float ControlDepth = 2;
        // The survey has steps of about a metre and its lowest one reads 0, rock at the surface. Every lawn keeps at least this much soil.
        const float Least = 1;

        internal BedrockMap(bool control)
        {
            MaxDepth = ControlDepth;
            if (control) return;
            var asset = Resources.Load<TextAsset>("Dirt/bed");
            if (!asset || asset.bytes.Length != Width * Height * 2)
                throw new InvalidOperationException("Missing or invalid Dirt/bed.bytes");
            cm = new ushort[Width * Height];
            Buffer.BlockCopy(asset.bytes, 0, cm, 0, cm.Length * 2);
            Resources.UnloadAsset(asset);
            int missing = 0;
            foreach (ushort value in cm)
            {
                if (value == ushort.MaxValue) { missing++; continue; }
                MaxDepth = Mathf.Max(MaxDepth, value * .01f);
            }
            if (MaxDepth > 8191 * .025f)
                throw new InvalidOperationException("Mapped thickness exceeds packed soil capacity");
            Debug.Log($"DIRT mapped depth max {MaxDepth:F2} m, {missing} missing samples of {cm.Length}");
        }

        internal float Depth(float x, float z)
        {
            if (cm == null) return ControlDepth;
            float u = (x-West)/Spacing, v = (z-South)/Spacing;
            if (u < 0 || v < 0 || u > Width-1 || v > Height-1) return ControlDepth;
            int i = Math.Min((int)u, Width-2), j = Math.Min((int)v, Height-2);
            int k = j*Width+i;
            int a = cm[k], b = cm[k+1], c = cm[k+Width], d = cm[k+Width+1];
            if (a == 65535 || b == 65535 || c == 65535 || d == 65535) return ControlDepth;
            float south = a + (b-a)*(u-i), north = c + (d-c)*(u-i);
            return Mathf.Max(Least, (south + (north-south)*(v-j))*.01f);
        }
    }
}
