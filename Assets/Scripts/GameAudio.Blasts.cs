using System.Threading.Tasks;
using UnityEngine;

namespace AlliantTower
{
    public partial class GameAudio
    {
        const int BlastRate = 48000, Reflections = 3;
        sealed class Blast
        {
            public readonly float[] samples = new float[2 * 4 * BlastRate];
            public readonly BlastPaths.Echo[] paths = new BlastPaths.Echo[Reflections];
            public readonly AudioSource[] sources = new AudioSource[1 + Reflections];
            public readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[1 + Reflections];
            public AudioClip clip, early;
            public readonly float[] scattered = new float[2 * BlastRate];
            public Task render;
            public Vector3 at;
            public int count;
            public double time, end;
            public float size, distance, obstruction;
            public bool cancelled, ducked;
        }

        readonly Blast[] blasts = new Blast[MaxExplosions];
        int serial;
        byte[] blastEnvelope;
        [Header("Blast audition (Play Mode, component context menu)")]
        [Range(1, 80)] public float testRadius = 12;
        [Range(1, 1000)] public float testDistance = 50;
        public bool shock = true, roar = true, tail = true, rattles = true, echoes = true;
        Vector3 testOrigin;

        [ContextMenu("Audition blast ahead")]
        void Audition()
        {
            if (!ears) return;
            testOrigin = ears.position + ears.forward * testDistance;
            Replay();
        }

        [ContextMenu("Replay at saved position")]
        void Replay()
        {
            if (ears) StartBlast(testOrigin, testRadius, 12345,
                (shock ? 1 : 0) | (roar ? 2 : 0) | (tail ? 4 : 0) | (rattles ? 8 : 0), echoes);
        }

        public void Explosion(Vector3 at, float radius = 8) =>
            StartBlast(at, radius, unchecked(++serial * 7919), 15, true);

        void StartBlast(Vector3 at, float radius, int seed, int layers, bool reflect)
        {
            if (!ears || Distance(at) > 3000) return;
            double now = AudioSettings.dspTime;
            Blast b = null;
            for (int i = 0; i < blasts.Length; i++)
            {
                var candidate = blasts[i] ??= new Blast();
                if (candidate.render != null) continue;
                if (candidate.end <= now) { b = candidate; break; }
                if (now < candidate.time + candidate.distance / SpeedOfSound + .18) continue;
                if (b == null || candidate.time < b.time) b = candidate;
            }
            // Coalesce bursts while all renderers are busy or still playing their attacks.
            if (b == null) return;
            foreach (var source in b.sources) if (source) source.Stop();
            b.time = now;
            b.at = at;
            b.distance = Distance(at);
            b.size = LogRange(2, 65, radius);
            b.cancelled = b.ducked = false;
            float wet = BlastPaths.Trace(at, ears.position, b.paths, out b.count, out b.obstruction, true);
            if (!reflect || b.count == 0) { wet = 0; b.count = 0; }
            if (blastEnvelope == null) blastEnvelope = Resources.Load<TextAsset>("Sounds/BlastEnvelope").bytes;
            // Only PCM math runs on the worker. A slot owns its buffer until completion.
            b.render = Task.Run(() =>
            {
                BlastSynth.Render(b.samples, BlastRate, b.size, seed, wet, layers, blastEnvelope);
                if (b.count > 0) BlastSynth.Scatter(b.samples, b.scattered, BlastRate, seed);
            });
        }

        void UpdateBlasts()
        {
            double now = AudioSettings.dspTime;
            foreach (var b in blasts)
            {
                if (b == null || b.cancelled && b.render == null) continue;
                if (b.render != null)
                {
                    if (!b.render.IsCompleted) continue;
                    var error = b.render.Exception;
                    b.render = null;
                    if (error != null) { Debug.LogException(error); b.cancelled = true; }
                    if (b.cancelled) continue;
                    if (!b.clip) b.clip = AudioClip.Create("Procedural blast", b.samples.Length / 2, 2, BlastRate, false);
                    b.clip.SetData(b.samples, 0);
                    if (b.count > 0)
                    {
                        if (!b.early) b.early = AudioClip.Create("Facade return", b.scattered.Length, 1, BlastRate, false);
                        b.early.SetData(b.scattered, 0);
                    }
                    float reach = Mathf.Lerp(14, 95, b.size);
                    float gain = Mathf.Lerp(.54f, 1, b.size);
                    b.time = System.Math.Max(b.time, AudioSettings.dspTime + .01 - b.distance / SpeedOfSound);
                    Emit(b, 0, b.at, b.distance, gain * (1 - .65f * b.obstruction), reach,
                        Mathf.Lerp(22000, 850, Mathf.Sqrt(b.obstruction)));
                    for (int i = 0; i < b.count; i++)
                    {
                        var path = b.paths[i];
                        Emit(b, i + 1, path.point, path.distance, gain * path.gain *
                            Mathf.Min(1, reach / Mathf.Max(1, b.distance)), 3000, path.cutoff);
                    }
                }
                double arrival = b.time + b.distance / SpeedOfSound;
                if (!b.ducked && now >= arrival + .065)
                {
                    b.ducked = true;
                    float proximity = 1 - Mathf.Clamp01(b.distance / Mathf.Lerp(6, 40, b.size));
                    if (proximity > 0 && ears && ears.TryGetComponent<AudioLimiter>(out var limiter))
                        limiter.Duck(proximity * (1 - b.obstruction));
                }
            }
        }

        void Emit(Blast b, int i, Vector3 point, float metres, float gain, float reach, float cutoff)
        {
            if (!b.sources[i])
            {
                var go = new GameObject(i == 0 ? "Blast" : "Reflection");
                go.transform.SetParent(transform, false);
                b.sources[i] = Source(go);
                b.filters[i] = go.AddComponent<AudioLowPassFilter>();
            }
            var s = b.sources[i];
            s.transform.position = point;
            s.clip = i == 0 ? b.clip : b.early;
            s.priority = i == 0 ? 32 : 150;
            s.spread = i == 0 ? Mathf.Lerp(120, 25, b.distance / 80) : 15;
            s.minDistance = reach;
            s.volume = gain;
            b.filters[i].cutoffFrequency = Mathf.Clamp(cutoff * Mathf.Exp(-metres / 290), 380, 22000);
            double start = b.time + metres / SpeedOfSound;
            s.PlayScheduled(start);
            b.end = System.Math.Max(b.end, start + s.clip.length);
        }

        void ResetBlasts(bool dispose)
        {
            foreach (var b in blasts)
            {
                if (b == null) continue;
                b.cancelled = true;
                b.end = 0;
                foreach (var source in b.sources) if (source) source.Stop();
                if (dispose && b.clip) Destroy(b.clip);
                if (dispose && b.early) Destroy(b.early);
            }
        }
    }
}
