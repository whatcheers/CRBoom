using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// What it takes to stop him. Every rocket that hits him, wherever it lands, takes off a twentieth of his armour. With all of it off
    /// the teal joints in his knees show, and ten hits on one put him on that knee with his eye open. Then he shakes it off, grows new
    /// armour and it starts again. Break the eye three times and he comes apart. A building dropped on him puts him down as well.
    /// </summary>
    public sealed class CamBotFight : MonoBehaviour
    {
        // Not constants, so a test can try other values
        public static float ShoulderHealth = 5500, PanelHealth = 2800;
        public static float EyeHealth = 57600;                                    // 20 rockets (all of one kneel) x 480 are a sixth of it
        public static float Gear = 1;                                             // how strong the player's weapon is, against his eye
        public static int ArmourHits = 20;                                        // rockets to strip all his armour
        public static int KneeHits = 10;                                          // rockets on one bare joint to put him down
        public static float DownFor = 10, RubbleAgain = 60;                        // s on his knee; s after that before falling rubble can put him down again
        public static float AngerPerHit = .02f, CalmAfter = 12, CalmFor = 60;      // 0 to 1 of his temper for each rocket; s until it starts to cool; s to cool
        public static float GlanceShort = 4, GlanceLong = 25;                      // s he keeps his eye on you after a hit, calm to furious
        public static float RubbleToKneel = 60000;                                // kg m/s of falling building within RubbleWithin
        public static float Dropped = .3f;                                        // of a building's pieces down, his own breaking apart, before its rubble counts
        public static float Waded = .1f;                                          // of them broken off by him, past which it is his own wreckage
        public const int EyesToBreak = 3;

        const float Shielded = .25f;                                              // of a hit gets through a joint's plates
        const float RocketDamage = 480;                                           // what counts as one hit
        const float JointReach = 3, ShoulderReach = 3, PanelReach = 6, EyeReach = 5; // m added to a blast's own radius: within it a hit counts in full
        const float RubbleWithin = 8, RubbleFalls = 6, RubbleHeight = 4;          // s; m/s down; m over the street
        const float PlateMomentum = 100000, MinedFor = 25;                        // s a building stays yours after your last hit on it
        const float MostRubbled = .1f;                                            // of his plates, the most one fall of rubble tears off
        const float Limp = .22f, MostLimp = .35f;                                  // of his pace, for each knee broken
        const float EyeShut = .05f, EyeOpen = 5f;

        static CamBotFight now;

        sealed class Joint { public string name; public float health, most, reach; public bool gone; }

        CamBotRig rig;
        CamBotCrush crush;
        CamBotArmour armour;
        readonly Joint[] shoulders = new Joint[2];
        readonly int[] jointHits = new int[2];
        Joint panel;
        readonly Dictionary<BreakableBuilding, float> mined = new Dictionary<BreakableBuilding, float>();
        readonly HashSet<BreakableBuilding> near = new HashSet<BreakableBuilding>();
        static readonly Collider[] hits = new Collider[2048];
        Transform eye;
        Material eyeSkin;
        float eyeHurt, rubble, rubbleUntil, canKneel;                              // canKneel: for rubble only
        int broken, rubbled;
        bool wasDown;

        public static CamBotFight Now => now;
        public int EyesBroken { get; private set; }
        public bool Beaten { get; private set; }
        public bool EyeIsOpen => !Beaten && rig.Down;
        public float DownLeft => rig.DownLeft;
        public Vector3 Eye => eye.position;
        public float EyeShare => Mathf.Clamp01(1 - eyeHurt / EyeHealth);         // of the eye he has now
        /// <summary>His armour is all off and his knee joints can be hurt.</summary>
        public bool Bare => armour.Bare;
        public int JointHits(int i) => jointHits[i];
        public Vector3 Knee(int i) => rig.Bone(i);
        public bool PanelGone => panel.gone;
        public int Arms => rig.Arms;
        /// <summary>How much he minds you, 0 to 1. It grows with every hit and cools when you leave him alone.</summary>
        public float Anger { get; private set; }
        /// <summary>You, for as long as he keeps his eye on you after a hit.</summary>
        public Vector3? Glance
        {
            get
            {
                var me = Player.Instance;
                if (Beaten || !me || Time.time > HurtAt + Mathf.Lerp(GlanceShort, GlanceLong, Anger)) return null;
                return (me.Flying ? me.FlightPosition : me.Position) + Vector3.up;
            }
        }
        public float ArmourShare => armour.Total == 0 ? 0 : (float)armour.Left / armour.Total;
        /// <summary>When the player last hurt him, and when a hit last landed on something that counts.</summary>
        public float HurtAt { get; private set; } = -99;
        public float CountedAt { get; private set; } = -99;
        /// <summary>All the falling building that has counted, and the most of it at once, kg m/s.</summary>
        public float RubbleTotal { get; private set; }
        public float RubblePeak { get; private set; }
        /// <summary>What has hit him from buildings that were not coming down.</summary>
        public float RubbleStray { get; private set; }
        public event System.Action<Vector3> Tore;                                 // an arm or the panel comes off

        void Awake()
        {
            now = this;
            rig = GetComponent<CamBotRig>();
            crush = GetComponent<CamBotCrush>();
            armour = gameObject.AddComponent<CamBotArmour>();
            for (int i = 0; i < 2; i++)
            {
                string s = i == 0 ? "_L" : "_R";
                shoulders[i] = new Joint { name = "upperarm" + s, health = ShoulderHealth, most = ShoulderHealth, reach = ShoulderReach };
            }
            panel = new Joint { name = "panel", health = PanelHealth, most = PanelHealth, reach = PanelReach };
            foreach (var t in GetComponentsInChildren<Transform>()) if (t.name == "CamBot_eye") eye = t;
            var glass = eye.GetComponent<MeshRenderer>();
            eyeSkin = new Material(glass.sharedMaterial) { name = "CamBot eye" };
            glass.sharedMaterials = new[] { eyeSkin };
        }

        void OnEnable() => rig.Knelt += OnKnelt;
        void OnDisable() => rig.Knelt -= OnKnelt;

        void OnDestroy()
        {
            if (now == this) now = null;
            if (eyeSkin && !Beaten) Destroy(eyeSkin);                             // his head lies on with the eye in it
        }

        static void Note(string what) => Debug.Log("CAMBOT " + what);

        void OnKnelt(Vector3 at)
        {
            if (CameraShake.Instance) CameraShake.Instance.Shake(.6f, at, .6f);
            if (DustEmitter.Instance) DustEmitter.Instance.Impact(at, 25f, 90000f);
            if (CityLifeManager.Instance) CityLifeManager.Instance.Blast(at, 12, 14);
        }

        void Update()
        {
            if (Beaten) return;
            if (rig.Down) wasDown = true;
            else if (wasDown)                                                     // he gets up, and it starts again
            {
                wasDown = false;
                jointHits[0] = jointHits[1] = 0;
                armour.Grow();
                Note("SHAKES IT OFF");
            }
            if (Time.time > HurtAt + CalmAfter) Anger = Mathf.MoveTowards(Anger, 0, Time.deltaTime / CalmFor);
            float glow = EyeIsOpen ? EyeOpen * (.75f + .25f * Mathf.Sin(Time.time * 9)) : EyeShut;
            eyeSkin.SetColor("_EmissionColor", Color.white * glow);
            eyeSkin.color = Color.white * (EyeIsOpen ? 1 : .25f);
            if (Time.time > rubbleUntil) { rubble = 0; rubbled = 0; }
        }

        // ---- being hit ----

        /// <summary>Every blast in the city comes past here.</summary>
        public static void Blast(Vector3 centre, float radius, float damage)
        {
            if (now && !now.Beaten && CamBotRaid.Active && !CamBotRaid.Hold) now.Hit(centre, radius, damage);
        }

        void Hit(Vector3 centre, float radius, float damage)
        {
            near.Clear();
            int count = Physics.OverlapSphereNonAlloc(centre, radius, hits, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (hits[i].TryGetComponent(out BreakableBuilding whole)) near.Add(whole);
                else if (hits[i].TryGetComponent(out Piece piece) && piece.Structure && piece.Structure.Building) near.Add(piece.Structure.Building);
            }
            foreach (var b in near) mined[b] = Time.time;

            bool touched = false;
            foreach (var limb in rig.Limbs)
            {
                if (!limb.box || Vector3.Distance(limb.box.ClosestPoint(centre), centre) > radius) continue;
                touched = true;
                break;
            }
            if (EyeIsOpen && Reaches(eye.position, EyeReach, centre, radius))
            {
                CountedAt = Time.time;
                Rile(damage / RocketDamage);
                eyeHurt += damage * Gear;
                if (eyeHurt >= EyeHealth) BreakEye();
                return;
            }
            if (!touched) return;
            float rockets = damage / RocketDamage;
            Rile(rockets);
            HitArmour(centre, radius, rockets);

            for (int i = 0; i < 2; i++)
            {
                if (!shoulders[i].gone && Hurt(shoulders[i], Middle(shoulders[i].name), centre, radius, damage)) TearArm(i);
            }
            if (!panel.gone && Hurt(panel, Middle("panel"), centre, radius, damage)) TearPanel();
        }

        void Rile(float rockets)
        {
            HurtAt = Time.time;
            Anger = Mathf.Min(1, Anger + rockets * AngerPerHit);
        }

        // Armour first, wherever the hit lands. The one that takes the last plate does not count for a joint
        void HitArmour(Vector3 centre, float radius, float rockets)
        {
            if (armour.Growing) return;                                           // new armour shrugs it off until it is whole
            if (!armour.Bare)
            {
                CountedAt = Time.time;
                armour.Wear(centre, rockets / ArmourHits);
                if (armour.Bare) Note("ARMOUR OFF");
                return;
            }
            if (rig.Kneeling) return;
            int i = Vector3.Distance(centre, rig.Bone(0)) <= Vector3.Distance(centre, rig.Bone(1)) ? 0 : 1;
            if (!Reaches(rig.Bone(i), JointReach, centre, radius)) return;
            CountedAt = Time.time;
            armour.FlashJoint(i);
            if (++jointHits[i] >= KneeHits) BreakKnee(i);
        }

        Vector3 Middle(string part)
        {
            foreach (var limb in rig.Limbs) if (limb.name == part && limb.box) return limb.box.bounds.center;
            return transform.position;
        }

        static bool Reaches(Vector3 at, float extra, Vector3 centre, float radius) => Vector3.Distance(at, centre) <= extra + radius;

        // True when this one breaks it
        bool Hurt(Joint joint, Vector3 at, Vector3 centre, float radius, float damage)
        {
            if (!Reaches(at, joint.reach, centre, radius)) return false;
            joint.health -= damage * Mathf.Lerp(1, Shielded, armour.Cover(at, joint.reach + 4));
            CountedAt = Time.time;
            return joint.health <= 0;
        }

        void BreakKnee(int i)
        {
            if (!Stagger(i)) return;
            broken++;
            rig.Pace = Mathf.Max(1 - MostLimp, 1 - Limp * broken);
            Note("KNEE BROKEN");
        }

        bool Stagger(int leg)
        {
            if (Beaten || rig.Kneeling) return false;
            canKneel = Time.time + DownFor + RubbleAgain;
            rig.Kneel(DownFor, leg);
            return true;
        }

        void BreakEye()
        {
            EyesBroken++;
            Anger = 1;
            eyeHurt = 0;
            armour.Strip(eye.position, 6);
            if (DustEmitter.Instance) DustEmitter.Instance.Explosion(eye.position, 9);
            if (GameAudio.Instance) GameAudio.Instance.Explosion(eye.position, 9);
            if (EyesBroken >= EyesToBreak) { ComeApart(); return; }
            Note($"EYE BROKEN {EyesBroken} OF {EyesToBreak}");
            rig.GetUp();
        }

        void TearArm(int i)
        {
            shoulders[i].gone = true;
            string s = i == 0 ? "_L" : "_R";
            rig.LoseArm(i);
            Tear(new[] { "upperarm" + s, "forearm" + s, "hand" + s }, 60000);
            Note(rig.Arms > 0 ? "ARM OFF" : "BOTH ARMS OFF");
        }

        void TearPanel()
        {
            panel.gone = true;
            Tear(new[] { "panel" }, 15000);
            Note("SOLAR PANEL OFF");
        }

        void Tear(string[] names, float mass)
        {
            var wreck = CamBotWreck.Make(rig, names, mass);
            armour.Flush();
            foreach (var name in names) { rig.Detach(name); armour.Forget(name); }
            if (!wreck) return;
            Vector3 away = wreck.transform.position - (transform.position + Vector3.up * 50);
            away.y = 0;
            wreck.linearVelocity = away.normalized * 5;
            Tore?.Invoke(wreck.transform.position);
        }

        void ComeApart()
        {
            Beaten = true;
            Note("CAMBOT IS DOWN");
            GetComponent<CamBotCrush>().enabled = false;
            armour.Strip(Middle("torso"), 25);
            armour.Flush();
            armour.enabled = false;
            armour.HideJoints();
            eyeSkin.SetColor("_EmissionColor", Color.black);
            // He stops being posed first, so every part falls from where it is
            rig.enabled = false;
            var names = new List<string>();
            foreach (var limb in rig.Limbs) if (limb.box) names.Add(limb.name);
            names.Remove("head");
            var skull = rig.Part("head");                                          // the eye and brows go with it
            CamBotWreck.Make(rig, new[] { "head" }, 40000, skull ? skull.parent : null);
            foreach (var name in names)
            {
                var wreck = CamBotWreck.Make(rig, new[] { name }, 30000);
                if (wreck) wreck.linearVelocity = Vector3.ProjectOnPlane(Random.insideUnitSphere, Vector3.up) * 4;
            }
            names.Add("head");
            foreach (var name in names) { rig.Detach(name); armour.Forget(name); }
            Tore?.Invoke(Middle("torso"));
        }

        // ---- buildings on his head ----

        /// <summary>A loose piece of a building ran into him. It counts if it was falling and the player brought it down.</summary>
        public static void Rubble(Piece piece, float momentum, Vector3 at, float falling)
        {
            if (!now || now.Beaten || falling < RubbleFalls || at.y < now.transform.position.y + RubbleHeight) return;
            var building = piece.Structure ? piece.Structure.Building : null;
            if (!building || !now.Mined(building)) return;
            // Loose bits of a building that is still standing are not a building on his head, nor is what he walks through
            var graph = building.Graph;
            if (!graph) return;
            int all = graph.pieces.Length, took = now.crush.Took(building);
            if (took > all * Waded || all - graph.Standing - took < all * Dropped) { now.RubbleStray += momentum; return; }
            now.HurtAt = now.CountedAt = Time.time;
            now.rubble += momentum;
            now.RubbleTotal += momentum;
            now.RubblePeak = Mathf.Max(now.RubblePeak, now.rubble);
            now.rubbleUntil = Time.time + RubbleWithin;
            now.pending += momentum;
            now.pendingAt = at;
        }

        float pending;
        Vector3 pendingAt;

        // Plates are not torn off inside a collision callback
        void LateUpdate()
        {
            if (pending <= 0 || Beaten) return;
            int plates = Mathf.Min(4, (int)(pending / PlateMomentum), (int)(armour.Total * MostRubbled) - rubbled);
            if (plates > 0) { armour.Strip(pendingAt, plates); rubbled += plates; pending = 0; }
            if (rubble >= RubbleToKneel && Time.time >= canKneel && Stagger(Random.Range(0, 2)))
            {
                rubble = 0;
                Note("BUILDING DROPPED ON HIM");
            }
        }

        /// <summary>Whether the player has hit this building lately.</summary>
        public bool Mined(BreakableBuilding building) => mined.TryGetValue(building, out float when) && Time.time < when + MinedFor;

        /// <summary>Whether he took so much out of it himself, by hand or with his eye, that its fall is his own doing.</summary>
        public bool Wrecked(BreakableBuilding building) =>
            building.Graph && crush.Took(building) > building.Graph.pieces.Length * Waded;

        /// <summary>A district's marked building came down on him, by the player's doing.</summary>
        public void Crushed(Vector3 at)
        {
            if (Beaten) return;
            HurtAt = CountedAt = Time.time;
            armour.Strip(new Vector3(at.x, transform.position.y + 35, at.z), Mathf.CeilToInt(armour.Total * .15f));
            if (Stagger(Random.Range(0, 2))) Note("DISTRICT DROPPED ON HIM");
        }
    }

    /// <summary>A part of him that has come off: heavy, and it breaks what it lands on.</summary>
    public sealed class CamBotWreck : MonoBehaviour
    {
        const float Bump = 5f, HurtPerSpeed = 40f, Reach = 6f, StopAfter = 12f;   // m/s; damage per m/s; m; s
        const int MostBlows = 6;
        float born;
        int blows;
        bool due;
        Vector3 at;
        float speed;

        public static Rigidbody Make(CamBotRig rig, string[] names, float mass, Transform along = null)
        {
            GameObject go = null;
            foreach (var name in names)
            {
                var part = rig.Part(name);
                if (!part) continue;
                BoxCollider from = null;
                foreach (var limb in rig.Limbs) if (limb.name == name) from = limb.box;
                if (!go)
                {
                    go = new GameObject("CamBot wreck " + name);
                    go.transform.SetPositionAndRotation(part.position, part.rotation);
                    go.transform.SetParent(rig.transform.parent, true);
                }
                var box = new GameObject("box " + name).AddComponent<BoxCollider>();
                box.transform.SetPositionAndRotation(part.position, part.rotation);
                box.center = from.center;
                box.size = from.size * .9f;
                box.transform.SetParent(go.transform, true);
                part.SetParent(go.transform, true);
                foreach (var limb in rig.Limbs) if (limb.box) Physics.IgnoreCollision(box, limb.box);
            }
            if (!go) return null;
            if (along) along.SetParent(go.transform, true);
            var body = go.AddComponent<Rigidbody>();
            body.mass = mass;
            body.maxDepenetrationVelocity = 3;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            go.AddComponent<CamBotWreck>().born = Time.time;
            return body;
        }

        void OnCollisionEnter(Collision hit)
        {
            float v = hit.relativeVelocity.magnitude;
            if (v < Bump || blows >= MostBlows || hit.contactCount == 0 || due && v < speed) return;
            due = true;
            at = hit.GetContact(0).point;
            speed = v;
        }

        // Breaking things waits until the physics step is over
        void Update()
        {
            if (due)
            {
                due = false;
                blows++;
                foreach (var c in Physics.OverlapSphere(at, Reach, Player.World, QueryTriggerInteraction.Ignore))
                    if (c.TryGetComponent(out BreakableBuilding building) && !building.Ready) building.Hit(at, Reach, speed * HurtPerSpeed, 6);
                Explosive.Damage(at, Reach, speed * HurtPerSpeed, 6, null);
                if (DustEmitter.Instance) DustEmitter.Instance.Impact(at, speed, 90000f);
                if (GameAudio.Instance) GameAudio.Instance.Rubble(at, 200000);
                if (CameraShake.Instance) CameraShake.Instance.Shake(.4f, at, .5f);
            }
            if (Time.time > born + StopAfter && TryGetComponent(out Rigidbody body) && body.IsSleeping()) body.isKinematic = true;
        }
    }
}
