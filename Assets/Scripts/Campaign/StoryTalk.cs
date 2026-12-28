using System;
using System.Collections;
using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Who is talking and what they say, from Resources/Campaign/story_lines.txt: scene|kind|speaker|text.
    /// One line is up at a time, long enough to read; Return hurries it on. Line numbers count the say rows of a scene from 1.
    /// </summary>
    public static class StoryTalk
    {
        const float PerLetter = .055f, Least = 2.2f, ExtraRead = 1f, Between = .25f, Pace = 1, Hurry = .4f;       // s; s; +s per line; pause between lines; scale on both; s before Return counts
        const float LongestFrame = .1f;                                           // s: a hitch must not eat a line

        // Heard over the earpiece or the car radio. Quaker at Receiving stands beside you, so that scene is not here
        static readonly HashSet<string> OnRadio = new()
        {
            "cam04_install", "cams_done", "penford_down", "radio_volunteers", "lost_1", "lost_2", "lost_3",
            "impaired", "cam04_criminal", "cambot_rises", "otto_charge",
        };

        sealed class Words { public readonly List<(string speaker, string text)> say = new(); public readonly List<string> aim = new(); }
        static Dictionary<string, Words> scenes;
        static readonly Queue<(string scene, int line, string speaker, string text, float least)> waiting = new();
        static float read, needs, gap;
        static int queued, done, hushes;                                          // lines ever queued and ever finished, so that Run knows its own
        static bool up, radio;
        static Teller teller;

        public static bool Talking => up || waiting.Count > 0;
        public static string Speaker { get; private set; } = "";
        public static string Text { get; private set; } = "";
        /// <summary>The line before this one, still up over it; empty when there is none.</summary>
        public static string Above { get; private set; } = "";
        public static string AboveSpeaker { get; private set; } = "";
        static readonly HashSet<(string, int)> Beneath = new() { ("radio_volunteers", 3) };   // said small, under the open mic
        static (string text, string speaker) last;
        /// <summary>Who is shown with three dots, or null.</summary>
        internal static string Dots { get; private set; }
        public static event Action<string, int, string> Said;                     // scene, line, speaker

        /// <summary>Calls Tick from an object of its own, which lives across scenes.</summary>
        sealed class Teller : MonoBehaviour { void Update() => Tick(); }

        static Words Scene(string scene)
        {
            if (scenes == null)
            {
                scenes = new();
                var file = Resources.Load<TextAsset>("Campaign/story_lines");
                foreach (var row in file ? file.text.Split('\n') : new string[0])
                {
                    var p = row.Trim().Split(new[] { '|' }, 4);
                    if (p.Length != 4 || p[0].StartsWith("#")) continue;
                    if (!scenes.TryGetValue(p[0], out var s)) scenes[p[0]] = s = new();
                    if (p[1] == "aim") s.aim.Add(p[3]); else s.say.Add((p[2], p[3]));
                }
            }
            if (scenes.TryGetValue(scene, out var words)) return words;
            Debug.LogWarning("STORY missing scene " + scene);
            return null;
        }

        /// <summary>The scene's n'th instruction, from 1.</summary>
        public static string Aim(string scene, int n = 1)
        {
            var s = Scene(scene);
            if (s != null && n >= 1 && n <= s.aim.Count) return s.aim[n - 1];
            Debug.LogWarning($"STORY missing aim {scene} {n}");
            return "";
        }

        public static void Play(string scene) => Queue(scene, 1, int.MaxValue);

        /// <summary>Part of a scene, said while the game goes on.</summary>
        public static void Play(string scene, int from, int to, float least = 0) => Queue(scene, from, to, least);

        public static IEnumerator Run(string scene) => Run(scene, 1, int.MaxValue);

        /// <summary>Lines from to to, both included, each for at least so many seconds. Ends when the last has been read, or at once after Hush.</summary>
        public static IEnumerator Run(string scene, int from, int to, float least = 0)
        {
            Queue(scene, from, to, least);
            int last = queued, mine = hushes;
            while (done < last && mine == hushes) yield return null;
        }

        static void Queue(string scene, int from, int to, float least = 0)
        {
            var s = Scene(scene);
            if (s == null) return;
            if (!teller)
            {
                var go = new GameObject("Story talk") { hideFlags = HideFlags.HideInHierarchy };
                UnityEngine.Object.DontDestroyOnLoad(go);
                teller = go.AddComponent<Teller>();
            }
            for (int i = Mathf.Max(1, from); i <= Mathf.Min(to, s.say.Count); i++)
            {
                waiting.Enqueue((scene, i, s.say[i - 1].speaker, s.say[i - 1].text, least));
                queued++;
            }
            if (!up && gap <= 0) Next();
        }

        static void Next()
        {
            if (waiting.Count == 0) return;
            var (scene, line, speaker, text, least) = waiting.Dequeue();
            (Above, AboveSpeaker) = Beneath.Contains((scene, line)) ? last : ("", "");
            last = (text, speaker);
            Speaker = speaker; Text = text; up = true;
            read = 0;
            bool machine = speaker.StartsWith("Camera") || speaker == "CamBot";       // read off like a print-out: slower than people talk
            float baseTime = Mathf.Max(machine ? 3.2f : Least, text.Length * (machine ? .085f : PerLetter)) * Pace + ExtraRead;
            needs = Mathf.Max(least, baseTime);
            radio = OnRadio.Contains(scene);
            if (radio) CampaignRadio.Call(needs);
            Said?.Invoke(scene, line, speaker);
        }

        static void Finish()
        {
            if (radio) CampaignRadio.Quiet();
            up = radio = false;
            Speaker = Text = Above = AboveSpeaker = "";
        }

        /// <summary>A scene that is staged to the second: Return does not hurry its lines.</summary>
        public static bool Steady;

        public static void Tick()
        {
            if (GameMenu.Open) return;
            if (!up)
            {
                if (gap > 0)
                {
                    gap -= Mathf.Min(Time.unscaledDeltaTime, LongestFrame);
                    if (gap <= 0) { gap = 0; Next(); }
                }
                return;
            }
            read += Mathf.Min(Time.unscaledDeltaTime, LongestFrame);
            if (read < needs && !(read >= Hurry && !Steady && Input.GetKeyDown(KeyCode.Return))) return;
            // A line that ran its time keeps the radio's closing click; one hurried on is cut off
            if (read >= needs) radio = false;
            Finish();
            done++;
            if (waiting.Count > 0) gap = Between;
            else Next();
        }

        /// <summary>Name and three dots, until turned off.</summary>
        public static void Thinking(string speaker, bool on)
        {
            if (on) Dots = speaker;
            else if (Dots == speaker) Dots = null;
        }

        /// <summary>Nothing more is to be said.</summary>
        public static void Hush()
        {
            Finish();
            waiting.Clear();
            gap = 0;
            done = queued;
            hushes++;
            Dots = null;
        }
    }
}
