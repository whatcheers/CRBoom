using System;
using System.Net;
using AlliantTower;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally
{
    public sealed partial class SessionManager : MonoBehaviour
    {
        NetworkManager net;
        SteamLobbyManager lobby;
        string status = "Offline", address = "127.0.0.1", code = "", title = "Downtown";
        int limit = 8;
        SteamLobbyManager.Visibility visibility = SteamLobbyManager.Visibility.Friends;
        bool pending, hosting, steam, startup;
        Vector2 menuScroll;
        uint app;
        ushort port = NetworkProtocol.Port;
        uint generation;
        byte[] hello;
        public bool Active => pending || changing || (net && (net.IsListening || net.ShutdownInProgress));

        static string Arg(string key)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            return i < 0 ? null : i + 1 < args.Length ? args[i + 1] : "";
        }

        void Start()
        {
            instance = this;
            lobby = gameObject.AddComponent<SteamLobbyManager>();
            lobby.JoinRequested += JoinInvitation;
            if (int.TryParse(Arg("-crLimit"), out var n)) limit = Mathf.Clamp(n, 2, 8);
            uint.TryParse(Arg("-crAppId") ?? Environment.GetEnvironmentVariable("SteamAppId"), out app);
            if (app != 0)
            {
                try { lobby.Initialize(app); }
                catch (Exception e) { Report(e.Message); }
            }
            StartBrowser();
            startup = true;
            if (SteamLobbyManager.StartupLobbyId != 0) JoinInvitation(SteamLobbyManager.StartupLobbyId);
            else if (Arg("-crHost") != null) Connect(true, false);
            else if (Arg("-crJoin") != null) { address = Arg("-crJoin"); Connect(false, false); }
            else if (Arg("-crSteamHost") != null) Connect(true, true);
            else if (ulong.TryParse(Arg("-crSteamJoin"), out var id)) JoinInvitation(id);
            startup = false;
        }

        // Solo games: every fresh city gets its Seasons. Online the shared simulation brings them.
        void LateUpdate()
        {
            if (Active || HighWater.Exists || Match.Exists || !Player.Instance) return;
            if (HighWater.Wanted) new GameObject("High Water").AddComponent<HighWater>().Initialize(null);
            else new GameObject("Match").AddComponent<Match>().Initialize(null);
        }

        void JoinInvitation(ulong id)
        {
            if (Active) { Debug.Log("CRNET invitation ignored: already in a session"); return; }
            code = id.ToString();
            Connect(false, true);
        }

        void Report(string message)
        {
            status = message;
            Debug.Log("CRNET " + message);
        }

        async void Connect(bool host, bool useSteam)
        {
            if (Active) return;
            uint attempt = ++generation;
            pending = true;
            hosting = host;
            steam = useSteam;
            bool fresh = startup;
            Report("Connecting...");
            try
            {
                var identity = FindAnyObjectByType<NetworkBootstrap>();
                if (!identity) throw new InvalidOperationException("Open a network build of DowntownWalk.");
                hello = NetworkProtocol.Hello(Application.version, identity.city, identity.physics);
                NetworkTransport transport;
                if (steam)
                {
                    if (app == 0) throw new InvalidOperationException("Steam requires -crAppId or SteamAppId.");
                    if (host) transport = await lobby.HostAsync(app, title, limit, visibility, Fingerprint(hello));
                    else if (ulong.TryParse(code, out var id)) transport = await lobby.JoinAsync(app, id);
                    else throw new InvalidOperationException("Enter a numeric Steam lobby code.");
                    if (!this || attempt != generation) return;
                }
                else
                {
                    var target = address.Trim().Split(':');
                    port = NetworkProtocol.Port;
                    if (host)
                    {
                        announcer?.Dispose();
                        announcer = null;
                        port = LanDiscovery.FreePort();
                        if (port == 0) throw new InvalidOperationException("Too many games are already hosted on this PC. Close one and try again.");
                    }
                    else if (target.Length > 2 || !IPAddress.TryParse(target[0], out var ip) ||
                        ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
                        (target.Length == 2 && (!ushort.TryParse(target[1], out port) || port == 0)))
                        throw new InvalidOperationException("Enter the host IPv4 address, like 192.168.1.20 or 192.168.1.20:7779.");
                    var lan = GetComponent<UnityTransport>() ?? gameObject.AddComponent<UnityTransport>();
                    lan.SetConnectionData(host ? "127.0.0.1" : target[0], port, host ? "0.0.0.0" : null);
                    transport = lan;
                }
                if (!fresh)
                {
                    // Damage done in single player was never recorded, so both sides start from an intact city.
                    await SceneManager.LoadSceneAsync(SceneManager.GetActiveScene().buildIndex);
                    await Awaitable.NextFrameAsync();
                    if (!this || attempt != generation) return;
                }
                if (!net)
                {
                    var root = new GameObject("CRBoom Network");
                    root.SetActive(false);
                    net = root.AddComponent<NetworkManager>();
                    net.NetworkConfig = new NetworkConfig {
                        TickRate = NetworkProtocol.TickRate, EnableSceneManagement = false,
                        ConnectionApproval = true, NetworkTransport = transport
                    };
                    root.SetActive(true);
                    net.ConnectionApprovalCallback = Approve;
                    net.OnClientConnectedCallback += Connected;
                    net.OnClientDisconnectCallback += Disconnected;
                    net.OnClientStopped += Stopped;
                }
                net.NetworkConfig.NetworkTransport = transport;
                net.NetworkConfig.ConnectionData = hello;
                if (!(host ? net.StartHost() : net.StartClient()))
                    throw new InvalidOperationException("Could not start transport.");
                BeginSession();
                Application.runInBackground = true;
                if (host) Report("host ready" + (steam ? " lobby " + lobby.LobbyId : " on port " + port));
                GameMenu.Show(false);
            }
            catch (Exception e)
            {
                if (this && attempt == generation) { Leave(); Report(e.Message); }
            }
            finally { if (attempt == generation) pending = false; }
        }

        void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            string reason = NetworkProtocol.Reject(hello, request.Payload, net.ConnectedClientsIds.Count, limit);
            if (reason == null && HighWater.Active && HighWater.Finished)
                reason = "The round is over. Join after the host restarts.";
            response.Approved = reason == null;
            response.Reason = reason ?? "";
            response.CreatePlayerObject = false;
            response.Pending = false;
        }

        void Connected(ulong id)
        {
            if (hosting && id != 0) SendSettings(id);
            if (!hosting) Report("connected");
            else if (id != NetworkManager.ServerClientId) Report("peer ready " + id);
        }

        void Disconnected(ulong id)
        {
            if (hosting) Report("peer left " + id);
            else Report(string.IsNullOrEmpty(net.DisconnectReason) ? "Host disconnected" : net.DisconnectReason);
        }

        void Stopped(bool wasHost)
        {
            EndSession();
            lobby.Leave();
            if (!Application.isBatchMode) GameMenu.Show(true);
        }

        public void Leave()
        {
            ++generation;
            pending = false;
            if (net && net.IsListening) net.Shutdown();
            lobby.Leave();
            Report("Offline");
        }

        public void Draw(Rect area)
        {
            GUILayout.BeginArea(area);
            menuScroll = GUILayout.BeginScrollView(menuScroll);
            GUILayout.Label("MULTIPLAYER   /   DOWNTOWN");
            GUILayout.Label(status);
            if (Active)
            {
                if (hosting && net && net.IsListening)
                    GUILayout.Label($"Players   {net.ConnectedClientsIds.Count} / {limit}");
                if (lobby.LobbyId != 0)
                {
                    GUILayout.TextField(lobby.LobbyId.ToString());
                    if (GUILayout.Button("Invite friends")) lobby.InviteFriends();
                }
                DrawRoster();
                if (GUILayout.Button(hosting ? "End session" : "Leave session")) Leave();
            }
            else
            {
                GUILayout.Label("Server name");
                title = GUILayout.TextField(title, 40);
                SandboxOptions();
                GUILayout.Label($"Player limit   {limit}");
                limit = Mathf.RoundToInt(GUILayout.HorizontalSlider(limit, 2, 8));
                if (GUILayout.Button("Host LAN")) Connect(true, false);
                address = GUILayout.TextField(address, 21);
                if (GUILayout.Button("Join LAN")) Connect(false, false);
                if (app != 0) DrawSteam();
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void DrawSteam()
        {
            GUILayout.Space(10);
            if (GUILayout.Button("Steam visibility:  " + (visibility == SteamLobbyManager.Visibility.Public ? "Everyone" :
                visibility == SteamLobbyManager.Visibility.Friends ? "Friends only" : "Invite only")))
                visibility = (SteamLobbyManager.Visibility)(((int)visibility + 1) % 3);
            if (GUILayout.Button("Host Steam")) Connect(true, true);
            GUILayout.Label("Lobby code");
            code = GUILayout.TextField(code, 20);
            if (GUILayout.Button("Join Steam")) Connect(false, true);
        }
    }
}
