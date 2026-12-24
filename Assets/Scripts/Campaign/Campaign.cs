using System.Collections;
using System.Collections.Generic;
using AlliantTower;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    /// <summary>The story: an opening course and four missions, played alone. This part holds what the player owns, what the screen says,
    /// checkpoints and restarts. The missions themselves are in Campaign.Missions.cs, places in CampaignPlaces.cs.</summary>
    public sealed partial class Campaign : MonoBehaviour
    {
        public enum Mission { Course, Demolition, Delivery, Renewal, Demonstration }
        public struct Mark { public Vector3 at; public string name; public bool good; }

        public const int FullRockets = 3;
        const string SavedKey = "Campaign_Mission", CarsKey = "Campaign_Cars";
        const float BriefFor = 7f, NoteFor = 6f;

        static Campaign me;
        bool running, loading, loaded;
        Mission mission;

        /// <summary>A mission is being played or loaded.</summary>
        public static bool Active => me && me.running;
        public static bool Loading => Active && me.loading;
        public static Mission Now => me ? me.mission : Mission.Course;
        /// <summary>The checkpoint to go on from.</summary>
        public static Mission Saved => (Mission)Mathf.Clamp(PlayerPrefs.GetInt(SavedKey, 0), 0, (int)Mission.Demonstration);

        // ---------------------------------------------------------------- What he owns
        public static bool HasCharges { get; private set; }
        public static bool HasLauncher { get; private set; }
        /// <summary>His own charges no longer hurt him.</summary>
        public static bool C5 { get; private set; }
        /// <summary>The launcher never runs out.</summary>
        public static bool Endless => Active && endless;
        static bool endless;
        public static int Rockets { get; private set; }
        /// <summary>Nothing hurts him just now: he is being sent over the rooftops, or watching.</summary>
        public static bool Immune { get; private set; }
        /// <summary>The story has the camera and the controls.</summary>
        public static bool Watching => Active && me.scene && me.scene.On;
        public static bool OwnBlastHurts => Active && !C5;
        /// <summary>Until the launcher has its chip.</summary>
        public static bool OwnRocketHurts => Active && !endless;

        internal static bool Owns(Weapon w) => !Active || (w == Weapon.Rockets ? HasLauncher : HasCharges);

        /// <summary>Takes a rocket for this shot. False, and a click, if there is none.</summary>
        internal static bool Spend(Player who)
        {
            if (!Active || endless || !who.IsLocal) return true;
            if (Rockets > 0) { Rockets--; return true; }
            if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("campaign-launcher-click"), who.Position + Vector3.up * 1.4f, .35f, 1, 4);
            return false;
        }

        internal static void AddRockets(int n) => Rockets += n;

        // ---------------------------------------------------------------- What the screen says
        public static string Title { get; private set; }
        public static string Line { get; private set; }
        public static float BriefUntil { get; private set; }
        public static string Objective { get; private set; }
        public static string Detail { get; private set; }
        public static string Note { get; private set; }
        public static float NoteUntil { get; private set; }
        public static bool Radio { get; private set; }
        public static readonly List<Mark> Marks = new();
        public static TallLoad Load { get; private set; }
        public static Tally Result { get; private set; }
        public static IReadOnlyList<Vector3> Route { get; private set; }

        public sealed class Tally { public int buildings, vehicles; public double cost; }

        static void Brief(string title, string line)
        {
            Title = title; Line = line; BriefUntil = Time.unscaledTime + BriefFor;
        }
        static void Aim(string objective, string detail = null) { Objective = objective; Detail = detail; }
        static void Say(string text, bool radio = false, float seconds = NoteFor)
        {
            Note = text; Radio = radio; NoteUntil = Mathf.Max(Time.unscaledTime, BriefUntil) + seconds;   // the briefing goes first
            if (radio) CampaignRadio.Call(seconds);
        }
        static void Point(Vector3 at, string name, bool good = false) => Marks.Add(new Mark { at = at, name = name, good = good });

        // ---------------------------------------------------------------- Starting, restarting, leaving
        static Campaign Get()
        {
            if (me) return me;
            me = new GameObject("Campaign").AddComponent<Campaign>();
            DontDestroyOnLoad(me.gameObject);
            SceneManager.sceneLoaded += me.Loaded;
            return me;
        }

        void OnDestroy() => SceneManager.sceneLoaded -= Loaded;

        /// <summary>A fresh city, at the start of this mission.</summary>
        public static void Begin(Mission from)
        {
            var session = FindAnyObjectByType<SessionManager>();
            if (!session || session.Active || Loading) return;
            // Starting the last mission over from inside it keeps the city he prepared
            if (!(Active && from == Mission.Demonstration && me.mission == from)) Get().prepared = null;
            if (from == Mission.Course) PlayerPrefs.SetInt(CarsKey, 0);
            me.Restart(from);
        }

        void Restart(Mission from)
        {
            StopAllCoroutines();
            CleanUp();
            mission = from;
            running = loading = true;
            loaded = false;
            StartCoroutine(Play());
        }

        /// <summary>Back to the city without the story. What has fallen stays down.</summary>
        public static void Leave()
        {
            if (!me || !me.running) return;
            me.StopAllCoroutines();
            me.CleanUp();
            me.running = me.loading = false;
            C5 = endless = HasCharges = HasLauncher = false;
            Rockets = 0;
            var you = Player.Instance;
            foreach (var x in FindObjectsByType<AmmoCrate>()) Destroy(x.gameObject);
            foreach (var x in FindObjectsByType<Chip>()) Destroy(x.gameObject);
            foreach (var x in FindObjectsByType<Ambulance>()) Destroy(x.gameObject);
            foreach (var x in FindObjectsByType<TallLoad>()) Destroy(x);
            foreach (var x in FindObjectsByType<ClarionSite>()) Destroy(x.gameObject);
            foreach (var x in FindObjectsByType<BombJeep>()) Destroy(you && you.Car && you.Car.gameObject == x.gameObject ? x : x.gameObject);   // the one he sits in is just a Jeep now
        }

        void CleanUp()
        {
            CamBotRaid.Hold = CamBotRaid.FromAfar = false;
            CamBotRaid.End();
            CamBotFight.EyeHealth = usualEye;
            Marks.Clear();
            Aim(null);
            Title = Line = Note = null;
            BriefUntil = NoteUntil = 0;
            Result = null;
            Route = null;
            Load = null;
            Immune = false;
            if (scene) scene.Stop();
            CampaignRadio.Quiet();
            ClearAir();
            BombJeep.Supply(false);
            upright.Clear();
            if (course) Destroy(course);
            for (int i = 0; i < GameHUD.Landmarks.Length; i++) if (usualPin is { } pin && GameHUD.Landmarks[i].Name == pin.Name) GameHUD.Landmarks[i] = pin;
        }

        GameObject course;
        GameHUD.Landmark? usualPin;
        static readonly float usualEye = CamBotFight.EyeHealth;

        void Loaded(Scene s, LoadSceneMode mode)
        {
            if (loading && !loaded) loaded = true;
            else Leave();                                                         // New Game or hosting took the city away
        }

        IEnumerator Play()
        {
            var session = FindAnyObjectByType<SessionManager>();
            session.Solo();
            while (!loaded) yield return null;
            while (session.Active || !Player.Instance || !Player.Instance.Loadout || !Match.Exists) yield return null;
            for (int i = 0; i < 3; i++) yield return null;
            Setup();
            loading = false;
            while (true)
            {
                PlayerPrefs.SetInt(SavedKey, (int)mission);
                PlayerPrefs.Save();
                Debug.Log($"CAMPAIGN mission {mission}");
                Marks.Clear();
                switch (mission)
                {
                    case Mission.Course: yield return Course(); break;
                    case Mission.Demolition: yield return Demolition(); break;
                    case Mission.Delivery: yield return Delivery(); break;
                    case Mission.Renewal: yield return Renewal(); break;
                    default: yield return Demonstration(); yield break;
                }
                mission++;
            }
        }

        void Setup()
        {
            HasCharges = HasLauncher = mission > Mission.Course;
            C5 = mission > Mission.Demolition;
            endless = mission > Mission.Renewal;
            Rockets = HasLauncher ? FullRockets : 0;
            Immune = false;
            you = Player.Instance;
            if (!you.GetComponent<Crowbar>()) you.gameObject.AddComponent<Crowbar>();
            scene = you.gameObject.GetComponent<CampaignCamera>();
            if (!scene) scene = you.gameObject.AddComponent<CampaignCamera>();
            you.Loadout.RestoreSelection(HasLauncher ? Weapon.Rockets : Weapon.Charges, !HasLauncher);
            // The pin stays where it always was. Finding the gun is the mission
            for (int i = 0; i < GameHUD.Landmarks.Length; i++)
                if (GameHUD.Landmarks[i].Name == "Mount Trashmore")
                {
                    usualPin ??= GameHUD.Landmarks[i];
                    GameHUD.Landmarks[i] = new GameHUD.Landmark("Mount Trashmore", "Southeast", Places.HillPin.x, Places.HillPin.z, 145);
                }
            FindBuildings();
            if (mission > Mission.Demolition) foreach (var b in penford) Rubble.Flatten(b);
            if (mission > Mission.Renewal) { Rubble.Flatten(blocker); Rubble.Flatten(centre); }
            if (prepared != null) foreach (var b in FindObjectsByType<BreakableBuilding>()) if (prepared.fallen.Contains(Key(b))) Rubble.Flatten(b);
            Physics.SyncTransforms();
            AmmoCrate.PlaceAll();
            var (jeepAt, jeepYaw) = JeepSpot;
            jeep = CampaignCars.Jeep(jeepAt, jeepYaw);
            if (mission > Mission.Delivery) BombJeep.Supply(true);
            Vector3 at = mission == Mission.Course ? Places.OnCourse(0, -33) + Vector3.up * Places.WalkHeight
                : mission == Mission.Demolition ? Places.OnCourse(1, Places.JeepAlong) : Places.Beside(jeepAt, jeepYaw, -2.6f);
            home = at = Places.Floor(at, mission == Mission.Course ? Places.WalkHeight : 0) + Vector3.up * .1f;
            homeYaw = jeepYaw;
            you.Respawn(at, homeYaw);
        }

        /// <summary>This mission is done, even if he quits before the next one starts.</summary>
        void Done()
        {
            PlayerPrefs.SetInt(SavedKey, (int)mission + 1);
            PlayerPrefs.Save();
        }

        // ---------------------------------------------------------------- Shared by the missions
        Player you;
        RallyCar jeep;
        CampaignCamera scene;
        Vector3 home;
        float homeYaw;

        /// <summary>Where the old Jeep stands at the start of this mission.</summary>
        (Vector3 at, float yaw) JeepSpot => mission <= Mission.Demolition ? (Places.OnCourse(4, Places.JeepAlong), Places.CourseYaw)
            : mission == Mission.Renewal ? (Places.Site, Places.SiteYaw) : (Places.Pickup, Places.PickupYaw);

        bool Driving(RallyCar car) => car && you.Now == Player.State.InCar && you.Car == car;
        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);
        float Off(Vector3 at) => Flat(you.Position - at).magnitude;

        /// <summary>Where he comes back after dying in a mission that goes on.</summary>
        internal static bool Spot(Player who, out Vector3 at, out float yaw)
        {
            at = default; yaw = 0;
            if (!Active || !who.IsLocal) return false;
            at = me.home; yaw = me.homeYaw;
            return true;
        }

        void Update()
        {
            if (!running) return;
            if (SessionManager.Online) { Leave(); return; }
            if (loading || !jeep || !you) return;
            BombJeep.Tick();
            // The Jeep is no use on the river bed
            if (jeep.transform.position.y < Places.Lowest && !Driving(jeep)) CampaignCars.Put(jeep, JeepSpot.at, JeepSpot.yaw);
        }

        float usualFog;
        void ClearAir()
        {
            if (usualFog > 0 && RenderSettings.fogEndDistance >= 9000) RenderSettings.fogEndDistance = usualFog;
            usualFog = 0;
        }

        void LateUpdate()
        {
            if (Active && you && you.Now == Player.State.Artillery) 
            {
                if (RenderSettings.fogEndDistance < 9000) usualFog = RenderSettings.fogEndDistance;
                RenderSettings.fogEndDistance = Mathf.Max(RenderSettings.fogEndDistance, 9000);
            }
            else ClearAir();
        }

        /// <summary>Every charge, rocket and Bomb Jeep in the city comes past here.</summary>
        internal static void Blast(Vector3 at, float radius)
        {
            if (!Active || me.loading) return;
            BombJeep.Near(at, radius);
            if (me.mission == Mission.Renewal) me.Sweep(at, radius);
            if (Load && !Load.Lost && (Load.transform.position - at).sqrMagnitude < radius * radius * .5f) Load.Spill();
        }

        internal static void Shell(Vector3 at) { if (Active) me.shellAt = at; }
        Vector3? shellAt;
    }
}
