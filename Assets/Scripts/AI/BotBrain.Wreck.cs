using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Bringing a building down on purpose: from under somebody, on top of somebody, or before he gets the multiplier on it.
    /// Ordinary rockets, low on one side, from far enough off. It only plans for people it has seen there.
    /// </summary>
    public sealed partial class BotBrain
    {
        enum Aim { Camper, Street, Prize }

        const float Upstairs = 5f, Recent = 10f, LeftFor = 3f;                    // m above the street that counts as up on it; s it trusts what it last saw; s he may be off it
        const float Lowest = 6f, Highest = 60f, Bay = 6.5f;                       // m of building; m between columns, as in BuildingCutter
        const int MostColumns = 42;                                               // on one storey: more takes too many rockets
        const float GetThere = 16f, WreckFor = 25f, LeaveFor = 4f;                // s to get to its spot, to bring it down, and to back off after
        const float ShotAtHim = 22f, ShotUpAtHim = 12f;                           // m: in view and nearer than this it shoots him instead; the second while he is on the building
        const float Spill = 14f, Nearest = 16f;                                   // m it keeps from the rubble, and from the walls at least
        const float RetryAfter = 6f;                                              // s, when it never fired
        static readonly float[] Across = { 0, .45f, -.45f, .75f, -.75f };         // where along a wall it looks for a way through
        static readonly Collider[] nearby = new Collider[256];

        /// <summary>For tests: buildings brought down on purpose, plans made, and rockets spent on them. Those are not in Shots.</summary>
        public int Wrecks { get; private set; }
        public int WreckPlans { get; private set; }
        public int WreckShots { get; private set; }
        /// <summary>The building it is after, or was last.</summary>
        internal BreakableBuilding Wrecking => wreck;

        // Who it saw up on what, and since when
        Player sitter;
        BreakableBuilding perch;
        bool perchFits;
        float perchSince, perchSeen, offSince;
        Vector3 spot;                                                             // where he has been hanging about in the street
        float spotSince, spotSeen;

        bool razing, atPost, aiming;
        Aim aim;
        BreakableBuilding wreck;
        Player victim;
        Vector3 post, postSide, fell, wallAim;                                    // where it fires from; the wall it fires at from there, by the way that faces; the way the building should go over; the next rocket
        int denied, moves, spent;
        Vector3 deniedAt;
        float nextWreck, nextPlot, setOff, walking, settled, spentFor, blank, strayed, nextMark, leaving, struck = -99;
        readonly List<Piece> supports = new();                                    // columns of its two lowest storeys
        Rocket rocket;

        static bool Fallen(BreakableBuilding b) => b.Collapsed || b.Ready && b.Graph && b.Graph.Standing < b.Graph.pieces.Length * .6f;
        // The ground at its walls. Its own streetY is the lowest for 30 m around, which can be the river bank.
        static float Street(BreakableBuilding b)
        {
            if (b.ground == null || b.ground.Length == 0) return b.streetY;
            float least = float.MaxValue;
            foreach (var g in b.ground) least = Mathf.Min(least, g.y);
            return least;
        }
        static float Height(BreakableBuilding b) => b.GetComponent<MeshRenderer>().bounds.max.y - Street(b);
        static Vector3 Middle(BreakableBuilding b) { var m = b.GetComponent<MeshRenderer>().bounds.center; m.y = Street(b) + 1.8f; return m; }
        // How far out from the wall it was shot at its top comes down
        static float Throw(float height) => StructureGraph.Throw(height);

        static BreakableBuilding Owner(Collider c)
        {
            if (c.TryGetComponent(out BreakableBuilding b)) return b;
            return c.TryGetComponent(out Piece piece) && !piece.IsBroken && piece.Structure ? piece.Structure.Building : null;
        }

        static BreakableBuilding Under(Vector3 at, float depth) =>
            Physics.Raycast(at + Vector3.up * .5f, Vector3.down, out var hit, depth + .5f, Player.World, QueryTriggerInteraction.Ignore) ? Owner(hit.collider) : null;

        // Up on a building, or on his way up its wall
        static BreakableBuilding Perch(Player p)
        {
            if (p.Car) return null;
            if (p.Climbing) return Physics.Raycast(p.Position + Vector3.up, p.transform.forward, out var hit, 1.5f, Player.World, QueryTriggerInteraction.Ignore) ? Owner(hit.collider) : null;
            var b = Under(p.Position, 2.5f);
            return b && p.Position.y > Street(b) + Upstairs ? b : null;
        }

        // From its walls to there. ground only has the corners, so it goes by how far they stick out each way.
        static float Away(BreakableBuilding b, Vector3 at)
        {
            Vector3 off = Flat(at - Middle(b));
            float most = 0;
            for (int a = 0; a < 24; a++)
            {
                Vector3 way = Quaternion.Euler(0, a * 15, 0) * Vector3.forward;
                most = Mathf.Max(most, Vector3.Dot(off, way) - Reach(b, way));
            }
            return most;
        }

        static bool Suits(BreakableBuilding b) => b && !b.core && b.ground != null && b.ground.Length > 0 && !Fallen(b)
            && Height(b) is >= Lowest and <= Highest && Columns(b) <= MostColumns;

        // On its lowest storey. Before it is split, a guess from the tightest box around its walls.
        static int Columns(BreakableBuilding b)
        {
            int count = 0;
            if (b.Ready && b.Graph)
            {
                foreach (var p in b.Graph.pieces) if (p && p.kind == PieceKind.Column && p.floor == 1) count++;
                return count;
            }
            float least = float.MaxValue;
            for (int a = 0; a < 90; a += 10)
            {
                Vector3 x = Quaternion.Euler(0, a, 0) * Vector3.right, z = Quaternion.Euler(0, a, 0) * Vector3.forward;
                float wide = Reach(b, x) + Reach(b, -x), deep = Reach(b, z) + Reach(b, -z);
                if (wide * deep >= least) continue;
                least = wide * deep;
                count = (Mathf.Max(1, Mathf.RoundToInt(wide / Bay)) + 1) * (Mathf.Max(1, Mathf.RoundToInt(deep / Bay)) + 1);
            }
            return count;
        }

        // From its middle to its farthest wall this way
        static float Reach(BreakableBuilding b, Vector3 way)
        {
            Vector3 middle = Middle(b);
            float most = 0;
            foreach (var g in b.ground) most = Mathf.Max(most, Vector3.Dot(g - middle, way));
            return most;
        }

        // ---------------------------------------------------------------- What it has seen of him
        void Watch(Player p)
        {
            float now = Time.time;
            if (p != sitter) { sitter = p; perch = null; spotSince = now; }
            var on = Perch(p);
            if (on)
            {
                if (on != perch) { perch = on; perchSince = now; perchFits = Suits(on); }
                perchSeen = offSince = now;
            }
            else if (perch && now > offSince + LeftFor) perch = null;             // a jump is not leaving
            if (perch || p.Car || Flat(p.Position - spot).magnitude > 8 || Mathf.Abs(p.Position.y - spot.y) > 3) { spot = p.Position; spotSince = now; }
            spotSeen = now;
        }

        // Heard from up there: he still is
        void StillThere(Vector3 at, Player by)
        {
            if (perch && by == sitter && Under(at, 5) == perch) perchSeen = offSince = Time.time;
        }

        void Forgive()
        {
            sitter = null;
            perch = null;
            spotSince = Time.time;
        }

        // Would rather bring it down than climb up after him
        bool Biding => skill.camp > 0 && perch && perchFits && Time.time >= nextWreck && Time.time < perchSeen + Recent && body.Position.y < Street(perch) + 4;

        // ---------------------------------------------------------------- The plan
        /// <summary>Makes a plan if there is reason to, and follows it. False when there is none.</summary>
        bool Raze(Vector3 here)
        {
            if (sitter && sitter.Dead) Forgive();
            if (!razing && !Plan(here)) return false;
            float now = Time.time;
            if (leaving > 0)
            {
                if (now > leaving) { Stop(); return false; }
                Now = Mood.Wreck;
                return true;
            }
            if (!wreck) { GiveUp("the building is gone"); return false; }
            if (Fallen(wreck))
            {
                if (spent == 0) { GiveUp("it came down without it"); return false; }
                Wrecks++;
                nextWreck = now + skill.cooldown;
                Debug.Log($"BOT wreck done: {wreck.name}, {spent} rockets in {now - setOff:F1} s");
                leaving = now + LeaveFor;
                atPost = aiming = false;
                if (!busy) path.Clear();
                nextRoute = 0;
                goal = OnGround(here + Clear(here) * 34, here.y);
                hasGoal = true;
                Now = Mood.Wreck;
                return true;
            }
            if (WhyNot(here, now) is { } why) { GiveUp(why); return false; }

            Now = Mood.Wreck;
            goal = post;
            hasGoal = true;
            bool was = atPost;
            atPost = !busy && body.Now == Player.State.OnFoot && !ragdoll.Rising && walk.Grounded
                && Flat(here - post).magnitude < (was ? 5 : 3) && Mathf.Abs(here.y - post.y) < 3;
            if (!atPost)
            {
                if (was) walking = now;                                           // knocked away from it
                aiming = false;
                return true;
            }
            if (!was) { settled = now; path.Clear(); }
            spentFor += Think;
            if (aiming || now < nextMark || spent > 0 && wreck.Started && !wreck.Ready) return true;   // the first rocket makes it split; the rest go at what is really there
            nextMark = now + .3f;
            if (Mark(view.Eye, out var at)) { wallAim = at; aiming = true; blank = 0; return true; }
            if ((blank += .3f) < 1.5f) return true;
            blank = 0;
            if (++moves > 2 || !FindPost(here, true)) { GiveUp("nothing left to hit"); return false; }
            atPost = false;
            walking = now;
            nextRoute = 0;
            return true;
        }

        string WhyNot(Vector3 here, float now)
        {
            if (skill.camp <= 0) return "not on this level";
            if (struck > setOff) return "it was hit";
            if (!victim || victim.Dead) return "he is dead";
            if (Sees && Target == victim && (trail - here).magnitude < (perch == wreck ? ShotUpAtHim : ShotAtHim)) return "a clear shot at him";
            if (aim == Aim.Camper && perch != wreck) return "he left";
            if (aim != Aim.Street || !Sees || Away(wreck, trail) < Throw(Height(wreck))) strayed = now;
            if (now > strayed + LeftFor) return "he left";
            if (aim == Aim.Prize && (!Match.Boosts || !Match.Boosts.There(denied) || (Match.Boosts.At(denied) - deniedAt).sqrMagnitude > 1)) return "the multiplier is gone";
            if (spentFor > WreckFor) return "too long";
            if (atPost) return null;
            if (now > walking + GetThere) return "could not get there";
            return !busy && path.Done && !path.Whole && (routed - post).sqrMagnitude < 1 && Flat(here - post).magnitude > 4 ? "no way there" : null;
        }

        void GiveUp(string why)
        {
            if (!razing) return;
            if (leaving <= 0)
            {
                nextWreck = Time.time + (spent > 0 ? skill.cooldown : RetryAfter);
                Debug.Log($"BOT wreck gave up: {why}, {(wreck ? wreck.name : "none")}, {spent} rockets, at {body.Position}");
            }
            Stop();
        }

        void Stop()
        {
            razing = atPost = aiming = hasGoal = false;
            leaving = 0;
            if (!busy) path.Clear();
            nextRoute = 0;
        }

        bool Plan(Vector3 here)
        {
            float now = Time.time;
            if (skill.camp <= 0 || now < nextWreck || now < nextPlot || busy || Errand.HasValue
                || body.Now != Player.State.OnFoot || ragdoll.Rising || !walk.Grounded) return false;
            BreakableBuilding b = null;
            if (perch)
            {
                if (perchFits && now >= perchSince + skill.camp && now < perchSeen + Recent && !(Sees && (trail - here).magnitude < ShotUpAtHim)) { b = perch; aim = Aim.Camper; }
            }
            else if (skill.denies && sitter)
            {
                nextPlot = now + .5f;
                float far = (trail - here).magnitude;
                if (Sees && Target == sitter && (far > Far || now > lastChance + 1)) b = Deny(here);
                if (!b && now >= spotSince + skill.camp && now < spotSeen + Recent * .6f && (!Sees || far > Far)) b = Over(here);
            }
            if (!b || !Suits(b) || Under(here, 2.5f) == b) return false;
            wreck = b;
            victim = sitter;
            fell = aim == Aim.Street ? Flat(spot - Middle(b)).normalized : Vector3.zero;
            if (!FindPost(here, false)) { nextWreck = now + RetryAfter; return false; }
            fell = postSide;
            razing = true;
            atPost = aiming = false;
            moves = spent = 0;
            spentFor = blank = leaving = nextMark = 0;
            setOff = walking = settled = strayed = now;
            wallAim = Middle(b);
            supports.Clear();
            WreckPlans++;
            if (!rocket) rocket = Resources.Load<Rocket>("Weapons/Rocket");
            path.Clear();
            nextRoute = 0;
            Debug.Log($"BOT wreck start: {aim}, {b.name}, {Height(b):F0} m high, about {Columns(b)} columns, from {here} to {post}");
            return true;
        }

        // The building under a multiplier he is running for and will get to first
        BreakableBuilding Deny(Vector3 here)
        {
            var boosts = Match.Boosts;
            if (!boosts || !boosts.Ready || Match.Of(sitter.PlayerId).multiplier >= Match.MostMultiplier) return null;
            BreakableBuilding best = null;
            float least = 80;
            for (int i = 0; i < Boosts.Count; i++)
            {
                if (!boosts.There(i)) continue;
                Vector3 at = boosts.At(i);
                float his = Trouble(trail, at);
                if (his >= least || his > Trouble(here, at) * .6f || Vector3.Dot(trailSpeed, (at - trail).normalized) < 2) continue;
                var b = Under(at, 3);
                if (!Suits(b)) continue;
                least = his;
                best = b;
                denied = i;
                deniedAt = at;
                aim = Aim.Prize;
            }
            return best;
        }

        // One tall enough to land on him where he was hanging about
        BreakableBuilding Over(Vector3 here)
        {
            BreakableBuilding best = null, own = Under(here, 2.5f);
            float most = 0;
            int count = Physics.OverlapSphereNonAlloc(spot, 25, nearby, Player.World, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (!nearby[i].TryGetComponent(out BreakableBuilding b) || b == own || spot.y > Street(b) + 4 || !Suits(b)) continue;
                float over = Throw(Height(b)) - Away(b, spot);
                if (over <= most) continue;
                most = over;
                best = b;
                aim = Aim.Street;
            }
            return best;
        }

        // ---------------------------------------------------------------- Where from
        // Open street with a view of the foot of its walls, out of reach of the rubble. The nearest, unless it should fall a certain way.
        bool FindPost(Vector3 here, bool another)
        {
            Vector3 middle = Middle(wreck), old = post;
            float far = Mathf.Max(Nearest, Throw(Height(wreck)) + Spill), least = float.MaxValue;
            int rings = 3 + Mathf.CeilToInt((far - Nearest) / 6);
            if (!another && here.y < Street(wreck) + 4 && Away(wreck, here) is var gap && gap >= Nearest && gap < far + 30) Judge(here, here, middle, 0, ref least);
            for (int a = 0; a < 24; a++)
            {
                Vector3 way = Quaternion.Euler(0, a * 15, 0) * Vector3.forward;
                float edge = Reach(wreck, way) + Nearest;
                for (int ring = 0; ring < rings; ring++)
                {
                    Vector3 at = middle + way * (edge + 1 + ring * 6);
                    at.y = 220;                                                   // from above: a ray that starts inside a building does not see its walls
                    if (Flat(at - here).magnitude > 90 || another && Flat(at - old).magnitude < 10 || !PlayableArea.Contains(at)
                        || !Physics.Raycast(at, Vector3.down, out var hit, 320, Player.World, QueryTriggerInteraction.Ignore)
                        || hit.normal.y < .7f || Mathf.Abs(hit.point.y - Street(wreck)) > 5 || Owner(hit.collider) || walk.InWater(hit.point, out _) || !Player.Clear(hit.point + Vector3.up * .15f)) continue;
                    Judge(hit.point, here, middle, 4, ref least);
                }
            }
            return least < float.MaxValue;
        }

        void Judge(Vector3 at, Vector3 here, Vector3 middle, float more, ref float least)
        {
            float worth = more + Flat(at - here).magnitude ;
            if (worth >= least) return;
            Vector3 eye = at + Vector3.up * view.height;
            int open = 0;
            Vector3 side = Vector3.zero;
            for (int i = 0; i < 3; i++)
            {
                if (!Foot(eye, Across[i], out _, out var faces)) continue;
                if (side == Vector3.zero) side = faces;
                if (Vector3.Dot(side, faces) > .8f) open++;
            }
            if (open < 2 || !Beside(at, middle, side)) return;                    // it goes over towards the side it is shot at
            if (fell != Vector3.zero && Vector3.Dot(side, fell) is var agrees)
            {
                if (agrees < .4f) return;
                worth += (1 - agrees) * 40;
            }
            if (open < 2 || (worth += (3 - open) * 10) >= least) return;
            least = worth;
            post = at;
            postSide = side;
        }

        // Out of its way when it goes over like that: farther out than the top gets, or well to one side
        bool Beside(Vector3 at, Vector3 middle, Vector3 side)
        {
            Vector3 off = Flat(at - middle), across = Vector3.Cross(Vector3.up, side);
            if (Vector3.Dot(off, across) < 0) across = -across;
            return Vector3.Dot(off, side) - Reach(wreck, side) > Throw(Height(wreck)) + Spill
                || Vector3.Dot(off, across) - Reach(wreck, across) > Spill;
        }

        // Which way to run from it: straight out when it is past the top already, or else off to the side
        Vector3 Clear(Vector3 here)
        {
            Vector3 off = Flat(here - Middle(wreck)), across = Vector3.Cross(Vector3.up, fell);
            if (fell == Vector3.zero || Vector3.Dot(off, fell) - Reach(wreck, fell) > Throw(Height(wreck))) return off.normalized;
            return Vector3.Dot(off, across) < 0 ? -across : across;
        }

        // The foot of the wall it looks at, this far across from the middle
        bool Foot(Vector3 eye, float across, out Vector3 at) => Foot(eye, across, out at, out _);
        bool Foot(Vector3 eye, float across, out Vector3 at, out Vector3 faces)
        {
            Vector3 middle = Middle(wreck), side = Vector3.Cross(Vector3.up, Flat(middle - eye).normalized);
            Vector3 to = middle + side * (across * Reach(wreck, across < 0 ? -side : side)) - eye;
            bool found = Physics.Raycast(eye, to, out var hit, to.magnitude, Player.World, QueryTriggerInteraction.Ignore)
                && hit.distance > TooClose + 1 && Owner(hit.collider) == wreck;
            at = hit.point;
            faces = Flat(hit.normal).normalized;
            return found;
        }

        // ---------------------------------------------------------------- Where at
        // The shot that takes out the most of one low storey's columns from here, those on the side it should fall to first
        bool Mark(Vector3 eye, out Vector3 at)
        {
            at = default;
            if (!wreck.Ready)
            {
                foreach (float across in Across) if (Foot(eye, across, out at)) return true;
                return false;
            }
            if (supports.Count == 0)
                foreach (var p in wreck.Graph.pieces) if (p && p.kind == PieceKind.Column && p.floor <= 2) supports.Add(p);
            supports.RemoveAll(Gone);
            float near = float.MaxValue, best = .15f;
            foreach (var p in supports) near = Mathf.Min(near, Flat(p.transform.position - eye).magnitude);
            for (int i = 0; i < supports.Count; i++)
            {
                Vector3 a = supports[i].transform.position;
                if (Flat(a - eye).magnitude > near + 10) continue;
                Try(eye, a, ref best, ref at);
                for (int j = i + 1; j < supports.Count; j++)                      // between two, for both at once
                {
                    Vector3 b = supports[j].transform.position;
                    if (supports[j].floor == supports[i].floor && (a - b).sqrMagnitude < 8.5f * 8.5f) Try(eye, (a + b) / 2, ref best, ref at);
                }
            }
            return best > .15f;
        }

        static bool Gone(Piece p) => !p || p.IsBroken;

        void Try(Vector3 eye, Vector3 to, ref float best, ref Vector3 at)
        {
            if (!Physics.Raycast(eye, to - eye, out var hit, 120, Player.World, QueryTriggerInteraction.Ignore) || hit.distance < TooClose + 1) return;
            Vector3 blast = hit.point + hit.normal * Rocket.StandOff, middle = Middle(wreck);
            float first = 0, second = 0;
            foreach (var p in supports)
            {
                Vector3 there = p.transform.position;
                if ((there - blast).sqrMagnitude > (rocket.radius + 2) * (rocket.radius + 2)) continue;
                float power = rocket.damage * (1 - Vector3.Distance(blast, p.Box.ClosestPoint(blast)) / rocket.radius);
                if (power <= 0) continue;
                float gain = (power >= p.Health ? 1 : .4f * power / p.Health) * (1 + .5f * Vector3.Dot(Flat(there - middle).normalized, fell));
                if (p.floor == 1) first += gain; else second += gain;
            }
            if (hit.collider.TryGetComponent(out Piece wall) && wall.Wall && Vector3.Dot(hit.normal, fell) < .5f) { first *= .3f; second *= .3f; }   // another wall: it would go over that way instead
            // Finish the storey it has begun on
            float worth = Mathf.Max(first * (1 + 2 * wreck.Graph.Weakness(1)), second * (1 + 2 * wreck.Graph.Weakness(2)));
            if (worth <= best) return;
            best = worth;
            at = hit.point;
        }

        // Its hands while it stands at its spot. True when the rocket should go.
        bool Lay(Vector3 eye, bool standing, float dt)
        {
            float wide = Toward(eye, wallAim, Mathf.Lerp(1, .4f, (Time.time - settled) / 3), dt);
            return aiming && standing && walk.Grounded && wide < 1.2f && Time.time >= nextShot && body.Loadout && body.Loadout.Loaded
                && body.Loadout.Now == Weapon.Rockets && !body.Loadout.IsHolstered
                && !Physics.Raycast(eye, Quaternion.Euler(pitch, yaw, 0) * Vector3.forward, TooClose, Player.World, QueryTriggerInteraction.Ignore);
        }

        void Laid(Vector3 eye)
        {
            WreckShots++;
            spent++;
            aiming = false;
            nextMark = Time.time + BotAim.TimeTo(Vector3.Distance(eye, wallAim)) + .15f;   // once it can see what that did
        }
    }
}
