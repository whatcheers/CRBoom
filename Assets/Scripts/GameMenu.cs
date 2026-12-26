using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>Esc pauses and offers Resume, Fast Travel Map, Restart, Settings, and Quit. Auto-creates itself on scene load.</summary>
    public class GameMenu : MonoBehaviour
    {
        public static bool Open { get; private set; }
        public const string Tagline = "IOWA'S MOST AMBITIOUS URBAN RENEWAL PROJECT";

        /// <summary>Makes on-screen text the same size on every monitor.</summary>
        public static float ScaleGUI()
        {
            GUI.matrix = Matrix4x4.Scale(Vector3.one * Scale);
            return Scale;
        }
        internal static float Scale => Mathf.Max(1f, Screen.height / 900f);

        // Display settings state
        bool displayPage;
        bool networkPage;
        bool actsPage;                                                            // for whoever is making the game: F8 hides it with the other tools
        static CedarRally.SessionManager session;
        List<Vector2Int> resolutions = new List<Vector2Int>();
        int selResIdx;
        int selModeIdx; // 0 = Fullscreen, 1 = Windowed
        bool selVsync;
        int selQuality;
        static readonly FullScreenMode[] Modes = { FullScreenMode.FullScreenWindow, FullScreenMode.Windowed };   // never exclusive: the game dies (swapchain 887a0001) when another window opens over it
        static readonly string[] ModeLabels = { "Fullscreen", "Windowed" };

        const string PrefW = "CRBoom_ResW", PrefH = "CRBoom_ResH", PrefMode = "CRBoom_Mode", PrefVsync = "CRBoom_VSync";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            Open = false;
            Time.timeScale = 1;
            AudioListener.pause = false;
            DontDestroyOnLoad(new GameObject("Game Menu").AddComponent<GameMenu>().gameObject);
        }

        void Awake()
        {
            session = gameObject.AddComponent<CedarRally.SessionManager>();
            BuildResolutionList();
            LoadSavedDisplay();
        }

        void BuildResolutionList()
        {
            var seen = new HashSet<Vector2Int>();
            resolutions.Clear();
            int maxW = Display.main != null ? Display.main.systemWidth : Screen.currentResolution.width;
            int maxH = Display.main != null ? Display.main.systemHeight : Screen.currentResolution.height;
            if (maxW < 1280) maxW = 1920;
            if (maxH < 720) maxH = 1080;

            foreach (var r in Screen.resolutions)
            {
                if (r.width < 800 || r.height < 600) continue;
                var v = new Vector2Int(r.width, r.height);
                if (seen.Add(v)) resolutions.Add(v);
            }
            // Ensure common 16:9 / 16:10 presets up to native monitor size are available
            foreach (var p in new[] { new Vector2Int(1280, 720), new Vector2Int(1600, 900), new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(3840, 2160) })
            {
                if (p.x <= maxW && p.y <= maxH && seen.Add(p)) resolutions.Add(p);
            }
            var cur = new Vector2Int(Screen.width, Screen.height);
            if (cur.x >= 640 && cur.y >= 480 && seen.Add(cur)) resolutions.Add(cur);
            resolutions.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        }

        void LoadSavedDisplay()
        {
            GraphicsPreset.Load();
            if (PlayerPrefs.HasKey(PrefW) && PlayerPrefs.HasKey(PrefH))
            {
                int w = Mathf.Max(800, PlayerPrefs.GetInt(PrefW, Screen.width));
                int h = Mathf.Max(600, PlayerPrefs.GetInt(PrefH, Screen.height));
                int m = PlayerPrefs.GetInt(PrefMode, 1) == 2 ? 1 : 0;                // saved as 0 exclusive, 1 borderless, 2 windowed
                bool vs = PlayerPrefs.GetInt(PrefVsync, QualitySettings.vSyncCount > 0 ? 1 : 0) != 0;
                QualitySettings.vSyncCount = vs ? 1 : 0;
                if (!Application.isBatchMode && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-keepWindow") < 0) Screen.SetResolution(w, h, Modes[m]);   // a test run must not take over the screen
            }
            SyncDisplaySelection();
        }

        void SyncDisplaySelection()
        {
            if (resolutions.Count == 0) BuildResolutionList();
            selResIdx = resolutions.Count - 1;
            int bestDiff = int.MaxValue;
            for (int i = 0; i < resolutions.Count; i++)
            {
                int diff = Mathf.Abs(resolutions[i].x - Screen.width) + Mathf.Abs(resolutions[i].y - Screen.height);
                if (diff < bestDiff) { bestDiff = diff; selResIdx = i; }
            }
            selModeIdx = Screen.fullScreenMode == FullScreenMode.Windowed ? 1 : 0;
            selVsync = QualitySettings.vSyncCount > 0;
            selQuality = GraphicsPreset.Current;
        }

        void ApplyDisplay()
        {
            var r = resolutions[Mathf.Clamp(selResIdx, 0, resolutions.Count - 1)];
            var mode = Modes[Mathf.Clamp(selModeIdx, 0, Modes.Length - 1)];
            QualitySettings.vSyncCount = selVsync ? 1 : 0;
            GraphicsPreset.Choose(selQuality);
            Screen.SetResolution(r.x, r.y, mode);
            PlayerPrefs.SetInt(PrefW, r.x);
            PlayerPrefs.SetInt(PrefH, r.y);
            PlayerPrefs.SetInt(PrefMode, selModeIdx + 1);
            PlayerPrefs.SetInt(PrefVsync, selVsync ? 1 : 0);
            PlayerPrefs.Save();
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Return) && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            {
                bool toWindowed = Screen.fullScreenMode != FullScreenMode.Windowed;
                selModeIdx = toWindowed ? 1 : 0;
                if (toWindowed)
                    Screen.SetResolution(Mathf.Min(Screen.width, 1600), Mathf.Min(Screen.height, 900), FullScreenMode.Windowed);
                else
                    Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
                SyncDisplaySelection();
            }
            if (Input.GetKeyDown(KeyCode.F7) && DevWheel.ToolsVisible && !DevWheel.Open && !session.Active)
            {
                bool leave = Open && actsPage;
                Show(!leave);
                displayPage = networkPage = false;
                actsPage = !leave;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (DevWheel.Open) { DevWheel.Cancel(); return; }
                if (GameHUD.MapOpen) { GameHUD.MapOpen = false; return; }
                if (Open && actsPage) { actsPage = false; return; }
                if (Open && displayPage) { displayPage = false; return; }
                if (Open && networkPage) { if (!session.Back()) networkPage = false; return; }
                Show(!Open);
                if (Open) { displayPage = false; SyncDisplaySelection(); }
            }
        }

        public void ShowNetwork() { displayPage = actsPage = false; networkPage = true; Show(true); }

        public static void Show(bool open)
        {
            Open = open;
            if (open) { GameHUD.MapOpen = false; DevWheel.Cancel(); }
            Time.timeScale = open && !(session && session.Active) ? 0 : 1;
            AudioListener.pause = open && !(session && session.Active);
        }

        void OnGUI()
        {
            if (!Open) return;
            ScaleGUI();
            float sw = Screen.width / Scale, sh = Screen.height / Scale;
            GameHUD.DrawRect(new Rect(0, 0, sw, sh), Ui.Fade(Ui.Night, .66f));

            bool browser = networkPage && !displayPage && session.Browsing;
            bool acts = actsPage && !displayPage && !networkPage, dev = DevWheel.ToolsVisible && !session.Active;
            float mw = acts ? 620f : displayPage ? 460f : browser ? 800f : networkPage ? 440f : 420f, foot = networkPage || acts ? 0 : mw * .2f;
            float mh = acts ? 150f + (CedarRally.Campaign.Acts.Length + 1) / 2 * 46f : displayPage ? 512f : networkPage ? 590f : (session.Active ? 494f : 666f) + (CedarRally.Match.CanStart ? 46f : 0) + (dev ? 46f : 0);
            var modal = new Rect((sw - mw) * 0.5f, (sh - mh) * 0.5f, mw, mh);
            Ui.Sign(modal);
            // The skyline off the project's own billboard, along the bottom
            if (!skyline) skyline = Resources.Load<Texture2D>("Billboards/urban-renewal");
            if (skyline && foot > 0 && Event.current.type == EventType.Repaint)
                GUI.DrawTextureWithTexCoords(new Rect(modal.x, modal.yMax - foot, mw, foot), skyline, new Rect(0, .085f, 1, .345f));

            float x = modal.x + 28f, bw = mw - 56f, y = modal.y + 14f;
            Ui.Text(new Rect(x, y, bw, 50f), acts ? "Skip to an act" : displayPage ? "Display" : browser ? "Servers" : networkPage ? "Multiplayer" : "CRBoom", 44, Ui.Navy, TextAnchor.MiddleCenter, true);
            y += 60f;

            if (displayPage) { DrawDisplaySettings(x, bw, y); return; }
            if (acts) { DrawActs(x, bw, y); return; }
            if (networkPage)
            {
                var area = new Rect(x, y, bw, 440);
                Ui.Round(new Rect(x - 12, y - 8, bw + 24, 456), Ui.Navy, 6);
                if (browser) session.DrawBrowser(this, area);
                else session.Draw(area);
                if (MenuButton(new Rect(x, modal.yMax - 60, bw, 40), "Back", false) && !session.Back()) networkPage = false;
                return;
            }

            const float Step = 46f, Tall = 40f;
            float half = (bw - 8f) * .5f;
            Rect Left() => new Rect(x, y, half, Tall);
            Rect Right() => new Rect(x + half + 8f, y, half, Tall);
            Rect Whole() => new Rect(x, y, bw, Tall);

            if (MenuButton(Whole(), "Resume", true)) Show(false);
            y += Step;
            if (CedarRally.Match.CanStart)
            {
                if (MenuButton(Whole(), "Start a match", false)) { Show(false); CedarRally.Match.Begin(); }
                y += Step;
            }
            if (!session.Active)
            {
                if (CedarRally.Campaign.Active)
                {
                    if (MenuButton(Left(), "Restart mission", false)) CedarRally.Campaign.Begin(CedarRally.Campaign.Now);
                    if (MenuButton(Right(), "Leave campaign", false)) { CedarRally.Campaign.Leave(); Show(false); }
                }
                else if (CedarRally.Campaign.Saved == 0)
                {
                    if (MenuButton(Whole(), "Campaign", false)) CedarRally.Campaign.Begin(0);
                }
                else
                {
                    if (MenuButton(Left(), "Campaign  " + Ui.Calm(CedarRally.Campaign.Number(CedarRally.Campaign.Saved)), false)) CedarRally.Campaign.Begin(CedarRally.Campaign.Saved);
                    if (MenuButton(Right(), "From the start", false)) CedarRally.Campaign.Begin(0);
                }
                y += Step;
                if (MenuButton(Left(), "CamBot", false)) { CedarRally.Campaign.Leave(); CedarRally.CamBotRaid.StartFresh(); }
                if (MenuButton(Right(), "New city", false)) session.Solo();
                y += Step;
            }
            if (dev)
            {
                if (MenuButton(Whole(), "Skip to an act   F7", false)) actsPage = true;
                y += Step;
            }
            if (MenuButton(Left(), session.Active ? "Players" : "Multiplayer", false)) networkPage = true;
            if (MenuButton(Right(), "Map", false)) { Show(false); GameHUD.MapOpen = true; }
            y += Step + 4;

            if (!session.Active)
            {
                Ui.Text(new Rect(x, y, bw, 28f), "Rival developer", 22, Ui.Teal);
                y += 30;
                float third = (bw - 12f) / 3f;
                for (int i = 0; i < 3; i++)
                    if (MenuButton(new Rect(x + i * (third + 6f), y, third, 36f), Ui.Calm(CedarRally.BotSkill.Names[i]), CedarRally.BotSkill.Level == i))
                        CedarRally.BotSkill.Level = i;
                y += 50f;
            }

            if (MenuButton(Left(), "Display", false)) { SyncDisplaySelection(); displayPage = true; }
            if (MenuButton(Right(), "Time: " + AtmosphereController.CurrentPresetName.ToLowerInvariant(), false)) AtmosphereController.CyclePreset();
            y += Step;
            if (MenuButton(Left(), GameHUD.UseMph ? "Speed in mph" : "Speed in km/h", false)) GameHUD.UseMph = !GameHUD.UseMph;
            if (MenuButton(Right(), GameHUD.HudVisible ? "HUD on" : "HUD off", false)) GameHUD.HudVisible = !GameHUD.HudVisible;
            y += Step + 2;

            GameAudio.Volume = VolumeSlider(x, bw, y, "Sound", GameAudio.Volume);
            y += 40f;
            CedarRally.GameMusic.Volume = VolumeSlider(x, bw, y, "Music", CedarRally.GameMusic.Volume);
            y += 46f;
            if (MenuButton(Whole(), "Quit", false, true)) Application.Quit();
        }
        Texture2D skyline;

        float VolumeSlider(float x, float bw, float y, string label, float value)
        {
            Ui.Text(new Rect(x, y, 80f, 30f), label, 22, Ui.Teal);
            var track = new Rect(x + 84f, y, bw - 84f, 30f);
            Ui.Round(new Rect(track.x, y + 11f, track.width, 8f), Ui.Fade(Ui.River, .25f), 4);
            if (value > .01f) Ui.Round(new Rect(track.x, y + 11f, Mathf.Max(8, track.width * value), 8f), Ui.River, 4);
            Ui.Dot(track.x + 9 + (track.width - 18) * value, y + 15f, Ui.Cream, 8, Ui.Navy);
            return GUI.HorizontalSlider(track, value, 0f, 1f, GUIStyle.none, GUIStyle.none);
        }

        // Down the left side, then down the right
        void DrawActs(float x, float bw, float y)
        {
            var list = CedarRally.Campaign.Acts;
            int rows = (list.Length + 1) / 2;
            float half = (bw - 8f) * .5f;
            for (int i = 0; i < list.Length; i++)
                if (MenuButton(new Rect(x + i / rows * (half + 8f), y + i % rows * 46f, half, 40f), $"{i + 1}   {list[i].name}", false))
                {
                    actsPage = false;
                    CedarRally.Campaign.Jump(list[i].act);
                }
            if (MenuButton(new Rect(x, y + rows * 46f + 6f, bw, 40f), "Back", false)) actsPage = false;
        }

        void DrawDisplaySettings(float x, float bw, float y)
        {
            float each = (bw - 6f) / 2f;
            for (int i = 0; i < ModeLabels.Length; i++)
                if (MenuButton(new Rect(x + i * (each + 6f), y, each, 40f), ModeLabels[i], selModeIdx == i)) selModeIdx = i;
            y += 58f;

            Ui.Text(new Rect(x, y, bw, 26f), "Resolution", 22, Ui.Teal);
            y += 30f;
            const float Arrow = 44f;
            if (MenuButton(new Rect(x, y, Arrow, 40f), "<", false)) selResIdx = (selResIdx - 1 + resolutions.Count) % resolutions.Count;
            var pick = resolutions[Mathf.Clamp(selResIdx, 0, resolutions.Count - 1)];
            Ui.Text(new Rect(x + Arrow, y, bw - Arrow * 2, 40f), $"{pick.x} × {pick.y}", 27, Ui.Navy, TextAnchor.MiddleCenter, true);
            if (MenuButton(new Rect(x + bw - Arrow, y, Arrow, 40f), ">", false)) selResIdx = (selResIdx + 1) % resolutions.Count;
            y += 54f;

            Ui.Text(new Rect(x, y, bw, 26f), "Graphics", 22, Ui.Teal);
            y += 30f;
            float qw = (bw - 18f) / 4f;
            for (int i = 0; i < GraphicsPreset.Labels.Length; i++)
                if (MenuButton(new Rect(x + i * (qw + 6f), y, qw, 40f), Ui.Calm(GraphicsPreset.Labels[i]), selQuality == i)) selQuality = i;
            y += 54f;

            if (MenuButton(new Rect(x, y, bw, 40f), selVsync ? "VSync on" : "VSync off", false)) selVsync = !selVsync;
            y += 54f;

            float half = (bw - 8f) * 0.5f;
            if (MenuButton(new Rect(x, y, half, 42f), "Apply", true)) ApplyDisplay();
            if (MenuButton(new Rect(x + half + 8f, y, half, 42f), "Back", false)) displayPage = false;
        }

        internal bool MenuButton(Rect r, string text, bool primary, bool danger = false)
        {
            bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
            Ui.Round(r, primary ? Color.Lerp(Ui.Sun, Color.white, hover ? .3f : 0) : hover ? danger ? Ui.Red : Ui.River : Color.Lerp(Ui.Cream, Ui.River, .16f), 5);
            Ui.Text(r, text, 24, hover && !primary ? Ui.Cream : danger ? Ui.Red : Ui.Navy, TextAnchor.MiddleCenter, true);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }
    }
}
