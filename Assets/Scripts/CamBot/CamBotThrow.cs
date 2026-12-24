using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// He throws the city at you. He stops, reaches down with one arm, takes a loose piece of a building (or pulls one off), lifts it,
    /// holds it a moment and lobs it where you are about to be. The piece stays real rubble: while he has it, it is held out of
    /// physics and of the debris cap, and when he lets go of it, for whatever reason, it is rubble again.
    /// </summary>
    [RequireComponent(typeof(CamBotRig))]
    public sealed class CamBotThrow : MonoBehaviour
    {
        // Not constants, so a test can try other values
        public static float Share = .5f;                                          // of the times he turns on you
        public static float Near = 30f, Far = 250f;                               // m
        public static float PickWithin = 35f, Shortest = 2f, Longest = 9f;        // m: from him; the piece's longest side
        public static float Wanted = 4f;                                          // m: shorter ones only if there is nothing this long
        public static float ReachFor = 1.4f, RaiseFor = 1.2f, HoldFor = .7f, SwingFor = .35f, AfterFor = .8f;   // s
        public static float FlightLeast = 1.5f, FlightMost = 2.5f;                // s, near to far
        public static float Lead = .2f;                                            // of where you would be if you kept going
        public static float HitRadius = 6f, HitDamage = 500f, HitPush = 12f;      // m, -, m/s
        public static float KnockWithin = 6f, KnockSpeed = 16f;                   // m, m/s

        const float StopWithin = 15f, LongestFlight = 6f;                         // s
        const float LiesBelow = 12f, PullBelow = 45f;                             // m over the street
        const float Restless = 3f;                                                // m/s: faster is not lying there
        const float BodyNear = 3f, CarPush = 12f, CarDamage = 900f;               // m; m/s; -

        public enum Phase { Off, Stopping, Reaching, Raising, Holding, Swinging, After }

        public static CamBotThrow Now { get; private set; }
        public Phase State { get; private set; }
        /// <summary>He is busy throwing. The piece may still be in the air after this.</summary>
        public bool Busy => State != Phase.Off;
        public bool InAir => flying;
        public Piece Held => held;
        public int Throws { get; private set; }
        public int Landed { get; private set; }
        public int PlayerHits { get; private set; }

        static readonly Collider[] near = new Collider[4096];
        static readonly RaycastHit[] hits = new RaycastHit[64];

        CamBotRig rig;
        CamBotFight fight;
        CamBotCrush crush;
        StructureGraph tree;
        Piece wanted, held;
        bool pull, flying;
        int arm;
        float clock, flight, airTime;
        Vector3 took, from, velocity, spin, target, lastAt, going, thin;
        Quaternion turned;

        void Awake()
        {
            Now = this;
            rig = GetComponent<CamBotRig>();
            fight = GetComponent<CamBotFight>();
            crush = GetComponent<CamBotCrush>();
            var standing = GameObject.Find("Tree of Five Seasons");
            if (standing) tree = standing.GetComponent<StructureGraph>();
        }

        // The raid ended or the city went: what he has falls
        void OnDisable() => Stop();

        void OnDestroy()
        {
            Stop();
            if (flying) Release(velocity * .3f);
            if (Now == this) Now = null;
        }

        /// <summary>He stops and throws something at the player. False if he cannot: no arm, out of range or nothing to take.</summary>
        public bool Begin()
        {
            var me = Player.Instance;
            if (Busy || flying || rig.Kneeling || rig.Arms == 0 || !me || (fight && fight.Beaten)) return false;
            float off = Flat(me.Position - rig.Position).magnitude;
            if (off < Near || off > Far || !Find()) return false;
            State = Phase.Stopping;
            clock = 0;
            lastAt = target = me.Position;
            going = Vector3.zero;
            rig.Hold = true;
            return true;
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        // ---- what to take ----

        static float Length(Piece p)
        {
            Vector3 size = Vector3.Scale(p.Box.size, p.transform.lossyScale);
            return Mathf.Max(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
        }

        // Its longest side by its next, m2: how much of it there is to see
        static float Size(Piece p)
        {
            Vector3 s = Vector3.Scale(p.Box.size, p.transform.lossyScale);
            float x = Mathf.Abs(s.x), y = Mathf.Abs(s.y), z = Mathf.Abs(s.z);
            return Mathf.Max(x, y, z) * (x + y + z - Mathf.Max(x, y, z) - Mathf.Min(x, y, z));
        }

        bool Fits(Piece p)
        {
            if (!p || !p.Box || !p.Box.enabled || !p.gameObject.activeInHierarchy || p.IsFragment || p.SummitDebris || p.IsLatched) return false;
            if (tree && p.Structure == tree) return false;
            float length = Length(p);
            return length >= Shortest && length <= Longest;
        }

        // The biggest loose one lying near him, else the biggest to pull off a split building; short ones only if there is no other
        bool Find()
        {
            Vector3 here = rig.Position;
            Piece loose = null, standing = null;
            float bestLoose = 0, bestStanding = 0;
            int count = Physics.OverlapCapsuleNonAlloc(here, here + Vector3.up * PullBelow, PickWithin, near, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (near[i] is not BoxCollider || !near[i].TryGetComponent(out Piece p) || !Fits(p)) continue;
                Vector3 at = p.Box.bounds.center;
                float length = Length(p);
                // Bigger is better, then nearer; any of the wanted length beats every shorter one
                float score = (length >= Wanted ? 1000 : 0) + Size(p) * 4 - Flat(at - here).magnitude * .1f + 10;
                if (p.IsBroken)
                {
                    if (score <= bestLoose || at.y > here.y + LiesBelow || (p.Body && !p.Body.isKinematic && p.Body.linearVelocity.sqrMagnitude > Restless * Restless)) continue;
                    loose = p;
                    bestLoose = score;
                }
                else if (p.Structure && p.Structure.Building && score > bestStanding && !(p.Wall && p.Wall.Shattered))
                {
                    standing = p;
                    bestStanding = score;
                }
            }
            // A long one pulled off a building before a short one off the ground
            wanted = loose && (bestLoose >= 1000 || bestStanding < 1000) ? loose : standing ? standing : loose;
            pull = wanted && wanted != loose;
            return wanted;
        }

        bool StillThere() => Fits(wanted) && wanted.IsBroken != pull && Flat(wanted.Box.bounds.center - rig.Position).magnitude <= PickWithin + Longest;

        // Out of physics and out of the debris manager's reach: latched pieces are neither frozen nor removed
        bool Take()
        {
            if (!StillThere() && !Find()) return false;
            var p = wanted;
            var debris = DebrisManager.Instance;
            if (pull)
            {
                var building = p.Structure ? p.Structure.Building : null;
                p.Break(Vector3.up);
                if (building && crush) crush.Burnt(building);                     // his own doing
            }
            else p.Thaw();
            if (!p || !p.Body || !p.Box || !p.Box.enabled) return false;
            p.AddLatch();
            if (debris) debris.ThawAround(p.Box.bounds);                          // what lay on it notices
            p.Body.isKinematic = true;
            p.Body.interpolation = RigidbodyInterpolation.None;
            p.Box.enabled = false;
            PlayerRagdoll.OnColliderReplaced(p.Box);
            held = p;
            turned = p.transform.rotation;
            Vector3 size = Vector3.Scale(p.Box.size, p.transform.lossyScale);
            size = new(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
            thin = size.x <= size.y && size.x <= size.z ? Vector3.right : size.y <= size.z ? Vector3.up : Vector3.forward;
            took = p.transform.TransformPoint(p.Box.center);
            return true;
        }

        // Puts the piece's middle there
        void Carry(Vector3 middle)
        {
            held.transform.rotation = turned;
            held.transform.position = middle - turned * Vector3.Scale(held.Box.center, held.transform.lossyScale);
        }

        Vector3 Middle() => held.transform.TransformPoint(held.Box.center);

        // As the player sees him: out to the side of the arm that holds it, whichever way his body is turned
        Vector3 Aside() => Vector3.Cross(Vector3.up, Flat(target - rig.Position)).normalized * rig.ArmSide(arm);

        // Above his hand and outward, not at its middle: the hand is some 7 m across and would swallow the piece
        Vector3 Grip() => rig.Palm(arm) + Vector3.up * (3.5f + Length(held) * .2f) + Aside() * (2f + Length(held) * .35f);

        // Back to being rubble, moving like this. Never anything to do with his own body
        void Release(Vector3 speed)
        {
            flying = false;
            var p = held;
            held = null;
            if (!p || !p.Box || !p.Body) return;
            p.RemoveLatch();
            p.Box.enabled = true;
            if (rig && rig.Limbs != null)
                foreach (var limb in rig.Limbs) if (limb.box) Physics.IgnoreCollision(p.Box, limb.box);   // forgotten by Unity if done while the box is off
            p.Body.position = p.transform.position;
            p.Body.rotation = p.transform.rotation;
            p.Body.interpolation = RigidbodyInterpolation.Interpolate;
            p.Body.isKinematic = false;
            p.Body.linearVelocity = speed;
            p.Body.angularVelocity = spin;
            PlayerRagdoll.OnPieceBodyReady(p);
        }

        // Whatever he was doing, he stops doing it. A piece still in his hand just falls
        void Stop()
        {
            if (!Busy) return;
            State = Phase.Off;
            wanted = null;
            if (held && !flying) { spin = Vector3.zero; Release(Vector3.zero); }
            if (!rig) return;
            rig.LetGo();
            rig.Watch = null;
            rig.Hold = false;
        }

        // ---- the throw ----

        // Late, so that his hand is where this frame put it
        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            if (flying) Fly(dt);
            if (!Busy) return;

            if (rig.Kneeling || (fight && fight.Beaten) || rig.Arms == 0) { Stop(); return; }
            if (State > Phase.Stopping && State < Phase.After && !rig.HasArm(arm)) { Stop(); return; }
            if (State >= Phase.Raising && State < Phase.After && !held) { Stop(); return; }
            var me = Player.Instance;
            if (me)
            {
                Vector3 moved = (me.Position - lastAt) / dt;
                lastAt = me.Position;
                if (moved.sqrMagnitude < 80 * 80) going = Vector3.Lerp(going, Flat(moved), Mathf.Clamp01(dt * 4));   // not a respawn
                target = me.Position;
            }
            rig.Watch = target + Vector3.up;
            clock += dt;

            switch (State)
            {
                case Phase.Stopping:
                    if (clock > StopWithin) { Stop(); return; }
                    if (!rig.Planted) return;
                    if (!StillThere() && !Find()) { GiveUp(); return; }
                    arm = Vector3.Dot(wanted.Box.bounds.center - rig.Position, transform.right) * rig.ArmSide(0) >= 0 ? 0 : 1;
                    if (!rig.HasArm(arm)) arm = 1 - arm;
                    Next(Phase.Reaching);
                    break;

                case Phase.Reaching:
                    if (!StillThere() && !Find()) { GiveUp(); return; }
                    rig.Haul(arm, wanted.Box.bounds.center, 1, wanted.Box.bounds.center);
                    if (clock < ReachFor) return;
                    if (!Take()) { GiveUp(); return; }
                    if (TryGetComponent(out CamBotVoice voice)) voice.Heave();
                    Next(Phase.Raising);
                    break;

                case Phase.Raising:
                case Phase.Holding:
                    float up = State == Phase.Raising ? Mathf.SmoothStep(0, 1, clock / RaiseFor) : 1;
                    // its broad side to you, so that you see what is coming
                    Vector3 toYou = (target - Middle()).normalized, face = turned * thin;
                    turned = Quaternion.Slerp(turned, Quaternion.FromToRotation(face, Vector3.Dot(face, toYou) < 0 ? -toYou : toYou) * turned, Mathf.Clamp01(dt * 5));
                    rig.Haul(arm, Vector3.Lerp(took, Raised(), up), 1 - up, target);
                    // It leaps the last of the way into his hand: his arm cannot reach all that lies around him
                    Carry(Vector3.Lerp(took, Grip(), Mathf.Clamp01(up * 1.6f)));
                    if (State == Phase.Raising && clock >= RaiseFor) Next(Phase.Holding);
                    else if (State == Phase.Holding && clock >= HoldFor) Next(Phase.Swinging);
                    break;

                case Phase.Swinging:
                    float k = Mathf.Clamp01(clock / SwingFor);
                    Vector3 shoulder = rig.Shoulder(arm), towards = Flat(target - shoulder).normalized;
                    rig.Haul(arm, Vector3.Lerp(Raised(), shoulder + towards * 35 + Vector3.up * 5, k * k), 0, target);
                    Carry(Grip());
                    if (k < 1) return;
                    Launch();
                    Next(Phase.After);
                    break;

                case Phase.After:
                    rig.LetGo();
                    if (clock >= AfterFor) Stop();
                    break;
            }
        }

        void Next(Phase phase)
        {
            State = phase;
            clock = 0;
        }

        // Up and well out to the side: any nearer and his own head hides the piece
        Vector3 Raised() => rig.Shoulder(arm) + Aside() * 32 + Vector3.up * 8 - Flat(target - rig.Position).normalized * 3;

        // Nothing to take after all: his eye will do
        void GiveUp()
        {
            Stop();
            if (TryGetComponent(out CamBotLaser laser)) laser.Hunt();
        }

        void Launch()
        {
            from = Middle();
            Vector3 off = Flat(target - rig.Position);
            flight = Mathf.Lerp(FlightLeast, FlightMost, Mathf.InverseLerp(Near, Far, off.magnitude));
            Vector3 at = target + Vector3.ClampMagnitude(going, 30) * (flight * Lead);
            at = Flat(rig.Position) + Vector3.ClampMagnitude(Flat(at - rig.Position), Far) + Vector3.up * at.y;
            velocity = (at - from - Physics.gravity * (flight * flight / 2)) / flight;
            spin = Random.onUnitSphere * 2.5f;
            flying = true;
            airTime = 0;
            Throws++;
            Debug.Log("CAMBOT throws");
        }

        // Its own arc, so that stepping aside works: whatever it meets on the way is where it lands
        void Fly(float dt)
        {
            if (!held || !held.Box) { flying = false; return; }
            float before = airTime;
            airTime += dt;
            Vector3 last = from + velocity * before + Physics.gravity * (before * before / 2);
            Vector3 next = from + velocity * airTime + Physics.gravity * (airTime * airTime / 2);
            Vector3 step = next - last;
            float length = step.magnitude;
            if (length < .001f) return;
            Vector3 way = step / length;

            float best = float.MaxValue;
            Vector3 point = default, normal = Vector3.up;
            int count = Physics.SphereCastNonAlloc(last, 1f, way, hits, length, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var h = hits[i];
                if (h.distance <= 0 || h.distance >= best || CamBotCrush.Owns(h.rigidbody)) continue;
                best = h.distance;
                point = h.point;
                normal = h.normal;
            }
            var me = Player.Instance;
            if (me && !me.Flying && !me.Splatted)
            {
                Vector3 you = me.Position + Vector3.up;
                float t = Mathf.Clamp01(Vector3.Dot(you - last, step) / (length * length));
                if ((last + step * t - you).sqrMagnitude < BodyNear * BodyNear && t * length < best)
                {
                    best = t * length;
                    point = last + step * t;
                    normal = Vector3.up;
                }
            }

            turned = Quaternion.AngleAxis(spin.magnitude * dt * Mathf.Rad2Deg, spin) * turned;
            if (best < float.MaxValue) Land(point, normal, velocity + Physics.gravity * airTime);
            else if (airTime > LongestFlight || next.y < -50) Release(velocity + Physics.gravity * airTime);
            else Carry(next);
        }

        void Land(Vector3 at, Vector3 normal, Vector3 speed)
        {
            Carry(at + normal * Mathf.Max(1f, Length(held) * .25f));
            Strike(at, Flat(speed).normalized);                                   // before its box is back, so it is not broken by its own blow
            Release(Vector3.ProjectOnPlane(speed, normal) * .15f + normal * 3);

            var me = Player.Instance;
            float off = me ? Vector3.Distance(me.Position + Vector3.up, at) : -1;
            Landed++;
            Debug.Log($"CAMBOT throw lands {off:0} m from the player");
            if (!me || me.Flying || me.Splatted || off > KnockWithin) return;
            PlayerHits++;
            if (me.Now == Player.State.InCar && me.Car)
            {
                me.Car.DebrisStrike(CarDamage);
                if (me.Car.TryGetComponent(out Rigidbody body)) body.AddForce((Flat(speed).normalized + Vector3.up * .6f) * CarPush, ForceMode.VelocityChange);
            }
            else me.Blast(at, KnockWithin, KnockSpeed);
        }

        // What it does to the city: nothing here is credited to a player, and nothing reaches him
        static void Strike(Vector3 at, Vector3 way)
        {
            foreach (var c in Physics.OverlapSphere(at, HitRadius, Player.World, QueryTriggerInteraction.Ignore))
            {
                if (c.TryGetComponent(out BreakableBuilding building) && !building.Ready) building.Hit(at, HitRadius, HitDamage, HitPush, way);
                else if (c.TryGetComponent(out Skywalk skywalk)) skywalk.Fall(Vector3.zero);
            }
            Explosive.Damage(at, HitRadius, HitDamage, HitPush, null, way);
            if (CityLifeManager.Instance) CityLifeManager.Instance.Blast(at, HitRadius, HitPush);
            if (DustEmitter.Instance) DustEmitter.Instance.Impact(at, 25f, 90000f);
            if (GameAudio.Instance) GameAudio.Instance.Rubble(at, 200000);
            if (CameraShake.Instance) CameraShake.Instance.Shake(.6f, at, .6f);
        }
    }
}
