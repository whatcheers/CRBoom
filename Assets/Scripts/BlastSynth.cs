using System;

namespace AlliantTower
{
    /// <summary>Per-event stereo blast generator. All time constants are in seconds.</summary>
    public static class BlastSynth
    {
        // Reuse delay memory on each rendering thread. No state crosses detonations.
        [ThreadStatic] static float[] delays;

        static float Decay(int rate, float seconds) { return (float)Math.Exp(-1.0 / (rate * seconds)); }
        static float Pole(int rate, float hz) { return 1 - Decay(rate, .159155f / hz); }

        static float Noise(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return unchecked((int)state) * (1f / 2147483648f);
        }

        // A damped resonator struck by the frame or pane moving against its stops.
        struct Mode
        {
            readonly float feedback, loss;
            float current, previous;

            public Mode(int rate, float hz, float decay)
            {
                float r = Decay(rate, decay);
                feedback = 2 * r * (float)Math.Cos(2 * Math.PI * hz / rate);
                loss = r * r;
                current = previous = 0;
            }

            public float Strike(float hit)
            {
                float value = feedback * current - loss * previous + hit;
                previous = current;
                current = value;
                return value;
            }
        }

        // Spread the early return over small offsets from neighbouring facade features.
        // Only the initial energy reflects here. The late field already includes diffusion.
        public static void Scatter(float[] source, float[] result, int rate, int seed)
        {
            uint rng = (uint)seed | 1u;
            int a = (int)(rate * (.007f + .003f * Noise(ref rng)));
            int b = (int)(rate * (.019f + .006f * Noise(ref rng)));
            int c = (int)(rate * (.041f + .009f * Noise(ref rng)));
            float tone = 0, k = Pole(rate, 2400 + 600 * Noise(ref rng));
            for (int i = 0; i < result.Length; i++)
            {
                float x = .77f * Fold(source, i);
                if (i >= a) x += .34f * Fold(source, i - a);
                if (i >= b) x -= .23f * Fold(source, i - b);
                if (i >= c) x += .19f * Fold(source, i - c);
                tone += k * (x - tone);
                float f = 1 - (float)i / result.Length;
                result[i] = tone * f * f;
            }
        }


        static float Fold(float[] stereo, int i) { return .55f * (stereo[2*i] + stereo[2*i+1]); }

        // Half-octave RMS envelopes measured from the sharp dry synthesis.
        // 18 bands x 480 five-millisecond frames x two channels, 0.5 dB per step.
        static readonly float[] levels = Levels();
        static float[] Levels()
        {
            var result = new float[256];
            for (int i = 0; i < 255; i++) result[i] = (float)Math.Pow(10, -i / 40.0);
            return result;
        }

        static void Excite(float[] stereo, int rate, float size, ref uint rng, int layers, byte[] envelope)
        {
            Array.Clear(stereo, 0, stereo.Length);
            int frame = 8 * (int)(rate * .005f * (.77f + .4f * size) / 8 + .5f);
            float pitch = 1.18f - .32f * size + .035f * Noise(ref rng);
            for (int band = 0; band < 18; band++)
            {
                if ((layers & (band < 5 ? 4 : band < 10 ? 2 : 1)) == 0) continue;
                float hz = 32 * (float)Math.Pow(2, band * .5) * pitch;
                // Run low bands at a reduced rate, interpolating between outputs.
                int hop = hz < 450 ? 8 : hz < 1700 ? 4 : 1;
                double w = 2 * Math.PI * hz * hop / rate, alpha = Math.Sin(w) / 4;
                float k = (float)(alpha / (1 + alpha)), a = (float)(2 * Math.Cos(w) / (1 + alpha));
                float b = 2 * k - 1, scale = (float)Math.Sqrt(6 / k);
                for (int ch = 0; ch < 2; ch++)
                {
                    float n1=0,n2=0,y1=0,y2=0,z1=0,z2=0,last=0;
                    int pos = (band * 480) * 2 + ch;
                    for (int f = 0; f < 479; f++, pos += 2)
                    {
                        float amp = levels[envelope[pos]] * scale;
                        float delta = (levels[envelope[pos+2]] * scale - amp) * hop / frame;
                        for (int i = f * frame; i < (f+1)*frame; i += hop)
                        {
                            float n = Noise(ref rng);
                            float y = k*(n-n2)+a*y1+b*y2, z = k*(y-y2)+a*z1+b*z2;
                            n2=n1; n1=n; y2=y1; y1=y; z2=z1; z1=z;
                            float next = z * amp;
                            int steps = Math.Min(hop, (f+1)*frame-i);
                            float step = (next-last)/steps;
                            for (int j = 0; j < steps; j++) stereo[(i+j)*2+ch] += last += step;
                            amp += delta;
                        }
                    }
                }
            }
        }

