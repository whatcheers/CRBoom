using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// What the giant CamBot sounds like. Sits beside CamBotRig. World sounds go through GameAudio, so they are muffled and late with
    /// distance; the hum and the menu sounds have sources of their own. A clip that is missing stays silent.
    /// </summary>
    [RequireComponent(typeof(CamBotRig))]
    public sealed class CamBotVoice : MonoBehaviour
    {
        const float StepFull = 80f, AlertFull = 150f, SmashFull = 120f, WindUpFull = 80f;  // m at full volume, halved for each doubling
        const float CrunchFull = 30f, LiftFull = 20f, ServoFull = 15f;
        const float LiftHeard = 180f, ServoHeard = 150f;                          // m; not played farther off than this
        const float HumVolume = .45f, HumFull = 35f, HumNone = 170f, HumHeight = 35f; // fades to nothing; m up his body
        const float HumFade = 1f, CrunchGap = .25f;                               // s
        const float FirstWarning = 200f, LastWarning = 100f;                      // m from the tree

        // One sound in its versions, never the same one twice running
        sealed class Bank
        {
            readonly AudioClip[] clips;
            int last = -1;

            public Bank(AudioClip[] clips) { this.clips = clips; }

            public AudioClip Next()
            {
                if (clips.Length < 2) return clips.Length > 0 ? clips[0] : null;
                int i = Random.Range(0, last < 0 ? clips.Length : clips.Length - 1);
                if (last >= 0 && i >= last) i++;
                last = i;
                return clips[i];
            }
        }

        readonly HashSet<AudioClip> used = new HashSet<AudioClip>();              // to find our own voices in GameAudio
        CamBotRig rig;
        CamBotCrush crush;
        Bank step, lift, servo, smash, crunch;
        AudioClip alert, windUp, treeDown, raidStart, raidWarning;
        AudioSource hum, menu;
        Transform ears;
        float nextCrunch;
        int warned;
        bool toldTree, over;

        void Awake()
        {
            rig = GetComponent<CamBotRig>();
            crush = GetComponent<CamBotCrush>();
            step = Versions("cambot-step");
            lift = Versions("cambot-lift");
            servo = Versions("cambot-servo");
            smash = Versions("cambot-smash");
            crunch = Versions("cambot-crunch");
            alert = GameAudio.Clip("cambot-alert");
            windUp = GameAudio.Clip("cambot-windup");
            treeDown = GameAudio.Clip("tree-down");
            raidStart = GameAudio.Clip("raid-start");
            raidWarning = GameAudio.Clip("raid-warning");
            foreach (var c in new[] { alert, windUp }) if (c) used.Add(c);

            var body = new GameObject("Sound cambot-hum");
            body.transform.SetParent(transform, false);
            body.transform.localPosition = Vector3.up * HumHeight;
            hum = GameAudio.Source(body);
            hum.clip = GameAudio.Clip("cambot-hum");
            hum.loop = true;
            hum.volume = HumVolume;
            hum.rolloffMode = AudioRolloffMode.Linear;
            hum.minDistance = HumFull;
            hum.maxDistance = HumNone;
            hum.priority = 0;                                                     // never dropped for rubble

            var flat = new GameObject("Sound cambot-raid");
            flat.transform.SetParent(transform, false);
            menu = GameAudio.Source(flat);
            menu.spatialBlend = 0;
            menu.priority = 0;
        }

        Bank Versions(string name)
        {
            var clips = GameAudio.Clips(name);
            used.UnionWith(clips);
            return new Bank(clips);
        }

        void Start()
        {
            var listener = FindAnyObjectByType<AudioListener>();
            ears = listener ? listener.transform : null;
            if (hum.clip) hum.Play();                                             // once: a pause holds it by itself
            Flat(raidStart, .8f);
        }

        void OnEnable()
        {
            rig.Woke += OnWoke;
            rig.Lifted += OnLifted;
            rig.WindUp += OnWindUp;
            rig.Footfall += OnFootfall;
            rig.Struck += OnStruck;
            if (crush) crush.Broke += OnBroke;
        }

        void OnDisable()
        {
            rig.Woke -= OnWoke;
            rig.Lifted -= OnLifted;
            rig.WindUp -= OnWindUp;
            rig.Footfall -= OnFootfall;
            rig.Struck -= OnStruck;
            if (crush) crush.Broke -= OnBroke;
            Silence();
        }

        void Update()
        {
            if (over) return;
            if (!CamBotRaid.Active || CamBotRaid.Won)
            {
                // The result has been shown: the hum dies away and nothing more is heard
                hum.volume = Mathf.MoveTowards(hum.volume, 0, HumVolume / HumFade * Time.deltaTime);
                if (hum.volume > 0) return;
                over = true;
                Silence();
                return;
            }
            if (CamBotRaid.TreeDown)
            {
                if (!toldTree) Flat(treeDown, .9f);
                toldTree = true;
                return;
            }
            float left = CamBotRaid.ToTree;
            int due = left <= LastWarning ? 2 : left <= FirstWarning ? 1 : 0;
            if (due <= warned) return;
            warned = due;
            Flat(raidWarning, .8f);
        }

        void OnWoke() => World(alert, rig.Position + Vector3.up * 75, 1f, AlertFull);
        void OnWindUp() => World(windUp, rig.Position + Vector3.up * 55, .9f, WindUpFull);
        void OnFootfall(Vector3 at, float radius) => World(step.Next(), at, 1f, StepFull);
        void OnStruck(Vector3 at, float radius) => World(smash.Next(), at, 1f, SmashFull);

        void OnLifted(Vector3 foot)
        {
            if (Near(foot, LiftHeard)) World(lift.Next(), foot, .6f, LiftFull);
            Vector3 knee = foot + Vector3.up * 20;
            if (Near(knee, ServoHeard)) World(servo.Next(), knee, .5f, ServoFull);
        }

        void OnBroke(Vector3 at)
        {
            if (Time.time < nextCrunch) return;
            nextCrunch = Time.time + CrunchGap;
            World(crunch.Next(), at, .7f, CrunchFull);
        }

        bool Near(Vector3 at, float within) => !ears || (at - ears.position).sqrMagnitude < within * within;

        void World(AudioClip clip, Vector3 at, float volume, float fullWithin)
        {
            if (over || !clip || !GameAudio.Instance) return;
            GameAudio.Instance.Play(clip, at, volume, Random.Range(.97f, 1.03f), fullWithin);
        }

        void Flat(AudioClip clip, float volume)
        {
            if (!over && clip) menu.PlayOneShot(clip, volume);
        }

        // GameAudio hands out no handles, so ours are found by their clips, those still on their way included
        void Silence()
        {
            if (hum) hum.Stop();
            if (menu) menu.Stop();
            if (!GameAudio.Instance) return;
            foreach (var s in GameAudio.Instance.GetComponentsInChildren<AudioSource>())
                if (s.clip && used.Contains(s.clip)) s.Stop();
        }
    }
}
