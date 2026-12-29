using AlliantTower;
using System.Collections;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    public sealed partial class SessionManager
    {
        static SessionManager instance;
        const string Rules = "cr.rules";
        GameObject simulation;
        bool flight = true, travel = true, knockback = true, changing, initialized, titleAfterDisconnect;
        uint epoch;
        Vector2 scroll;
        public static bool Online => instance && instance.net && instance.net.IsListening;
        public static bool IsReplica => Online && !instance.net.IsServer;
        /// <summary>Developer flight: on your own with the dev tools on (F8), Tab flies in a match and in the campaign too.</summary>
        public static bool DevFlight => !Online && DevWheel.ToolsVisible;
        public static bool AllowFlight => DevFlight || !Match.Active && !Campaign.Active && (!Online || instance.flight);
        public static bool AllowTravel => !Match.Active && !Campaign.Active && (!Online || instance.travel);
        public static bool AllowKnockback => Match.Active || !Online || instance.knockback;
        public static float Clock => Online ? (float)instance.net.ServerTime.Time : Time.time;
        internal uint Epoch => epoch;
        /// <summary>Netcode drops messages with no handler, so packets from before a city restart never reach the new one.</summary>
        internal static string Channel(string name) => $"{name}.{(instance is null ? 0 : instance.epoch)}";

        internal void TriggerRestart()
        {
            if (!Online || !hosting || changing) return;
            ++epoch;
            SendSettings();
            StartCoroutine(Reload(true));
        }

        void BeginSession()
        {
            initialized = true;
            epoch = 0;
            gotRules = false;
            net.CustomMessagingManager.RegisterNamedMessageHandler(Rules, ReceiveSettings);
            // A client waits for the rules: they carry the epoch its channels need, and arrive before any world data.
            if (net.IsServer) StartSimulation();
        }

        void StartSimulation()
        {
            simulation = new GameObject("Shared Downtown");
            simulation.AddComponent<Match>().Initialize(net);
            simulation.AddComponent<StructuralReplication>().Initialize(net);
            simulation.AddComponent<NetworkPlayer>().Initialize(net);
            simulation.AddComponent<NetworkVehicle>().Initialize(net);
            simulation.AddComponent<NetworkWeapons>().Initialize(net);
            simulation.AddComponent<MultiplayerHUD>().Initialize(net);
            var args = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(args, "-crLateJoinExercise") >= 0 || System.Array.IndexOf(args, "-crStressExercise") >= 0 ||
                System.Array.IndexOf(args, "-crHeavyExercise") >= 0)
                simulation.AddComponent<NetworkTestHarness>().Initialize(net, this);
        }

        void EndSession()
        {
            if (!initialized) return;
            initialized = false;
            if (net && net.CustomMessagingManager != null)
                net.CustomMessagingManager.UnregisterNamedMessageHandler(Rules);
            bool started = simulation;                                            // a refused join never touched the city
            if (simulation) Destroy(simulation);
            if (started && !Application.isBatchMode && gameObject.activeInHierarchy && !changing)
                StartCoroutine(Reload(false));
        }

        IEnumerator Reload(bool resume)
        {
            changing = true;
            GameMenu.Show(false);
            if (simulation) { simulation.SetActive(false); Destroy(simulation); }
            yield return null;
            yield return SceneManager.LoadSceneAsync(SceneManager.GetActiveScene().buildIndex);
            yield return null;
            changing = false;
            if (resume && initialized && Online)
            {
                StartSimulation();
                Debug.Log($"CRNET restart ready epoch={epoch}");
            }
            else if (!Application.isBatchMode)
            {
                bool openMp = !titleAfterDisconnect;
                titleAfterDisconnect = false;
                GameMenu.EnterTitleImmediate(openMp);
            }
        }

        void SendSettings(ulong id = ulong.MaxValue)
        {
            if (!net || !net.IsServer) return;
            using var w = new FastBufferWriter(16, Allocator.Temp);
            w.WriteValueSafe(epoch);
            w.WriteValueSafe(flight);
            w.WriteValueSafe(travel);
            w.WriteValueSafe(knockback);
            foreach (var peer in net.ConnectedClientsIds)
                if (peer != 0 && (id == ulong.MaxValue || id == peer))
                    net.CustomMessagingManager.SendNamedMessage(Rules, peer, w, NetworkDelivery.ReliableSequenced);
        }

        void ReceiveSettings(ulong sender, FastBufferReader r)
        {
            if (sender != 0 || net.IsServer) return;
            r.ReadValueSafe(out uint revision);
            r.ReadValueSafe(out flight);
            r.ReadValueSafe(out travel);
            r.ReadValueSafe(out knockback);
            bool first = !gotRules, restarted = revision > epoch;
            epoch = revision;
            gotRules = true;
            if (changing) return;                                                 // the reload under way picks up the new epoch
            if (first) StartSimulation();
            else if (restarted) StartCoroutine(Reload(true));
        }
        bool gotRules;

        /// <summary>A fresh city, playing alone.</summary>
        public void Solo()
        {
            if (!Active) StartCoroutine(LoadSolo());
        }

        /// <summary>Cleanly exits any active session or reloads a fresh city onto the title screen.</summary>
        public void ReturnToTitle()
        {
            if (Active) { titleAfterDisconnect = true; Leave(); }
            else if (!changing) StartCoroutine(LoadTitle());
        }

        IEnumerator LoadTitle()
        {
            changing = true;
            GameMenu.Show(false);
            yield return SceneManager.LoadSceneAsync(SceneManager.GetActiveScene().buildIndex);
            yield return null;
            changing = false;
            GameMenu.EnterTitleImmediate(false);
        }

        IEnumerator LoadSolo()
        {
            changing = true;
            GameMenu.Show(false);
            yield return SceneManager.LoadSceneAsync(SceneManager.GetActiveScene().buildIndex);
            yield return null;
            changing = false;
        }

        /// <summary>Another round, for those who can start one.</summary>
        public static bool CanRestart => instance && !instance.changing && (!Online || instance.hosting);
        public static void Again()
        {
            if (!CanRestart) return;
            if (Online) instance.TriggerRestart();
            else instance.Solo();
        }

        void SandboxOptions()
        {
            bool a = GUILayout.Toggle(flight, "Flying camera");
            bool b = GUILayout.Toggle(travel, "Fast travel");
            bool c = GUILayout.Toggle(knockback, "Player knockback");
            if (a == flight && b == travel && c == knockback) return;
            flight = a; travel = b; knockback = c;
            if (Online && hosting) SendSettings();
        }

        void DrawRoster()
        {
            if (!Online || changing) return;
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(108));
            ulong remove = 0;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label($"P{p.PlayerId + 1}   {p.Now}   {(int)p.Position.x}, {(int)p.Position.z}");
                if (hosting && !p.IsLocal && GUILayout.Button("Remove")) remove = p.PlayerId;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            if (remove != 0) net.DisconnectClient(remove, "Removed by host");
            if (!hosting) return;
            SandboxOptions();
            if (GUILayout.Button("Restart city")) TriggerRestart();
        }
    }
}
