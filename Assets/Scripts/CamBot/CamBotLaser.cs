using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// His eye is his weapon. He stops, turns his head, charges, then burns a line through everything between him and what he wants gone:
    /// you, or a building he saws through from side to side. Down on one knee he does it too, with his eye open to your rockets.
    /// Pieces in the beam turn to ash and leave no rubble; what stood on them comes down as usual. Breaking the eye stops it.
    /// </summary>
    [RequireComponent(typeof(CamBotRig))]
    public sealed class CamBotLaser : MonoBehaviour
    {
        // Not constants, so a test can try other values
        public static float ChargeFor = 1.6f, FireFor = 6.5f, AttackFor = 4.5f;   // s; on his knee; on his feet
        public static float Radius = 2.5f;                                        // m
        public static float Chase = 8f;                                           // m/s the beam comes after you: faster than a run, slower than a sprint
        public static float PiecesPerStep = 14;

        public static float SawSpeed = 11f;                                       // m/s along a building
        public static float FeintFor = 1.2f, FeintHalf = 4f;                      // s; m to each side: the burn on the ground short of the tree

        const float SawLeast = 3f, SawMost = 7f, SawPast = 4f;                    // s; s; m beyond each end
        const float Linger = .35f;                                                // s it burns on once it has you, so you can see what is left
        const float Opening = 20f, Range = 350f, Shoot = 250f;                    // m it starts short of you; m; m/s
        const float Past = 60f;                                                   // m beyond you that buildings are split for it
        const float Again = 8f;                                                   // s before it can flatten you twice
        const float CarPush = 16f, GroundBlast = 6f, GroundEvery = .25f, StrikeEvery = .5f, OweEvery = .3f;
        const float BodyHalf = .6f, FloorWithin = 3f;                             // m
        const float AshFor = .6f;                                                 // s
        const int MostAsh = 160, MostOwed = 48;

        public enum Phase { Off, Charging, Firing }
        public static CamBotLaser Now { get; private set; }
        enum Job { None, Hunt, Saw }
        public Phase State { get; private set; }
        /// <summary>It is after the player and not a building.</summary>
        public bool Hunting => State != Phase.Off && job != Job.Saw;
        /// <summary>On his way to an attack, or at it.</summary>
        public bool Busy => job != Job.None;
        public int Attacks { get; private set; }
        public int Burnt { get; private set; }
        public int PlayerHits { get; private set; }
        /// <summary>The burn short of the tree has been seen through.</summary>
        public bool Feinted { get; private set; }
        public Vector3 From { get; private set; }
        public Vector3 End { get; private set; }
        /// <summary>The middle of a piece as it goes.</summary>
        public event System.Action<Vector3> Ate;

        struct Owed { public BreakableBuilding building; public Vector3 from, to; }
        struct Ash { public GameObject go; public float until; }

        CamBotRig rig;
        CamBotFight fight;
        CamBotCrush crush;
        StructureGraph tree;
        Vector3 aim, dir;
        float clock, reach, nextHurt, nextGround;
        Job job;
        Vector3 sawFrom, sawTo;
        float fireFor;
        bool atTree, feint;
        bool spent;                                                               // one shot for each time he goes down
        int step;

        static readonly Collider[] near = new Collider[2048];
        static readonly RaycastHit[] hits = new RaycastHit[512];
        readonly List<(Piece piece, float along)> found = new List<(Piece, float)>();
        readonly Queue<Piece> queue = new Queue<Piece>();
        readonly HashSet<Piece> queued = new HashSet<Piece>();
        readonly List<Owed> owed = new List<Owed>();
        readonly Dictionary<BreakableBuilding, float> nextOwed = new Dictionary<BreakableBuilding, float>();
        readonly Dictionary<StructureGraph, float> nextStrike = new Dictionary<StructureGraph, float>();
        readonly List<Ash> ashes = new List<Ash>();

        LineRenderer core, glow;
        Transform eyeFlare, endFlare;
        Light lamp;
        ParticleSystem embers;
        AudioSource voice;
        AudioClip charge, beam;
        Material coreSkin, glowSkin, flareSkin, ash;
        MaterialPropertyBlock block;
        static readonly int Atlas = Shader.PropertyToID("_Atlas"), Tint = Shader.PropertyToID("_Tint"), Born = Shader.PropertyToID("_Born"), Span = Shader.PropertyToID("_Span");

        void Awake()
        {
            Now = this;
            rig = GetComponent<CamBotRig>();
            fight = GetComponent<CamBotFight>();
            crush = GetComponent<CamBotCrush>();
            var standing = GameObject.Find("Tree of Five Seasons");
            if (standing) tree = standing.GetComponent<StructureGraph>();
            Build();
            Show(false);
        }

        void OnDestroy()
        {
            if (Now == this) Now = null;
            foreach (var a in ashes) if (a.go) Destroy(a.go);
            foreach (var m in new[] { coreSkin, glowSkin, flareSkin, ash }) if (m) Destroy(m);
            if (embers) Destroy(embers.gameObject);
        }

        // ---- when ----

        /// <summary>He stops and burns the player down.</summary>
        public bool Hunt()
        {
            if (Busy || State != Phase.Off || rig.Kneeling || !Player.Instance) return false;
            job = Job.Hunt;
            fireFor = AttackFor;
            rig.Hold = true;
            return true;
        }

        /// <summary>He stops and saws along the foot of this, side to side. Depth is how far in from his side, 0 to 1.</summary>
        public bool Saw(Bounds box, float depth, bool backwards, bool theTree = false)
        {
            if (Busy || State != Phase.Off || rig.Kneeling) return false;
            job = Job.Saw;
            atTree = theTree;
            Vector3 way = Vector3.ProjectOnPlane(box.center - rig.Position, Vector3.up).normalized, side = Vector3.Cross(Vector3.up, way);
            float Half(Vector3 along) => Mathf.Abs(along.x) * box.extents.x + Mathf.Abs(along.z) * box.extents.z;
            Vector3 middle = box.center + way * (Half(way) * (depth * 2 - 1));
            middle.y = box.min.y + 1;
            float half = Half(side) + SawPast;
            if (backwards) half = -half;
            sawFrom = middle - side * half;
            sawTo = middle + side * half;
            fireFor = Mathf.Clamp(Mathf.Abs(half) * 2 / SawSpeed, SawLeast, SawMost);
            rig.Hold = true;
            return true;
        }

        /// <summary>He stops and burns the ground there for a moment, leaving the tree alone.</summary>
        public bool Feint(Vector3 at)
        {
            if (Busy || State != Phase.Off || rig.Kneeling) return false;
            job = Job.Saw;
            atTree = false;
            feint = true;
            Vector3 side = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(at - rig.Position, Vector3.up).normalized) * FeintHalf;
            sawFrom = at - side;
            sawTo = at + side;
            fireFor = FeintFor;
            rig.Hold = true;
            return true;
        }

        void Update()
        {
            Fade();
            var me = Player.Instance;
            if (!fight || fight.Beaten || !me) { Stop(); return; }
            Vector3 you = Middle(me);
            From = fight.Eye;
            if (rig.Kneeling)
            {
                if (Busy) Stop();                                                 // down he goes, whatever he was at
                if (!fight.EyeIsOpen) { Stop(); spent = false; return; }
                if (State == Phase.Off)
                {
                    rig.Watch = you;
                    if (spent) return;
                    spent = true;
                    fireFor = FireFor;
                    Begin(you);
                }
            }
            else
            {
                spent = false;
                if (!Busy) { Stop(); return; }
                if (State == Phase.Off)
                {
                    rig.Watch = job == Job.Saw ? sawFrom : you;
                    if (!rig.Planted) return;
                    Attacks++;
                    Begin(rig.Watch.Value);
                }
            }

            clock += Time.deltaTime;
            float fired = clock - ChargeFor;
            if (State == Phase.Charging)
            {
                aim = job == Job.Saw ? sawFrom : you;                             // the thin line is on you all the while
                if (fired >= 0) Open(you);
            }
            else
            {
                if (fired >= fireFor) { if (feint) Feinted = true; Stop(); return; }
                aim = job == Job.Saw ? Vector3.Lerp(sawFrom, sawTo, fired / fireFor) : Vector3.MoveTowards(aim, you, Chase * Time.deltaTime);
                reach += Shoot * Time.deltaTime;
            }
            rig.Watch = aim;
            Point();
            Draw();
            if (State == Phase.Firing) { Strike(me, you); Scorch(); }
        }

        void Begin(Vector3 at)
        {
            State = Phase.Charging;
            clock = 0;
            aim = at;
            if (charge) { voice.clip = charge; voice.loop = false; voice.pitch = Mathf.Clamp(charge.length / ChargeFor, .5f, 2); voice.volume = 1; voice.Play(); }
            Show(true);
        }

        // It opens short of you, on his side, and comes on from there
        void Open(Vector3 you)
        {
            State = Phase.Firing;
            if (job != Job.Saw) aim = you + Vector3.ClampMagnitude(Vector3.ProjectOnPlane(From - you, Vector3.up) * .5f, Opening);
            reach = 0;
            step = 0;
            if (beam) { voice.clip = beam; voice.loop = true; voice.pitch = beam.name == "cambot-beam" ? 1 : 2.6f; voice.volume = 1; voice.Play(); }
            if (CameraShake.Instance) CameraShake.Instance.Shake(.5f, From, .5f);
            Debug.Log($"CAMBOT laser fires at {(job == Job.Saw ? feint ? "the ground short of the tree" : atTree ? "the tree" : "a building" : "the player")}");
        }

        void Stop()
        {
            // Else it is on what he is throwing at. You, for a while, if you hit him
            if (!CamBotRaid.Hold && (!CamBotThrow.Now || !CamBotThrow.Now.Busy)) rig.Watch = fight ? fight.Glance : null;
            if (Busy) { job = Job.None; atTree = feint = false; rig.Hold = false; }
            if (State == Phase.Off) return;
            if (State == Phase.Firing) Debug.Log($"CAMBOT laser off, {Burnt} pieces burnt so far");
            State = Phase.Off;
            voice.Stop();
            Show(false);
        }

        static Vector3 Middle(Player p) => (p.Flying ? p.FlightPosition : p.Position) + Vector3.up;

        // Where it goes and where it ends: buildings do not stop it, the ground does
        void Point()
        {
            dir = (aim - From).normalized;
            float far = Range;
            int count = Physics.RaycastNonAlloc(From, dir, hits, Range, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (hits[i].distance < far && CamBotRig.IsGround(hits[i].collider)) far = hits[i].distance;
            if (State == Phase.Firing) far = Mathf.Min(far, reach);
            End = From + dir * far;
        }

        // ---- what it does ----

        void Strike(Player me, Vector3 you)
        {
            if (Time.time < nextHurt || me.Flying || me.Splatted) return;
            Vector3 line = End - From;
            float t = line.sqrMagnitude < .01f ? 0 : Mathf.Clamp01(Vector3.Dot(you - From, line) / line.sqrMagnitude);
            if ((From + line * t - you).sqrMagnitude > (Radius + BodyHalf) * (Radius + BodyHalf)) return;
            nextHurt = Time.time + Again;
            PlayerHits++;
            if (job != Job.Saw) fireFor = Mathf.Min(fireFor, clock - ChargeFor + Linger);
            if (me.Now == Player.State.InCar && me.Car)
            {
                Vector3 away = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
                me.Car.DebrisStrike(float.MaxValue);
                if (me.Car.TryGetComponent(out Rigidbody body))
                {
                    body.AddForce(away * CarPush + Vector3.up * CarPush * .6f, ForceMode.VelocityChange);
                    body.AddTorque(Random.onUnitSphere * 3, ForceMode.VelocityChange);
                }
            }
            me.Vaporise();
            for (int i = 0; i < 12; i++) Glow(new Bounds(you, new Vector3(.8f, 1.8f, .8f)), .3f);
        }

        void Scorch()
        {
            if (Time.time < nextGround || reach < Vector3.Distance(From, End) - .5f) return;
            nextGround = Time.time + GroundEvery;
            if (CityLifeManager.Instance) CityLifeManager.Instance.Blast(End, GroundBlast, 10);
            if (DustEmitter.Instance) DustEmitter.Instance.Impact(End, 12, 20000);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.2f, End, .3f);
        }

        void FixedUpdate()
        {
#if DEVELOPMENT_BUILD
            using var callbackTimer = new CityMetrics.CallbackTimer(CityMetrics.Callback.CamBotLaser);
#endif
            if (SessionManager.IsReplica) return;
            if (State != Phase.Off && step++ % 3 == 0)
            {
                if (State == Phase.Charging) Ready(From, aim + dir * Past);
                else { Ready(End, aim + dir * Past); Sweep(From, End); }
            }
            Repay();
            for (int done = 0; done < PiecesPerStep && queue.Count > 0;)
            {
                var p = queue.Dequeue();
                queued.Remove(p);
                if (p && Burn(p)) done++;
            }
        }

        // Splits the buildings it is about to go through
        static void Ready(Vector3 from, Vector3 to)
        {
            int count = Physics.OverlapCapsuleNonAlloc(from, to, Radius, near, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (near[i] is MeshCollider && near[i].TryGetComponent(out BreakableBuilding b) && !b.Started) b.Prepare();
        }

        void Sweep(Vector3 from, Vector3 to, StructureGraph only = null)
        {
            found.Clear();
            Vector3 along = (to - from).normalized;
            int count = Physics.OverlapCapsuleNonAlloc(from, to, Radius, near, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var c = near[i];
                if (c is BoxCollider)
                {
                    if (!c.TryGetComponent(out Piece p) || !p.IsBroken && !p.Structure || p.SummitDebris || queued.Contains(p)) continue;
                    if (tree && p.Structure == tree && !atTree || only && p.Structure != only) continue;   // the tree only once he has got to it
                    found.Add((p, Vector3.Dot(c.bounds.center - from, along)));
                }
                else if (!only && c is MeshCollider)
                {
                    if (c.TryGetComponent(out BreakableBuilding b)) Owe(b, from, to);
                    else if (c.TryGetComponent(out Skywalk skywalk)) skywalk.Fall(Vector3.zero);
                }
            }
            found.Sort((a, b) => a.along.CompareTo(b.along));                     // it eats its way in from his side
            foreach (var f in found) { queued.Add(f.piece); queue.Enqueue(f.piece); }
        }

        // A building still being split burns where the beam went as soon as it is ready
        void Owe(BreakableBuilding b, Vector3 from, Vector3 to)
        {
            if (b.Ready || b.Collapsed) return;
            b.Prepare();
            if (owed.Count >= MostOwed || nextOwed.TryGetValue(b, out float when) && Time.time < when) return;
            nextOwed[b] = Time.time + OweEvery;
            owed.Add(new Owed { building = b, from = from, to = to });
        }

        void Repay()
        {
            for (int i = 0; i < owed.Count; i++)
            {
                var o = owed[i];
                if (o.building && !o.building.Collapsed && !o.building.Ready) continue;
                owed.RemoveAt(i);
                if (o.building && o.building.Ready && o.building.Graph) Sweep(o.from, o.to, o.building.Graph);
                return;                                                           // one a step
            }
        }

        bool Burn(Piece p)
        {
            if (!p.Box || !p.Box.enabled || !p.gameObject.activeInHierarchy) return false;
            var box = p.Box.bounds;
            var graph = p.Structure;
            bool stood = !p.IsBroken;
            if (!p.Vaporise()) return false;
            Burnt++;
            if (stood && graph)
            {
                if (crush && graph.Building) crush.Burnt(graph.Building);
                // Cut through low down, it goes over towards you
                if (graph.topples && (!nextStrike.TryGetValue(graph, out float when) || Time.time >= when))
                {
                    nextStrike[graph] = Time.time + StrikeEvery;
                    Vector3 way = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
                    if (Player.Instance && Vector3.Dot(Middle(Player.Instance) - box.center, way) < 0) way = -way;
                    graph.Struck(box.center + way * Radius, 7, -way);
                }
            }
            Ate?.Invoke(box.center);
            Glow(box);
            ToAsh(p.gameObject);
            return true;
        }

        // ---- how it looks ----

        void ToAsh(GameObject go)
        {
            var parts = go.GetComponentsInChildren<MeshRenderer>();
            if (parts.Length == 0 || ashes.Count >= MostAsh) { Destroy(go); return; }
            foreach (var r in parts)
            {
                var was = r.sharedMaterials;
                var now = new Material[was.Length];
                for (int i = 0; i < now.Length; i++) now[i] = ash;
                r.sharedMaterials = now;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                for (int i = 0; i < was.Length; i++)
                {
                    var m = was[i];
                    var tex = m && m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                    block.Clear();
                    block.SetTexture(Atlas, tex ? tex : Texture2D.whiteTexture);
                    block.SetColor(Tint, m && m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white);
                    block.SetFloat(Born, Time.timeSinceLevelLoad);
                    block.SetFloat(Span, AshFor);
                    r.SetPropertyBlock(block, i);
                }
            }
            ashes.Add(new Ash { go = go, until = Time.time + AshFor });
        }

        void Fade()
        {
            for (int i = ashes.Count - 1; i >= 0; i--)
            {
                if (Time.time < ashes[i].until) continue;
                if (ashes[i].go) Destroy(ashes[i].go);
                ashes[i] = ashes[ashes.Count - 1];
                ashes.RemoveAt(ashes.Count - 1);
            }
        }

        void Glow(Bounds box, float size = 1)
        {
            for (int i = 0; i < 5; i++)
                embers.Emit(new ParticleSystem.EmitParams
                {
                    position = box.center + Vector3.Scale(box.extents, new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f))),
                    velocity = dir * Random.Range(1f, 5f) + Random.insideUnitSphere * 2.5f + Vector3.up * 2,
                    startSize = Random.Range(.15f, .55f) * size,
                    startLifetime = Random.Range(.6f, 1.8f),
                    startColor = Color.Lerp(new Color(1, .2f, .03f), new Color(1, .7f, .3f), Random.value)
                }, 1);
        }

        void Build()
        {
            var shader = Resources.Load<Shader>("CamBotBeam");
            Material Skin(Color colour, float gain, float round, float sharp, float ripple)
            {
                var m = new Material(shader);
                m.SetColor("_Color", colour);
                m.SetFloat("_Gain", gain);
                m.SetFloat("_Round", round);
                m.SetFloat("_Sharp", sharp);
                m.SetFloat("_Ripple", ripple);
                return m;
            }
            coreSkin = Skin(new Color(1, .75f, .6f), 3, 0, .8f, .08f);
            glowSkin = Skin(new Color(1, .07f, .02f), 1.4f, 0, 2.2f, .25f);
            flareSkin = Skin(new Color(1, .16f, .05f), 1.8f, 1, 2.5f, 0);
            ash = new Material(Resources.Load<Shader>("Disintegrate"));
            block = new MaterialPropertyBlock();

            LineRenderer Line(string name, Material skin)
            {
                var go = new GameObject("CamBot " + name);
                go.transform.SetParent(transform, false);
                var line = go.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.sharedMaterial = skin;
                line.alignment = LineAlignment.View;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                return line;
            }
            glow = Line("beam glow", glowSkin);
            core = Line("beam", coreSkin);

            Transform Flare(string name)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = "CamBot " + name;
                DestroyImmediate(go.GetComponent<Collider>());
                go.transform.SetParent(transform, false);
                var r = go.GetComponent<MeshRenderer>();
                r.sharedMaterial = flareSkin;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return go.transform;
            }
            eyeFlare = Flare("eye flare");
            endFlare = Flare("beam end");

            lamp = new GameObject("CamBot beam light").AddComponent<Light>();
            lamp.transform.SetParent(transform, false);
            lamp.type = LightType.Point;
            lamp.color = new Color(1, .3f, .12f);
            lamp.range = 45;
            lamp.shadows = LightShadows.None;

            embers = new GameObject("CamBot embers").AddComponent<ParticleSystem>(); // on its own, so they outlive the beam
            var main = embers.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 1500;
            main.gravityModifier = -.05f;
            var emission = embers.emission;
            emission.enabled = false;
            var shape = embers.shape;
            shape.enabled = false;
            var size = embers.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, 1, 1, 0));
            embers.GetComponent<ParticleSystemRenderer>().sharedMaterial = flareSkin;

            var mouth = new GameObject("Sound cambot-beam");
            mouth.transform.SetParent(transform, false);
            voice = GameAudio.Source(mouth);
            voice.minDistance = 120;
            voice.priority = 0;
            // Their own recordings once there are any
            charge = GameAudio.Clip("cambot-beam-charge");
            if (!charge) charge = GameAudio.Clip("cambot-windup");
            beam = GameAudio.Clip("cambot-beam");
            if (!beam) beam = GameAudio.Clip("cambot-hum");
        }

        void Show(bool on)
        {
            core.enabled = glow.enabled = lamp.enabled = on;
            eyeFlare.gameObject.SetActive(on);
            endFlare.gameObject.SetActive(on);
        }

        void Draw()
        {
            bool firing = State == Phase.Firing;
            float flicker = 1 + .12f * Mathf.Sin(Time.time * 71) + .08f * Mathf.Sin(Time.time * 43);
            float grown = Mathf.Clamp01(clock / ChargeFor), swell = firing ? Mathf.Clamp01((clock - ChargeFor) / .15f) : 0;
            // What he aims with is a hair; what he fires is as wide as what it burns
            float wide = firing ? Mathf.Lerp(.3f, Radius * 2, swell) * flicker : .12f + .2f * grown;
            Vector3 to = firing ? End : aim;
            foreach (var line in new[] { core, glow }) { line.SetPosition(0, From); line.SetPosition(1, to); }
            core.widthMultiplier = wide * .55f;
            glow.widthMultiplier = wide * (firing ? 2.4f : 3f);
            voice.transform.position = From;
            Face(eyeFlare, From, (firing ? 22 : Mathf.Lerp(3, 16, grown * grown)) * flicker);
            Face(endFlare, to, (firing ? 20 : 1.5f) * flicker);
            lamp.transform.position = to - dir * 2;
            lamp.intensity = firing ? 5 * flicker : grown;
        }

        static void Face(Transform flare, Vector3 at, float size)
        {
            var cam = Camera.main;
            if (!cam) return;
            // A little nearer than what it sits on, so that does not cut it in half
            Vector3 off = cam.transform.position - at;
            flare.position = at + Vector3.ClampMagnitude(off, 4);
            flare.rotation = Quaternion.LookRotation(-off);
            flare.localScale = Vector3.one * size / flare.parent.lossyScale.x;       // size is in metres, and he is scaled up
        }
    }
}
