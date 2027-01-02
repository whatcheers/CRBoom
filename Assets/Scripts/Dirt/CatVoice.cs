using System;

namespace CedarRally
{
    /// <summary>
    /// Cat 320 from recordings: idle, working speed, and the same kind of engine with its pumps loaded, all read in step with the rpm; steel tracks; bucket knocks.
    /// The pump's and the swing motor's whine are made, nine pistons each, at the pitch the recordings show. Packed by .work/harness/cat320/engine/cat_engine.py.
    /// No Unity types in here: it runs on the audio thread and in the offline check.
    /// </summary>
    public sealed class CatVoice
    {
        const float Level = .092f, SourceRate = 48000;
        readonly CycleLayer idle, fast, work; readonly TrackClank left, right; readonly short[][] knocks; readonly float[] knockScale; readonly float dt, rate; readonly Dice dice = new(5);
        float cycle, dark; double pump, motor, alarm;
        // Up to three knocks at once
        readonly int[] which = { -1, -1, -1 }; readonly double[] at = new double[3], pace = new double[3]; readonly float[] loud = new float[3]; int slot, last = -1;
        float grit, grit2, patter;

        public CatVoice(byte[] file, int rate)
        {
            dt = 1f / rate; this.rate = rate; if (BitConverter.ToInt32(file, 0) != 0x30323343) throw new ArgumentException("Not a Cat 320 sound file");
            int p = 8; idle = CycleLayer.Read(file, ref p); fast = CycleLayer.Read(file, ref p); work = CycleLayer.Read(file, ref p);
            var track = CycleLayer.ReadPcm(file, ref p, out float scale); left = new TrackClank(track, scale, dice, dt, 2.4f); right = new TrackClank(track, scale, dice, dt, 2.4f);
            knocks = new short[BitConverter.ToInt32(file, p)][]; knockScale = new float[knocks.Length]; p += 4; for (int i = 0; i < knocks.Length; i++) knocks[i] = CycleLayer.ReadPcm(file, ref p, out knockScale[i]);
        }

        /// <summary>Steel on something hard, 0..1. Never the same recording twice running.</summary>
        public void Knock(float strength)
        {
            int k = dice.Pick(knocks.Length); if (k == last) k = (k + 1) % knocks.Length; last = k;
            at[slot] = 0; pace[slot] = (.84 + .3 * dice.Roll()) * SourceRate / rate; loud[slot] = .12f + .5f * strength; which[slot] = k; slot = (slot + 1) % 3;
        }

        static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
        static float Sine(double turns) => (float)Math.Sin(turns * 2 * Math.PI);
        float Wave(ref double turns, double hz) { turns += hz * dt; if (turns > 1e6) turns -= 1e6; return Sine(turns); }

        /// <summary>One sample. Load, flow, turning, soil and pour 0..1; belts in m/s; run fades the engine in while the starter turns it.</summary>
        public void Tick(float rpm, float load, float flow, float turning, float beltL, float beltR, float soil, float pour, bool backing, float run, float extra, out float outL, out float outR)
        {
            cycle += rpm / 120 * dt; if (cycle >= 1) { cycle -= 1; idle.Next(dice); fast.Next(dice); work.Next(dice); }
            float s = Clamp01((rpm - 1000) / 420), strain = Clamp01(.75f * load + .35f * flow), e = 0;
            if (s < 1) e += idle.Play(cycle) * (float)Math.Sqrt(1 - s);
            if (s > 0) e += (fast.Play(cycle) * (float)Math.Sqrt(1 - strain) + 1.1f * work.Play(cycle) * (float)Math.Sqrt(strain)) * (float)Math.Sqrt(s);
            dark += (e - dark) * (1 - (float)Math.Exp(-2 * Math.PI * 1700 * dt)); e = dark + (e - dark) * (.6f + .6f * load);
            e *= (.58f + .2f * s + .3f * load) * run;

            // Axial piston pump and swing motor: nine strokes a turn, and twice that
            float whine = 0;
            if (flow > .003f || turning > .003f)
            {
                float p = Wave(ref pump, rpm / 60 * 9); whine += flow * (.3f * p + .42f * Sine(pump * 2 + .2) + .1f * Sine(pump * 4)) * (.7f + .5f * load);
                if (turning > .003f) { Wave(ref motor, 90 + 560 * turning); whine += (float)Math.Sqrt(turning) * (.34f * Sine(motor) + .16f * Sine(motor * 2 + .3) + .07f * Sine(motor * 3)); }
            }
            // Earth against steel, and earth that falls
            float noise = dice.Roll() * 2 - 1; grit += (noise - grit) * .16f; grit2 += (grit - grit2) * .02f; patter += ((dice.Pick(900) == 0 ? 1 : 0) * 26 - patter) * .004f;
            float earth = (grit - grit2) * (1.9f * soil * (.4f + Math.Min(patter, 1.6f)) + 1.5f * pour * (.5f + .7f * Math.Min(patter, 1.6f)));
            // Travel alarm, in reverse only: 1.3 kHz, about once a second
            float beep = 0; if (backing) { alarm += dt; double on = alarm % .96; if (on < .5) beep = .2f * (Sine(alarm * 1305) + .2f * Sine(alarm * 3915)) * Clamp01((float)Math.Min(on, .5 - on) * 400); } else alarm = 0;

            float knock = 0; for (int i = 0; i < 3; i++) { if (which[i] < 0) continue; var pcm = knocks[which[i]]; knock += CycleLayer.Sample(pcm, at[i]) * knockScale[which[i]] * loud[i]; at[i] += pace[i]; if (at[i] >= pcm.Length - 1) which[i] = -1; }
            float l = left.Tick(beltL), r = right.Tick(beltR), mid = (e + whine + earth + beep) * Level + knock * .5f + extra;
            outL = Soft(mid + (.52f * l + .2f * r) * Level); outR = Soft(mid + (.2f * l + .52f * r) * Level);
        }
        static float Soft(float v) => (float)Math.Tanh(v * 1.15f) / 1.15f;
    }
}
