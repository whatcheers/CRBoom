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
        const float TopSpeed = 2.8f, Level = .09985f;

        readonly CycleLayer low, mid, high, sub; readonly TrackClank chainL, chainR;
        readonly short[] track; readonly float trackScale, dt, darkStep;
        readonly Dice dice = new(8); float cycle, dark;

        public D8Voice(byte[] file, int rate)
        {
            dt = 1f / rate; darkStep = 1 - (float)Math.Exp(-2 * Math.PI * 1500 / rate);
            if (BitConverter.ToInt32(file, 0) != 0x31483844) throw new ArgumentException("Not a D8 sound file");
            int at = 8; low = CycleLayer.Read(file, ref at); mid = CycleLayer.Read(file, ref at); high = CycleLayer.Read(file, ref at); sub = CycleLayer.Read(file, ref at);
            track = CycleLayer.ReadPcm(file, ref at, out trackScale); chainL = new TrackClank(track, trackScale, dice, dt, TopSpeed); chainR = new TrackClank(track, trackScale, dice, dt, TopSpeed);
        }

        static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

        /// <summary>One sample. Belt speeds in m/s, load 0..1; run fades the engine in while the starter turns it.</summary>
        public void Tick(float rpm, float load, float left, float right, float run, float extra, out float outL, out float outR)
        {
            cycle += rpm / 120 * dt;
            if (cycle >= 1) { cycle -= 1; low.Next(dice); mid.Next(dice); high.Next(dice); sub.Next(dice); }
            float s = Clamp01((rpm - 740) / 200), u = Clamp01((rpm - 1120) / 160), e = 0;
            if (s < 1) e += low.Play(cycle) * (float)Math.Sqrt(1 - s);
            if (s > 0 && u < 1) e += mid.Play(cycle) * (float)Math.Sqrt(s * (1 - u));
            if (u > 0) e += high.Play(cycle) * (float)Math.Sqrt(u * s);
            dark += (e - dark) * darkStep; e = dark + (e - dark) * (.55f + .75f * load);
            e = (e + sub.Play(cycle) * (.45f + .45f * load)) * (.5f + .25f * Clamp01((rpm - 550) / 850) + .35f * load) * run;
            float l = chainL.Tick(left), r = chainR.Tick(right);
            outL = Soft((e + .5f * l + .17f * r) * Level + extra); outR = Soft((e + .17f * l + .5f * r) * Level + extra);
        }

        static float Soft(float v) => (float)Math.Tanh(v * 1.15f) / 1.15f;
    }
}
