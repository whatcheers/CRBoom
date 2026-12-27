using System;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>What the last mission does to the picture: black, another lens, and air clear enough to see three kilometres. Puts it all back when it goes.</summary>
    [DefaultExecutionOrder(600)]                                                  // after the story's camera
    sealed class FinaleView : MonoBehaviour
    {
        const float FadeFor = .6f, FarAir = 9000;                                 // s; m
        float black, wanted, usualView, usualAir;
        Camera lens;

        /// <summary>Degrees up and down; null is the usual lens.</summary>
        public float? Fov { get; set; }
        public bool Clear { get; set; }
        public bool Settled => Mathf.Approximately(black, wanted);

        public static FinaleView Make()
        {
            var v = new GameObject("Finale view").AddComponent<FinaleView>();
            StoryStage.Keep(v.gameObject);
            return v;
        }

        public void Black(bool on) => wanted = on ? 1 : 0;

        void Update() { if (!GameMenu.Open) black = Mathf.MoveTowards(black, wanted, Mathf.Min(Time.unscaledDeltaTime, .05f) / FadeFor); }

        void LateUpdate()
        {
            if (!lens && Player.Instance && Player.Instance.fly) lens = Player.Instance.fly.GetComponentInChildren<Camera>();
            if (Fov is { } want && lens)
            {
                if (usualView == 0) usualView = lens.fieldOfView;
                lens.fieldOfView = want;
            }
            else Refocus();
            if (Clear)
            {
                if (usualAir == 0 && RenderSettings.fogEndDistance < FarAir) usualAir = RenderSettings.fogEndDistance;
                RenderSettings.fogEndDistance = Mathf.Max(RenderSettings.fogEndDistance, FarAir);
            }
            else Haze();
        }

        void Refocus() { if (usualView > 0 && lens) lens.fieldOfView = usualView; usualView = 0; }
        void Haze() { if (usualAir > 0) RenderSettings.fogEndDistance = usualAir; usualAir = 0; }

        void OnDestroy() { Refocus(); Haze(); }

        void OnGUI()
        {
            if (black <= 0 || Event.current.type != EventType.Repaint) return;
            GUI.depth = 5;                                                        // under the captions and the menu
            var ink = GUI.color;
            GUI.color = new Color(0, 0, 0, black);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = ink;
        }
    }

    /// <summary>The player's body where walking has no pose for it: under the zip line, on a bench, or with scissors in both hands.
    /// Holding him still turns his walk off; it comes back on when this goes.</summary>
    [DefaultExecutionOrder(90)]                                                   // after the walk, the launcher and the crowbar
    sealed class FinaleBody : MonoBehaviour
    {
        public enum Legs { Free, Straight, Hang, Sit }
        const float SeatDrop = .46f;                                              // m his hips sink on a seat

        public Legs Now { get; set; }
        /// <summary>Where his hands are, in the world. Left first; null leaves them alone.</summary>
        public Func<(Vector3 left, Vector3 right)> Hands { get; set; }
        /// <summary>Standing feet-to-grip height with arms nearly extended overhead.</summary>
        public float ReachHeight { get; private set; } = 1.79f;
        /// <summary>When true, pulls wrists slightly below the bar center and curls fingers around transform.right.</summary>
        public bool GripBar { get; set; }

        PlayerWalk walk;
        Transform hips;
        readonly Transform[] arm = new Transform[2], elbow = new Transform[2], hand = new Transform[2], thigh = new Transform[2], shin = new Transform[2], foot = new Transform[2];
        readonly Transform[,,] fingers = new Transform[2, 5, 3];
        Transform[] joints;
        Quaternion[] rest;
        Vector3 origin;
        bool still;

        public static FinaleBody On(Player who, bool still)
        {
            var b = who.gameObject.AddComponent<FinaleBody>();
            if (still) b.Hold();
            return b;
        }

        void Awake()
        {
            walk = GetComponent<PlayerWalk>();
            var rig = GetComponent<Animator>();
            hips = rig.GetBoneTransform(HumanBodyBones.Hips);
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                arm[i] = rig.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                elbow[i] = rig.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                hand[i] = rig.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                thigh[i] = rig.GetBoneTransform(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                shin[i] = rig.GetBoneTransform(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                foot[i] = rig.GetBoneTransform(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                fingers[i, 0, 0] = rig.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                fingers[i, 0, 1] = rig.GetBoneTransform(left ? HumanBodyBones.LeftIndexIntermediate : HumanBodyBones.RightIndexIntermediate);
                fingers[i, 0, 2] = rig.GetBoneTransform(left ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal);
                fingers[i, 1, 0] = rig.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                fingers[i, 1, 1] = rig.GetBoneTransform(left ? HumanBodyBones.LeftMiddleIntermediate : HumanBodyBones.RightMiddleIntermediate);
                fingers[i, 1, 2] = rig.GetBoneTransform(left ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal);
                fingers[i, 2, 0] = rig.GetBoneTransform(left ? HumanBodyBones.LeftRingProximal : HumanBodyBones.RightRingProximal);
                fingers[i, 2, 1] = rig.GetBoneTransform(left ? HumanBodyBones.LeftRingIntermediate : HumanBodyBones.RightRingIntermediate);
                fingers[i, 2, 2] = rig.GetBoneTransform(left ? HumanBodyBones.LeftRingDistal : HumanBodyBones.RightRingDistal);
                fingers[i, 3, 0] = rig.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                fingers[i, 3, 1] = rig.GetBoneTransform(left ? HumanBodyBones.LeftLittleIntermediate : HumanBodyBones.RightLittleIntermediate);
                fingers[i, 3, 2] = rig.GetBoneTransform(left ? HumanBodyBones.LeftLittleDistal : HumanBodyBones.RightLittleDistal);
                fingers[i, 4, 0] = rig.GetBoneTransform(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
                fingers[i, 4, 1] = rig.GetBoneTransform(left ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate);
                fingers[i, 4, 2] = rig.GetBoneTransform(left ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);
            }
            if (arm[0] && elbow[0] && hand[0])
            {
                float upper = Vector3.Distance(arm[0].position, elbow[0].position);
                float lower = Vector3.Distance(elbow[0].position, hand[0].position);
                ReachHeight = (arm[0].position.y - transform.position.y) + (upper + lower) * .97f + .045f;
            }
        }

        void Hold()
        {
            still = true;
            walk.Stop();
            walk.enabled = false;
            joints = hips.GetComponentsInChildren<Transform>(true);
            rest = joints.Select(t => t.localRotation).ToArray();
            origin = hips.localPosition;
        }

        void OnDestroy() { if (still && walk) walk.enabled = true; }

        void LateUpdate()
        {
            if (still)
            {
                for (int i = 0; i < joints.Length; i++) if (joints[i]) joints[i].localRotation = rest[i];
                hips.localPosition = origin;
            }
            Vector3 ahead = transform.forward, up = transform.up;
            if (Now == Legs.Sit) hips.position -= up * SeatDrop;
            if (Now != Legs.Free)
                for (int i = 0; i < 2; i++)
                {
                    Vector3 upper = Now switch { Legs.Sit => ahead - up * .06f, Legs.Hang => ahead * (.2f + .1f * i) - up, _ => -up };
                    Vector3 lower = Now switch { Legs.Sit => ahead * .08f - up, Legs.Hang => -ahead * (.35f + .15f * i) - up, _ => -up };
                    var flat = foot[i] ? foot[i].rotation : Quaternion.identity;
                    Turn(thigh[i], shin[i], upper);
                    Turn(shin[i], foot[i], lower);
                    if (foot[i] && Now != Legs.Hang) foot[i].rotation = flat;
                }
            if (Hands == null) return;
            var (l, r) = Hands();
            Reach(0, l);
            Reach(1, r);
        }

        static void Turn(Transform bone, Transform next, Vector3 way)
        {
            if (bone && next) bone.rotation = Quaternion.FromToRotation(next.position - bone.position, way) * bone.rotation;
        }

        // The elbow goes down and a little out (slightly forward when reaching overhead)
        void Reach(int i, Vector3 to)
        {
            if (!arm[i] || !elbow[i] || !hand[i]) return;
            Vector3 from = arm[i].position;
            if (GripBar)
            {
                Vector3 toBar = to - from;
                if (toBar.sqrMagnitude > 1e-4f) to -= toBar.normalized * .038f;
            }
            Vector3 way = to - from;
            float a = Vector3.Distance(from, elbow[i].position), b = Vector3.Distance(elbow[i].position, hand[i].position);
            float d = Mathf.Clamp(way.magnitude, Mathf.Abs(a - b) + .01f, a + b - .005f);
            way.Normalize();
            float cos = Mathf.Clamp((a * a + d * d - b * b) / (2 * a * d), -1, 1);
            Vector3 hint = -transform.up + transform.right * (i == 0 ? -.5f : .5f);
            if (Vector3.Dot(way, transform.up) > .3f) hint += transform.forward * .35f;
            Vector3 bend = Vector3.ProjectOnPlane(hint, way);
            bend = bend.sqrMagnitude > 1e-4f ? bend.normalized : transform.forward;
            Turn(arm[i], elbow[i], way * cos + bend * Mathf.Sqrt(1 - cos * cos));
            Turn(elbow[i], hand[i], from + way * d - elbow[i].position);
            if (GripBar) CurlFingers(i);
        }

        // Curl fingers around the handlebar axis (world transform.right) so FBX bone roll never twists them backward
        void CurlFingers(int i)
        {
            Vector3 axis = transform.right;
            float[] curls = { -45f, -62f, -45f };
            for (int f = 0; f < 4; f++)
                for (int j = 0; j < 3; j++)
                    if (fingers[i, f, j])
                        fingers[i, f, j].rotation = Quaternion.AngleAxis(curls[j], axis) * fingers[i, f, j].rotation;
            float[] thumbCurls = { 28f, 38f, 24f };
            for (int j = 0; j < 3; j++)
                if (fingers[i, 4, j])
                    fingers[i, 4, j].rotation = Quaternion.AngleAxis(thumbCurls[j], axis) * fingers[i, 4, j].rotation;
        }
    }

    /// <summary>The three live screens on the ribbon table. Nothing is drawn for them unless he is close enough to see it.</summary>
    sealed class FinaleFeeds : MonoBehaviour
    {
        const float Near = 15, Every = .3f;                                       // m; s between two pictures
        const int Wide = 288, High = 176;
        static readonly int Shine = Shader.PropertyToID("_EmissionColor"), Picture = Shader.PropertyToID("_EmissionMap");
        readonly Camera[] eyes = new Camera[3];
        readonly RenderTexture[] film = new RenderTexture[3];
        readonly Material[] glass = new Material[3];
        readonly bool[] on = new bool[3];
        float next;
        int turn;

        /// <summary>This screen's picture moves properly: the story is looking at it. -1 is none.</summary>
        public int Live { get; set; } = -1;
        public Transform Screen(int i) => StoryStage.Find(transform, $"Screen_{i + 1}");

        public void Aim(int i, Vector3 eye, Vector3 at, float fov)
        {
            var screen = Screen(i);
            if (!screen) { Debug.LogError($"CAMPAIGN no screen {i + 1} on the ribbon table"); return; }
            film[i] = new RenderTexture(Wide, High, 16) { name = $"Feed {i + 1}" };
            eyes[i] = new GameObject($"Feed eye {i + 1}").AddComponent<Camera>();
            eyes[i].transform.SetParent(transform, true);
            eyes[i].transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye));
            eyes[i].enabled = false;
            eyes[i].targetTexture = film[i];
            eyes[i].fieldOfView = fov;
            eyes[i].nearClipPlane = 1;
            eyes[i].farClipPlane = 900;
            var skin = screen.GetComponent<MeshRenderer>();
            if (!skin) return;
            var mats = skin.materials;                                            // copies, let go of in OnDestroy
            foreach (var m in mats) if (m.name.StartsWith("Feed_")) glass[i] = m;
            if (!glass[i]) return;
            glass[i].color = Color.black;
            glass[i].EnableKeyword("_EMISSION");
            glass[i].SetColor(Shine, Color.black);
        }

        public void Light(int i)
        {
            if (!eyes[i]) return;
            on[i] = true;
            eyes[i].Render();
            if (!glass[i]) return;
            glass[i].SetTexture(Picture, film[i]);
            glass[i].SetColor(Shine, Color.white);
        }

        void Update()
        {
            var you = Player.Instance;
            if (!you || Time.deltaTime <= 0) return;
            if (Live >= 0) { if (on[Live] && Time.frameCount % 2 == 0) eyes[Live].Render(); return; }
            if (Time.time < next || (you.Position - transform.position).sqrMagnitude > Near * Near) return;
            next = Time.time + Every;
            turn = (turn + 1) % 3;
            if (on[turn]) eyes[turn].Render();
        }

        void OnDestroy()
        {
            foreach (var e in eyes) if (e) e.targetTexture = null;
            foreach (var f in film) if (f) { f.Release(); Destroy(f); }
            foreach (var g in glass) if (g) Destroy(g);
        }
    }

    /// <summary>A small gray number that floats up and fades.</summary>
    sealed class FloatingNumber : MonoBehaviour
    {
        const float Lasts = 2.2f, Rise = 1.3f;                                    // s; m/s
        TextMesh text, edge;
        float age;

        public static void Show(string what, Vector3 at, float high)
        {
            var go = new GameObject("Number");
            StoryStage.Keep(go);
            go.transform.position = at;
            var t = go.AddComponent<TextMesh>();
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.font = font;
            t.text = what;
            t.fontSize = 96;
            t.characterSize = high * .13f;
            t.anchor = TextAnchor.MiddleCenter;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            // A dark one behind it, or gray is lost against the street
            var dark = Instantiate(t, go.transform);
            var me = go.AddComponent<FloatingNumber>();
            (me.text, me.edge) = (t, dark);
            dark.transform.localPosition = new Vector3(.07f * high / 2, -.07f * high / 2, .05f);
        }

        void LateUpdate()
        {
            age += Time.deltaTime;
            if (age > Lasts) { Destroy(gameObject); return; }
            transform.position += Vector3.up * (Rise * Time.deltaTime);
            float seen = Mathf.Clamp01((Lasts - age) * 1.5f);
            text.color = new Color(.72f, .73f, .75f, seen);
            edge.color = new Color(.1f, .11f, .13f, seen);
            if (Camera.main) transform.rotation = Camera.main.transform.rotation;
        }
    }
}
