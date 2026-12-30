using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Everything a story scene puts into the city: props out of story_props2.fbx, and their sounds. Clear() takes it all away again.</summary>
    static class StoryStage
    {
        const string File = "story_props2";
        static Transform root;
        static Transform Root
        {
            get
            {
                if (!root) root = new GameObject("Story stage").transform;
                return root;
            }
        }

        /// <summary>A prop with its front toward yaw. Its COL_ boxes become colliders. Standing on the street unless told to stay at the height given.</summary>
        public static GameObject Prop(string name, Vector3 at, float yaw, bool exact = false)
        {
            // Unity reads these files facing back
            var go = CampaignCars.Part(name == "MuseumSign" ? "datacenter_sign" : File, name, exact ? at : Places.Floor(at), Quaternion.Euler(0, yaw + 180, 0));
            go.transform.SetParent(Root, true);
            if (go.transform.childCount == 0 && !go.GetComponent<MeshFilter>()) Debug.LogError("CAMPAIGN no story prop " + name);
            foreach (var t in go.GetComponentsInChildren<Transform>())
            {
                if (!t.name.StartsWith("COL_") || !t.TryGetComponent(out MeshFilter shape)) continue;
                var box = t.gameObject.AddComponent<BoxCollider>();
                box.center = shape.sharedMesh.bounds.center;
                box.size = shape.sharedMesh.bounds.size;
                if (t.TryGetComponent(out MeshRenderer seen)) seen.enabled = false;
            }
            return go;
        }

        /// <summary>A camera on a wall, or on its own pole.</summary>
        public static StoryCamera Camera(string name, Vector3 at, float yaw, bool pole = false)
        {
            if (pole)
            {
                var mount = Find(Prop("FlockPole", at, yaw).transform, "CameraMount");
                if (mount) at = mount.position;
            }
            var go = Prop("FlockCamera", at, yaw + 180f, true);
            go.name = name;
            return go.AddComponent<StoryCamera>();
        }

        public static Transform Find(Transform under, string name)
        {
            foreach (var t in under.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }

        public static void Keep(GameObject x) => x.transform.SetParent(Root, true);

        public static void Clear()
        {
            if (root) Object.Destroy(root.gameObject);
            root = null;
        }

        /// <summary>A story sound by its short name; heard from a place, or in the ear if none is given.</summary>
        public static void Sound(string name, Vector3? at = null, float volume = .7f, float reach = 12)
        {
            var clip = GameAudio.Clip("story-" + name);
            if (!clip) { Debug.LogWarning("CAMPAIGN no sound story-" + name); return; }
            if (GameAudio.Instance) GameAudio.Instance.Play(clip, at ?? (UnityEngine.Camera.main ? UnityEngine.Camera.main.transform.position : Vector3.zero), volume, 1, reach);
        }

        /// <summary>A sound that goes on for as long as its object is there.</summary>
        public static AudioSource Loop(GameObject on, string name, float volume = .5f, float reach = 12)
        {
            var s = GameAudio.Source(on);
            s.clip = GameAudio.Clip("story-" + name);
            s.loop = true;
            s.volume = volume;
            s.spatialBlend = 1;
            s.minDistance = reach * 0.25f;
            s.maxDistance = reach * 3.5f;
            s.rolloffMode = AudioRolloffMode.Custom;
            var curve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.25f / 3.5f, 1f),
                new Keyframe(0.35f, 0.3f),
                new Keyframe(0.7f, 0.08f),
                new Keyframe(1f, 0f));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, curve);
            s.Play();
            return s;
        }
    }

    /// <summary>One of City Hall's Flock cameras. It can turn its head, blink, and know who it is looking at.</summary>
    sealed class StoryCamera : MonoBehaviour
    {
        const float Turning = 70, BlinkOn = .22f, BlinkOff = .2f;                  // degrees a second; s
        static readonly Color Dark = new(.05f, .06f, .08f), Orange = new(1, .5f, .08f);
        Transform head;
        Quaternion rest;
        Material light;
        System.Func<Vector3> target;
        bool lit;
        float blinks, since;

        public bool Chip { get; private set; }
        public bool Watching => target != null;
        public Vector3 Eye => head ? head.position : transform.position;

        void Awake()
        {
            head = StoryStage.Find(transform, "Head");
            if (head) rest = head.localRotation;
            var lamp = StoryStage.Find(transform, "Light");
            if (lamp && lamp.TryGetComponent(out MeshRenderer r)) { light = r.material; light.EnableKeyword("_EMISSION"); }
            Show(false);
        }

        void OnDestroy() { if (light) Destroy(light); }

        /// <summary>The chip is in: the light comes on.</summary>
        public void Install() { Chip = lit = true; Show(true); StoryStage.Sound("chip-insert", Eye); }

        /// <summary>It has had its chip since an earlier mission.</summary>
        public void Ready() { Chip = lit = true; Show(true); }

        /// <summary>Watches this from now on; null sends it back to where it was put.</summary>
        public void Watch(System.Func<Vector3> what)
        {
            target = what;
            StoryStage.Sound("camera-turn", Eye, .6f);
        }

        public void Blink(int times)
        {
            blinks = times;
            since = Time.time;
            StoryStage.Sound("camera-blink", Eye, .6f);
        }

        void Show(bool on)
        {
            if (!light) return;
            light.color = on ? Orange : Dark;
            light.SetColor("_EmissionColor", on ? Orange * 2 : Color.black);
        }

        void LateUpdate()
        {
            if (head)
            {
                var want = transform.rotation * rest;
                if (target != null)
                {
                    // FlockCamera's lens faces local +Z
                    Vector3 to = target() - head.position;
                    if (to.sqrMagnitude > .01f) want = Quaternion.LookRotation(to, Vector3.up) * rest;
                }
                head.rotation = Quaternion.RotateTowards(head.rotation, want, Turning * Time.deltaTime);
            }
            if (blinks <= 0) return;
            float t = Time.time - since;
            int n = (int)(t / (BlinkOn + BlinkOff));
            if (n >= blinks) { blinks = 0; Show(lit); return; }
            Show(t - n * (BlinkOn + BlinkOff) < BlinkOn);
        }
    }
}
