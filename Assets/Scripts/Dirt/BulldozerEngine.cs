using UnityEngine;

namespace CedarRally
{
    /// <summary>D8H sound: recorded engine and tracks (<see cref="D8Voice"/>), with a made starter and implement pump.</summary>
    public sealed class BulldozerEngine : MonoBehaviour
    {
        public Bulldozer dozer;
        volatile float wantRevs, wantLoad, wantLeft, wantRight, wantPump;
        volatile bool driven;
        float dt, age, gain, revs, load, pump, left, right, starter, vane, hunt, air;
        uint seed = 7;
        D8Voice voice;
        /// <summary>Loudest sample since a test last set it to 0.</summary>
        public volatile float Peak;

        void Awake()
        {
            int rate = AudioSettings.outputSampleRate;
            dt = 1f / rate;
            var file = Resources.Load<TextAsset>("Dirt/d8-engine");
            if (!file) { Debug.LogError("D8 engine sound is missing"); enabled = false; return; }
            voice = new D8Voice(file.bytes, rate);
            Resources.UnloadAsset(file);
            var s = gameObject.AddComponent<AudioSource>();
            s.spatialBlend = 0; s.loop = true; s.clip = AudioClip.Create("quiet", rate, 1, rate, false); s.Play();
        }

        void Update()
        {
            if (!dozer) { driven = false; return; }
            wantRevs = Mathf.Clamp(dozer.Revs, 400, 1600);
            wantLoad = Mathf.Clamp01(dozer.Strain);
            wantPump = Mathf.Clamp01(dozer.HydraulicLoad);
            wantLeft = Mathf.Abs(dozer.BeltL);
            wantRight = Mathf.Abs(dozer.BeltR);
            driven = dozer.Driven;
        }

        float Tone(ref float phase, float hz)
        {
            phase += hz * dt;
            phase -= Mathf.Floor(phase);
            return Mathf.Sin(phase * 2 * Mathf.PI);
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            bool on = driven;
            if (voice == null || !on && gain == 0) return;
            for (int i = 0; i < data.Length; i += channels)
            {
                gain = Mathf.MoveTowards(gain, on ? 1 : 0, dt * (on ? 14 : 3));
                if (gain == 0) { age = revs = pump = left = right = load = 0; return; }
                age = Mathf.Min(age + dt, 2);
                float run = Mathf.Clamp01((age - .46f) * 5);
                float target = Mathf.Lerp(190, wantRevs + 180 * (1 - run), run);
                revs += (target - revs) * dt * 17;
                load += (wantLoad - load) * dt * 10;
                pump += (wantPump - pump) * dt * 22;
                left += (wantLeft - left) * dt * 28;
                right += (wantRight - right) * dt * 28;

                seed = unchecked(seed * 1664525u + 1013904223u);
                air += (seed / 2147483648f - 1 - air) * dt * 6800;
                float extra = pump * (.022f * Tone(ref vane, revs * .46f + 72 * pump) + .05f * air);
                if (run < 1) extra += (1 - run) * (.08f * Tone(ref starter, 58 + revs * 1.36f) + .12f * air);
                voice.Tick(revs + 6 * Tone(ref hunt, .9f), load, left, right, .2f + .8f * run, extra, out float l, out float r);
                if (l > Peak) Peak = l;
                data[i] = gain * (channels == 1 ? (l + r) * .5f : l);
                if (channels > 1) data[i + 1] = gain * r;
                for (int c = 2; c < channels; c++) data[i + c] = 0;
            }
        }
    }
}
