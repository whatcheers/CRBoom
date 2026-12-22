using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Finds a way on foot by feeling out the city as it stands right now, a few checks a frame: along streets, up walls and off edges.
    /// Nothing is prepared or kept, so a street that rubble has closed, or a wall that is gone, is simply how it is.
    /// </summary>
    public sealed class BotPath
    {
        public enum Way { Walk, Climb, Drop }

        /// <summary>One piece of a route. A climb starts at the foot of a wall and a drop at the edge, both going this way.</summary>
        public struct Leg { public Vector3 at, foot, dir; public Way way; public bool slide; }

        const float Cell = 3f, StepUp = 1.1f, StepDown = 2.5f;                    // m
        const float HighestClimb = 62f, Fall = 14f, HighestDrop = 62f;            // m; falls farther than Fall are broken by catching the wall
        const float ClimbCost = 2.5f;                                             // metres of running a metre of wall is worth
        const float Hurry = 1.25f;                                                // leans toward the goal: a slightly longer way, found much sooner
        const int ChecksPerFrame = 160, MostNodes = 4000;

        struct Node { public Leg leg; public int from; public float cost; public bool wet, closed; public Vector3 at => leg.at; }

        readonly List<Node> nodes = new();
        readonly Dictionary<Vector3Int, int> known = new();
        readonly List<(float worth, int node)> heap = new();
        readonly List<Leg> route = new();
        readonly List<Vector3> bad = new();                                       // walls and edges that did not work out
        Vector3 goal, origin;
        int nearest, next, checks;
        bool fresh;

        public bool Searching { get; private set; }
        public bool Any => next < route.Count;
        /// <summary>The last route has been walked to its end.</summary>
        public bool Done => !Searching && route.Count > 0 && next >= route.Count;
        /// <summary>The last search got all the way, and how long it took.</summary>
        public bool Whole { get; private set; }
        public int Frames { get; private set; }
        public Leg Next => route[next];
        public void Pass() => next++;
        /// <summary>Stops looking and keeps the route in use.</summary>
        public void Settle() => Searching = false;
        /// <summary>This wall or edge did not work: not again for a while.</summary>
        public void Avoid(Vector3 foot)
        {
            if (bad.Count > 11) bad.RemoveAt(0);
            bad.Add(foot);
        }

        public void Clear()
        {
            Searching = false;
            route.Clear();
            next = 0;
        }

        /// <summary>Starts looking. The old route stays in use until the new one is found.</summary>
        public void Find(Vector3 from, Vector3 to)
        {
            goal = to;
            origin = from;
            nodes.Clear();
            known.Clear();
            heap.Clear();
            nodes.Add(new Node { leg = new Leg { at = from }, from = -1, wet = Wet(from) });
            known[Key(from)] = 0;
            nearest = 0;
            Push(Left(from), 0);
            Searching = true;
            Frames = 0;
        }

        Vector3Int Key(Vector3 at) => new(Mathf.RoundToInt((at.x - origin.x) / Cell), Mathf.RoundToInt(at.y / 3), Mathf.RoundToInt((at.z - origin.z) / Cell));
        float Left(Vector3 at) => (Flat(at - goal) + Mathf.Max(0, goal.y - at.y - 1) * ClimbCost) * Hurry;
        bool There(Vector3 at) => Flat(at - goal) < Cell && Mathf.Abs(at.y - goal.y) < 1.1f;   // beside a box it stands on is not there
        static bool Wet(Vector3 at) => RiverPhysics.Instance && RiverPhysics.Instance.SampleWaterY(at, out float water) && at.y < water;

        public void Tick()
        {
            if (!Searching) return;
            Frames++;
            for (checks = 0; checks < ChecksPerFrame;)
            {
                if (heap.Count == 0 || nodes.Count > MostNodes) { Finish(nearest, false); return; }
                int i = Pop();
                var here = nodes[i];
                if (here.closed) continue;
                here.closed = true;
                nodes[i] = here;
                if (Left(here.at) < Left(nodes[nearest].at) - .5f) nearest = i;
                if (There(here.at)) { Finish(i, true); return; }
                for (int x = -1; x <= 1; x++)
                for (int z = -1; z <= 1; z++)
                {
                    if (x == 0 && z == 0) continue;
                    checks++;
                    Vector3 way = new(x, 0, z);
                    if (Step(here, way * Cell, out var there, out bool wet))
                    {
                        Offer(i, new Leg { at = there }, Vector3.Distance(here.at, there) * (wet ? 4 : 1), wet);
                        continue;
                    }
                    if (x != 0 && z != 0 || here.wet) continue;
                    if (Climb(here.at, way, out var leg)) Offer(i, leg, 5 + (leg.at.y - leg.foot.y) * ClimbCost, false);
                    else if (Drop(here.at, way, out leg)) Offer(i, leg, 4 + (leg.foot.y - leg.at.y) * (leg.slide ? .9f : .4f), false);
                }
            }
        }

        void Offer(int from, Leg leg, float more, bool wet)
        {
            float cost = nodes[from].cost + more;
            var key = Key(leg.at);
            var node = new Node { leg = leg, from = from, cost = cost, wet = wet };
            if (known.TryGetValue(key, out int old))
            {
                if (nodes[old].closed || nodes[old].cost <= cost) return;
                nodes[old] = node;
                Push(cost + Left(leg.at), old);
                return;
            }
            known[key] = nodes.Count;
            Push(cost + Left(leg.at), nodes.Count);
            nodes.Add(node);
        }

        static bool Step(Node from, Vector3 by, out Vector3 there, out bool wet)
        {
            wet = false;
            there = from.at + by;
            if (!PlayableArea.Contains(there)) return false;
            if (!Physics.Raycast(there + Vector3.up * 3.4f, Vector3.down, out var ground, 3.4f + StepDown, Player.World, QueryTriggerInteraction.Ignore)) return false;
            float rise = ground.point.y - from.at.y;
            if (rise > StepUp && ground.normal.y > .97f                           // under something, or a step too high: from lower down
                && (!Physics.Raycast(there + Vector3.up * 1.6f, Vector3.down, out ground, 1.6f + StepDown, Player.World, QueryTriggerInteraction.Ignore)
                    || (rise = ground.point.y - from.at.y) > StepUp)) return false;
            if (ground.normal.y < .7f) return false;
            if (rise > StepUp)                                                    // up a pitched roof: only if it is a slope all the way
            {
                Vector3 half = from.at + by * .5f + Vector3.up * (rise * .5f);
                if (!Player.Ground(half + Vector3.up * .5f, 1f, out _)) return false;
            }
            there = ground.point;
            wet = Wet(there);
            if (wet && !from.wet) return false;                                   // never into the river, but out of it
            Vector3 a = from.at + Vector3.up * 1.15f, b = there + Vector3.up * 1.15f;
            return !Physics.SphereCast(a, .3f, b - a, out _, Vector3.Distance(a, b), Player.World, QueryTriggerInteraction.Ignore);
        }

        bool Bad(Vector3 foot)
        {
            foreach (var b in bad) if ((b - foot).sqrMagnitude < 4) return true;
            return false;
        }

        // Goes up the wall a bit at a time, asking the same questions PlayerWalk asks as he climbs
        bool Climb(Vector3 here, Vector3 way, out Leg leg)
        {
            leg = default;
            if (!Physics.Raycast(here + Vector3.up, way, out var wall, Cell + .6f, Player.World, QueryTriggerInteraction.Ignore)
                || Mathf.Abs(wall.normal.y) > .28f || wall.rigidbody && !wall.rigidbody.isKinematic) return false;
            Vector3 dir = Vector3.ProjectOnPlane(-wall.normal, Vector3.up).normalized;
            Vector3 foot = wall.point - dir * (PlayerWalk.Radius + .1f);
            checks += 2;
            if (!Player.Ground(foot, 1f + StepUp, out foot) || foot.y > here.y + StepUp || Bad(foot) || Wet(foot)) return false;
            Vector3 a = here + Vector3.up * 1.15f, b = foot + Vector3.up * 1.15f - dir * .1f;
            if (Physics.SphereCast(a, .25f, b - a, out _, Vector3.Distance(a, b), Player.World, QueryTriggerInteraction.Ignore)) return false;
            float most = goal.y > here.y + 1.5f ? Mathf.Min(HighestClimb, goal.y - here.y + 8) : 3;
            Vector3 at = foot + Vector3.up * .05f + dir * .05f;
            for (; at.y - foot.y < most; at.y += .3f)
            {
                checks += 2;
                if (!Holds(at, dir, 1f, out wall) && !Holds(at, dir, .38f, out wall)) return false;
                if (PlayerWalk.Ledge(at, wall.point, dir, out var top))
                {
                    leg = new Leg { at = top, foot = foot, dir = dir, way = Way.Climb };
                    return true;
                }
                at += dir * Mathf.Clamp(wall.distance - PlayerWalk.Radius - .05f, -.2f, .2f);
                // A cornice that juts out stops him, however little
                Vector3 up = at + Vector3.up * (PlayerWalk.Height - PlayerWalk.Radius);
                if (Physics.SphereCast(up - dir * .02f - Vector3.up * .3f, PlayerWalk.Radius, Vector3.up, out _, .65f, Player.World, QueryTriggerInteraction.Ignore)) return false;
            }
            return false;
        }

        static bool Holds(Vector3 feet, Vector3 dir, float height, out RaycastHit wall) =>
            Physics.Raycast(feet + Vector3.up * height, dir, out wall, PlayerWalk.Radius + .26f, Player.World, QueryTriggerInteraction.Ignore)
            && Mathf.Abs(wall.normal.y) < .28f && Vector3.Dot(wall.normal, dir) < -.72f && (!wall.rigidbody || wall.rigidbody.isKinematic);

        // Off an edge. A long way down needs a wall all the way to catch hold of.
        bool Drop(Vector3 here, Vector3 way, out Leg leg)
        {
            leg = default;
            float on = 0, off = 0;
            for (float t = .5f; t <= Cell + .5f; t += .5f)
            {
                checks++;
                if (Under(here + way * t, out _)) { on = t; continue; }
                off = t;
                break;
            }
            if (off == 0) return false;
            for (int i = 0; i < 3; i++) { float half = (on + off) / 2; if (Under(here + way * half, out _)) on = half; else off = half; }
            Vector3 edge = here + way * on, over = here + way * (off + .42f);
            if (Bad(edge) || !PlayableArea.Contains(over)) return false;
            Vector3 a = here + Vector3.up * 1.25f, b = over + Vector3.up * 1.25f;
            checks += 6;
            if (Physics.SphereCast(a, .3f, b - a, out _, Vector3.Distance(a, b), Player.World, QueryTriggerInteraction.Ignore)
                || !Physics.SphereCast(b, .3f, Vector3.down, out var hit, HighestDrop, Player.World, QueryTriggerInteraction.Ignore)
                || hit.normal.y < .7f) return false;
            Vector3 land = new(over.x, hit.point.y, over.z);
            float down = here.y - land.y;
            if (down < 1.2f || Wet(land) || !Player.Clear(land + Vector3.up * .1f)) return false;
            leg = new Leg { at = land, foot = edge, dir = way, way = Way.Drop, slide = down > Fall };
            if (!leg.slide) return true;
            for (float y = here.y - 3; y > land.y + 3; y -= 2)
            {
                checks++;
                if (!Physics.Raycast(new Vector3(over.x, y, over.z), -way, out hit, 1.1f, Player.World, QueryTriggerInteraction.Ignore)
                    || Mathf.Abs(hit.normal.y) > .28f || Vector3.Dot(hit.normal, way) < .75f || hit.rigidbody && !hit.rigidbody.isKinematic) return false;
            }
            return true;
        }

        static bool Under(Vector3 at, out RaycastHit ground) =>
            Physics.Raycast(at + Vector3.up * 1.1f, Vector3.down, out ground, 2.1f, Player.World, QueryTriggerInteraction.Ignore);

        void Finish(int end, bool whole)
        {
            Searching = false;
            Whole = whole;
            route.Clear();
            for (int i = end; i > 0; i = nodes[i].from) route.Add(nodes[i].leg);
            route.Reverse();
            next = 0;
            fresh = true;
        }

        /// <summary>The farthest point of the route that can be walked straight to. Stops at the foot of a wall and at an edge.</summary>
        public Vector3 Ahead(Vector3 feet)
        {
            if (fresh)                                                            // he kept moving while it was looking
            {
                fresh = false;
                float least = float.MaxValue;
                for (int i = 0; i < route.Count && i < 12 && route[i].way == Way.Walk; i++)
                {
                    float far = (route[i].at - feet).sqrMagnitude;
                    if (far < least) { least = far; next = i; }
                }
            }
            while (next < route.Count && route[next].way == Way.Walk && Flat(route[next].at - feet) < 1.5f && Mathf.Abs(route[next].at.y - feet.y) < 2.5f) next++;
            if (next >= route.Count) return feet;
            if (route[next].way != Way.Walk) return route[next].foot;
            int last = next;
            while (last < next + 4 && last + 1 < route.Count && route[last + 1].way == Way.Walk) last++;
            for (int i = last; i > next; i--) if (Straight(feet, route[i].at)) { next = i; break; }
            return route[next].at;
        }

        static bool Straight(Vector3 feet, Vector3 to)
        {
            if (Mathf.Abs(to.y - feet.y) > 1) return false;
            Vector3 a = feet + Vector3.up * 1.15f, b = to + Vector3.up * 1.15f;
            float far = Vector3.Distance(a, b);
            if (Physics.SphereCast(a, .35f, b - a, out _, far, Player.World, QueryTriggerInteraction.Ignore)) return false;
            for (float t = 1.5f; t < far; t += 1.5f) if (!Under(Vector3.Lerp(feet, to, t / far), out _)) return false;
            return true;
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        void Push(float worth, int node)
        {
            heap.Add((worth, node));
            for (int i = heap.Count - 1; i > 0;)
            {
                int up = (i - 1) / 2;
                if (heap[up].worth <= heap[i].worth) break;
                (heap[up], heap[i]) = (heap[i], heap[up]);
                i = up;
            }
        }

        int Pop()
        {
            int top = heap[0].node;
            heap[0] = heap[^1];
            heap.RemoveAt(heap.Count - 1);
            for (int i = 0; ;)
            {
                int least = i, left = i * 2 + 1;
                if (left < heap.Count && heap[left].worth < heap[least].worth) least = left;
                if (left + 1 < heap.Count && heap[left + 1].worth < heap[least].worth) least = left + 1;
                if (least == i) return top;
                (heap[least], heap[i]) = (heap[i], heap[least]);
                i = least;
            }
        }
    }
}
