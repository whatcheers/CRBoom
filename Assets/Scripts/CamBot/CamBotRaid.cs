using AlliantTower;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>The giant CamBot's walk: puts him on 5th St SE, leads him to the Tree of Five Seasons and has him smash it. Solo only.</summary>
    public sealed class CamBotRaid : MonoBehaviour
    {
        // The way there, about 680 m, east to west. It stays on the near bank and goes through the blocks between
        static readonly Vector3[] Way =
        {
            new(480, 0, 150), new(385, 0, 136), new(290, 0, 128),                 // past the 3rd Avenue ramp
            new(190, 0, 122), new(105, 0, 122),
            new(20, 0, 132), new(-60, 0, 121), new(-135, 0, 118),                 // U.S. Bank, then the last blocks
        };

        const float Reach = 30f, FootAside = 9f, Clear = 60f;                     // m: where his hands come down; a foot from his middle; from the player
        const float TurnRadius = 53f;                                             // a step is 18.6 m and turns at most 20 degrees
        const float Stalled = 10f, ResultFor = 15f;                               // s
        const int Tries = 3;

        enum Stage { Loading, Walking, Smashing, Trampling, Result, Done }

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
            TreeDown = false;
            if (!instance) return;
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

            var route = new Vector3[Way.Length + 1];
            Way.CopyTo(route, 0);
            route[Way.Length] = FiveSeasonsTree.Position;

            float yaw = Quaternion.LookRotation(Flat(route[next] - start)).eulerAngles.y;
            var go = Instantiate(prefab);
            bot = go.GetComponent<CamBotRig>();
            bot.Place(Ground(start), yaw);
            var crush = go.GetComponent<CamBotCrush>();
            if (!crush) crush = go.AddComponent<CamBotCrush>();
            crush.Route = route;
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

        // The last point is where he stops to smash, short of the tree
        static Vector3 Point(int i)
        {
            if (i < Way.Length) return Way[i];
            Vector3 tree = Flat(FiveSeasonsTree.Position);
            return tree - (tree - Way[Way.Length - 1]).normalized * Reach;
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
            if (stage == Stage.Walking) { Walk(); return; }

            if (!tree || tree.Standing * 2 < total)
            {
                TreeDown = true;
                Finish();
                Debug.Log("CAMBOT the tree is down");
            }
            else if (stage == Stage.Smashing) Smash();
            else if (Reached(2))
            {
                bot.Stand();
                tries = 0;
                stage = Stage.Smashing;
            }
        }

        void Walk()
        {
            float early = 2;
            if (next < Way.Length)
            {
                float turn = Vector3.Angle(to - from, Flat(Point(next + 1)) - to);
                early = TurnRadius * Mathf.Tan(Mathf.Min(turn, 90) * .5f * Mathf.Deg2Rad);
            }
            if (!Reached(early)) return;
            if (next < Way.Length)
            {
                next++;
                Head(to, Point(next));
                return;
            }
            bot.Stand();
            stage = Stage.Smashing;
        }

        void Smash()
        {
            if (bot.Busy || Time.time < wait) return;
            if (tries < Tries)
            {
                if (!bot.Smash(FiveSeasonsTree.Position + Vector3.up * 8)) return;
                tries++;
                wait = Time.time + 2;
            }
            else if (!trampled)
            {
                // His hands pass over it: put a foot through it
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
