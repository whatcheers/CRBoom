using UnityEngine;

namespace CedarRally
{
    /// <summary>Feeds the excavator's sound (<see cref="CatVoice"/>) on the audio thread. The starter is made.</summary>
    public sealed class ExcavatorEngine : MonoBehaviour
    {
        public Excavator digger;
        volatile float wantRevs = 800, wantLoad, wantFlow, wantTurning, wantL, wantR, wantSoil, wantPour, struck; volatile bool driven, backing;
        float dt, age, gain, revs, load, flow, turning, left, right, soil, pour, starter, hunt, air; uint seed = 7; int knocks; float carried; CatVoice voice;
        /// <summary>Loudest sample since a test last set it to 0.</summary>
        public volatile float Peak;

        void Awake()
        {
            int rate = AudioSettings.outputSampleRate; dt = 1f / rate; var file = Resources.Load<TextAsset>("Dirt/cat320-engine"); if (!file) { Debug.LogError("Excavator sound is missing"); enabled = false; return; }
            voice = new CatVoice(file.bytes, rate); Resources.UnloadAsset(file); var s = gameObject.AddComponent<AudioSource>(); s.spatialBlend = 0; s.loop = true; s.clip = AudioClip.Create("quiet", rate, 1, rate, false); s.Play();
        }
        void Update()
        {
            if (!digger) { driven = false; return; }
            wantRevs = Mathf.Clamp(digger.Revs, 600, 2000); wantLoad = digger.Strain; wantFlow = digger.Flow; wantTurning = Mathf.Clamp01(digger.Turning); wantL = Mathf.Abs(digger.BeltL); wantR = Mathf.Abs(digger.BeltR);
            wantSoil = Mathf.InverseLerp(4000, 70000, digger.DigForce) * Mathf.Clamp01(digger.BucketSpeed / .8f); float fell = Time.deltaTime > 0 ? Mathf.Max(0, carried - digger.Load) / Time.deltaTime : 0; carried = digger.Load; wantPour = Mathf.Lerp(wantPour, Mathf.Clamp01(fell / 1200), .2f);
            backing = digger.BeltL < -.15f && digger.BeltR < -.15f; if (digger.Knocks != knocks) { knocks = digger.Knocks; struck = digger.Knock; } driven = digger.Driven;
        }
        float Tone(ref float phase, float hz) { phase += hz * dt; phase -= Mathf.Floor(phase); return Mathf.Sin(phase * 2 * Mathf.PI); }

        void OnAudioFilterRead(float[] data, int channels)
        {
            bool on = driven; if (voice == null || !on && gain == 0) return; if (struck > 0) { voice.Knock(struck); struck = 0; }
            for (int i = 0; i < data.Length; i += channels)
            {
                gain = Mathf.MoveTowards(gain, on ? 1 : 0, dt * (on ? 14 : 3)); if (gain == 0) { age = revs = load = flow = turning = left = right = soil = pour = 0; return; }
                age = Mathf.Min(age + dt, 2); float run = Mathf.Clamp01((age - .55f) * 4); revs += (Mathf.Lerp(200, wantRevs + 150 * (1 - run), run) - revs) * dt * 15;
                load += (wantLoad - load) * dt * 10; flow += (wantFlow - flow) * dt * 20; turning += (wantTurning - turning) * dt * 14; left += (wantL - left) * dt * 24; right += (wantR - right) * dt * 24; soil += (wantSoil - soil) * dt * 14; pour += (wantPour - pour) * dt * 9;
                float extra = 0; if (run < 1) { seed = unchecked(seed * 1664525u + 1013904223u); air += (seed / 2147483648f - 1 - air) * dt * 6800; extra = (1 - run) * (.06f * Tone(ref starter, 72 + revs * 1.5f) + .09f * air); }
                voice.Tick(revs + 5 * Tone(ref hunt, .8f), load, flow, turning, left, right, soil, pour, backing, .15f + .85f * run, extra, out float l, out float r);
                if (l > Peak) Peak = l; data[i] = gain * (channels == 1 ? (l + r) * .5f : l); if (channels > 1) data[i + 1] = gain * r; for (int c = 2; c < channels; c++) data[i + c] = 0;
            }
        }
    }
}
