using UnityEngine;

namespace CedarRally
{
    /// <summary>A six cylinder diesel made from numbers: firing pulses, rattle and track clatter. Silent while nobody drives.</summary>
    public sealed class BulldozerEngine : MonoBehaviour
    {
        public Bulldozer dozer;
        double phase, clack;
        float low, revs = 700, load, loud;
        uint seed = 7;
        int rate;
        volatile float wantRevs = 700, wantLoad, wantBelt, wantLoud;

        void Awake()
        {
            rate = AudioSettings.outputSampleRate;
            var s = gameObject.AddComponent<AudioSource>();
            s.spatialBlend = 0; s.loop = true; s.clip = AudioClip.Create("quiet", rate, 1, rate, false); s.Play();
        }

        void Update()
        {
            if (!dozer) return;
            wantRevs = dozer.Revs; wantLoad = dozer.Strain; wantBelt = (Mathf.Abs(dozer.BeltL) + Mathf.Abs(dozer.BeltR)) / 2; wantLoud = dozer.Driven ? .35f : 0;
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (rate == 0) return;
            for (int i = 0; i < data.Length; i += channels)
            {
                revs += (wantRevs - revs) * .0004f; load += (wantLoad - load) * .0004f; loud += (wantLoud - loud) * .0001f;
                phase += revs / 60 * 3 / rate; if (phase >= 1) phase -= 1;         // six cylinders fire three times a turn
                seed = seed * 1664525 + 1013904223;
                float noise = seed / 2147483648f - 1, p = (float)phase;
                float bang = Mathf.Exp(-p * (7 - 3 * load)) * Mathf.Sin(p * 19) + .35f * Mathf.Sin(p * 6.283f), hiss = noise * (.08f + .16f * load) * Mathf.Exp(-p * 4);
                clack += wantBelt / .2f / rate; if (clack >= 1) clack -= 1;
                float shoe = wantBelt > .05f ? noise * Mathf.Exp(-(float)clack * 30) * .22f : 0;
                low += (bang * (.55f + .6f * load) + hiss - low) * .16f;
                float o = (low + shoe * .4f) * loud;
                for (int c = 0; c < channels; c++) data[i + c] = o;
            }
        }
    }
}
