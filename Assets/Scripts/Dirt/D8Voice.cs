using System;

namespace CedarRally
{
    /// <summary>
    /// Recorded D8H engine and tracks. The recordings are cut into engine cycles (two turns) and read in step with the rpm;
    /// now and then a layer blends over to a similar cycle, so no loop is heard. Made by .work/harness/d8h/engine/export.py.
    /// No Unity types in here: it runs on the audio thread and in the offline check.
    /// </summary>
    public sealed class D8Voice
    {
        const int Fade = 4, Choices = 6, SourceRate = 48000;
        const float TopSpeed = 2.8f, Level = .09985f;

        sealed class Layer
        {
            public short[] pcm; public float scale; public float[] marks; public int[] jumps; public int cycles;
            int a, b = -1, k, left = 8;

            public void Start(int cycle) { a = cycle; }

            float At(int cycle, float part)
            {
                double p = marks[cycle] + (double)(marks[cycle + 1] - marks[cycle]) * part;
                return Sample(pcm, p) * scale;
            }

            public float Read(float part)
            {
                float v = At(a, part);
                if (b < 0) return v;
                float m = .5f - .5f * (float)Math.Cos(Math.PI * (k + part) / Fade);
                return v * (float)Math.Sqrt(1 - m) + At(b, part) * (float)Math.Sqrt(m);
            }

            /// <summary>Called once per finished cycle.</summary>
            public void Next(D8Voice v)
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
        }

        sealed class Chain
        {
            // Two overlapping pieces of the track recording, from random places.
            readonly double[] at = new double[2]; float turn;
            public void Start(D8Voice v) { at[0] = v.Place(); at[1] = v.Place(); }
            public float Tick(D8Voice v, float speed)
            {
                float share = Math.Min(speed / TopSpeed, 1);
                if (share < .004f) return 0;
                float before = turn; turn += v.dt / 2.2f;
                if (before < .5f && turn >= .5f) at[1] = v.Place();
                if (turn >= 1) { turn -= 1; at[0] = v.Place(); }
                double step = (.72 + .36 * share) * SourceRate * v.dt; at[0] += step; at[1] += step;
                float angle = (float)Math.PI * turn;                 // piece 0 is silent at 0 and 1, piece 1 at a half
                float mix = (float)Math.Sin(angle) * Sample(v.track, at[0]) + Math.Abs((float)Math.Cos(angle)) * Sample(v.track, at[1]);
                return mix * v.trackScale * (float)Math.Pow(share, .7);
            }
        }

        readonly Layer low, mid, high, sub; readonly Chain chainL = new Chain(), chainR = new Chain();
        readonly short[] track; readonly float trackScale, dt, darkStep;
        uint seed = 8; float cycle, dark;

        public D8Voice(byte[] file, int rate)
        {
            dt = 1f / rate; darkStep = 1 - (float)Math.Exp(-2 * Math.PI * 1500 / rate);
            if (BitConverter.ToInt32(file, 0) != 0x31483844) throw new ArgumentException("Not a D8 sound file");
            int at = 8; low = ReadLayer(file, ref at); mid = ReadLayer(file, ref at); high = ReadLayer(file, ref at); sub = ReadLayer(file, ref at);
            track = ReadPcm(file, ref at, out trackScale); chainL.Start(this); chainR.Start(this);
        }

        static short[] ReadPcm(byte[] f, ref int at, out float scale)
        {
            var pcm = new short[BitConverter.ToInt32(f, at)]; scale = BitConverter.ToSingle(f, at + 4); at += 8;
            Buffer.BlockCopy(f, at, pcm, 0, pcm.Length * 2); at += pcm.Length * 2; return pcm;
        }

        static Layer ReadLayer(byte[] f, ref int at)
        {
            var l = new Layer(); l.pcm = ReadPcm(f, ref at, out l.scale); l.cycles = BitConverter.ToInt32(f, at); int first = BitConverter.ToInt32(f, at + 4); at += 8;
            l.marks = new float[l.cycles + 1]; Buffer.BlockCopy(f, at, l.marks, 0, l.marks.Length * 4); at += l.marks.Length * 4;
            l.jumps = new int[l.cycles * Choices]; Buffer.BlockCopy(f, at, l.jumps, 0, l.jumps.Length * 4); at += l.jumps.Length * 4;
            l.Start(first); return l;
        }

        static float Sample(short[] pcm, double p)
        {
            int i = (int)p; if (i < 0) return pcm[0]; if (i >= pcm.Length - 1) return pcm[pcm.Length - 1];
            float f = (float)(p - i); return pcm[i] + (pcm[i + 1] - pcm[i]) * f;
        }

        int Pick(int n) { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return (int)(seed % (uint)n); }
        double Place() => Pick(track.Length - (int)(2.6f * SourceRate));
        static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

        /// <summary>One sample. Belt speeds in m/s, load 0..1; run fades the engine in while the starter turns it.</summary>
        public void Tick(float rpm, float load, float left, float right, float run, float extra, out float outL, out float outR)
        {
            cycle += rpm / 120 * dt;
            if (cycle >= 1) { cycle -= 1; low.Next(this); mid.Next(this); high.Next(this); sub.Next(this); }
            float s = Clamp01((rpm - 740) / 200), u = Clamp01((rpm - 1120) / 160), e = 0;
            if (s < 1) e += low.Read(cycle) * (float)Math.Sqrt(1 - s);
            if (s > 0 && u < 1) e += mid.Read(cycle) * (float)Math.Sqrt(s * (1 - u));
            if (u > 0) e += high.Read(cycle) * (float)Math.Sqrt(u * s);
            dark += (e - dark) * darkStep; e = dark + (e - dark) * (.55f + .75f * load);
            e = (e + sub.Read(cycle) * (.45f + .45f * load)) * (.5f + .25f * Clamp01((rpm - 550) / 850) + .35f * load) * run;
            float l = chainL.Tick(this, left), r = chainR.Tick(this, right);
            outL = Soft((e + .5f * l + .17f * r) * Level + extra); outR = Soft((e + .17f * l + .5f * r) * Level + extra);
        }

        static float Soft(float v) => (float)Math.Tanh(v * 1.15f) / 1.15f;
    }
}
