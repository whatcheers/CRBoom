using System;
using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>The list of games to join: local network hosts and Steam lobbies together.</summary>
    public sealed partial class SessionManager
    {
        sealed class Server
        {
            public string key, name, where, build, address;
            public ulong lobby;
            public int players, limit, ping = -1;
            public float seen;
            public uint question;
        }

        const float LanEvery = 2, SteamEvery = 5, Forget = 11;
        const int MaxServers = 64;
        readonly List<Server> servers = new();
        LanDiscovery announcer, finder;
        string fingerprint, selected;
        float drawn = -10, nextLan, nextSteam, nextAnnounce, asked;
        uint question;
        bool searching, browseAlways, joinFirst, hostPage;
        Vector2 listScroll;
        GUIStyle cell, head;

        public bool Browsing => !Active && !hostPage;
        public bool Back() { bool was = hostPage && !Active; hostPage = false; return was; }

        string Fingerprint()
        {
            if (fingerprint != null) return fingerprint;
            var identity = FindAnyObjectByType<NetworkBootstrap>();
            return fingerprint = identity ? Fingerprint(NetworkProtocol.Hello(Application.version, identity.city, identity.physics)) : "";
        }
        static string Fingerprint(byte[] hello) => Hash128.Compute(System.Text.Encoding.UTF8.GetString(hello)).ToString();

        void StartBrowser()
        {
            joinFirst = Arg("-crBrowseJoin") != null;
            browseAlways = joinFirst || Arg("-crBrowse") != null;
            if (!string.IsNullOrEmpty(Arg("-crName"))) title = LanDiscovery.Clean(Arg("-crName"));
            if (browseAlways && !Application.isBatchMode) GetComponent<GameMenu>().ShowNetwork();
        }

        void Update()
        {
            Announce();
            float now = Time.unscaledTime;
            if (Active || (!browseAlways && now - drawn > .5f))
            {
                finder?.Dispose();
                finder = null;
                servers.Clear();
                nextLan = nextSteam = 0;
                return;
            }
            Search(now);
            servers.RemoveAll(s => now - s.seen > Forget);
            if (!joinFirst) return;
            var first = servers.Find(CanJoin);
            if (first == null) return;
            joinFirst = browseAlways = false;
            Join(first);
        }

        void Announce()
        {
            bool open = hosting && !steam && net && net.IsListening;
            if (!open) { announcer?.Dispose(); announcer = null; return; }
            if (announcer == null && Time.unscaledTime >= nextAnnounce)
            {
                nextAnnounce = Time.unscaledTime + 5;
                try { announcer = LanDiscovery.Host(port); Debug.Log("CRNET listed on LAN"); }
                catch (System.Net.Sockets.SocketException e) { Debug.LogWarning("CRNET not listed on LAN: " + e.Message); }
            }
            announcer?.Answer(Fingerprint(), title, net.ConnectedClientsIds.Count, limit);
        }

        void Search(float now)
        {
            if (now >= nextLan)
            {
                nextLan = now + LanEvery;
                try
                {
                    finder ??= LanDiscovery.Browser();
                    asked = Time.realtimeSinceStartup;
                    finder.Ask(++question);
                }
                catch (System.Net.Sockets.SocketException e) { Report("LAN search failed: " + e.Message); }
            }
            finder?.Collect(reply =>
            {
                if (reply.nonce != question) return;
                string key = "lan" + reply.host;
                var s = servers.Find(x => x.key == key);
                // One host answers once per network path. The first answer is the fastest path, so ignore the rest.
                if (s != null && s.question == question) return;
                s = Add(key, reply.name, reply.address == "127.0.0.1" ? "This PC" : "LAN  " + reply.address, reply.build, reply.players, reply.limit);
                if (s == null) return;
                s.question = question;
                s.address = reply.address + ":" + reply.port;
                s.ping = Mathf.RoundToInt((Time.realtimeSinceStartup - asked) * 1000);
            });
            if (app != 0 && now >= nextSteam && !searching) FindSteam();
        }

        async void FindSteam()
        {
            searching = true;
            try
            {
                var found = await lobby.FindAsync(app);
                if (!this || Active) return;
                foreach (var f in found)
                {
                    var s = Add("steam" + f.id, LanDiscovery.Clean(f.name), f.friend ? "Steam friend" : "Steam", f.build, f.players, f.limit);
                    if (s != null) s.lobby = f.id;
                }
            }
            catch (Exception e) { if (this) Debug.LogWarning("CRNET Steam search failed: " + e.Message); }
            finally { searching = false; nextSteam = Time.unscaledTime + SteamEvery; }
        }

        Server Add(string key, string name, string where, string build, int players, int max)
        {
            var s = servers.Find(x => x.key == key);
            if (s == null)
            {
                if (servers.Count >= MaxServers) return null;
                servers.Add(s = new Server { key = key });
                Debug.Log($"CRNET found server \"{name}\" {players}/{max} {(build == Fingerprint() ? "compatible" : "different version")}");
            }
            s.name = name.Length > 0 ? name : "Unnamed";
            s.where = where;
            s.build = build;
            s.players = players;
            s.limit = max;
            s.seen = Time.unscaledTime;
            return s;
        }

        bool SameBuild(Server s) => Fingerprint().Length > 0 && s.build == Fingerprint();
        bool CanJoin(Server s) => s != null && SameBuild(s) && s.players < s.limit;

        void Join(Server s)
        {
            if (!CanJoin(s) || Active) return;
            if (s.lobby != 0) { code = s.lobby.ToString(); Connect(false, true); }
            else { address = s.address; Connect(false, false); }
        }

        public void DrawBrowser(GameMenu menu, Rect area)
        {
            drawn = Time.unscaledTime;
            cell ??= new GUIStyle(GUI.skin.label) { fontSize = 14, richText = false, wordWrap = false, clipping = TextClipping.Clip,
                alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color(.95f, .96f, .98f) } };
            head ??= new GUIStyle(cell) { fontSize = 11, fontStyle = FontStyle.Bold, normal = { textColor = new Color(.64f, .71f, .80f) } };

            const float Row = 34;
            float listHeight = area.height - 24 - 34 - 38;
            void Columns(float x, float y, float h, GUIStyle style, string a, string b, string c, string d)
            {
                float w = area.width - 36;
                GUI.Label(new Rect(x + 12, y, w * .44f, h), a, style);
                GUI.Label(new Rect(x + 12 + w * .46f, y, w * .26f, h), b, style);
                GUI.Label(new Rect(x + 12 + w * .74f, y, w * .13f, h), c, style);
                GUI.Label(new Rect(x + 12 + w * .88f, y, w * .12f, h), d, style);
            }
            Columns(area.x, area.y, 20, head, "SERVER", "WHERE", "PLAYERS", "PING");

            var list = new Rect(area.x, area.y + 24, area.width, listHeight);
            GameHUD.DrawRect(list, new Color(.025f, .035f, .055f, .9f));
            GameHUD.DrawOutline(list, new Color(.45f, .54f, .66f, .3f), 1);
            if (servers.Count == 0) GUI.Label(new Rect(list.x + 12, list.y + 8, list.width - 24, 26),
                app == 0 ? "Looking for games on your network..." : "Looking for games on your network and Steam...", cell);
            Server join = null;
            listScroll = GUI.BeginScrollView(list, listScroll, new Rect(0, 0, list.width - 18, servers.Count * Row));
            for (int i = 0; i < servers.Count; i++)
            {
                var s = servers[i];
                var row = new Rect(1, i * Row + 1, list.width - 2, Row - 1);
                bool hover = row.Contains(Event.current.mousePosition);
                if (s.key == selected) { GameHUD.DrawRect(row, new Color(.96f, .65f, .14f, .22f)); GameHUD.DrawRect(new Rect(1, row.y, 3, row.height), new Color(.96f, .65f, .14f)); }
                else if (hover) GameHUD.DrawRect(row, new Color(.16f, .21f, .29f, .8f));
                GUI.color = CanJoin(s) ? Color.white : new Color(1, 1, 1, .5f);
                Columns(0, row.y, row.height, cell, s.name, s.where,
                    !SameBuild(s) ? "Other version" : s.players >= s.limit ? "Full" : $"{s.players} / {s.limit}", s.ping < 0 ? "-" : s.ping + " ms");
                GUI.color = Color.white;
                if (Event.current.type != EventType.MouseDown || Event.current.button != 0 || !hover) continue;
                selected = s.key;
                if (Event.current.clickCount == 2) join = s;
                Event.current.Use();
            }
            GUI.EndScrollView();

            string note = status != "Offline" ? status : Fingerprint().Length == 0 ? "This build has no multiplayer." :
                app == 0 ? "Showing games on your network. Double-click a game to join it." : "Double-click a game to join it.";
            GUI.Label(new Rect(area.x, list.yMax + 6, area.width, 24), note, head);

            var pick = servers.Find(s => s.key == selected);
            float y = area.yMax - 38, w = (area.width - 24) / 4;
            GUI.enabled = CanJoin(pick);
            GUI.color = Color.white;
            if (menu.MenuButton(new Rect(area.x, y, w, 38), "JOIN", GUI.enabled) && CanJoin(pick)) join = pick;
            GUI.enabled = true;
            if (menu.MenuButton(new Rect(area.x + w + 8, y, w, 38), "REFRESH", false)) { servers.Clear(); nextLan = nextSteam = 0; status = "Offline"; }
            if (menu.MenuButton(new Rect(area.x + (w + 8) * 2, y, w * 2 + 8, 38), "HOST, OR JOIN BY ADDRESS", false)) hostPage = true;
            if (join != null) Join(join);
        }

        void OnDestroy()
        {
            announcer?.Dispose();
            finder?.Dispose();
        }
    }
}
