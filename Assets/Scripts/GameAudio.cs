using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// Plays every sound in the world. It creates itself, so no scene needs it. Clips come from Resources/Sounds; one that is missing stays silent.
    /// Sounds are quieter, duller and later the farther away they are.
    /// </summary>
    public partial class GameAudio : MonoBehaviour
    {
        public static GameAudio Instance { get; private set; }

        const int Voices = 24, MaxExplosions = 6, MaxCollapses = 3, MaxRubble = 10;
        const float SpeedOfSound = 343f, FadeSeconds = .25f;
        const int SmallestCollapse = 6, LargestCollapse = 300;                    // pieces
        const string VolumeKey = "volume";

        enum Kind { Collapse, Rubble, Other, Reflection }

        class Voice
        {
            public AudioSource source;
            public AudioLowPassFilter muffle;
            public Kind kind;
            public float started;
            public bool fading;
            public bool Busy => source.isPlaying;
        }

        readonly List<Voice> voices = new List<Voice>();
        readonly Dictionary<StructureGraph, (float until, int size)> collapsing = new Dictionary<StructureGraph, (float, int)>();
        readonly BlastPaths.Echo[] launchPaths = new BlastPaths.Echo[Reflections];
        AudioClip collapse, rocketLaunch;
        AudioSource ringing;
        AudioClip[] rubble;
        Transform ears;
        AudioSource downtown, suburban, country;
        float nextRubble;

        public static float Volume
        {
            get => AudioListener.volume;
            set { if (Mathf.Approximately(value, AudioListener.volume)) return; AudioListener.volume = value; PlayerPrefs.SetFloat(VolumeKey, value); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            AudioListener.volume = PlayerPrefs.GetFloat(VolumeKey, .8f);
            Instance = new GameObject("Game Audio").AddComponent<GameAudio>();
            DontDestroyOnLoad(Instance.gameObject);
            Instance.SceneReady();
            SceneManager.sceneLoaded += Instance.OnSceneLoaded;
        }

        public static AudioClip Clip(string name) => Resources.Load<AudioClip>("Sounds/" + name);

        /// <summary>Every clip called name-1, name-2 and so on.</summary>
        public static AudioClip[] Clips(string name) => Enumerable.Range(1, 9).Select(i => Clip($"{name}-{i}")).Where(c => c).ToArray();

        void Awake()
        {
            collapse = Clip("collapse");
            rocketLaunch = Clip("rocket-launch");
            rubble = Clips("rubble");
            for (int i = 0; i < Voices; i++)
            {
                var go = new GameObject("Voice");
                go.transform.SetParent(transform, false);
                voices.Add(new Voice { source = Source(go), muffle = go.AddComponent<AudioLowPassFilter>() });
            }
        }

        internal static void RingEars()
        {
            if (!Instance || Volume <= 0) return;
            if (!Instance.ringing)
            {
                const int rate = 24000;
                var samples = new float[rate * 2];
                for (int i = 0; i < samples.Length; i++)
                {
                    float t = (float)i / rate;
                    float fade = 1 - t * .5f;
                    samples[i] = Mathf.SmoothStep(0, 1, t / .06f) * fade * fade * Mathf.Sin(2 * Mathf.PI * 2650 * t);
                }
                var source = Instance.ringing = Source(Instance.gameObject);
                source.spatialBlend = 0;
                source.volume = .035f;
                source.clip = AudioClip.Create("Ringing ears", samples.Length, 1, rate, false);
                source.clip.SetData(samples, 0);
            }
            if (!Instance.ringing.isPlaying) Instance.ringing.Play();
        }

        /// <summary>A silent sound source placed in the world, set up the way this game needs it.</summary>
        public static AudioSource Source(GameObject go)
        {
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 1;
            s.spread = 60;
            s.dopplerLevel = 0;                                                   // the camera moves in steps, which Doppler turns into warble
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.maxDistance = 3000;
            return s;
        }

        void OnDestroy() { SceneManager.sceneLoaded -= OnSceneLoaded; ResetBlasts(true); }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            foreach (var v in voices) { v.source.Stop(); v.fading = false; }
            ResetBlasts(false);
            collapsing.Clear();
            nextRubble = 0;
            SceneReady();
        }

        void SceneReady()
        {
            var listener = FindAnyObjectByType<AudioListener>();
            ears = listener ? listener.transform : null;
            if (ears && SceneManager.GetActiveScene().name == "DowntownWalk" && !downtown)
            {
                downtown = OutdoorLoop("downtown");
                suburban = OutdoorLoop("suburban");
                country = OutdoorLoop("country");
            }
            if (listener && !listener.GetComponent<AudioLimiter>()) listener.gameObject.AddComponent<AudioLimiter>();
            foreach (var car in FindObjectsByType<CedarRally.RallyCar>())
                if (!car.GetComponent<CedarRally.CarAudio>()) car.gameObject.AddComponent<CedarRally.CarAudio>();
        }

        AudioSource OutdoorLoop(string area)
        {
            var audio = Source(gameObject);
            audio.spatialBlend = 0;
            audio.volume = 0;
            audio.loop = true;
            audio.clip = Clip("ambience-" + area);
            if (audio.clip) audio.Play();
            else Debug.LogWarning("Missing ambience for " + area);
            return audio;
        }

        void UpdateOutdoors()
        {
            if (!downtown) return;
            var player = CedarRally.Player.Instance;
            if (!ears || SceneManager.GetActiveScene().name != "DowntownWalk" ||
                (player && player.Now == CedarRally.Player.State.InCar))
            {
                downtown.volume = suburban.volume = country.volume = 0;
                return;
            }
            if (AudioListener.pause) return;
            Vector3 p = ears.position;
            // The map origin is downtown. Ignore altitude on roofs and bridges.
            // Suburban by default. The residential grid extends much farther east than south.
            float outer = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(550, 1050, new Vector2(p.x, p.z).magnitude));
            float south = Mathf.InverseLerp(3500, 3900, -p.z);
            float southeast = Mathf.Min(Mathf.InverseLerp(3000, 3400, p.x), Mathf.InverseLerp(1100, 1500, -p.z));
            float east = Mathf.Min(Mathf.InverseLerp(5500, 5900, p.x), Mathf.InverseLerp(250, 650, -p.z));
            float rural = Mathf.SmoothStep(0, 1, Mathf.Max(south, Mathf.Max(southeast, east)));
            // Indoors only a trace of the street comes through the walls.
            var hall = CityHallBuilding.Instance;
            float open = hall && hall.Indoors(p) ? .15f : 1;
            float fade = 1 - Mathf.Exp(-Time.unscaledDeltaTime * (open < 1 ? 3 : 1.5f));
            // The quiet mix is baked into the clips. Crossfade at equal power.
            downtown.volume = Mathf.Lerp(downtown.volume, open * Mathf.Sqrt(1 - outer), fade);
            suburban.volume = Mathf.Lerp(suburban.volume, open * Mathf.Sqrt(outer - rural), fade);
            country.volume = Mathf.Lerp(country.volume, open * Mathf.Sqrt(rural), fade);
        }

        void Update()
        {
            UpdateOutdoors();
            UpdateBlasts();
            foreach (var v in voices)
            {
                if (!v.fading) continue;
                v.source.volume -= Time.unscaledDeltaTime / FadeSeconds;
                if (v.source.volume > 0) continue;
                v.source.Stop();
                v.fading = false;
            }
        }

        /// <summary>Part of a building lost its support. One sound at a time for each building, unless something much bigger follows.</summary>
        public void Collapse(StructureGraph building, Vector3 at, int size)
        {
            if (size < SmallestCollapse || !collapse) return;
            if (building && collapsing.TryGetValue(building, out var last) && Time.time < last.until && size < last.size * 4) return;
            float big = LogRange(SmallestCollapse, LargestCollapse, size), pitch = Mathf.Lerp(1.15f, .8f, big) * Random.Range(.96f, 1.04f);
            if (building) collapsing[building] = (Time.time + collapse.length / pitch * .5f, size);
            MakeRoom(Kind.Collapse, MaxCollapses);
            Play(Kind.Collapse, collapse, at, Mathf.Lerp(.35f, 1f, big), pitch, Mathf.Lerp(25, 70, big));
        }

        /// <param name="momentum">Mass in kg times speed in m/s.</param>
        public void Rubble(Vector3 at, float momentum)
        {
            if (rubble.Length == 0 || Time.time < nextRubble || voices.Count(v => v.kind == Kind.Rubble && v.Busy) >= MaxRubble) return;
            float big = LogRange(300, 100000, momentum);
            if (Distance(at) > Mathf.Lerp(120, 500, big)) return;                 // too faint to spend a voice on
            nextRubble = Time.time + .03f;
            Play(Kind.Rubble, rubble[Random.Range(0, rubble.Length)], at, Mathf.Lerp(.2f, 1f, big), Mathf.Lerp(1.25f, .75f, big) * Random.Range(.92f, 1.08f), Mathf.Lerp(6, 25, big));
        }

        public void Play(AudioClip clip, Vector3 at, float volume, float pitch, float fullWithin) => Play(Kind.Other, clip, at, volume, pitch, fullWithin);

        public void RocketLaunch(Vector3 at, float pitch)
        {
            float distance = Distance(at);
            if (!rocketLaunch || !ears || distance > 3000) return;
            BlastPaths.Trace(at, ears.position, launchPaths, out int count, out float obstruction, true);
            const float gain = .9f, reach = 25;
            Play(Kind.Other, rocketLaunch, at, gain * (1 - .65f * obstruction), pitch, reach,
                distance, Mathf.Lerp(22000, 850, Mathf.Sqrt(obstruction)));
            // The path gain already accounts for the detour. Avoid a second rolloff from the facade.
            float level = gain * Mathf.Min(1, reach / Mathf.Max(1, distance));
            for (int i = 0; i < count; i++)
            {
                var path = launchPaths[i];
                Play(Kind.Reflection, rocketLaunch, path.point, level * path.gain, pitch, 3000,
                    path.distance, path.cutoff);
            }
        }

        void Play(Kind kind, AudioClip clip, Vector3 at, float volume, float pitch, float fullWithin,
            float distance = -1, float cutoff = 22000)
        {
            if (!clip) return;
            var v = voices.Find(x => !x.Busy);
            if (v == null && kind != Kind.Reflection) v = voices.Find(x => x.kind == Kind.Reflection);
            if (v == null && kind != Kind.Rubble && kind != Kind.Reflection) v = voices.Where(x => x.kind == Kind.Rubble).OrderBy(x => x.started).FirstOrDefault();
            if (v == null) return;
            if (distance < 0) distance = Distance(at);
            v.kind = kind;
            v.started = Time.time;
            v.fading = false;
            v.source.Stop();
            v.source.transform.position = at;
            v.source.clip = clip;
            v.source.volume = volume;
            v.source.pitch = pitch;
            v.source.minDistance = fullWithin;
            v.muffle.cutoffFrequency = Mathf.Clamp(cutoff * Mathf.Exp(-distance / 250), 500, 22000);
            v.source.PlayDelayed(distance / SpeedOfSound);
        }

        // Fades the oldest of its kind, so the newest is always heard
        void MakeRoom(Kind kind, int most)
        {
            var playing = voices.Where(v => v.kind == kind && v.Busy && !v.fading).OrderBy(v => v.started).ToList();
            for (int i = 0; i <= playing.Count - most; i++) playing[i].fading = true;
        }

        float Distance(Vector3 at) => ears ? Vector3.Distance(at, ears.position) : 0;

        // 0 at low, 1 at high, even steps for every doubling
        static float LogRange(float low, float high, float x) => Mathf.InverseLerp(Mathf.Log(low), Mathf.Log(high), Mathf.Log(Mathf.Max(x, 1)));
    }
}
