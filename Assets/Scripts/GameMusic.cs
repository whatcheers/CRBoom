using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Background music from Resources/Music, shuffled: every track plays once before any repeats. Period skips to the next.
    /// It creates itself, so no scene needs it, and a song carries on when the city restarts.
    /// </summary>
    public class GameMusic : MonoBehaviour
    {
        const float DefaultVolume = .3f, Gap = 2f, FadeSeconds = 1.5f, SkipSeconds = .3f, ShowFor = 5f;
        const KeyCode NextKey = KeyCode.Period;                                   // N is the car's neutral
        const string VolumeKey = "musicVolume";

        // The gain brings each track to about -20 LUFS, from its measured loudness
        static readonly (string file, string title, float gain)[] Tracks =
        {
            ("alla-turca", "Mozart: Alla Turca  ·  Markus Staab", 1f),
            ("sonata-b-flat-allegretto", "Mozart: Sonata in B-flat, Allegretto grazioso  ·  Brendan Kinsella", 1.7f),
            ("halloween-night", "Halloween Night  ·  Alex-Productions", .41f),
            ("andante-k467", "Mozart: Andante from Concerto K. 467  ·  Markus Staab", 1.24f),
            ("pumpkin-polka", "Pumpkin Polka  ·  Scott Buckley", .51f),
            ("swing-machine", "Swing Machine  ·  Kevin MacLeod", .56f),
            ("symphony-40", "Mozart: Symphony No. 40, Molto allegro  ·  Czech National Symphony Orchestra", .7f),
        };

        static GameMusic instance;
        static float volume = DefaultVolume;

        readonly List<int> bag = new List<int>();
        AudioSource source;
        AudioClip clip;
        int track = -1;
        float wait, fade, shownFor;
        bool started, paused, skipping;
        GUIStyle style;

        /// <summary>0 is off.</summary>
        public static float Volume
        {
            get => volume;
            set { if (Mathf.Approximately(value, volume)) return; volume = value; PlayerPrefs.SetFloat(VolumeKey, value); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (instance || Application.isBatchMode) return;
            volume = PlayerPrefs.GetFloat(VolumeKey, DefaultVolume);
            instance = new GameObject("Game Music").AddComponent<GameMusic>();
            DontDestroyOnLoad(instance.gameObject);
        }

        void Awake()
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            source.priority = 0;                                                  // never dropped for a sound effect
            source.ignoreListenerPause = true;                                    // plays on in the menu, where its slider is
            source.bypassListenerEffects = true;                                  // or AudioLimiter would turn it down with every blast
            source.bypassReverbZones = true;
        }

        void Update()
        {
            if (volume <= 0)
            {
                if (started && !paused) { source.Pause(); paused = true; }
                return;
            }
            if (paused) { source.UnPause(); paused = false; }
            if (Input.GetKeyDown(NextKey) && clip && !GameMenu.Open && !DevWheel.Open)
            {
                if (started) skipping = true;
                else wait = 0;
            }
            float dt = Time.unscaledDeltaTime;
            shownFor -= dt;

            if (!clip) { Pick(); return; }
            if (!started)
            {
                wait -= dt;
                if (wait > 0 || clip.loadState == AudioDataLoadState.Loading) return;
                if (clip.loadState == AudioDataLoadState.Failed) { Drop(); return; }
                source.clip = clip;
                source.volume = 0;
                source.Play();
                started = true;
                fade = 0;
                shownFor = ShowFor;
                return;
            }
            // A source also reads as stopped while the game is in the background
            if (!source.isPlaying) { if (Application.isFocused) Drop(); return; }

            fade = Mathf.MoveTowards(fade, skipping ? 0 : 1, dt / (skipping ? SkipSeconds : FadeSeconds));
            if (skipping && fade <= 0) { Drop(); wait = 0; return; }
            float ending = Mathf.Clamp01((clip.length - source.time) / FadeSeconds);
            source.volume = Mathf.Min(1, volume * Tracks[track].gain) * fade * ending;
        }

        void Pick()
        {
            if (bag.Count == 0)
            {
                for (int i = 0; i < Tracks.Length; i++) bag.Insert(Random.Range(0, bag.Count + 1), i);
                if (bag[0] == track) { bag[0] = bag[bag.Count - 1]; bag[bag.Count - 1] = track; }
            }
            track = bag[0];
            bag.RemoveAt(0);
            clip = Resources.Load<AudioClip>("Music/" + Tracks[track].file);
            if (clip) clip.LoadAudioData();
        }

        void Drop()
        {
            source.Stop();
            source.clip = null;
            clip.UnloadAudioData();
            clip = null;
            started = skipping = false;
            shownFor = 0;
            wait = Gap;
        }

        void OnGUI()
        {
            if (shownFor <= 0 || volume <= 0 || !GameHUD.HudVisible || GameHUD.HelpOpen || GameHUD.BlocksGameplay || GameMenu.Open) return;
            if (style == null) style = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11, alignment = TextAnchor.MiddleLeft, wordWrap = false,
                padding = new RectOffset(0, 0, 0, 0), normal = { textColor = new Color(.64f, .71f, .80f) }
            };
            float sh = Screen.height / GameMenu.ScaleGUI();
            var text = new GUIContent(Tracks[track].title);
            var r = new Rect(14f, sh - 62f, style.CalcSize(text).x + 20f, 22f);   // just above the controls footer
            GameHUD.DrawRect(r, new Color(.05f, .07f, .10f, .72f));
            GameHUD.DrawOutline(r, new Color(1, 1, 1, .10f), 1f);
            GUI.Label(new Rect(r.x + 10f, r.y, r.width - 16f, r.height), text, style);
        }
    }
}
