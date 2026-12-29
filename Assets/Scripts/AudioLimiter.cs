using UnityEngine;

namespace AlliantTower
{
    /// <summary>Sits on the listener and turns the whole mix down while it is too loud, so many sounds at once do not crackle.</summary>
    public class AudioLimiter : MonoBehaviour
    {
        const float Ceiling = .9f, RecoverPerSecond = 1.5f;

        float[] held;                                                             // the block before this one: playing it a block late lets the volume drop before a loud one starts
        float gain = 1, heldLimit = 1;
        int sampleRate;
        float pendingDuck;
        float hearing = 1;

        public void Duck(float amount) => System.Threading.Interlocked.Exchange(ref pendingDuck, Mathf.Clamp01(amount));

        void Awake() { sampleRate = AudioSettings.outputSampleRate; }

        // Runs on the audio thread
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (held == null || held.Length != data.Length) { held = new float[data.Length]; heldLimit = 1; }
            float duck = System.Threading.Interlocked.Exchange(ref pendingDuck, 0f);
            float target = Mathf.Min(hearing, 1 - .55f * duck);
            float peak = 0;
            foreach (float x in data) peak = Mathf.Max(peak, Mathf.Abs(x));
            float limit = peak > Ceiling ? Ceiling / peak : 1;                    // the most this block can take
            int frames = data.Length / channels;
            float next = Mathf.Min(gain + RecoverPerSecond * frames / Mathf.Max(sampleRate, 1), Mathf.Min(limit, heldLimit));
            for (int f = 0; f < frames; f++)
            {
                float t = (float)f / frames;
                float g = Mathf.Lerp(gain, next, t) * Mathf.Lerp(hearing, target, t);
                for (int c = 0; c < channels; c++)
                {
                    int i = f * channels + c;
                    float now = data[i];
                    data[i] = held[i] * g;
                    held[i] = now;
                }
            }
            gain = next;
            hearing = Mathf.Min(1, target + .85f * frames / Mathf.Max(sampleRate, 1));
            heldLimit = limit;
        }
    }
}
