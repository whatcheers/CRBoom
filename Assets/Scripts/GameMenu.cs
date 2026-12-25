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
        static float Scale => Mathf.Max(1f, Screen.height / 900f);

        static readonly Color ColGlass  = new Color(0.045f, 0.060f, 0.088f, 0.94f);
        static readonly Color ColBorder = new Color(0.45f,  0.54f,  0.66f,  0.30f);
        static readonly Color ColAmber  = new Color(0.96f,  0.65f,  0.14f,  1.00f);
        static readonly Color ColText   = new Color(0.95f,  0.96f,  0.98f,  1.00f);
        static readonly Color ColMuted  = new Color(0.64f,  0.71f,  0.80f,  1.00f);

        Font uiFont;
        GUIStyle sBrand, sSub, sBtnText, sLabel, sValue, sResText;
        bool stylesReady;

        // Display settings state
        bool displayPage;
        bool networkPage;
        static CedarRally.SessionManager session;
        List<Vector2Int> resolutions = new List<Vector2Int>();
        int selResIdx;
        int selModeIdx; // 0 = Fullscreen, 1 = Borderless, 2 = Windowed
        bool selVsync;
        int selQuality;
        static readonly FullScreenMode[] Modes = { FullScreenMode.ExclusiveFullScreen, FullScreenMode.FullScreenWindow, FullScreenMode.Windowed };
        static readonly string[] ModeLabels = { "FULLSCREEN", "BORDERLESS", "WINDOWED" };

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
            uiFont = null; // use Unity built-in LegacyRuntime font (guaranteed crisp in standalone builds)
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
                int m = Mathf.Clamp(PlayerPrefs.GetInt(PrefMode, 1), 0, Modes.Length - 1);
                bool vs = PlayerPrefs.GetInt(PrefVsync, QualitySettings.vSyncCount > 0 ? 1 : 0) != 0;
                QualitySettings.vSyncCount = vs ? 1 : 0;
                if (!Application.isBatchMode) Screen.SetResolution(w, h, Modes[m]);   // a test run must not take over the screen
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
            selModeIdx = Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen ? 0
                       : Screen.fullScreenMode == FullScreenMode.Windowed ? 2 : 1;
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
            PlayerPrefs.SetInt(PrefMode, selModeIdx);
            PlayerPrefs.SetInt(PrefVsync, selVsync ? 1 : 0);
            PlayerPrefs.Save();
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Return) && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            {
                bool toWindowed = Screen.fullScreenMode != FullScreenMode.Windowed;
                selModeIdx = toWindowed ? 2 : 1;
                if (toWindowed)
                    Screen.SetResolution(Mathf.Min(Screen.width, 1600), Mathf.Min(Screen.height, 900), FullScreenMode.Windowed);
                else
                    Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
                SyncDisplaySelection();
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (DevWheel.Open) { DevWheel.Cancel(); return; }
                if (GameHUD.MapOpen) { GameHUD.MapOpen = false; return; }
                if (Open && displayPage) { displayPage = false; return; }
                if (Open && networkPage) { if (!session.Back()) networkPage = false; return; }
                Show(!Open);
                if (Open) { displayPage = false; SyncDisplaySelection(); }
            }
        }

        public void ShowNetwork() { displayPage = false; networkPage = true; Show(true); }

        public static void Show(bool open)
        {
            Open = open;
            if (open) { GameHUD.MapOpen = false; DevWheel.Cancel(); }
            Time.timeScale = open && !(session && session.Active) ? 0 : 1;
            AudioListener.pause = open && !(session && session.Active);
        }

        void EnsureStyles()
        {
            if (stylesReady) return;
            stylesReady = true;
            Font f = uiFont ? uiFont : GUI.skin.font;

            GUIStyle Make(int sz, FontStyle st, Color c, TextAnchor al) => new GUIStyle(GUI.skin.label)
            {
                font = f, fontSize = sz, fontStyle = st, alignment = al, richText = true,
                padding = new RectOffset(0, 0, 0, 0), normal = { textColor = c }
            };
            sBrand   = Make(26, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);
            sSub     = Make(11, FontStyle.Normal, ColMuted, TextAnchor.MiddleCenter);
            sBtnText = Make(14, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);
            sLabel   = Make(12, FontStyle.Bold,   ColMuted, TextAnchor.MiddleLeft);
            sValue   = Make(12, FontStyle.Bold,   ColAmber, TextAnchor.MiddleRight);
            sResText = Make(14, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);
        }

        void OnGUI()
        {
            if (!Open) return;
            EnsureStyles();
            ScaleGUI();
            float sw = Screen.width / Scale, sh = Screen.height / Scale;

            // Dimmed backdrop
            GameHUD.DrawRect(new Rect(0, 0, sw, sh), new Color(0.02f, 0.03f, 0.05f, 0.72f));

            bool browser = networkPage && !displayPage && session.Browsing;
            float mw = displayPage ? 380f : browser ? 760f : 330f, mh = displayPage ? 418f : networkPage || session.Active ? 620f : 758f;
            var modal = new Rect((sw - mw) * 0.5f, (sh - mh) * 0.5f, mw, mh);
            GameHUD.DrawRect(modal, ColGlass);
            GameHUD.DrawOutline(modal, ColBorder, 1f);
            GameHUD.DrawRect(new Rect(modal.x, modal.y, modal.width, 3f), ColAmber);

            float x = modal.x + 24f, bw = mw - 48f, y = modal.y + 18f;

            // Header
            GUI.Label(new Rect(x, y, bw, 32f), "CR<color=#F5A623>BOOM</color>", sBrand);
            y += 30f;
            GUI.Label(new Rect(modal.x + 4f, y, mw - 8f, 16f), displayPage ? "DISPLAY & VIDEO SETTINGS" : browser ? "SERVER BROWSER" : Tagline, sSub);
            y += 28f;
            GameHUD.DrawRect(new Rect(x, y, bw, 1f), ColBorder);
            y += 14f;

            if (displayPage)
            {
                DrawDisplaySettings(x, bw, y);
                return;
            }

            if (networkPage)
            {
                if (browser) session.DrawBrowser(this, new Rect(x, y, bw, 410));
                else session.Draw(new Rect(x, y, bw, 410));
                if (MenuButton(new Rect(x, y + 416, bw, 38), "BACK", false) && !session.Back()) networkPage = false;
                return;
            }
            // Primary actions
            if (MenuButton(new Rect(x, y, bw, 40f), "RESUME", true)) Show(false);
            y += 48f;
            if (MenuButton(new Rect(x, y, bw, 38f), session.Active ? "PLAYERS & SESSION" : "MULTIPLAYER", false)) networkPage = true;
            y += 46f;
            if (MenuButton(new Rect(x, y, bw, 38f), CedarRally.SessionManager.AllowTravel ? "FAST TRAVEL MAP  (M)" : "MAP  (M)", false)) { Show(false); GameHUD.MapOpen = true; }
            y += 46f;
            if (MenuButton(new Rect(x, y, bw, 38f), "DISPLAY SETTINGS", false)) { SyncDisplaySelection(); displayPage = true; }
            y += 46f;
            if (!session.Active)
            {
                if (MenuButton(new Rect(x, y, bw, 38f), "NEW GAME  (FRESH CITY)", false)) session.Solo();
                y += 46f;
                if (MenuButton(new Rect(x, y, bw, 38f), "CAMBOT", false)) { CedarRally.Campaign.Leave(); CedarRally.CamBotRaid.StartFresh(); }
                y += 46f;
                float half = (bw - 8f) * .5f;
                var left = new Rect(x, y, half, 38f);
                var right = new Rect(x + half + 8f, y, half, 38f);
                if (CedarRally.Campaign.Active)
                {
                    if (MenuButton(left, "RESTART MISSION", false)) CedarRally.Campaign.Begin(CedarRally.Campaign.Now);
                    if (MenuButton(right, "LEAVE CAMPAIGN", false)) { CedarRally.Campaign.Leave(); Show(false); }
                }
                else if (CedarRally.Campaign.Saved == 0)
                {
                    if (MenuButton(new Rect(x, y, bw, 38f), "CAMPAIGN", false)) CedarRally.Campaign.Begin(0);
                }
                else
                {
                    if (MenuButton(left, $"CAMPAIGN  {CedarRally.Campaign.Number(CedarRally.Campaign.Saved)}", false)) CedarRally.Campaign.Begin(CedarRally.Campaign.Saved);
                    if (MenuButton(right, "FROM THE START", false)) CedarRally.Campaign.Begin(0);
                }
            }
            y += 50f;
            if (!session.Active)
            {
                GUI.Label(new Rect(x, y - 2f, bw, 18f), "RIVAL DEVELOPER", sLabel);
                float third = (bw - 12f) / 3f;
                for (int i = 0; i < 3; i++)
                    if (MenuButton(new Rect(x + i * (third + 6f), y + 20f, third, 30f), CedarRally.BotSkill.Names[i], CedarRally.BotSkill.Level == i))
                        CedarRally.BotSkill.Level = i;
                y += 62f;
            }

            // Settings divider
            GameHUD.DrawRect(new Rect(x, y, bw, 1f), ColBorder);
            y += 12f;

            // Speed units toggle + HUD toggle
            float halfW = (bw - 8f) * 0.5f;
            if (MenuButton(new Rect(x, y, halfW, 32f), GameHUD.UseMph ? "UNITS: MPH" : "UNITS: KM/H", false))
                GameHUD.UseMph = !GameHUD.UseMph;
            if (MenuButton(new Rect(x + halfW + 8f, y, halfW, 32f), GameHUD.HudVisible ? "HUD: ON" : "HUD: OFF", false))
                GameHUD.HudVisible = !GameHUD.HudVisible;
            y += 40f;

            // Real Cedar Rapids Time-of-Day lighting preset selector
            if (MenuButton(new Rect(x, y, bw, 32f), $"TIME OF DAY:  {AtmosphereController.CurrentPresetName}  (F6)", false))
                AtmosphereController.CyclePreset();
            y += 42f;

            // Volume sliders
            GameAudio.Volume = VolumeSlider(x, bw, y, "MASTER VOLUME", GameAudio.Volume);
            y += 54f;
            CedarRally.GameMusic.Volume = VolumeSlider(x, bw, y, "MUSIC", CedarRally.GameMusic.Volume);
            y += 54f;

            // Quit button
            if (MenuButton(new Rect(x, y, bw, 38f), "QUIT TO DESKTOP", false, true)) Application.Quit();
        }

        float VolumeSlider(float x, float bw, float y, string label, float value)
        {
            GUI.Label(new Rect(x, y, bw * 0.6f, 18f), label, sLabel);
            GUI.Label(new Rect(x + bw * 0.6f, y, bw * 0.4f, 18f), $"{value * 100f:0}%", sValue);
            y += 22f;
            var track = new Rect(x, y + 6f, bw, 6f);
            GameHUD.DrawRect(track, new Color(0.14f, 0.18f, 0.24f, 1f));
            GameHUD.DrawRect(new Rect(track.x, track.y, track.width * value, track.height), ColAmber);
            float knobX = track.x + track.width * value;
            GameHUD.DrawRect(new Rect(knobX - 5f, y + 1f, 10f, 16f), Color.white);
            return GUI.HorizontalSlider(new Rect(x, y, bw, 18f), value, 0f, 1f, GUIStyle.none, GUIStyle.none);
        }

        void DrawDisplaySettings(float x, float bw, float y)
        {
            // Window mode selector (3 buttons)
            GUI.Label(new Rect(x, y, bw, 18f), "DISPLAY MODE  (ALT+ENTER)", sLabel);
            y += 22f;
            float mw3 = (bw - 12f) / 3f;
            for (int i = 0; i < 3; i++)
            {
                if (MenuButton(new Rect(x + i * (mw3 + 6f), y, mw3, 34f), ModeLabels[i], selModeIdx == i))
                    selModeIdx = i;
            }
            y += 46f;

            // Resolution selector (< 1920 x 1080 >)
            GUI.Label(new Rect(x, y, bw * 0.55f, 18f), "RESOLUTION", sLabel);
            GUI.Label(new Rect(x + bw * 0.55f, y, bw * 0.45f, 18f), $"NOW {Screen.width}×{Screen.height}", sValue);
            y += 22f;
            float arrowW = 40f;
            if (MenuButton(new Rect(x, y, arrowW, 34f), "<", false))
                selResIdx = (selResIdx - 1 + resolutions.Count) % resolutions.Count;
            var resBox = new Rect(x + arrowW + 6f, y, bw - (arrowW + 6f) * 2f, 34f);
            GameHUD.DrawRect(resBox, new Color(0.08f, 0.11f, 0.16f, 0.95f));
            GameHUD.DrawOutline(resBox, ColBorder, 1f);
            var curSel = resolutions[Mathf.Clamp(selResIdx, 0, resolutions.Count - 1)];
            GUI.Label(resBox, $"{curSel.x} × {curSel.y}", sResText);
            if (MenuButton(new Rect(x + bw - arrowW, y, arrowW, 34f), ">", false))
                selResIdx = (selResIdx + 1) % resolutions.Count;
            y += 46f;

            // Graphics quality
            GUI.Label(new Rect(x, y, bw, 18f), "GRAPHICS QUALITY", sLabel);
            y += 22f;
            float qw = (bw - 18f) / 4f;
            for (int i = 0; i < GraphicsPreset.Labels.Length; i++)
                if (MenuButton(new Rect(x + i * (qw + 6f), y, qw, 34f), GraphicsPreset.Labels[i], selQuality == i))
                    selQuality = i;
            y += 46f;

            // VSync toggle
            if (MenuButton(new Rect(x, y, bw, 34f), selVsync ? "VSYNC:  ON" : "VSYNC:  OFF", false))
                selVsync = !selVsync;
            y += 48f;

            // Apply / Back buttons
            float halfW = (bw - 8f) * 0.5f;
            if (MenuButton(new Rect(x, y, halfW, 38f), "APPLY", true))
                ApplyDisplay();
            if (MenuButton(new Rect(x + halfW + 8f, y, halfW, 38f), "BACK", false))
                displayPage = false;
        }

        internal bool MenuButton(Rect r, string text, bool primary, bool danger = false)
        {
            bool hover = r.Contains(Event.current.mousePosition);
            Color bg = primary
                ? (hover ? new Color(0.98f, 0.70f, 0.22f, 1f) : ColAmber)
                : danger
                ? (hover ? new Color(0.55f, 0.14f, 0.14f, 0.95f) : new Color(0.24f, 0.08f, 0.09f, 0.90f))
                : (hover ? new Color(0.16f, 0.21f, 0.29f, 0.95f) : new Color(0.09f, 0.12f, 0.18f, 0.92f));
            Color border = primary ? ColAmber : (danger && hover ? new Color(0.95f, 0.3f, 0.3f, 1f) : (hover ? ColAmber : ColBorder));

            GameHUD.DrawRect(r, bg);
            GameHUD.DrawOutline(r, border, 1f);
            var old = sBtnText.normal.textColor;
            sBtnText.normal.textColor = primary ? new Color(0.05f, 0.06f, 0.08f, 1f) : ColText;
            GUI.Label(r, text, sBtnText);
            sBtnText.normal.textColor = old;
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }
    }
}
