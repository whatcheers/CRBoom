using System.Collections.Generic;
using AlliantTower;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>
    /// Diegetic in-car radio music from Resources/Music, shuffled: every track plays once before any repeats.
    /// Plays only while the local player is in a car, routed through 3D in-car speakers using shared BlastPaths acoustics.
    /// Period skips to the next track. It creates itself, so no scene needs it.
    /// </summary>
    public class GameMusic : MonoBehaviour
    {
        const float DefaultVolume = .65f, Gap = 2f, FadeSeconds = 1.5f, SkipSeconds = .3f, ShowFor = 5f;
        const float EnterFadeSeconds = .6f, ExitFadeSeconds = .35f;
        const KeyCode NextKey = KeyCode.Period;                                   // N is the car's neutral
        const string VolumeKey = "carRadioVolume";

        // Gains bring each track to about -14 LUFS (clamped to 1.0), from ffmpeg ebur128 measurements.
        static readonly (string file, string title, float gain)[] Tracks =
        {
            ("andriig-family-music", "Family Music  ·  andriig", 1.00f),
            ("atlasaudio-hip-hop-beat", "Hip Hop Beat  ·  atlasaudio", .66f),
            ("atlasaudio-reggae", "Reggae  ·  atlasaudio", .60f),
            ("blesksound-advert-music", "Advert Music  ·  blesksound", .58f),
            ("blesksound-food-hip-hop", "Food Hip Hop  ·  blesksound", .52f),
            ("blesksound-hiphop", "Hip Hop  ·  blesksound", .58f),
            ("cambot-heroic-military-trailer", "Heroic Military Trailer  ·  berrydeep", .60f),
            ("cityhall-funny-comedy-music", "Funny Comedy Music  ·  maksymmalko", 1.00f),
            ("coma-media-fuzz-drifter", "Fuzz Drifter  ·  coma-media", .52f),
            ("comastudio-sport-fashion-rock", "Sport Fashion Rock Sleek  ·  comastudio", .60f),
            ("cutscene-arabian-cinematic-trailer", "Arabian Cinematic Trailer  ·  arctsound", .88f),
            ("hitslab-bossa-nova-jazz", "Bossa Nova Jazz  ·  hitslab", .88f),
            ("hitslab-epic-music", "Epic Music  ·  hitslab", .72f),
            ("musicdream-epic-action-signature", "Epic Action Signature  ·  musicdream", .58f),
            ("sigmamusicart-epic", "Epic  ·  sigmamusicart", .66f),
            ("sub-clair-chill-beats", "Chill Beats  ·  sub_clair", .62f),
            ("velariomusic-lofi-relaxing", "Lofi Relaxing  ·  velariomusic", 1.00f),
            ("viacheslavstarostin-elevator-music", "Elevator Music  ·  viacheslavstarostin", .72f),
            ("zephiramusic-positive-chill-hop", "Positive Chill Hop  ·  zephiramusic", 1.00f),
        };

        public static string[] TrackFiles
        {
            get
            {
                var files = new string[Tracks.Length];
                for (int i = 0; i < Tracks.Length; i++) files[i] = Tracks[i].file;
                return files;
            }
        }

        static GameMusic instance;
        static float volume = DefaultVolume;

        readonly List<int> bag = new List<int>();
        CarRadioAcoustics acoustics;
        Transform ears;
        RallyCar activeCar;
        RallyCar fadeCar;
        AudioClip clip;
        int track = -1;
        float wait, fade, radioFade, shownFor;
        bool started, paused, skipping, loggedPcmFlow;

        /// <summary>0 is off.</summary>
        public static float Volume
        {
            get => volume;
            set { if (Mathf.Approximately(value, volume)) return; volume = value; PlayerPrefs.SetFloat(VolumeKey, value); }
        }

        public static string CurrentTitle =>
            instance && volume > 0 && ActiveCar() && instance.track >= 0 && instance.track < Tracks.Length
                ? Tracks[instance.track].title
                : null;

        public static void Skip()
        {
            if (!instance || !ActiveCar() || !instance.clip) return;
            if (instance.started) instance.skipping = true;
            else instance.wait = 0;
        }

        static RallyCar ActiveCar()
        {
            var p = Player.Instance;
            return p && p.Now == Player.State.InCar && !p.Flying && p.Car ? p.Car : null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (instance || Application.isBatchMode) return;
            volume = PlayerPrefs.GetFloat(VolumeKey, DefaultVolume);
            instance = new GameObject("Game Music").AddComponent<GameMusic>();
            DontDestroyOnLoad(instance.gameObject);
            instance.RefreshListener();
            SceneManager.sceneLoaded += instance.OnSceneLoaded;
        }

        void Awake()
        {
            acoustics = gameObject.AddComponent<CarRadioAcoustics>();
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            activeCar = fadeCar = null;
            radioFade = 0;
            shownFor = 0;
            if (acoustics)
            {
                acoustics.SetEchoesActive(false);
                if (acoustics.DirectSource && acoustics.DirectSource.isPlaying) acoustics.DirectSource.Pause();
                acoustics.ResetAcoustics();
            }
            paused = started;
            RefreshListener();
        }

        void RefreshListener()
        {
            var listener = FindAnyObjectByType<AudioListener>();
            ears = listener ? listener.transform : null;
        }

        void Update()
        {
            if (AudioListener.pause) return;
            float dt = Time.unscaledDeltaTime;
            var car = ActiveCar();
            var src = acoustics.DirectSource;

            if (car != activeCar)
            {
                if (car)
                {
                    if (activeCar != null) acoustics.ResetTraceTimer();
                    else fadeCar = car;
                    if (started && !skipping) shownFor = ShowFor;
                }
                else
                {
                    fadeCar = activeCar;
                    shownFor = 0;
                }
                activeCar = car;
            }

            if (!car)
            {
                radioFade = Mathf.MoveTowards(radioFade, 0f, dt / ExitFadeSeconds);
                if (radioFade <= 0f)
                {
                    fadeCar = null;
                    if (started && !paused) { src.Pause(); paused = true; }
                    acoustics.SetEchoesActive(false);
                }
                return;
            }

            fadeCar = car;

            if (volume <= 0)
            {
                radioFade = 0f;
                if (started && !paused) { src.Pause(); paused = true; }
                acoustics.SetEchoesActive(false);
                return;
            }

            if (paused) { src.UnPause(); paused = false; }
            acoustics.SetEchoesActive(true);
            radioFade = Mathf.MoveTowards(radioFade, 1f, dt / EnterFadeSeconds);

            if (Input.GetKeyDown(NextKey) && clip && !GameMenu.Open && !DevWheel.Open)
            {
                if (started) skipping = true;
                else wait = 0;
            }
            shownFor -= dt;

            if (!clip) { Pick(); return; }
            if (!started)
            {
                wait -= dt;
                if (clip.loadState == AudioDataLoadState.Unloaded) { clip.LoadAudioData(); return; }
                if (clip.loadState == AudioDataLoadState.Failed) { Drop(); return; }
                if (wait > 0 || clip.loadState != AudioDataLoadState.Loaded) return;
                src.clip = clip;
                src.volume = 1f;
                src.Play();
                started = true;
                fade = radioFade < 0.99f ? 1f : 0f;
                shownFor = ShowFor;
                Debug.Log($"[CarRadio] Playing {Tracks[track].file} (vol={volume:F2}, gain={Tracks[track].gain:F2}, car={car.name})");
                return;
            }

            if (!loggedPcmFlow && acoustics.HasSeenAudio)
            {
                loggedPcmFlow = true;
                Debug.Log("[CarRadio] Audio DSP tap active (receiving non-zero PCM).");
            }

            // A source also reads as stopped while the game is in the background
            if (!src.isPlaying) { if (Application.isFocused) Drop(); return; }

            fade = Mathf.MoveTowards(fade, skipping ? 0 : 1, dt / (skipping ? SkipSeconds : FadeSeconds));
            if (skipping && fade <= 0) { Drop(); wait = 0; }
        }

        void LateUpdate()
        {
            var car = activeCar ? activeCar : (radioFade > 0f ? fadeCar : null);
            if (!car || !started || paused || !clip) return;
            if (!ears) RefreshListener();
            if (!ears) return;

            float ending = Mathf.Clamp01((clip.length - acoustics.DirectSource.time) / FadeSeconds);
            float baseVolume = Mathf.Min(1f, volume * Tracks[track].gain) * fade * ending * radioFade;
            var p = Player.Instance;
            bool cockpit = p && p.chase && p.chase.FirstPerson && car == activeCar;
            acoustics.UpdateAcoustics(car, ears, cockpit, baseVolume, Time.unscaledDeltaTime);
        }

        void Pick()
        {
            if (bag.Count == 0)
            {
                for (int i = 0; i < Tracks.Length; i++) bag.Insert(Random.Range(0, bag.Count + 1), i);
                if (bag.Count > 1 && bag[0] == track) { bag[0] = bag[bag.Count - 1]; bag[bag.Count - 1] = track; }
            }
            track = bag[0];
            bag.RemoveAt(0);
            clip = Resources.Load<AudioClip>("Music/" + Tracks[track].file);
            if (clip) clip.LoadAudioData();
        }

        void Drop()
        {
            var src = acoustics.DirectSource;
            src.Stop();
            src.clip = null;
            if (clip) clip.UnloadAudioData();
            clip = null;
            acoustics.ClearBuffer();
            started = paused = skipping = false;
            shownFor = 0;
            wait = Gap;
        }

        void OnGUI()
        {
            if (shownFor <= 0 || volume <= 0 || !ActiveCar() || !GameHUD.HudVisible || GameHUD.HelpOpen || GameHUD.BlocksGameplay || GameMenu.Open) return;
            float scale = GameMenu.ScaleGUI();
            Ui.Over(new Rect(Screen.width / scale - 528, 24, 500, 28), Tracks[track].title, Ui.Small, Ui.Fade(Ui.Cream, Mathf.Clamp01(shownFor)), TextAnchor.MiddleRight, false);
        }
    }
}
