using AlliantTower;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Someone to practise aerials on, when playing alone. G puts them down in front of you and takes them away again.
    /// They keep throwing themselves into the air, and rocket hits on them up there are counted.
    /// </summary>
    public class PracticeBot : MonoBehaviour
    {
        const float LeastUp = 12f, MostUp = 16f, MostAside = 5f;                  // m/s of each throw: about 7 to 13 m high
        const float StandsFor = 1.2f, Strays = 30f, Headroom = 14f;               // s between throws; m from the spot before being put back; m of free air above it
        const float ShowFor = 4f;

        static PracticeBot instance;
        Player bot;
        PlayerRagdoll ragdoll;
        Vector3 spot;
        float upright, shownAt = -99;
        int streak, best;
        string message;
        GUIStyle style;

        /// <summary>The bot, if there is one.</summary>
        public static Player Body => instance ? instance.bot : null;
        internal static bool Is(Player player) => instance && player && player == instance.bot;
        /// <summary>Aerials in a row since the bot last stood.</summary>
        public static int Streak => instance ? instance.streak : 0;

        /// <summary>Aerials hit so far. Never goes down.</summary>
        public static int Hits { get; private set; }

        static bool Networked => NetworkManager.Singleton && NetworkManager.Singleton.IsListening;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (instance) return;
            instance = new GameObject("Practice bot control").AddComponent<PracticeBot>();
            DontDestroyOnLoad(instance.gameObject);
        }

        void Update()
        {
            if (Networked) { Remove(); return; }
            if (Input.GetKeyDown(KeyCode.G) && !GameMenu.Open && !GameHUD.BlocksGameplay) Toggle();
            if (!bot) return;
            if (bot.Now != Player.State.OnFoot || ragdoll.Rising) { upright = 0; return; }
            if (upright == 0)
            {
                streak = 0;
                if ((bot.Position - spot).magnitude > Strays && Player.Clear(spot)) bot.GetComponent<PlayerWalk>().Place(spot, Vector3.zero);
            }
            upright += Time.deltaTime;
            if (upright < StandsFor) return;
            upright = 0;
            Vector2 aside = Random.insideUnitCircle * MostAside;
            bot.Knock(new Vector3(aside.x, Random.Range(LeastUp, MostUp), aside.y), voluntary: true);
        }

        public static void Toggle()
        {
            if (!instance || Networked) return;
            if (Match.Active) { instance.Say("No practice bot during a match"); return; }
            if (instance.bot) { instance.Remove(); instance.Say("Practice bot removed"); }
            else instance.Say(instance.Add() ? "Practice bot added. Hit them in the air. G removes them" : "No open ground in front of you for the bot");
        }

        /// <summary>A match has begun: he is only for practice.</summary>
        internal static void Clear()
        {
            if (!instance || !instance.bot) return;
            PlayerRegistry.Remove(instance.bot);
            instance.Remove();
        }

        /// <summary>He came back to life somewhere else.</summary>
        internal static void Moved(Vector3 to)
        {
            if (!instance) return;
            instance.spot = to;
            instance.upright = 0;
        }

        bool Add()
        {
            var me = Player.Instance;
            if (!me || !Player.Template || !FindSpot(me, out spot)) return false;
            bot = Instantiate(Player.Template, spot, Quaternion.identity);
            bot.name = "Practice bot";
            bot.keyboard = false;
            bot.gameObject.SetActive(true);                                       // registers itself under a free ID
            ragdoll = bot.GetComponent<PlayerRagdoll>();
            upright = 0;
            streak = best = 0;
            return true;
        }

        void Remove()
        {
            if (bot) Destroy(bot.gameObject);
            bot = null;
        }

        // Ahead of the view first, then farther round to the sides
        static bool FindSpot(Player me, out Vector3 found)
        {
            Vector3 from = (me.Flying ? me.FlightPosition : me.Position) + Vector3.up * 1.4f;
            float yaw = me.Flying ? me.fly.transform.eulerAngles.y : me.GetComponent<PlayerCamera>().Yaw;
            for (int i = 0; i <= 12; i++)
                foreach (float far in new[] { 20f, 15f, 10f })
                {
                    Vector3 way = Quaternion.Euler(0, yaw + (i + 1) / 2 * 15 * (i % 2 == 0 ? 1 : -1), 0) * Vector3.forward;
                    Vector3 at = from + way * far;
                    if (!PlayableArea.Contains(at) || Physics.SphereCast(from, .4f, way, out _, far, Player.World, QueryTriggerInteraction.Ignore)) continue;
                    if (!Player.Ground(at + Vector3.up, me.Flying ? 300 : 8, out found) || !Player.Clear(found)) continue;
                    if (Physics.SphereCast(found + Vector3.up, .5f, Vector3.up, out _, Headroom, Player.World, QueryTriggerInteraction.Ignore)) continue;
                    return true;
                }
            found = default;
            return false;
        }

        /// <summary>A rocket went off on this person. Called before the blast, so they are still where and how they were hit.</summary>
        internal static void RocketHit(Player victim, Player shooter)
        {
            if (!instance || !victim || victim != instance.bot || !shooter || !victim.Tumbling || victim.Dead) return;
            Vector3 at = victim.Position, from = shooter.Flying ? shooter.FlightPosition : shooter.Position;
            float up = Physics.Raycast(at, Vector3.down, out var ground, 300, Player.World, QueryTriggerInteraction.Ignore) ? ground.distance : 0;
            instance.streak++;
            Hits++;
            instance.best = Mathf.Max(instance.best, instance.streak);
            instance.Say($"AERIAL   {Vector3.Distance(from, at):F0} m away, {up:F0} m up" +
                (instance.streak > 1 ? $"   {instance.streak} in a row" : "") + (instance.best > 1 ? $"   best {instance.best}" : ""));
        }

        void Say(string text)
        {
            message = text;
            shownAt = Time.unscaledTime;
        }

        void OnGUI()
        {
            if (message == null || Time.unscaledTime - shownAt > ShowFor || GameMenu.Open || GameHUD.BlocksGameplay) return;
            float scale = Mathf.Max(1, Screen.height / 1080f);
            style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            style.fontSize = Mathf.RoundToInt(24 * scale);
            var box = new Rect(0, Screen.height * .2f, Screen.width, 40 * scale);
            style.normal.textColor = Color.black;
            GUI.Label(new Rect(box.x + 2 * scale, box.y + 2 * scale, box.width, box.height), message, style);
            style.normal.textColor = new Color(.96f, .65f, .14f);
            GUI.Label(box, message, style);
        }
    }
}
