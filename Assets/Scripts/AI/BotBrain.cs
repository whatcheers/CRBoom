using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>How good it is. Health and rockets are the same for everybody.</summary>
    public struct BotSkill
    {
        public float reaction, error, turn, rest;                                 // s before it acts on what it sees; degrees off at first; degrees a second; s between shots beyond the reload
        public float reach, snatch;                                               // how far it goes for a multiplier, in metres of running, with nobody about and while it is after somebody
        public float pause;                                                       // s it spends looking for a fight between one multiplier and the next
        public int fill;                                                          // it stops collecting at this multiplier
        public static readonly BotSkill Easy = new() { reaction = .6f, error = 6, turn = 160, rest = 1.1f, reach = 70, snatch = 0, pause = 45, fill = 2 };
        public static readonly BotSkill Normal = new() { reaction = .4f, error = 3, turn = 240, rest = .55f, reach = 110, snatch = 20, pause = 40, fill = 3 };
        public static readonly BotSkill Hard = new() { reaction = .25f, error = 1.5f, turn = 360, rest = .15f, reach = 220, snatch = 45, pause = 10, fill = 4 };

        public static readonly string[] Names = { "EASY", "NORMAL", "HARD" };
        const string Key = "CRBoom_Level";
        static int level = -1;
        /// <summary>What the menu is set to: 0 easy, 1 normal, 2 hard. Kept between games.</summary>
        public static int Level
        {
            get => level >= 0 ? level : level = Mathf.Clamp(PlayerPrefs.GetInt(Key, 1), 0, 2);
            set { level = Mathf.Clamp(value, 0, 2); PlayerPrefs.SetInt(Key, level); PlayerPrefs.Save(); }
        }
        public static BotSkill At(int level) => level == 0 ? Easy : level == 2 ? Hard : Normal;
    }

    /// <summary>
    /// Plays a body through the same commands a person's keys give. It only knows what it has seen, heard, or been hit from.
    /// A shot goes at someone in view, or for a moment at the wall he just went behind.
    /// </summary>
    [DefaultExecutionOrder(-20)]                                                  // before Player reads the command
    public sealed class BotBrain : MonoBehaviour
    {
        public enum Mood { Search, Collect, Hunt, Fight }

        const float Think = .1f, Sight = 170f, HalfView = 65f, Close = 12f;       // s, m, degrees, m: nearer than this it notices without looking
        const float Hearing = 150f, Forget = 14f, Stubborn = 1.4f;                // m; s until a trail is cold; s it keeps shooting at the wall you went behind
        const float Near = 14f, Far = 42f, TooClose = 8.5f;                       // m: the range it likes to fight at; never fires at anything nearer
        const float HintAfter = 4f, HintBlur = 32f, Hint = .6f;                             // with no trail at all it gets what the minimap would show, roughly

        public BotSkill skill = BotSkill.Normal;
        public Mood Now { get; private set; }
        public Player Target { get; private set; }
        public bool Sees { get; private set; }
        /// <summary>For tests: shots, shots at someone it knew nothing about (never), times it was stuck and put back, and metres covered.</summary>
        public int Shots { get; private set; }
        public int Blind { get; private set; }
        public int PutBack { get; private set; }
        public int Climbs { get; private set; }
        public int Drops { get; private set; }
        public int Slips { get; private set; }
        public int Missed { get; private set; }
        /// <summary>Somewhere to be, when there is nobody to fight.</summary>
        internal Vector3? Errand;
        internal BotPath Path => path;
        internal string Doing => busy && path.Any ? $"{path.Next.way}{(path.Next.slide ? " slide" : "")}{(lost ? " lost" : "")} {path.Next.foot} to {path.Next.at}" : $"{Now} heading {heading} goal {goal}";
        public float Walked { get; private set; }

        static readonly System.Collections.Generic.List<BotBrain> all = new();
        static readonly float[] Headings = { 0, 25, -25, 50, -50, 80, -80, 120, -120, 180 };

        Player body;
        PlayerWalk walk;
        PlayerCamera view;
        PlayerRagdoll ragdoll;
        uint sequence;
        float nextThink, inView, lastSeen = -99, lastHeard = -99, tracked, nextShot, lastTrail;
        Vector3 trail, trailSpeed, goal;
        bool hasGoal;
        float strafe = 1, nextStrafe, nextJump, still, detourUntil, strandedFor;
        Vector3 heading, detour, before, mark;
        Vector2 error;
        readonly BotPath path = new();
        Vector3 routed;                                                           // where the route in use goes
        float nextRoute;
        float lastChance;                                                         // when it last had a clear shot
        bool busy, airborne, lost;                                                    // on a wall or going off an edge, which it sees through
        float busySince, topped, lingers;
        Vector3 around;                                                           // where it has been hanging about
        float blur = HintBlur;                                                    // m: smaller each time a hint leads nowhere
        int prize = -1;                                                           // the multiplier it is after
        Vector3 prizeAt;
        float prizeUntil, nextPrize;
        readonly System.Collections.Generic.List<(Vector3 at, float until)> spoiled = new();   // those it could not get to
        float yaw, pitch, lookYaw, nextGlance;

        void OnEnable() => all.Add(this);
        void OnDisable() => all.Remove(this);

        void Awake()
        {
            body = GetComponent<Player>();
            walk = GetComponent<PlayerWalk>();
            view = GetComponent<PlayerCamera>();
            ragdoll = GetComponent<PlayerRagdoll>();
            before = mark = transform.position;
            Wobble();
        }

        /// <summary>Starts afresh, facing this way: a new life, so nothing is known.</summary>
        internal void Reborn(float facing)
        {
            yaw = lookYaw = facing;
            pitch = 0;
            Target = null;
            prize = -1;
            nextPrize = Time.time + skill.pause * .6f;
            Sees = hasGoal = false;
            inView = tracked = still = strandedFor = 0;
            lastSeen = lastHeard = -99;
            lastTrail = Time.time;
            detourUntil = 0;
            path.Clear();
            busy = false;
            blur = HintBlur;
            nextRoute = 0;
            lastChance = Time.time;
            heading = Quaternion.Euler(0, facing, 0) * Vector3.forward;
            before = mark = body.Position;
            nextShot = Time.time + skill.reaction;
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);
        static Vector3 Head(Player p) => p.Now == Player.State.OnFoot ? p.Position + Vector3.up * 1.6f : p.Position + Vector3.up * .15f;

        /// <summary>A launcher went off here.</summary>
        internal static void Bang(Vector3 at, Player by)
        {
            foreach (var bot in all)
                if (by && by != bot.body && Vector3.Distance(at, bot.body.Position) < Hearing) bot.Hears(at, by);
        }

        /// <summary>It was hurt, and feels where from.</summary>
        internal static void Hurt(Player victim, Player by)
        {
            foreach (var bot in all) if (bot.body == victim && by && by != victim) bot.Hears(by.Position, by);
        }

        void Hears(Vector3 at, Player by)
        {
            if (Sees || by.Dead) return;
            float far = Vector3.Distance(at, body.Position);
            Vector2 off = Random.insideUnitCircle * (far * .12f);
            Target = by;
            trail = at + new Vector3(off.x, 0, off.y);
            trailSpeed = Vector3.zero;
            lastHeard = lastTrail = Time.time;
            hasGoal = false;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            if (!Match.Active || body.Dead || body.Replica)
            {
                Give(default);
                return;
            }
            Vector3 moved = Flat(body.Position - before);
            if (moved.magnitude < 3) Walked += moved.magnitude;
            before = body.Position;
            if (Time.time >= nextThink)
            {
                nextThink = Time.time + Think;
                Look();
                Decide();
                Steer();
            }
            path.Tick();
            Act(dt);
        }

        // ---------------------------------------------------------------- What it knows
        void Look()
        {
            Player best = null;
            float least = Sight;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p || p == body || p.Dead || p.Flying || PracticeBot.Is(p)) continue;
                float far = Vector3.Distance(p.Position, body.Position);
                if (far < least && Visible(p, far)) { least = far; best = p; }
            }
            if (best)
            {
                if (best != Target) { inView = Sees ? inView : 0; tracked = 0; }
                Target = best;
                inView += Think;
                Sees = inView >= skill.reaction;
                if (!Sees) return;
                tracked += Think;
                trail = best.Position;
                trailSpeed = SpeedOf(best);
                lastSeen = lastTrail = Time.time;
                blur = HintBlur;
                return;
            }
            Sees = false;
            inView = 0;
            tracked = Mathf.Max(0, tracked - Think * 2);
            if (Target && (Target.Dead || Time.time > Mathf.Max(lastSeen, lastHeard) + Forget + Mathf.Abs(trail.y - body.Position.y) * .8f)) { Target = null; hasGoal = false; }
        }

        bool Visible(Player p, float far)
        {
            Vector3 eye = Head(body), to = p.Position - body.Position;
            if (far > Close && Vector3.Angle(Quaternion.Euler(0, yaw, 0) * Vector3.forward, Flat(to)) > HalfView) return false;
            return Clear(eye, Head(p), p) || Clear(eye, Match.Middle(p), p);
        }

        static bool Clear(Vector3 from, Vector3 to, Player who) =>
            !Physics.Linecast(from, to, out var hit, Player.World, QueryTriggerInteraction.Ignore)
            || who && who.Car && hit.collider.transform.IsChildOf(who.Car.transform);

        static Vector3 SpeedOf(Player p) => p.Car ? p.Car.GetComponent<Rigidbody>().linearVelocity
            : p.Now == Player.State.Down ? p.GetComponent<PlayerRagdoll>().HipsBody.linearVelocity
            : p.Now == Player.State.OnFoot ? p.GetComponent<PlayerWalk>().Velocity : Vector3.zero;

        // ---------------------------------------------------------------- What it wants
        void Decide()
        {
            Now = Sees ? Mood.Fight : Target ? Mood.Hunt : Mood.Search;
            Vector3 here = body.Position;
            if (Now == Mood.Fight)
            {
                Vector3 to = Flat(trail - here), way = to.normalized, side = Vector3.Cross(Vector3.up, way);
                if (Time.time >= nextStrafe) { nextStrafe = Time.time + Random.Range(.6f, 1.7f); strafe = Random.value < .75f ? -strafe : strafe; }
                float far = to.magnitude;
                goal = here + side * (strafe * 8) + way * (Crowded ? -12 : far > Far || Time.time > lastChance + 2.5f ? 10 : far < Near ? -8 : 0);   // no shot from here: closer, unless it is too close to fire
                hasGoal = true;
                return;
            }
            if (Now == Mood.Hunt)
            {
                if (Time.time > lastSeen + 2 && Collect(here, skill.snatch)) return;
                if (!hasGoal || Reached(here, 4))
                {
                    // First where he was going, then round about
                    bool fresh = !hasGoal;
                    goal = OnGround(trail + (fresh ? Vector3.ClampMagnitude(Flat(trailSpeed), 6) : Around(18)), trail.y);
                    hasGoal = true;
                }
                return;
            }
            if (Errand.HasValue) { goal = Errand.Value; hasGoal = true; return; }
            if (Collect(here, skill.reach)) return;
            if (Time.time > lastTrail + HintAfter && !busy && Rough(out var hint))
            {
                bool roof = Player.Instance && hint.y > Player.Instance.DowntownStart.y + 5;
                lastTrail = Time.time + (roof ? 14 : 0);                          // getting up there takes longer
                Vector3 about = hint + Around(blur);
                goal = OnGround(about, roof ? hint.y + 8 : hint.y);
                blur = Mathf.Max(8, blur * Hint);
                hasGoal = true;
            }
            if (!hasGoal || Reached(here, 5))
            {
                goal = OnGround(here + Quaternion.Euler(0, yaw + Random.Range(-70, 70f), 0) * Vector3.forward * Random.Range(25, 50f), here.y);
                hasGoal = true;
            }
        }

        // Nearer than it dares to fire, with a bit to spare
        bool Crowded => (trail - body.Position).magnitude < TooClose + 2;

        // Goes for the multiplier that is the least trouble. Everybody can see where they are.
        bool Collect(Vector3 here, float within)
        {
            var boosts = Match.Boosts;
            if (!boosts || !boosts.Ready || within <= 0 || Match.Of(body.PlayerId).multiplier >= skill.fill) { Drop(); return false; }
            if (prize >= 0 && (!boosts.There(prize) || (boosts.At(prize) - prizeAt).sqrMagnitude > 1)) Drop();
            if (prize >= 0 && !busy && (Time.time > prizeUntil || path.Done && !path.Whole && (routed - goal).sqrMagnitude < 1 && (goal - here).magnitude > 4))
            {
                Missed++;
                Debug.Log($"BOT gave up a multiplier at {prizeAt} from {here}, {(Time.time > prizeUntil ? "too long" : "no way")}, {Doing}");
                spoiled.Add((prizeAt, Time.time + 60));
                if (Time.time <= prizeUntil) nextPrize = Time.time + 20;          // no way from here: off and do something else first
                Drop();
            }
            if (prize < 0 && Time.time >= nextPrize)
            {
                nextPrize = Time.time + 1;
                spoiled.RemoveAll(s => Time.time > s.until);
                float least = within;
                for (int i = 0; i < Boosts.Count; i++)
                {
                    if (!boosts.There(i)) continue;
                    Vector3 at = boosts.At(i);
                    float trouble = Trouble(here, at);
                    if (trouble >= least || spoiled.Exists(s => (s.at - at).sqrMagnitude < 1)) continue;
                    least = trouble;
                    prize = i;
                    prizeAt = at;
                    prizeUntil = Time.time + 20 + trouble / 3;
                }
            }
            if (prize < 0 || Trouble(here, prizeAt) > within * 1.3f) return false;
            Now = Mood.Collect;
            goal = prizeAt + Vector3.down * 1.2f;
            hasGoal = true;
            return true;
        }

        void Drop()
        {
            if (prize >= 0)
            {
                hasGoal = false;
                nextPrize = Mathf.Max(nextPrize, Time.time + skill.pause);
            }
            prize = -1;
        }

        static float Trouble(Vector3 from, Vector3 to) => Flat(to - from).magnitude + Mathf.Max(0, to.y - from.y) * 2.5f;

        // There, or as near as there is a way
        bool Reached(Vector3 here, float within) => !busy && (Flat(goal - here).magnitude < within && Mathf.Abs(goal.y - here.y) < 3
            || path.Done && Flat(goal - routed).magnitude < 1 && Time.time > nextRoute);

        // What there is to stand on there, from about this high down
        static Vector3 OnGround(Vector3 at, float from)
        {
            at.y = from + 2.5f;
            if (Physics.Raycast(at, Vector3.down, out var hit, 90, Player.World, QueryTriggerInteraction.Ignore)) return hit.point;
            at.y = from;
            return at;
        }

        static Vector3 Around(float within) { var c = Random.insideUnitCircle * within; return new Vector3(c.x, 0, c.y); }

        bool Rough(out Vector3 at)
        {
            at = default;
            float least = float.MaxValue;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p || p == body || p.Dead || PracticeBot.Is(p)) continue;
                float far = (p.Position - body.Position).sqrMagnitude;
                if (far < least) { least = far; at = p.Position; }
            }
            return least < float.MaxValue;
        }

        // ---------------------------------------------------------------- Getting there
        void Steer()
        {
            if (body.Now != Player.State.OnFoot || ragdoll.Rising) busy = false;
            if (busy || body.Now != Player.State.OnFoot || ragdoll.Rising || !walk.Grounded) { mark = body.Position; still = 0; return; }
            bool wading = walk.InWater(body.Position, out _), closing = Now != Mood.Fight || Time.time > lastChance + 2.5f && !Crowded;
            Vector3 to = wading ? walk.Safe : Now == Mood.Fight ? trail : goal;
            if ((closing || wading) && !path.Searching && Time.time >= nextRoute
                && (!path.Any || (to - routed).magnitude > 6 || Time.time > nextRoute + 8))
            {
                path.Find(body.Position, routed = to);
                nextRoute = Time.time + 1;
            }
            bool routing = (closing || wading) && path.Any;
            Vector3 toward = routing ? path.Ahead(body.Position) : goal;
            if (routing && path.Any && path.Next.way != BotPath.Way.Walk && Flat(toward - body.Position).magnitude < 1.3f && Mathf.Abs(toward.y - body.Position.y) < 1.5f)
            {
                busy = true;
                airborne = lost = false;
                path.Settle();
                busySince = Time.time;
                topped = body.Position.y;
                return;
            }
            Vector3 want = Time.time < detourUntil ? detour : Flat(toward - body.Position).normalized;
            float most = float.MinValue;
            Vector3 pick = Vector3.zero;
            foreach (float turn in Headings)
            {
                Vector3 way = Quaternion.Euler(0, turn, 0) * want;
                float free = Free(way, wading);
                float worth = free * (1.6f + Vector3.Dot(way, want)) + Vector3.Dot(way, heading) * .8f;
                if (free < .8f) worth -= 20;
                if (worth > most) { most = worth; pick = way; }
            }
            heading = most < -10 ? Vector3.zero : pick;

            // Down in a hole, or going round in circles: a fresh start, if nobody can see it
            if (Vector3.Distance(body.Position, around) > 12 || Now == Mood.Fight || Errand.HasValue && Reached(body.Position, 5)) { around = body.Position; lingers = 0; }
            else if ((lingers += Think) > 25 && !Watched()) { Fresh(); return; }

            // Not getting anywhere: aside for a bit, then a hop, and in the end a fresh start out of sight
            still += Think;
            if (still < 1.5f) return;
            bool stuck = Flat(body.Position - mark).magnitude < 1;
            mark = body.Position;
            still = 0;
            if (!stuck) { strandedFor = 0; return; }
            strandedFor += 1.5f;
            strafe = -strafe;
            detour = Quaternion.Euler(0, Random.Range(0, 360f), 0) * Vector3.forward;
            detourUntil = Time.time + 1.3f;
            nextJump = 0;
            if (path.Any && path.Next.way != BotPath.Way.Walk) path.Avoid(path.Next.foot);
            path.Clear();
            nextRoute = 0;
            if (strandedFor < 12 || Sees || Watched()) return;
            Fresh();
        }

        void Fresh()
        {
            strandedFor = lingers = 0;
            PutBack++;
            Debug.Log($"BOT put back from {body.Position}, goal {goal}");
            Match.PutBack(body);
        }

        bool Watched()
        {
            foreach (var p in PlayerRegistry.ConnectedPlayers)
                if (p && p != body && !p.Dead && Vector3.Distance(p.Position, body.Position) < Sight && Clear(Head(p), Head(body), body)) return true;
            return false;
        }

        // Metres of open, dry, level-ish ground this way, up to 5
        float Free(Vector3 way, bool wading)
        {
            Vector3 feet = body.Position;
            float free = 5;
            if (Physics.SphereCast(feet + Vector3.up * 1.05f, .3f, way, out var hit, free, Player.World, QueryTriggerInteraction.Ignore)) free = hit.distance;
            foreach (float at in new[] { 1.2f, 3f })
            {
                if (at > free) break;
                Vector3 over = feet + way * at;
                if (!PlayableArea.Contains(over) || !Physics.Raycast(over + Vector3.up * 1f, Vector3.down, out var ground, 4.5f, Player.World, QueryTriggerInteraction.Ignore)
                    || !wading && RiverPhysics.Instance && RiverPhysics.Instance.SampleWaterY(ground.point, out float wet) && ground.point.y < wet) return at - 1.1f;
            }
            return free;
        }

        // ---------------------------------------------------------------- Walls and edges
        // Up a wall: face it and hold on. Nobody can shoot from there, the same as you.
        // Off an edge: step over it, and on a long way down catch hold of the wall now and then.
        void Traverse(float dt)
        {
            var leg = path.Next;
            var command = new PlayerCommand();
            Vector3 at = body.Position, move;
            bool grounded = walk.Grounded && !walk.Climbing;
            float height = Mathf.Abs(leg.at.y - leg.foot.y), took = Time.time - busySince;
            topped = Mathf.Max(topped, at.y);
            if (leg.way == BotPath.Way.Climb)
            {
                if (grounded && at.y > leg.at.y - .4f && Vector3.Dot(at - leg.foot, leg.dir) > .3f) { Climbs++; Passed(); return; }
                if (!lost && (took > height / 2.4f + 5 || at.y < topped - 1.5f || at.y > leg.at.y + 1)) lost = true;
                if (lost && (grounded || took > height / 2 + 20)) { Slipped(leg, at); return; }
                Turn(Quaternion.LookRotation(leg.dir).eulerAngles.y, 0, dt);
                Vector3 aside = Vector3.ProjectOnPlane(Flat(leg.foot - at), leg.dir);
                move = leg.dir + (walk.Climbing ? Vector3.zero : aside * 2);
                command.Run = walk.Climbing;                                      // the boost works on walls too
                command.Climb = Vector3.Angle(Quaternion.Euler(0, yaw, 0) * Vector3.forward, leg.dir) < 30;
                if (lost) command.Climb &= Catch(leg.foot.y);                     // it does not go: back down the same wall
            }
            else
            {
                float gone = Vector3.Dot(at - leg.foot, leg.dir);
                if (!grounded && at.y < leg.foot.y - .4f) airborne = true;
                if (airborne && grounded)
                {
                    Drops++;
                    if (Mathf.Abs(at.y - leg.at.y) < 2) Passed(); else { busy = false; path.Clear(); nextRoute = 0; }
                    return;
                }
                if (took > (airborne ? height / 3 + 8 : 4)) { Slipped(leg, at); return; }
                if (airborne || gone > .35f)
                {
                    move = Flat(leg.at - at) * 1.5f - Flat(walk.Velocity) * .35f;  // straight down, not out into the street
                    if (leg.slide)
                    {
                        Turn(Quaternion.LookRotation(-leg.dir).eulerAngles.y, 20, dt * 2);
                        if (airborne) move = -leg.dir;
                        command.Climb = airborne && Catch(leg.at.y);
                    }
                }
                else
                {
                    Vector3 aside = Vector3.ProjectOnPlane(Flat(leg.foot - at), leg.dir);
                    move = leg.dir + aside;
                    command.Jump = took > .8f && grounded && Flat(walk.Velocity).magnitude < .5f;   // over a low wall at the edge
                }
            }
            view.Yaw = yaw;
            view.Pitch = pitch;
            Vector3 local = Quaternion.Euler(0, -yaw, 0) * Vector3.ClampMagnitude(move, 1) * (grounded ? .32f : 1);   // slowly at an edge
            command.Move = new Vector2(local.x, local.z);
            Give(command);
        }

        // Coming off something high by mistake: no running on through the air, and back to the wall if there is one to catch
        bool Falling(out Vector3 wall)
        {
            wall = Vector3.zero;
            Vector3 middle = body.Position + Vector3.up;
            if (Physics.Raycast(middle, Vector3.down, 9, Player.World, QueryTriggerInteraction.Ignore)) return false;
            float least = 5;
            for (int i = 0; i < 12; i++)
                if (Physics.Raycast(middle, Quaternion.Euler(0, i * 30, 0) * Vector3.forward, out var hit, least, Player.World, QueryTriggerInteraction.Ignore) && Mathf.Abs(hit.normal.y) < .28f)
                {
                    least = hit.distance;
                    wall = Flat(-hit.normal).normalized;
                }
            if (wall == Vector3.zero) wall = -Flat(walk.Velocity).normalized;     // nothing yet: back the way it came
            return true;
        }

        // Time to take hold of the wall for a moment, on the way down to this height
        bool Catch(float down) => !walk.Climbing && walk.PeakAirY - body.Position.y > 5 && body.Position.y > down + 2;

        void Passed()
        {
            busy = false;
            path.Pass();
            Give(default);
        }

        void Slipped(BotPath.Leg leg, Vector3 at)
        {
            Slips++;
            busy = false;
            Debug.Log($"BOT slipped: {leg.way} {(leg.slide ? "slide " : "")}from {leg.foot} to {leg.at}, now {at}");
            path.Avoid(leg.foot);
            path.Clear();
            nextRoute = 0;
            Give(default);
        }

        // ---------------------------------------------------------------- Hands
        void Act(float dt)
        {
            if (busy && path.Any && body.Now == Player.State.OnFoot && !ragdoll.Rising) { Traverse(dt); return; }
            bool standing = body.Now == Player.State.OnFoot && !ragdoll.Rising;
            var command = new PlayerCommand();
            Vector3 eye = view.Eye;
            bool shoot = false;
            float grace = Time.time - lastSeen;
            if (Target && !Target.Dead && (Sees || grace < Stubborn))
            {
                Vector3 at = AimPoint(eye);
                Vector3 way = (at - eye).normalized;
                float off = Mathf.Lerp(1, .4f, tracked / 3);
                var want = Quaternion.LookRotation(way).eulerAngles;
                Turn(want.y + error.x * off, Mathf.DeltaAngle(0, want.x) + error.y * off, dt);
                float wide = Vector3.Angle(Quaternion.Euler(pitch, yaw, 0) * Vector3.forward,
                    Quaternion.Euler(Mathf.DeltaAngle(0, want.x) + error.y * off, want.y + error.x * off, 0) * Vector3.forward);
                bool open = standing && Worthwhile(eye, at);
                if (open || !Sees) lastChance = Time.time;
                shoot = open && wide < 1.2f && Time.time >= nextShot && Match.SafeLeft(Target.PlayerId) <= 0 && body.Loadout && body.Loadout.Loaded;
            }
            else
            {
                if (Now == Mood.Hunt && Flat(trail - body.Position).magnitude > 6) lookYaw = Quaternion.LookRotation(Flat(trail - body.Position)).eulerAngles.y;
                else if (Time.time >= nextGlance)
                {
                    nextGlance = Time.time + Random.Range(.8f, 2f);
                    float ahead = heading.sqrMagnitude > .1f ? Quaternion.LookRotation(heading).eulerAngles.y : yaw;
                    lookYaw = ahead + Random.Range(-75, 75f);
                }
                Turn(lookYaw, 2, dt * .6f);
            }
            view.Yaw = yaw;
            view.Pitch = pitch;
            if (body.Loadout && (body.Loadout.Now != Weapon.Rockets || body.Loadout.IsHolstered)) command.Rockets = true;

            if (standing)
            {
                Vector3 way = heading;
                if (!walk.Grounded && Falling(out var wall))
                {
                    way = wall;
                    if (wall != Vector3.zero)
                    {
                        yaw = Mathf.MoveTowardsAngle(yaw, Quaternion.LookRotation(wall).eulerAngles.y, 500 * dt);
                        view.Yaw = yaw;
                        shoot = false;
                        command.Climb = Vector3.Angle(Quaternion.Euler(0, yaw, 0) * Vector3.forward, wall) < 40 && walk.PeakAirY - body.Position.y > 4;
                    }
                }
                Vector3 local = Quaternion.Euler(0, -yaw, 0) * way;
                command.Move = new Vector2(local.x, local.z);
                // It boosts when it has far to go on open ground, the same as you would
                command.Run = Now != Mood.Fight && path.Any && walk.Grounded && Flat(goal - body.Position).magnitude > 30
                    && Player.Instance && body.Position.y < Player.Instance.DowntownStart.y + 3;
                if (Time.time >= nextJump && walk.Grounded && heading.sqrMagnitude > .1f)
                {
                    command.Jump = (Now == Mood.Fight || strandedFor > 0) && Landing(heading * 5);
                    nextJump = Time.time + Random.Range(1.8f, 5f);
                }
            }
            if (shoot)
            {
                command.Fire = true;
                Shots++;
                if (!Sees && grace >= Stubborn) Blind++;
                nextShot = Time.time + body.Loadout.reloadSeconds + Random.Range(.4f, 1.4f) * skill.rest;
                Wobble();
            }
            Give(command);
        }

        // Something to come down on that far off: no hopping off a roof by mistake
        bool Landing(Vector3 off) => Physics.Raycast(body.Position + off + Vector3.up, Vector3.down, 4, Player.World, QueryTriggerInteraction.Ignore);

        void Give(PlayerCommand command)
        {
            command.Sequence = ++sequence;
            body.ApplyCommand(command);
        }

        void Turn(float toYaw, float toPitch, float dt)
        {
            float step = skill.turn * dt;
            // Slows down as it comes onto the mark, like a hand on a mouse
            float left = Mathf.Abs(Mathf.DeltaAngle(yaw, toYaw));
            yaw = Mathf.MoveTowardsAngle(yaw, toYaw, Mathf.Min(step, left * 12 * dt + step * .15f));
            pitch = Mathf.Clamp(Mathf.MoveTowards(pitch, toPitch, step * .6f), -70, 85);
        }

        void Wobble() => error = Random.insideUnitCircle * skill.error;

        // At the ground by his feet if that is in view, so a near miss still counts. In the air, at him.
        Vector3 AimPoint(Vector3 eye)
        {
            bool air = Sees && (Target.Tumbling || Target.Now == Player.State.OnFoot && !Target.GetComponent<PlayerWalk>().Grounded);
            Vector3 speed = Sees ? trailSpeed : Vector3.zero;
            if (!air) speed.y = 0;
            Vector3 middle = Target.Now == Player.State.OnFoot || !Sees ? trail + Vector3.up : trail;
            Vector3 meet = BotAim.Lead(eye, middle, speed, air, out _);
            if (air) return meet;
            Vector3 feet = meet + Vector3.down * .85f;
            if (Clear(eye, feet, Target)) return feet;
            if (!Sees || Clear(eye, meet, Target)) return meet;
            return Head(Target);                                                  // all that shows over a wall
        }

        // Not into something right in front of its own nose, and only if the blast gets near him or the wall he is behind
        bool Worthwhile(Vector3 eye, Vector3 at)
        {
            Vector3 way = Quaternion.Euler(pitch, yaw, 0) * Vector3.forward;
            float far = Vector3.Distance(eye, at);
            if (far < TooClose) return false;
            if (!Physics.SphereCast(eye + way * .4f, .15f, way, out var hit, far, Player.World, QueryTriggerInteraction.Ignore)) return true;
            if (hit.distance < TooClose) return false;
            return !Sees || Vector3.Distance(hit.point, at) < 9;
        }
    }
}
