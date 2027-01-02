using System;

namespace CedarRally
{
    /// <summary>Random numbers for the audio thread.</summary>
    internal sealed class Dice { uint seed; public Dice(uint seed) { this.seed = seed; } public int Pick(int n) { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return (int)(seed % (uint)n); } public float Roll() => Pick(1 << 20) / (float)(1 << 20); }

    /// <summary>A recording cut into engine cycles (two turns), read in step with the rpm. Now and then it blends over to a similar cycle, so no loop is heard.</summary>
    internal sealed class CycleLayer
    {
        const int Fade = 4, Choices = 6;
        public short[] pcm; public float scale; public float[] marks; public int[] jumps; public int cycles;
        int a, b = -1, k, left = 8;

        public void Start(int cycle) { a = cycle; }

        float At(int cycle, float part)
        {
            double p = marks[cycle] + (double)(marks[cycle + 1] - marks[cycle]) * part;
            return Sample(pcm, p) * scale;
        }

        public float Play(float part)
        {
            float v = At(a, part);
            if (b < 0) return v;
            float m = .5f - .5f * (float)Math.Cos(Math.PI * (k + part) / Fade);
            return v * (float)Math.Sqrt(1 - m) + At(b, part) * (float)Math.Sqrt(m);
        }

        /// <summary>Called once per finished cycle.</summary>
        public void Next(Dice v)
        {
            if (b >= 0)
            {
                b++; k++; a++;
                if (k == Fade) { a = b; b = -1; left = 4 + v.Pick(6); }
            }
            else a++;
            if (b >= 0) return;
            left--;
            if (left > 0 && a < cycles - Fade - 2) return;
            b = jumps[a * Choices + v.Pick(Choices)]; k = 0;
        }

        public static short[] ReadPcm(byte[] f, ref int at, out float scale)
        {
            var pcm = new short[BitConverter.ToInt32(f, at)]; scale = BitConverter.ToSingle(f, at + 4); at += 8;
            Buffer.BlockCopy(f, at, pcm, 0, pcm.Length * 2); at += pcm.Length * 2; return pcm;
        }

        public static CycleLayer Read(byte[] f, ref int at)
        {
            var l = new CycleLayer(); l.pcm = ReadPcm(f, ref at, out l.scale); l.cycles = BitConverter.ToInt32(f, at); int first = BitConverter.ToInt32(f, at + 4); at += 8;
            l.marks = new float[l.cycles + 1]; Buffer.BlockCopy(f, at, l.marks, 0, l.marks.Length * 4); at += l.marks.Length * 4;
            l.jumps = new int[l.cycles * Choices]; Buffer.BlockCopy(f, at, l.jumps, 0, l.jumps.Length * 4); at += l.jumps.Length * 4;
            l.Start(first); return l;
        }

        public static float Sample(short[] pcm, double p)
        {
            int i = (int)p; if (i < 0) return pcm[0]; if (i >= pcm.Length - 1) return pcm[pcm.Length - 1];
            float f = (float)(p - i); return pcm[i] + (pcm[i + 1] - pcm[i]) * f;
        }
    }

    /// <summary>Steel track: two overlapping pieces of a recording, from random places, faster and louder with the belt.</summary>
    internal sealed class TrackClank
    {
        const int SourceRate = 48000;
        readonly short[] track; readonly float scale, dt, topSpeed; readonly Dice dice; readonly double[] at = new double[2]; float turn;
        public TrackClank(short[] track, float scale, Dice dice, float dt, float topSpeed) { this.track = track; this.scale = scale; this.dice = dice; this.dt = dt; this.topSpeed = topSpeed; at[0] = Place(); at[1] = Place(); }
        double Place() => dice.Pick(track.Length - (int)(2.6f * SourceRate));
        public float Tick(float speed)
        {
            float share = Math.Min(speed / topSpeed, 1);
            if (share < .004f) return 0;
            float before = turn; turn += dt / 2.2f;
            if (before < .5f && turn >= .5f) at[1] = Place();
            if (turn >= 1) { turn -= 1; at[0] = Place(); }
            double step = (.72 + .36 * share) * SourceRate * dt; at[0] += step; at[1] += step;
            float angle = (float)Math.PI * turn;                                     // piece 0 is silent at 0 and 1, piece 1 at a half
            float mix = (float)Math.Sin(angle) * CycleLayer.Sample(track, at[0]) + Math.Abs((float)Math.Cos(angle)) * CycleLayer.Sample(track, at[1]);
            return mix * scale * (float)Math.Pow(share, .7);
        }
    }
}
