using System.Collections.Generic;
using AlliantTower;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>The giant CamBot's walk: puts him on 5th St SE, leads him past five districts to the Tree of Five Seasons and has him
    /// burn down what he finds there. CamBotFight is how he is stopped. Solo only.</summary>
    public sealed class CamBotRaid : MonoBehaviour
    {
        // The way there, about 680 m, east to west. It stays on the near bank and goes through the blocks between
        static readonly Vector3[] Way =
        {
            new(480, 0, 150), new(385, 0, 136), new(290, 0, 128),                 // past the 3rd Avenue ramp
            new(190, 0, 122), new(105, 0, 122),
            new(20, 0, 132), new(-60, 0, 121), new(-135, 0, 118),                 // U.S. Bank, then the last blocks
        };

        const float Reach = 30f, FootAside = 9f, Clear = 60f;                     // m: how far short of the tree he stops; a foot from his middle; from the player
        const float TurnRadius = 53f;                                             // a step is 18.6 m and turns at most 20 degrees
        const float Stalled = 10f, ResultFor = 15f;                               // s
        const int Tries = 3;
        static readonly float[] Depths = { .35f, .65f, .15f };                    // how far into a building each cut goes

        const int DistrictCount = 5;
        const float Aside = 22f, Farthest = 62f, StopShort = 24f;                 // m: a marked building's near side from his way; the farthest one; he stops this far off it
        const float Lowest = 14f, Tallest = 75f, Fits = .5f;                      // m; a building with less than this left has fallen
        const float SplitWithin = 110f;                                           // m: a marked building is cut into pieces before he gets there
        const float DropReach = 50f;                                              // m: a marked building you bring down with its wall this near lands on him
        const float SwatEvery = 14f, SwatFar = 150f, SwatAnger = 8f;             // s, m, s since you hurt him

        enum Stage { Loading, Walking, Razing, Barging, Burning, Trampling, Result, Done }

        /// <summary>A stretch of his way, held for as long as its marked building stands.</summary>
        public sealed class District
        {
            public BreakableBuilding building;
            public Vector3 top;
            public bool lost;
            internal Vector3 middle, stand;
            internal Bounds box;
            internal bool his;                                                    // he has got to it: whatever it does now is his doing
            internal float along;
        }

        struct Goal { public Vector3 at; public District district; }

        readonly List<District> districts = new List<District>();
        readonly List<Goal> goals = new List<Goal>();
        float swatAt;
        bool swatting;
        CamBotLaser laser;

        public static IReadOnlyList<District> Districts => instance ? instance.districts : (IReadOnlyList<District>)System.Array.Empty<District>();
        /// <summary>He came apart before he got the tree.</summary>
        public static bool Won { get; private set; }

        static CamBotRaid instance;
        Stage stage = Stage.Done;
        CamBotRig bot;
        StructureGraph tree;
        int total, next, tries, frames;
        Vector3 from, to, lastAt;
        float wait, moved;
        bool loaded, trampled;

        /// <summary>From the start of the fresh city until the result has been shown.</summary>
        public static bool Active => instance && instance.stage != Stage.Done;
        public static CamBotRig Bot => instance ? instance.bot : null;
        /// <summary>Metres along the ground from him to the tree.</summary>
        public static float ToTree => Bot ? Flat(FiveSeasonsTree.Position - Bot.Position).magnitude : 0;
        /// <summary>He has got there and fewer than half its pieces stand.</summary>
        public static bool TreeDown { get; private set; }

        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        static CamBotRaid Get()
        {
            if (instance) return instance;
            instance = new GameObject("CamBot Raid").AddComponent<CamBotRaid>();
            DontDestroyOnLoad(instance.gameObject);
            SceneManager.sceneLoaded += instance.Loaded;
            return instance;
        }

        void OnDestroy() => SceneManager.sceneLoaded -= Loaded;

        /// <summary>A fresh city, and he sets off once it is there.</summary>
        public static void StartFresh()
        {
            var session = FindAnyObjectByType<SessionManager>();
            if (!session || session.Active) return;
            End();
            var raid = Get();
            raid.stage = Stage.Loading;
            raid.loaded = false;
            session.Solo();
        }

        /// <summary>He sets off in the city as it stands.</summary>
        public static void Begin()
        {
            if (SessionManager.Online || Match.Active) return;
            End();
            var me = Player.Instance;
            var tree = FindTree();
            var prefab = Resources.Load<GameObject>("CamBotGiant");
            if (!me || !tree || !prefab)
            {
                Debug.LogWarning($"CAMBOT cannot start: player {(bool)me}, tree {(bool)tree}, prefab {(bool)prefab}");
                return;
            }
            Get().SetOff(me, tree, prefab);
        }

        public static void End()
        {
            TreeDown = Won = false;
            if (!instance) return;
            instance.districts.Clear();
            instance.stage = Stage.Done;
            if (instance.bot) Destroy(instance.bot.gameObject);
            instance.bot = null;
        }

        static StructureGraph FindTree()
        {
            var root = GameObject.Find("Tree of Five Seasons");
            return root ? root.GetComponent<StructureGraph>() : null;
        }

        void SetOff(Player me, StructureGraph found, GameObject prefab)
        {
            if (Rival.Body) Destroy(Rival.Body.gameObject);
            tree = found;
            total = tree.Standing;

            // As far back along the way as is clear of the player
            Vector3 start = Way[0];
            next = 1;
            while (next < Way.Length && Flat(start - me.Position).magnitude < Clear)
            {
                start = Vector3.MoveTowards(start, Way[next], 10);
                if (start == Way[next]) next++;
            }

            Mark(start);
            var route = new Vector3[goals.Count + 1];
            route[0] = start;
            for (int i = 0; i < goals.Count; i++) route[i + 1] = goals[i].at;
            route[goals.Count] = FiveSeasonsTree.Position;                        // the last goal is a little short of it
            next = 0;
            swatAt = 0;
            swatting = false;

            float yaw = Quaternion.LookRotation(Flat(route[1] - start)).eulerAngles.y;
            var go = Instantiate(prefab);
            bot = go.GetComponent<CamBotRig>();
            bot.Place(Ground(start), yaw);
            var crush = go.GetComponent<CamBotCrush>();
            if (!crush) crush = go.AddComponent<CamBotCrush>();
            crush.Route = route;
            go.AddComponent<CamBotFight>();
            laser = go.AddComponent<CamBotLaser>();
            if (!go.GetComponent<CamBotVoice>()) go.AddComponent<CamBotVoice>();

            trampled = false;
            tries = 0;
            lastAt = start;
            stage = Stage.Walking;
            Head(start, Point(next));
            Debug.Log($"CAMBOT sets off from {start.x:0}, {start.z:0}");
        }

        // The lowest thing under the point: the street, whatever stands over it
        static Vector3 Ground(Vector3 at)
        {
            float low = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(new Vector3(at.x, 300, at.z), Vector3.down, 450, Player.World, QueryTriggerInteraction.Ignore))
                low = Mathf.Min(low, hit.point.y);
            at.y = low < float.MaxValue ? low : 0;
            return at;
        }

        Vector3 Point(int i) => goals[Mathf.Min(i, goals.Count - 1)].at;

        // His goals: the corners of his way, a stop at each district's building, and last a spot short of the tree
        void Mark(Vector3 start)
        {
            goals.Clear();
            districts.Clear();
            Vector3 tree = Flat(FiveSeasonsTree.Position);
            var way = new List<Vector3> { start };
            for (int i = next; i < Way.Length; i++) way.Add(Way[i]);
            way.Add(tree - (tree - Way[Way.Length - 1]).normalized * Reach);
            float length = 0;
            for (int i = 1; i < way.Count; i++) length += Vector3.Distance(way[i - 1], way[i]);

            // In each fifth of the way, the best building that he would otherwise walk past
            var best = new District[DistrictCount];
            var score = new float[DistrictCount];
            foreach (var b in FindObjectsByType<BreakableBuilding>())
            {
                if (b.Collapsed || !b.TryGetComponent(out MeshRenderer r)) continue;
                var box = r.bounds;
                if (box.size.y < Lowest || box.size.y > Tallest) continue;
                float run = 0, nearest = float.MaxValue, along = 0;
                Vector3 on = default;
                for (int i = 1; i < way.Count; i++)
                {
                    float leg = Vector3.Distance(way[i - 1], way[i]);
                    for (float s = 0; s < leg; s += 4)
                    {
                        Vector3 at = Vector3.Lerp(way[i - 1], way[i], s / leg);
                        float d = Mathf.Sqrt(box.SqrDistance(new Vector3(at.x, box.center.y, at.z)));
                        if (d < nearest) { nearest = d; along = run + s; on = at; }
                    }
                    run += leg;
                }
                if (nearest < Aside || nearest > Farthest || along < length * .06f || along > length * .94f) continue;
                if (Flat(box.center - tree).magnitude < Reach * 2) continue;
                float worth = box.size.y - nearest * .4f - Mathf.Max(0, Mathf.Max(box.size.x, box.size.z) - 45) * .5f;
                int k = Mathf.Min(DistrictCount - 1, (int)(along / length * DistrictCount));
                if (best[k] != null && worth <= score[k]) continue;
                score[k] = worth;
                Vector3 side = Flat(box.ClosestPoint(new Vector3(on.x, box.center.y, on.z)));
                best[k] = new District
                {
                    building = b, box = box, middle = box.center, top = new Vector3(box.center.x, box.max.y, box.center.z), along = along,
                    stand = Vector3.MoveTowards(side, Flat(on), StopShort)
                };
            }
            foreach (var d in best) if (d != null) districts.Add(d);

            float done = 0;
            int n = 0;
            for (int i = 1; i < way.Count; i++)
            {
                done += Vector3.Distance(way[i - 1], way[i]);
                for (; n < districts.Count && districts[n].along <= done; n++) goals.Add(new Goal { at = districts[n].stand, district = districts[n] });
                goals.Add(new Goal { at = way[i] });
            }
            Debug.Log($"CAMBOT districts {districts.Count}: " + string.Join(", ", districts.ConvertAll(d => $"{d.building.name} {d.middle.x:0},{d.middle.z:0} at {d.along:0} m")));
        }

        static bool Fallen(BreakableBuilding b) => !b || b.Collapsed || b.Ready && b.Graph && b.Graph.Standing < b.Graph.pieces.Length * Fits;

        // A marked building that has come down is his, whoever did it. Brought down by you beside him, it lands on him
        void Watch(CamBotFight fight)
        {
            int his = 0;
            foreach (var d in districts)
            {
                if (!d.lost && Fallen(d.building))
                {
                    d.lost = true;
                    bool yours = d.building && fight.Mined(d.building) && !d.his && !fight.Wrecked(d.building);
                    // To its near wall, not its middle: the wide ones are 50 m from wall to middle by themselves
                    float off = Mathf.Sqrt(d.box.SqrDistance(new Vector3(bot.Position.x, d.box.center.y, bot.Position.z)));
                    Debug.Log($"CAMBOT district lost at {d.along:0} m, {(yours ? "by the player" : "to him")}, {off:0} m from him");
                    if (yours && off < DropReach) fight.Crushed(d.middle);
                }
                if (d.lost) his++;
            }
            fight.Districts = his;
        }

        // He turns on you if you keep at him from close by. True while he is at it
        bool Swat(CamBotFight fight)
        {
            if (swatting)
            {
                if (laser.Busy) { moved = Time.time; return true; }
                swatting = false;
                return false;
            }
            var me = Player.Instance;
            if (bot.Kneeling || !me || me.Flying || me.Splatted || Time.time < swatAt || Time.time > fight.HurtAt + SwatAnger) return false;
            if (Flat(me.Position - bot.Position).magnitude > SwatFar || !laser.Hunt()) return false;
            swatAt = Time.time + SwatEvery;
            swatting = true;
            return true;
        }

        void Head(Vector3 start, Vector3 point)
        {
            from = Flat(start);
            to = Flat(point);
            moved = Time.time;
            bot.WalkTo(Ground(to));
        }

        // Past the point, less the room he needs to come round to the next one, or going nowhere
        bool Reached(float early)
        {
            if (Flat(bot.Position - lastAt).sqrMagnitude > 1) { lastAt = bot.Position; moved = Time.time; }
            Vector3 along = to - from;
            return Vector3.Dot(Flat(bot.Position) - from, along.normalized) >= along.magnitude - early || Time.time > moved + Stalled;
        }

        void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (stage == Stage.Loading && !loaded) { loaded = true; frames = 0; }
            else End();                                                           // New Game, Restart or hosting took the city with him in it
        }

        float usualDelta;
        int usualCascades;

        // Held only while he is about, and put back the moment he is not
        void Lighten()
        {
            bool on = Active && stage != Stage.Loading;
            if (on)
            {
                if (CamBotLoad.MaxDelta > 0)
                {
                    if (usualDelta == 0) usualDelta = Time.maximumDeltaTime;
                    Time.maximumDeltaTime = CamBotLoad.MaxDelta;
                }
                if (CamBotLoad.Cascades > 0)
                {
                    if (usualCascades == 0) usualCascades = QualitySettings.shadowCascades;
                    QualitySettings.shadowCascades = CamBotLoad.Cascades;
                }
            }
            else
            {
                if (usualCascades > 0) QualitySettings.shadowCascades = usualCascades;
                usualCascades = 0;
                if (usualDelta > 0) Time.maximumDeltaTime = usualDelta;
                usualDelta = 0;
            }
        }

        void LateUpdate() => Lighten();

        void Update()
        {
            if (SessionManager.Online) { End(); return; }
            if (stage == Stage.Loading)
            {
                // The city, the player and the tree all have to be there, and the session done loading
                if (!loaded || ++frames < 3 || !Player.Instance || !Match.Exists || !FindTree()) return;
                var session = FindAnyObjectByType<SessionManager>();
                if (session && session.Active) return;
                Begin();
                if (stage == Stage.Loading) End();                                // no prefab
                return;
            }
            if (stage == Stage.Done) return;
            if (!bot) { End(); return; }

            if (stage == Stage.Result)
            {
                if (Time.time >= wait) stage = Stage.Done;                        // he stays where he is, and the city as it is
                return;
            }

            var fight = CamBotFight.Now;
            if (fight)
            {
                if (fight.Beaten)
                {
                    Won = true;
                    stage = Stage.Result;
                    wait = Time.time + ResultFor;
                    return;
                }
                Watch(fight);
                if (bot.Kneeling) { moved = Time.time; return; }
                if (stage == Stage.Walking && Swat(fight)) return;
            }
            if (stage == Stage.Walking) { Walk(); return; }
            if (stage == Stage.Razing || stage == Stage.Barging) { Raze(goals[next].district); return; }

            if (!tree || tree.Standing * 2 < total)
            {
                TreeDown = true;
                Finish();
                Debug.Log("CAMBOT the tree is down");
            }
            else if (stage == Stage.Burning) Burn();
            else if (Reached(2))
            {
                bot.Stand();
                tries = 0;
                stage = Stage.Burning;
            }
        }

        void Walk()
        {
            var district = goals[next].district;
            if (district != null && district.lost) { Onward(); return; }           // nothing left there to stop for
            float early = 2;
            if (district != null && district.building && Flat(district.middle - bot.Position).magnitude < SplitWithin) district.building.Prepare();
            if (district == null && next < goals.Count - 1)
            {
                float turn = Vector3.Angle(to - from, Flat(Point(next + 1)) - to);
                early = TurnRadius * Mathf.Tan(Mathf.Min(turn, 90) * .5f * Mathf.Deg2Rad);
            }
            if (!Reached(early)) return;
            if (district != null)
            {
                bot.Stand();
                tries = 0;
                stage = Stage.Razing;
                district.his = true;
                return;
            }
            if (next < goals.Count - 1) { Onward(); return; }
            bot.Stand();
            tries = 0;
            stage = Stage.Burning;
        }

        void Onward()
        {
            stage = Stage.Walking;
            next++;
            Head(bot.Position, Point(next));
        }

        // Saws through the foot of a district's building, or walks through what his eye cannot finish
        void Raze(District d)
        {
            if (d.lost && !laser.Busy) { Onward(); return; }
            if (stage == Stage.Barging)
            {
                if (d.lost || Reached(2)) Onward();
                return;
            }
            if (laser.Busy) { wait = Time.time + 1; return; }                     // a moment for it to come down
            if (Time.time < wait) return;
            if (tries < Tries)
            {
                if (!laser.Saw(d.box, Depths[tries], tries % 2 == 1)) return;
                tries++;
                return;
            }
            stage = Stage.Barging;
            Head(bot.Position, d.middle);
        }

        Bounds TreeBox()
        {
            var box = new Bounds(FiveSeasonsTree.Position + Vector3.up, Vector3.one * 2);
            foreach (var p in tree.pieces) if (p && !p.IsBroken && p.Box) box.Encapsulate(p.Box.bounds);
            return box;
        }

        void Burn()
        {
            if (laser.Busy) { wait = Time.time + 1; return; }                     // a moment for it to come down
            if (Time.time < wait) return;
            if (tries < Tries)
            {
                if (!laser.Saw(TreeBox(), .5f, tries % 2 == 1, true)) return;
                tries++;
            }
            else if (!trampled)
            {
                // Not enough: put a foot through it
                trampled = true;
                Vector3 way = Flat(FiveSeasonsTree.Position - bot.Position).normalized;
                Head(bot.Position, FiveSeasonsTree.Position + Vector3.Cross(Vector3.up, way) * FootAside);
                stage = Stage.Trampling;
            }
            else
            {
                Debug.LogWarning($"CAMBOT the tree still stands: {tree.Standing} of {total}");
                Finish();
            }
        }

        void Finish()
        {
            bot.Stand();
            stage = Stage.Result;
            wait = Time.time + ResultFor;
        }
    }
}
