using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// Manages the live 3D Title Screen, streamlined in-game Pause Menu (Esc),
    /// tabbed Settings submenu, Multiplayer browser/session modal, and Dev Acts modal.
    /// Auto-creates itself on scene load.
    /// </summary>
    public partial class GameMenu : MonoBehaviour
    {
        public static bool OnTitle { get; private set; }
        public static bool Open => OnTitle || paused;
        internal static bool ShowingTitleCard => OnTitle && instance && instance.page == Page.Main;
        public const string Tagline = "IOWA'S MOST AMBITIOUS URBAN RENEWAL PROJECT";

        /// <summary>Makes on-screen text the same size on every monitor.</summary>
        public static float ScaleGUI()
        {
            GUI.matrix = Matrix4x4.Scale(Vector3.one * Scale);
            return Scale;
        }
        internal static float Scale => Mathf.Max(1f, Screen.height / 900f);

        enum Page { Main, Settings, Multiplayer, Acts }

        static readonly string[] BypassTitleFlags =
        {
            "-noTitle", "-dirtTest", "-summitTest", "-avatarCheck", "-reducedMapCheck", "-wave4Check",
            "-crHost", "-crJoin", "-crSteamHost", "-crSteamJoin", "-crBrowse", "-crBrowseJoin",
            "-crExercise", "-crDriveExercise", "-crCombatExercise", "-crLateJoinExercise",
            "-crStressExercise", "-crHeavyExercise"
        };

        static GameMenu instance;
        static CedarRally.SessionManager session;
        static bool paused;

        Page page = Page.Main;
        TitleCamera titleCamera;
        Texture2D skyline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            OnTitle = false;
            paused = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            DontDestroyOnLoad(new GameObject("Game Menu").AddComponent<GameMenu>().gameObject);
        }

        void Awake()
        {
            instance = this;
            session = gameObject.AddComponent<CedarRally.SessionManager>();
            titleCamera = gameObject.AddComponent<TitleCamera>();
            BuildResolutionList();
            LoadSavedDisplay();
            if (ShouldStartOnTitle()) EnterTitleImmediate(false);
        }

        static bool ShouldStartOnTitle()
        {
            if (Application.isBatchMode) return false;
            if (SceneManager.GetActiveScene().name != "DowntownWalk") return false;
            if (CedarRally.SteamLobbyManager.StartupLobbyId != 0) return false;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                for (int j = 0; j < BypassTitleFlags.Length; j++)
                {
                    if (string.Equals(args[i], BypassTitleFlags[j], StringComparison.OrdinalIgnoreCase))
                        return false;
                }
            }
            return true;
        }

        static void ApplyTimeAndAudio()
        {
            if (OnTitle)
            {
                Time.timeScale = 1f;
                AudioListener.pause = false;
                return;
            }
            bool freeze = paused && !(session && session.Active);
            Time.timeScale = freeze ? 0f : 1f;
            AudioListener.pause = freeze;
        }

        public static void Show(bool open)
        {
            paused = open;
            if (!open) OnTitle = false;
            if (instance) instance.page = Page.Main;
            if (open) { GameHUD.MapOpen = false; DevWheel.Cancel(); }
            ApplyTimeAndAudio();
        }

        public static void EnterTitleImmediate(bool openMultiplayer = false)
        {
            OnTitle = true;
            paused = false;
            GameHUD.MapOpen = false;
            DevWheel.Cancel();
            if (instance)
            {
                instance.page = openMultiplayer ? Page.Multiplayer : Page.Main;
                instance.SyncDisplaySelection();
                instance.titleCamera?.SnapOn();
            }
            ApplyTimeAndAudio();
        }

        public static void ReturnToTitle()
        {
            CedarRally.Campaign.Leave();
            CedarRally.CamBotRaid.End();
            CedarRally.Match.Leave();
            if (session) session.ReturnToTitle();
            else EnterTitleImmediate(false);
        }

        public void ShowNetwork()
        {
            page = Page.Multiplayer;
            if (!OnTitle)
            {
                Show(true);
                page = Page.Multiplayer;
            }
        }

        void StartMatchFromTitle()
        {
            if (titleCamera) titleCamera.SnapOff();
            Show(false);
            if (CedarRally.Match.CanStart) CedarRally.Match.Begin();
            else StartCoroutine(StartMatchWhenReady());
        }

        IEnumerator StartMatchWhenReady()
        {
            for (int i = 0; i < 10; i++)
            {
                if (CedarRally.Match.CanStart)
                {
                    CedarRally.Match.Begin();
                    yield break;
                }
                yield return null;
            }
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
                if (OnTitle)
                {
                    page = page == Page.Acts ? Page.Main : Page.Acts;
                }
                else
                {
                    bool leave = paused && page == Page.Acts;
                    Show(!leave);
                    page = leave ? Page.Main : Page.Acts;
                }
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (DevWheel.Open) { DevWheel.Cancel(); return; }
                if (GameHUD.MapOpen) { GameHUD.MapOpen = false; return; }
                if (OnTitle)
                {
                    if (page == Page.Multiplayer) { if (!session.Back()) page = Page.Main; return; }
                    if (page == Page.Settings) { PlayerPrefs.Save(); page = Page.Main; return; }
                    if (page == Page.Acts) { page = Page.Main; return; }
                    return;
                }
                if (paused && page == Page.Acts) { page = Page.Main; return; }
                if (paused && page == Page.Settings) { PlayerPrefs.Save(); page = Page.Main; return; }
                if (paused && page == Page.Multiplayer) { if (!session.Back()) page = Page.Main; return; }
                Show(!paused);
                if (paused) SyncDisplaySelection();
            }
        }

        void OnGUI()
        {
            if (!Open) return;
            ScaleGUI();
            float sw = Screen.width / Scale, sh = Screen.height / Scale;

            if (OnTitle)
            {
                DrawTitleScreen(sw, sh);
                return;
            }

            GameHUD.DrawRect(new Rect(0, 0, sw, sh), Ui.Fade(Ui.Night, .66f));
            switch (page)
            {
                case Page.Settings: DrawSettings(sw, sh); break;
                case Page.Multiplayer: DrawMultiplayer(sw, sh); break;
                case Page.Acts: DrawActsModal(sw, sh); break;
                default: DrawPauseMenu(sw, sh); break;
            }
        }

        void DrawPauseMenu(float sw, float sh)
        {
            bool dev = DevWheel.ToolsVisible && !session.Active;
            bool online = session.Active;
            string modeLabel = online ? "Multiplayer"
                : CedarRally.Campaign.Active ? "Campaign  ·  " + CedarRally.Campaign.StageLabel(CedarRally.Campaign.Now)
                : CedarRally.CamBotRaid.Active ? "CamBot Raid"
                : CedarRally.Match.Active ? "5-Minute Match"
                : "Free Play";

            const float mw = 424f, Step = 46f, Tall = 40f;
            float foot = mw * .20f;
            int rows = 5 + (dev ? 1 : 0);
            float mh = 98f + rows * Step + 4f + 16f + foot;
            var modal = new Rect((sw - mw) * 0.5f, (sh - mh) * 0.5f, mw, mh);
            Ui.Sign(modal);
            DrawSkylineFooter(modal, foot);

            float x = modal.x + 28f, bw = mw - 56f, y = modal.y + 14f;
            Ui.Text(new Rect(x, y, bw, 46f), "CRBoom", 42, Ui.Navy, TextAnchor.MiddleCenter, true);
            y += 44f;
            Ui.Text(new Rect(x, y, bw, 24f), modeLabel, 20, Ui.Teal, TextAnchor.MiddleCenter);
            y += 28f;
            GameHUD.DrawRect(new Rect(x, y, bw, 2f), Ui.Fade(Ui.River, .22f));
            y += 12f;

            float half = (bw - 8f) * .5f;
            Rect Left() => new Rect(x, y, half, Tall);
            Rect Right() => new Rect(x + half + 8f, y, half, Tall);
            Rect Whole() => new Rect(x, y, bw, Tall);

            if (MenuButton(Whole(), "Resume", true)) Show(false);
            y += Step;

            if (online)
            {
                if (CedarRally.Match.CanStart)
                {
                    if (MenuButton(Left(), "Players & Session", false)) page = Page.Multiplayer;
                    if (MenuButton(Right(), "Start match", false)) { Show(false); CedarRally.Match.Begin(); }
                }
                else
                {
                    if (MenuButton(Whole(), "Players & Session", false)) page = Page.Multiplayer;
                }
            }
            else if (CedarRally.Campaign.Active)
            {
                if (MenuButton(Left(), "Restart mission", false)) CedarRally.Campaign.Begin(CedarRally.Campaign.Now);
                if (MenuButton(Right(), "Exit to Free Play", false)) { CedarRally.Campaign.Leave(); Show(false); }
            }
            else if (CedarRally.CamBotRaid.Active)
            {
                if (MenuButton(Left(), "Restart raid", false)) { Show(false); CedarRally.CamBotRaid.StartFresh(); }
                if (MenuButton(Right(), "Exit to Free Play", false)) { CedarRally.CamBotRaid.End(); Show(false); }
            }
            else if (CedarRally.Match.Active)
            {
                if (MenuButton(Left(), "Restart match", false)) { CedarRally.Match.Restart(); Show(false); }
                if (MenuButton(Right(), "Exit to Free Play", false)) { CedarRally.Match.Leave(); Show(false); }
            }
            else
            {
                if (CedarRally.Match.CanStart)
                {
                    if (MenuButton(Left(), "5-Minute Match", false)) { Show(false); CedarRally.Match.Begin(); }
                    if (MenuButton(Right(), "Reset city", false)) session.Solo();
                }
                else
                {
                    if (MenuButton(Whole(), "Reset city", false)) session.Solo();
                }
            }
            y += Step;

            if (MenuButton(Left(), "Map", false)) { Show(false); GameHUD.MapOpen = true; }
            if (MenuButton(Right(), "Settings", false)) { SyncDisplaySelection(); page = Page.Settings; }
            y += Step;

            if (dev)
            {
                if (MenuButton(Whole(), "Skip to an act   F7", false)) page = Page.Acts;
                y += Step;
            }

            if (MenuButton(Whole(), "Return to Title", false)) ReturnToTitle();
            y += Step + 4f;

            if (MenuButton(Whole(), "Quit", false, true)) Application.Quit();
        }

        void DrawMultiplayer(float sw, float sh)
        {
            bool browser = session.Browsing;
            float mw = browser ? 800f : 440f;
            float mh = 590f;
            var modal = new Rect((sw - mw) * 0.5f, (sh - mh) * 0.5f, mw, mh);
            Ui.Sign(modal);

            float x = modal.x + 28f, bw = mw - 56f, y = modal.y + 14f;
            Ui.Text(new Rect(x, y, bw, 50f), browser ? "Servers" : "Multiplayer", 44, Ui.Navy, TextAnchor.MiddleCenter, true);
            y += 60f;

            var area = new Rect(x, y, bw, 440f);
            Ui.Round(new Rect(x - 12f, y - 8f, bw + 24f, 456f), Ui.Navy, 6);
            if (browser) session.DrawBrowser(this, area);
            else session.Draw(area);
            if (MenuButton(new Rect(x, modal.yMax - 60f, bw, 40f), "Back", false) && !session.Back()) page = Page.Main;
        }

        void DrawActsModal(float sw, float sh)
        {
            var list = CedarRally.Campaign.Acts;
            int rows = (list.Length + 1) / 2;
            const float mw = 620f;
            float mh = 150f + rows * 46f;
            var modal = new Rect((sw - mw) * 0.5f, (sh - mh) * 0.5f, mw, mh);
            Ui.Sign(modal);

            float x = modal.x + 28f, bw = mw - 56f, y = modal.y + 14f;
            Ui.Text(new Rect(x, y, bw, 50f), "Skip to an act", 44, Ui.Navy, TextAnchor.MiddleCenter, true);
            y += 60f;

            float half = (bw - 8f) * .5f;
            for (int i = 0; i < list.Length; i++)
            {
                if (MenuButton(new Rect(x + i / rows * (half + 8f), y + i % rows * 46f, half, 40f), $"{i + 1}   {list[i].name}", false))
                {
                    if (titleCamera) titleCamera.SnapOff();
                    page = Page.Main;
                    Show(false);
                    CedarRally.Campaign.Jump(list[i].act);
                }
            }
            if (MenuButton(new Rect(x, y + rows * 46f + 6f, bw, 40f), "Back", false)) page = Page.Main;
        }

        void DrawSkylineFooter(Rect modal, float foot)
        {
            if (!skyline) skyline = Resources.Load<Texture2D>("Billboards/urban-renewal");
            if (skyline && foot > 0f && Event.current.type == EventType.Repaint)
                GUI.DrawTextureWithTexCoords(new Rect(modal.x, modal.yMax - foot, modal.width, foot), skyline, new Rect(0f, .085f, 1f, .345f));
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