        public static void Render(float[] stereo, int rate, float size, int seed, float wet, int layers, byte[] envelope)
        {
            uint rng = unchecked((uint)seed * 2654435761u) | 1u;
            Excite(stereo, rate, size, ref rng, layers, envelope);
            float tail = 1, tailDecay = Decay(rate, .55f);
            uint rattleRng = rng ^ 0x859b6bacu;
            int nextHit = (int)(rate * (.16f + .056f * Noise(ref rattleRng)));
            float rattleLevel = (layers & 8) == 0 ? 0 : wet * (.001f + .005f * size);
            var frame = new Mode(rate, 615 + 120 * Noise(ref rattleRng), .021f);
            var pane = new Mode(rate, 2800 + 430 * Noise(ref rattleRng), .065f);
            var metal = new Mode(rate, 4330 + 670 * Noise(ref rattleRng), .042f);
            // Four unequal paths with a normalized Hadamard feedback matrix.
            // The feedback gain stays below unity, and every pass loses treble.
            int b = (int)(rate * .0793f) + 1, c = b + (int)(rate * .0971f) + 1;
            int d = c + (int)(rate * .1217f) + 1, end = d + (int)(rate * .1531f) + 1;
            if (delays == null || delays.Length < end) delays = new float[end];
            else Array.Clear(delays, 0, end);
            float[] ring = delays;
            int ia = 0, ib = b, ic = c, id = d;
            float a0 = 0, a1 = 0, a2 = 0, a3 = 0;
            float damping = Pole(rate, 1150), gain = .5f * (.49f + .36f * wet);
            float fade = Math.Max(1, .18f * rate);

            for (int i = 0; i < stereo.Length / 2; i++)
            {
                float dry = Fold(stereo, i), rattle = 0;
                if (rattleLevel > 0 && tail > .008f)
                {
                    float hit = 0;
                    if (i >= nextHit)
                    {
                        hit = Noise(ref rattleRng) * tail * rattleLevel * (48000f / rate);
                        float spacing = .5f + .5f * Noise(ref rattleRng);
                        nextHit = i + 1 + (int)(rate * (.006f + .14f * spacing * spacing * spacing));
                    }
                    rattle = .25f * frame.Strike(hit) + pane.Strike(hit) + .7f * metal.Strike(hit);
                }

                tail *= tailDecay;
                a0 += damping * (ring[ia] - a0);
                a1 += damping * (ring[ib] - a1);
                a2 += damping * (ring[ic] - a2);
                a3 += damping * (ring[id] - a3);
                ring[ia] = dry + gain * (a0 + a1 + a2 + a3);
                ring[ib] = dry + gain * (a0 - a1 + a2 - a3);
                ring[ic] = dry + gain * (a0 + a1 - a2 - a3);
                ring[id] = -dry + gain * (a0 - a1 - a2 + a3);
                if (++ia == b) ia = 0;
                if (++ib == c) ib = b;
                if (++ic == d) ic = c;
                if (++id == end) id = d;


                float room = rattle + .14f * wet * (a0 - a1 + a2 + a3);
                float window = Math.Min(1, (stereo.Length/2-i-1)/fade);
                for (int ch = 0; ch < 2; ch++)
                {
                    int j = 2*i+ch;
                    float x = stereo[j]+room;
                    stereo[j] = window * Math.Max(-.98f, Math.Min(.98f, x / (1 + .68f * Math.Abs(x))));
                }
            }
        }
    }
}
