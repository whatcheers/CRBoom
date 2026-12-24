using System;
using System.Collections.Generic;
using CedarRally;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// Modern tactical/arcade HUD for CRBoom:
    ///   - Top-center scrolling heading compass + district/landmark readout
    ///   - Top-left avatar launch height & distance meter + per-game high scores
    ///   - Top-right live Cedar Rapids GIS minimap (M toggles full map + click-to-teleport fast travel)
    ///   - Bottom-right contextual weapon loadout (RPG-7 / C4) OR Rally Car speedometer/tachometer/gear cluster
    ///   - Center dynamic reticle (RPG zoom-responsive reticle + C4 bracket reticle) & sleek keycap prompts
    ///   - Bottom-left compact control hints (H expands full keybind sheet, F9 toggles HUD visibility)
    /// Auto-creates itself on scene load via RuntimeInitializeOnLoadMethod.
    /// </summary>
    public partial class GameHUD : MonoBehaviour
    {
        public static GameHUD Instance { get; private set; }
        public static bool HudVisible { get; set; } = true;
        public static bool UseMph { get; set; } = true;
        public static bool MapOpen { get; set; }
        public static bool HelpOpen { get; set; }
        public static bool BlocksGameplay => MapOpen || DevWheel.Open || MatchOverview.Active || Campaign.Watching;

        // Bounds of the source GIS texture, including the area beyond the reduced scene.
        const float TileH = 804.672f;
        static readonly Rect GisBounds = Rect.MinMaxRect(-3f * TileH, -3f * TileH, 3f * TileH, TileH);
        static Rect MapBounds => PlayableArea.Active ? PlayableArea.ReducedBounds : GisBounds;
        const float MinimapSpanM = 680f;

        static Rect MapUVs(Rect world) => new Rect(
            (world.xMin - GisBounds.xMin) / GisBounds.width,
            (world.yMin - GisBounds.yMin) / GisBounds.height,
            world.width / GisBounds.width, world.height / GisBounds.height);

        static Vector3 MapPosition(Player player) =>
            player.Flying && player.fly ? player.fly.transform.position : player.Position;

        public struct Landmark
        {
            public string Name;
            public string District;
            public Vector2 XZ;
            public float Yaw;
            public Landmark(string name, string district, float x, float z, float yaw)
            { Name = name; District = district; XZ = new Vector2(x, z); Yaw = yaw; }
        }

        public static readonly Landmark[] Landmarks =
        {
            new Landmark("Alliant Tower",            "Downtown",      -20f,   -25f, 320f),
            new Landmark("Mays Island / Vets Mem.",  "Downtown",     -175f,  -145f, 195f),
            new Landmark("Quaker Oats Plant",        "Downtown N",    -225f,   402f, 139f),
            new Landmark("Mercy Medical Center",     "MedQuarter",    1120f,   177f, 141f),
            new Landmark("St. Luke's Hospital",      "MedQuarter",   676f,   760f, 305f),
            new Landmark("Wellington Heights",       "East Side",    1580f,   120f,  45f),
            new Landmark("I-380 South Overpass",     "I-380",        -218f, -1300f,   0f),
            new Landmark("African American Museum",  "NewBo", 652f,  -888f,  46f),
            new Landmark("Czech & Slovak Museum",    "Czech Village", 615f, -1210f, 225f),
            new Landmark("St. Ludmila Church",       "SW Side",      288f, -2186f,   0f),
            new Landmark("Kernels Vets Stadium",     "Southwest",   -1567f,  -992f, 320f),
            new Landmark("ImOn Ice / Kingston",      "Southwest",   -1715f, -1225f, 350f),
            new Landmark("Roosevelt School",         "West Side",   -1820f,  -175f, 350f),
            new Landmark("Mount Trashmore",          "Southeast",    1390f, -1380f, 145f),
        };

        // Palette
        static readonly Color ColGlass      = new Color(0.055f, 0.075f, 0.105f, 0.82f);
        static readonly Color ColGlassDark  = new Color(0.035f, 0.048f, 0.070f, 0.92f);
        static readonly Color ColBorder     = new Color(0.45f,  0.54f,  0.66f,  0.26f);
        static readonly Color ColAmber      = new Color(0.96f,  0.65f,  0.14f,  1.00f);
        static readonly Color ColOrange     = new Color(1.00f,  0.42f,  0.17f,  1.00f);
        static readonly Color ColTeal       = new Color(0.22f,  0.85f,  0.75f,  1.00f);
        static readonly Color ColGreen      = new Color(0.32f,  0.86f,  0.46f,  1.00f);
        static readonly Color ColRed        = new Color(0.95f,  0.25f,  0.24f,  1.00f);
        static readonly Color ColText       = new Color(0.95f,  0.96f,  0.98f,  1.00f);
        static readonly Color ColMuted      = new Color(0.72f,  0.79f,  0.87f,  1.00f);
        static readonly Color ColKeyBg      = new Color(0.16f,  0.21f,  0.28f,  0.95f);

        Texture2D mapTex;
        Texture2D arrowTex;
        Texture2D diamondTex;
        Texture2D circleTex;
        Texture2D cardTex;
        Texture2D keyTex;

        Font uiFont;
        GUIStyle sTitle, sBody, sSmall, sTiny, sBold, sBoldRight, sCenter, sCenterBold, sStat, sStatRight, sBigNum, sGear, sKey, sBtn, sBtnActive;
        bool stylesReady;
        bool travelFailed;
        float reticleSpread = 16f;
        readonly LaunchMeter launchMeter = new LaunchMeter();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            MapOpen = false;
            HelpOpen = false;
            if (Instance) return;
            var go = new GameObject("Game HUD");
            Instance = go.AddComponent<GameHUD>();
            Instance.useGUILayout = false;                                        // everything is placed by hand
            DontDestroyOnLoad(go);
            SceneManager.sceneLoaded += (_, __) => { MapOpen = false; HelpOpen = false; if (Instance) { Instance.launchMeter.Reset(); Instance.run.Reset(); } };
        }

        void Awake()
        {
            mapTex = Resources.Load<Texture2D>("UI/cedar_rapids_map");
            if (mapTex) mapTex.wrapMode = TextureWrapMode.Clamp;
            arrowTex = BuildArrowTexture(32);
            diamondTex = BuildDiamondTexture(16);
            circleTex = BuildCircleTexture(16);
            run.Load();
            uiFont = null; // use Unity built-in LegacyRuntime font (guaranteed crisp in standalone builds)
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9) && !DevWheel.Open) HudVisible = !HudVisible;
            if (Input.GetKeyDown(KeyCode.H) && !GameMenu.Open && !DevWheel.Open) HelpOpen = !HelpOpen;
            if (Input.GetKeyDown(KeyCode.M) && !GameMenu.Open && !DevWheel.Open)
            {
                MapOpen = !MapOpen;
                if (MapOpen) HelpOpen = false;
            }
            // Smooth reticle tightening when zooming
            var w = Weapons.Instance;
            float targetSpread = (w && w.IsZoomed) ? 10f : 18f;
            reticleSpread = Mathf.Lerp(reticleSpread, targetSpread, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
        }

        void LateUpdate()
        {
            launchMeter.Sample(Player.Instance, Time.deltaTime);
            run.Watch(Player.Instance, Time.deltaTime);
        }

        void EnsureStyles()
        {
            if (stylesReady) return;
            stylesReady = true;
            Font f = uiFont ? uiFont : GUI.skin.font;

            GUIStyle Make(int size, FontStyle style, Color col, TextAnchor align = TextAnchor.MiddleLeft) => new GUIStyle(GUI.skin.label)
            {
                font = f,
                fontSize = size,
                fontStyle = style,
                alignment = align,
                wordWrap = false,
                richText = true,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                normal = { textColor = col }
            };

            sTitle      = Make(15, FontStyle.Bold,   ColText);
            sBold       = Make(13, FontStyle.Bold,   ColText);
            sBoldRight  = Make(13, FontStyle.Bold,   ColText, TextAnchor.MiddleRight);
            sBody       = Make(12, FontStyle.Normal, ColText);
            sSmall      = Make(11, FontStyle.Normal, ColMuted);
            sTiny       = Make(10, FontStyle.Bold,   ColMuted, TextAnchor.MiddleCenter);
            sCenter     = Make(12, FontStyle.Normal, ColText,  TextAnchor.MiddleCenter);
            sCenterBold = Make(13, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);
            sStat       = Make(18, FontStyle.Bold,   ColText);
            sStatRight  = Make(18, FontStyle.Bold,   ColText,  TextAnchor.MiddleRight);
            sBigNum     = Make(42, FontStyle.Bold,   ColText,  TextAnchor.MiddleRight);
            sGear       = Make(26, FontStyle.Bold,   ColAmber, TextAnchor.MiddleCenter);
            sKey        = Make(11, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);

            sBtn = new GUIStyle(GUI.skin.button)
            {
                font = f,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(10, 10, 4, 4),
                normal = { background = Texture2D.whiteTexture, textColor = ColText },
                hover  = { background = Texture2D.whiteTexture, textColor = Color.white },
                active = { background = Texture2D.whiteTexture, textColor = ColAmber },
            };
            sBtnActive = new GUIStyle(sBtn)
            {
                normal = { background = Texture2D.whiteTexture, textColor = ColAmber },
            };
        }

        void OnGUI()
        {
            EnsureStyles();
            float scale = GameMenu.ScaleGUI();
            float sw = Screen.width / scale;
            float sh = Screen.height / scale;

            if (GameMenu.Open) return;
            // Only the map has anything to click. The rest is drawn once a frame, not again for every key and mouse event.
            if (!MapOpen && Event.current.type != EventType.Repaint) return;

            if (MapOpen)
            {
                DrawFullMapOverlay(sw, sh);
                return;
            }
            travelFailed = false;

            if (!HudVisible) return;

            if (MatchOverview.Active) { DrawOverview(sw, sh); return; }

            var player = Player.Instance;
            var weapons = Weapons.Instance;
            var placer = ChargePlacer.Instance;
            var cam = Camera.main ? Camera.main : FindAnyObjectByType<Camera>();

            Vector3 refPos = player ? MapPosition(player) : (cam ? cam.transform.position : Vector3.zero);
            float refYaw = cam ? cam.transform.eulerAngles.y : 0f;
            bool flying = player && player.Flying;
            bool driving = player && !flying && player.Now == Player.State.InCar && player.Car;

            DrawCompass(sw, refPos, refYaw);
            MultiplayerHUD.Draw(cam, sw, sh);
            if (player && player.Now == Player.State.Artillery)
            {
                DrawGun(sw, sh, player.Gun, cam);
                if (Campaign.Active) DrawCampaign(sw, sh, player, cam);
                if (HelpOpen) DrawHelpModal(sw, sh);
                return;
            }
            DrawLaunchCard(player);
            DrawRun();
            if (CamBotRaid.Active && !Campaign.Watching) DrawCamBot(sw, sh, cam);
            if (Campaign.Active) DrawCampaign(sw, sh, player, cam);
            else if (!CamBotRaid.Active) DrawMatch(sw, sh, player, cam);
            if (Campaign.Loading || Campaign.Watching || Campaign.Result != null) return;
            DrawMinimap(sw, refPos, refYaw, player);

            if (driving) DrawDrivingCluster(sw, sh, player.Car, placer);
            else DrawLoadoutCluster(sw, sh, weapons, placer, flying);

            DrawCenterReticleAndPrompts(sw, sh, player, weapons, cam);
            DrawControlsFooter(sh, player, driving, flying, weapons, placer);

            if (HelpOpen) DrawHelpModal(sw, sh);
        }

        // ------------------------------------------------------------------ Top-Center Compass
        void DrawGun(float sw, float sh, SummitGun gun, Camera cam)
        {
            var p = cam.WorldToViewportPoint(gun.Impact);
            float x = Mathf.Clamp(p.x * sw, 20, sw - 20);
            float y = Mathf.Clamp((1 - p.y) * sh, 70, sh - 104);
            for (int i = -1; i <= 1; i += 2)
            {
                DrawRect(new Rect(x + i * 15 - 6, y - 1, 12, 2), ColAmber);
                DrawRect(new Rect(x - 1, y + i * 15 - 6, 2, 12), ColAmber);
            }
            DrawRect(new Rect(x - 1, y - 1, 2, 2), ColAmber);
            var panel = new Rect(sw / 2 - 275, sh - 78, 550, 60);
            DrawPanel(panel, ColGlassDark, ColAmber);
            string status = gun.Ready ? (gun.HasTarget ? "READY" : "OUT OF RANGE") : !float.IsInfinity(gun.Remaining) ? $"LOADING  {gun.Remaining:F1} s" : "[R] RELOAD";
            GUI.Label(new Rect(panel.x, panel.y + 5, panel.width, 24),
                $"NUKE    /    {gun.Range:F0} m    /    {gun.Elevation:F2}\u00B0    /    <color=#F5A623>{status}</color>", sCenterBold);
            GUI.Label(new Rect(panel.x, panel.y + 30, panel.width, 22),
                "MOUSE  Aim      RMB  Zoom      LMB  Fire      R  Reload      E  Exit", sCenter);
        }

        void DrawCompass(float sw, Vector3 pos, float yaw)
        {
            float cw = 360f, ch = 36f;
            float cx = sw * 0.5f;
            var box = new Rect(cx - cw * 0.5f, 12f, cw, ch);
            DrawPanel(box, ColGlass, ColBorder);

            // Scroll ticks across [-90 .. +90] degrees around current yaw
            GUI.BeginGroup(new Rect(box.x + 12f, box.y, box.width - 24f, box.height));
            float innerW = box.width - 24f;
            float midX = innerW * 0.5f;
            float pxPerDeg = innerW / 140f;

            // Tick marks every 15 degrees
            int baseDeg = Mathf.FloorToInt(yaw / 15f) * 15;
            for (int off = -90; off <= 90; off += 15)
            {
                int deg = ((baseDeg + off) % 360 + 360) % 360;
                float delta = Mathf.DeltaAngle(yaw, deg);
                float tx = midX + delta * pxPerDeg;
                if (tx < 4f || tx > innerW - 4f) continue;

                float edgeFade = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(tx - midX) / (innerW * 0.50f)), 0.5f);
                string card = CardinalLabel(deg);
                bool major = deg % 90 == 0;

                if (card != null)
                {
                    var oldCol = sCenterBold.normal.textColor;
                    sCenterBold.normal.textColor = new Color(major ? ColAmber.r : ColText.r, major ? ColAmber.g : ColText.g, major ? ColAmber.b : ColText.b, edgeFade);
                    GUI.Label(new Rect(tx - 16f, 3f, 32f, 18f), card, sCenterBold);
                    sCenterBold.normal.textColor = oldCol;
                }
                else
                {
                    DrawRect(new Rect(tx - 0.5f, 10f, 1f, 7f), new Color(ColMuted.r, ColMuted.g, ColMuted.b, edgeFade * 0.65f));
                }
            }

            // Amber Alliant Tower bearing pip on compass
            Vector2 toTower = new Vector2(-52.8f - pos.x, 16.2f - pos.z);
            if (toTower.magnitude > 45f)
            {
                float towerYaw = Mathf.Atan2(toTower.x, toTower.y) * Mathf.Rad2Deg;
                float dTower = Mathf.DeltaAngle(yaw, towerYaw);
                float px = Mathf.Clamp(midX + dTower * pxPerDeg, 6f, innerW - 6f);
                DrawTinted(new Rect(px - 4.5f, 22f, 9f, 9f), diamondTex, ColAmber);
            }
            GUI.EndGroup();

            // Center caret + digital heading badge
            DrawRect(new Rect(cx - 1f, box.y, 2f, 6f), ColAmber);

            // Nearest landmark + district subtitle pill
            var nearest = Landmarks[0];
            float bestDist = float.MaxValue;
            Vector2 p2 = new Vector2(pos.x, pos.z);
            foreach (var lm in Landmarks)
            {
                if (!PlayableArea.Contains(lm.XZ.x, lm.XZ.y)) continue;
                float d = Vector2.Distance(p2, lm.XZ);
                if (d < bestDist) { bestDist = d; nearest = lm; }
            }
            int hdg = (Mathf.RoundToInt(yaw) % 360 + 360) % 360;
            string distStr = bestDist < 1000f ? $"{Mathf.RoundToInt(bestDist)} m" : $"{bestDist / 1000f:0.1} km";
            string sub = $"<color=#F5A623>{hdg:000}°</color>  ·  {nearest.District.ToUpperInvariant()}  ·  {nearest.Name} ({distStr})";
            var subRect = new Rect(cx - 190f, box.yMax + 4f, 380f, 20f);
            DrawPanel(subRect, new Color(0.05f, 0.07f, 0.10f, 0.65f), new Color(1, 1, 1, 0.08f));
            GUI.Label(subRect, sub, sCenter);
        }

        static string CardinalLabel(int deg) => deg switch
        {
            0 => "N", 45 => "NE", 90 => "E", 135 => "SE",
            180 => "S", 225 => "SW", 270 => "W", 315 => "NW", _ => null
        };

        static string FormatMeters(float m) => m >= 1000f ? $"{m:0} m" : $"{m:0.0} m";

        // ------------------------------------------------------------------ Top-Left Launch Meter Card
        void DrawLaunchCard(Player player)
        {
            var r = new Rect(14f, 12f, 268f, 102f);
            Color border = launchMeter.Active ? ColAmber : ColBorder;
            Color accent = launchMeter.NewBest ? ColGreen : (launchMeter.Active ? ColAmber : ColOrange);
            DrawPanel(r, ColGlass, border);
            DrawRect(new Rect(r.x, r.y + 8f, 3f, r.height - 16f), accent);

            float x = r.x + 14f, y = r.y + 8f, w = r.width - 26f;

            // Header: Launch title + live status
            GUI.Label(new Rect(x, y, 110f, 18f), "LAUNCH", sTitle);
            string status = launchMeter.Active
                ? (launchMeter.NewBest ? "<color=#52DB75>● NEW BEST!</color>"
                    : player && player.RidingDebris ? "<color=#38D9C0>● RIDING</color>"
                    : player && player.Latched ? "<color=#38D9C0>● LATCHED</color>"
                    : launchMeter.Airborne ? "<color=#F5A623>● AIRBORNE</color>"
                    : "<color=#FF6B2B>● TUMBLING</color>")
                : (launchMeter.HasLaunch
                    ? (launchMeter.NewBest ? "<color=#52DB75>NEW BEST</color>" : "<color=#A3B5CC>LAST LAUNCH</color>")
                    : "<color=#A3B5CC>RPG / C4</color>");
            GUI.Label(new Rect(x + 96f, y, w - 96f, 18f), status, sBoldRight);

            // Height & Distance columns
            float col1W = w * 0.50f;
            float col2X = x + w * 0.52f;
            float col2W = w * 0.48f;
            bool showValues = launchMeter.Active || launchMeter.HasLaunch;

            float statY = r.y + 29f;
            GUI.Label(new Rect(x, statY, col1W, 13f), "<color=#A3B5CC>HEIGHT</color>", sSmall);
            GUI.Label(new Rect(col2X, statY, col2W, 13f), "<color=#A3B5CC>DISTANCE</color>", sSmall);

            string hText = showValues ? FormatMeters(launchMeter.Height) : "--";
            string dText = showValues ? FormatMeters(launchMeter.Distance) : "--";
            Color hCol = launchMeter.NewBestHeight ? ColGreen : (launchMeter.Active ? ColAmber : ColText);
            Color dCol = launchMeter.NewBestDistance ? ColGreen : (launchMeter.Active ? ColTeal : ColText);

            var prevStatCol = sStat.normal.textColor;
            sStat.normal.textColor = hCol;
            GUI.Label(new Rect(x, statY + 13f, col1W, 22f), hText, sStat);
            sStat.normal.textColor = dCol;
            GUI.Label(new Rect(col2X, statY + 13f, col2W, 22f), dText, sStat);
            sStat.normal.textColor = prevStatCol;

            // Divider
            DrawRect(new Rect(x, r.y + 70f, w, 1f), new Color(1, 1, 1, 0.10f));

            // Per-game high scores
            string bestH = launchMeter.BestHeight > 0f ? FormatMeters(launchMeter.BestHeight) : "--";
            string bestD = launchMeter.BestDistance > 0f ? FormatMeters(launchMeter.BestDistance) : "--";
            GUI.Label(new Rect(x, r.y + 76f, col1W, 18f), $"<color=#A3B5CC>BEST</color>  <color=#F5A623>{bestH}</color>", sBold);
            GUI.Label(new Rect(col2X, r.y + 76f, col2W, 18f), $"<color=#A3B5CC>BEST</color>  <color=#38D9C0>{bestD}</color>", sBold);
        }

        // ------------------------------------------------------------------ Top-Right Live GIS Minimap
        void DrawMinimap(float sw, Vector3 pos, float yaw, Player player)
        {
            float size = 180f;
            var outer = new Rect(sw - size - 14f, 12f, size, size + 24f);
            DrawPanel(outer, ColGlassDark, ColBorder);

            var mapRect = new Rect(outer.x + 4f, outer.y + 4f, size - 8f, size - 8f);

            if (mapTex)
            {
                Rect world = MapBounds;
                float x = Mathf.Clamp(pos.x - MinimapSpanM * .5f, world.xMin, world.xMax - MinimapSpanM);
                float z = Mathf.Clamp(pos.z - MinimapSpanM * .5f, world.yMin, world.yMax - MinimapSpanM);
                var view = new Rect(x, z, MinimapSpanM, MinimapSpanM);
                GUI.DrawTextureWithTexCoords(mapRect, mapTex, MapUVs(view));

                // Subtle inner border
                DrawOutline(mapRect, new Color(1, 1, 1, 0.14f), 1f);

                // Helper: world XZ -> screen pixel inside mapRect
                Func<float, float, Vector2?> toScreen = (wx, wz) =>
                {
                    float nx = (wx - view.xMin) / view.width;
                    float ny = 1f - (wz - view.yMin) / view.height;
                    if (nx < 0f || nx > 1f || ny < 0f || ny > 1f) return null;
                    return new Vector2(mapRect.x + nx * mapRect.width, mapRect.y + ny * mapRect.height);
                };

                // Landmarks (amber diamonds)
                foreach (var lm in Landmarks)
                {
                    var sp = toScreen(lm.XZ.x, lm.XZ.y);
                    if (sp.HasValue) DrawTinted(new Rect(sp.Value.x - 4f, sp.Value.y - 4f, 8f, 8f), diamondTex, ColAmber);
                }

                // Rally Cars (teal dots)
                if (player && player.AllCars != null)
                {
                    foreach (var c in player.AllCars)
                    {
                        if (!c) continue;
                        var sp = toScreen(c.transform.position.x, c.transform.position.z);
                        if (sp.HasValue) DrawTinted(new Rect(sp.Value.x - 3.5f, sp.Value.y - 3.5f, 7f, 7f), circleTex, ColTeal);
                    }
                }

                // Dev Wheel scenery marks
                if (DevWheel.ToolsVisible)
                {
                    var marks = DevWheel.ActiveMarks;
                    for (int i = 0; i < marks.Count; i++)
                    {
                        var m = marks[i];
                        var sp = toScreen(m.worldPos.x, m.worldPos.z);
                        if (sp.HasValue) DrawTinted(new Rect(sp.Value.x - 3.5f, sp.Value.y - 3.5f, 7f, 7f), diamondTex, DevWheel.CategoryColor(m.category));
                    }
                }

                var boosts = Match.Boosts;
                if (boosts)
                    for (int i = 0; i < Boosts.Count; i++)
                    {
                        if (!boosts.There(i)) continue;
                        var sp = toScreen(boosts.At(i).x, boosts.At(i).z);
                        if (sp.HasValue) DrawTinted(new Rect(sp.Value.x - 5f, sp.Value.y - 5f, 10f, 10f), diamondTex, Boosts.Gold);
                    }
                var foe = Match.Active ? Rival.Body : PracticeBot.Body;
                if (foe && !foe.Dead)
                {
                    var sp = toScreen(foe.Position.x, foe.Position.z);
                    if (sp.HasValue) DrawTinted(new Rect(sp.Value.x - 4f, sp.Value.y - 4f, 8f, 8f), circleTex, ColRed);
                }

                DrawRoute(toScreen, 3f);
                MultiplayerHUD.Map(mapRect, view, false);
                // Player rotated arrow
                var pSp = toScreen(pos.x, pos.z);
                if (pSp.HasValue)
                    DrawMapArrow(pSp.Value, yaw, 8f);

                // North tag
                DrawPanel(new Rect(mapRect.x + 5f, mapRect.y + 5f, 18f, 16f), new Color(0.05f, 0.07f, 0.1f, 0.85f), ColBorder);
                GUI.Label(new Rect(mapRect.x + 5f, mapRect.y + 5f, 18f, 16f), "<color=#F5A623>N</color>", sTiny);
            }

            // Footer caption
            GUI.Label(new Rect(outer.x + 8f, mapRect.yMax + 2f, outer.width - 16f, 18f),
                "<color=#F5A623>[M]</color> Cedar Rapids Map", sSmall);
        }

        // ------------------------------------------------------------------ Bottom-Right Loadout (On Foot / Fly)
        void DrawLoadoutCluster(float sw, float sh, Weapons weapons, ChargePlacer placer, bool flying)
        {
            bool usingRockets = weapons && weapons.Now == Weapon.Rockets;
            int armed = placer ? placer.ArmedCount : 0;

            float cardW = 132f, cardH = 66f, gap = 8f;
            float totalW = cardW * 2f + gap;
            float x0 = sw - totalW - 14f;
            float y0 = sh - cardH - 14f;

            bool climbing = Player.Instance && Player.Instance.Climbing;
            if (Weapons.Holstered || climbing)
            {
                var status = new Rect(x0, y0, totalW, cardH);
                DrawPanel(status, ColGlassDark, ColAmber);
                GUI.Label(status, climbing ? "CLIMBING" : Campaign.Active ? "CROWBAR" : "WEAPON HOLSTERED", sCenterBold);
                return;
            }

            // Pulsing detonate banner above C4 card when charges are armed
            if (armed > 0)
            {
                float pulse = 0.72f + 0.28f * Mathf.Sin(Time.unscaledTime * 6f);
                var detRect = new Rect(x0, y0 - 30f, totalW, 24f);
                DrawPanel(detRect, new Color(0.28f, 0.10f, 0.04f, 0.90f), new Color(ColOrange.r, ColOrange.g, ColOrange.b, pulse));
                string detKey = flying ? "F / SPACE" : "F";
                GUI.Label(detRect, $"<color=#FF6B2B>[{detKey}]</color>  DETONATE {armed} CHARGE{(armed == 1 ? "" : "S")}", sCenterBold);
            }

            // Card 1: RPG-7
            var r1 = new Rect(x0, y0, cardW, cardH);
            DrawPanel(r1, usingRockets ? new Color(0.11f, 0.13f, 0.18f, 0.92f) : ColGlass, usingRockets ? ColAmber : ColBorder);
            if (usingRockets) DrawRect(new Rect(r1.x, r1.y, r1.width, 3f), ColAmber);
            DrawKeycap(new Rect(r1.x + 8f, r1.y + 9f, 18f, 18f), "1", usingRockets);
            GUI.Label(new Rect(r1.x + 32f, r1.y + 8f, r1.width - 38f, 20f), "RPG-7", sBold);
            if (Campaign.Active && Campaign.Endless) GUI.Label(new Rect(r1.x + 32f, r1.y + 7f, r1.width - 42f, 22f), "<size=22>\u221E</size>", sBoldRight);
            else if (Campaign.Active && Campaign.HasLauncher)
            {
                // Three slots, and a number for what does not fit
                int spare = Campaign.Rockets - Campaign.FullRockets;
                float left = r1.xMax - 10f - Campaign.FullRockets * 10f;
                for (int i = 0; i < Campaign.FullRockets; i++)
                {
                    var slot = new Rect(left + i * 10f, r1.y + 10f, 7f, 15f);
                    DrawRect(slot, i < Campaign.Rockets ? ColAmber : new Color(1, 1, 1, .3f));
                    if (i >= Campaign.Rockets) DrawRect(new Rect(slot.x + 1f, slot.y + 1f, slot.width - 2f, slot.height - 2f), new Color(0.11f, 0.13f, 0.18f, 1f));
                }
                if (spare > 0) GUI.Label(new Rect(r1.x + 32f, r1.y + 7f, left - r1.x - 36f, 22f), $"+{spare}", sBoldRight);
            }

            if (weapons && !weapons.Loaded)
            {
                GUI.Label(new Rect(r1.x + 8f, r1.y + 33f, r1.width - 16f, 14f), "<color=#F5A623>RELOADING</color>", sSmall);
                var pb = new Rect(r1.x + 8f, r1.y + 50f, r1.width - 16f, 6f);
                DrawRect(pb, new Color(0, 0, 0, 0.55f));
                DrawRect(new Rect(pb.x + 1f, pb.y + 1f, (pb.width - 2f) * weapons.ReloadProgress, pb.height - 2f), ColAmber);
            }
            else
            {
                GUI.Label(new Rect(r1.x + 8f, r1.y + 36f, r1.width - 16f, 18f),
                    Campaign.Active && !Campaign.HasLauncher ? "<color=#9FB0C7>NONE</color>" : Campaign.Active && !Campaign.Endless && Campaign.Rockets == 0 ? "<color=#F25C54>EMPTY</color>" : usingRockets ? "<color=#52DB75>● READY</color>" : "<color=#9FB0C7>STANDBY</color>", sSmall);
            }

            // Card 2: C4 Charges
            var r2 = new Rect(x0 + cardW + gap, y0, cardW, cardH);
            DrawPanel(r2, !usingRockets ? new Color(0.11f, 0.13f, 0.18f, 0.92f) : ColGlass, !usingRockets ? ColAmber : ColBorder);
            if (!usingRockets) DrawRect(new Rect(r2.x, r2.y, r2.width, 3f), ColAmber);
            DrawKeycap(new Rect(r2.x + 8f, r2.y + 9f, 18f, 18f), "2", !usingRockets);
            GUI.Label(new Rect(r2.x + 32f, r2.y + 8f, r2.width - 38f, 20f), Campaign.Active && Campaign.C5 ? "C5 CHARGES" : "C4 CHARGES", sBold);
            GUI.Label(new Rect(r2.x + 8f, r2.y + 36f, r2.width - 16f, 18f),
                armed > 0 ? $"<color=#FF6B2B>● {armed} ARMED</color>" : "<color=#9FB0C7>0 ARMED</color>", sSmall);
        }

        // ------------------------------------------------------------------ Bottom-Right Rally Telemetry (In Car)
        void DrawDrivingCluster(float sw, float sh, RallyCar car, ChargePlacer placer)
        {
            float w = 264f, h = 122f;
            var r = new Rect(sw - w - 14f, sh - h - 14f, w, h);
            DrawPanel(r, ColGlassDark, ColBorder);
            DrawRect(new Rect(r.x, r.y, r.width, 3f), ColTeal);

            // Armed C4 banner if charges exist while driving
            int armed = placer ? placer.ArmedCount : 0;
            if (armed > 0)
            {
                var detRect = new Rect(r.x, r.y - 30f, r.width, 24f);
                DrawPanel(detRect, new Color(0.28f, 0.10f, 0.04f, 0.90f), ColOrange);
                GUI.Label(detRect, $"<color=#FF6B2B>[F]</color>  DETONATE {armed} CHARGE{(armed == 1 ? "" : "S")}", sCenterBold);
            }

            // Car title + drivetrain
            string carTitle = car.label != null ? car.label : car.physics != null && !string.IsNullOrEmpty(car.physics.carName) ? car.physics.carName : car.name;
            if (carTitle.Length > 28) carTitle = carTitle.Substring(0, 27) + "…";
            GUI.Label(new Rect(r.x + 12f, r.y + 8f, r.width - 66f, 16f), carTitle, sSmall);
            var shifting = car.controls != null ? car.controls.shiftMode : RbrControlsConfig.ShiftMode.Auto;
            string modeTag = shifting == RbrControlsConfig.ShiftMode.Auto || shifting == RbrControlsConfig.ShiftMode.SemiAuto ? "AUTO" : "MAN";
            GUI.Label(new Rect(r.x + r.width - 54f, r.y + 8f, 42f, 16f), $"<color=#38D9C0>{modeTag}</color>", sBoldRight);

            // Gear box (left)
            var gearRect = new Rect(r.x + 12f, r.y + 30f, 48f, 48f);
            DrawPanel(gearRect, new Color(0.08f, 0.11f, 0.16f, 0.95f), ColAmber);
            string gearTxt = car.reverse ? "R" : (car.currentGear <= 0 ? "N" : car.currentGear.ToString());
            sGear.normal.textColor = car.reverse ? ColRed : ColAmber;
            GUI.Label(gearRect, gearTxt, sGear);

            // Speed readout (right)
            float kmh = car.speedKmh;
            float mph = kmh * 0.621371f;
            int mainSpd = Mathf.RoundToInt(UseMph ? mph : kmh);
            int subSpd = Mathf.RoundToInt(UseMph ? kmh : mph);
            GUI.Label(new Rect(r.x + 68f, r.y + 24f, 134f, 48f), mainSpd.ToString(), sBigNum);
            GUI.Label(new Rect(r.x + 206f, r.y + 34f, 48f, 18f), UseMph ? "MPH" : "KM/H", sBold);
            GUI.Label(new Rect(r.x + 206f, r.y + 52f, 48f, 16f), $"{subSpd} {(UseMph ? "km/h" : "mph")}", sSmall);

            // Brake / Handbrake indicators
            if (car.handbrake > 0.1f)
                DrawKeycap(new Rect(r.x + 68f, r.y + 62f, 36f, 16f), "HBK", true);
            else if (car.brake > 0.1f)
                DrawKeycap(new Rect(r.x + 68f, r.y + 62f, 36f, 16f), "BRK", true);

            // Segmented RPM Bar across bottom
            float rpmLimit = car.physics?.engine?.rpmLimit ?? 8000f;
            float rpmFrac = Mathf.Clamp01(car.engineRpm / Mathf.Max(rpmLimit, 1000f));
            int segs = 24;
            float bx = r.x + 12f, by = r.y + 88f, bw = r.width - 24f, bh = 12f;
            float segW = (bw - (segs - 1) * 2f) / segs;
            for (int i = 0; i < segs; i++)
            {
                float f = (i + 0.5f) / segs;
                bool lit = f <= rpmFrac;
                Color c = f > 0.86f ? ColRed : (f > 0.68f ? ColAmber : ColTeal);
                if (!lit) c = new Color(0.18f, 0.22f, 0.28f, 0.55f);
                else if (f > 0.88f && rpmFrac > 0.90f && Mathf.Sin(Time.unscaledTime * 28f) < 0f) c = Color.white;
                DrawRect(new Rect(bx + i * (segW + 2f), by, segW, bh), c);
            }
            GUI.Label(new Rect(r.x + 12f, r.y + 103f, r.width - 24f, 14f),
                $"RPM {Mathf.RoundToInt(car.engineRpm):N0}", sSmall);
        }

        // ------------------------------------------------------------------ Center Reticle & Action Prompts
        void DrawCenterReticleAndPrompts(float sw, float sh, Player player, Weapons weapons, Camera cam)
        {
            float cx = sw * 0.5f, cy = sh * 0.5f;
            if (!player) return;

            // Fly mode banner
            if (player.Flying)
            {
                float alt = cam ? cam.transform.position.y : 0f;
                var pill = new Rect(cx - 122f, sh - 74f, 244f, 28f);
                DrawPanel(pill, ColGlassDark, ColAmber);
                GUI.Label(pill, $"<color=#F5A623>[TAB]</color> DROP HERE   ·   ALT {Mathf.RoundToInt(alt)} m", sCenterBold);
                return;
            }

            if (player.Dead) return;                                              // DrawMatch says when he is back
            if (player.Now == Player.State.Splatted)
            {
                var splatPill = new Rect(cx - 104f, cy + 70f, 208f, 28f);
                DrawPanel(splatPill, new Color(0.28f, 0.05f, 0.05f, 0.92f), ColAmber);
                GUI.Label(splatPill, $"<color=#FF5555>{(player.Boned ? "VAPORIZED!" : "SPLAT!")}</color>   {player.SplatRemaining:0.0} s", sCenterBold);
                return;
            }

            if (player.Now == Player.State.Down)
            {
                if (player.Latched)
                {
                    var pill = new Rect(cx - 148f, cy + 70f, 296f, 28f);
                    DrawPanel(pill, ColGlassDark, player.RidingDebris ? ColTeal : ColAmber);
                    string msg = player.RidingDebris
                        ? "<color=#38D9C0>● RIDING PIECE</color>   ·   Release [SPACE]"
                        : player.CanClimbFromLatch
                            ? "<color=#F5A623>● LATCHED</color>   ·   <color=#52DB75>[W]</color> Climb   ·   Release [SPACE]"
                            : "<color=#F5A623>● LATCHED</color>   ·   Release [SPACE]";
                    GUI.Label(pill, msg, sCenterBold);
                    return;
                }
                if (player.CanLatch)
                {
                    var pill = new Rect(cx - 98f, cy + 70f, 196f, 28f);
                    DrawPanel(pill, ColGlassDark, ColTeal);
                    GUI.Label(pill, "<color=#38D9C0>[HOLD SPACE]</color>  LATCH", sCenterBold);
                    return;
                }
                if (!player.ShowKnockdown) return;
                var kdPill = new Rect(cx - 86f, cy + 70f, 172f, 28f);
                DrawPanel(kdPill, new Color(0.25f, 0.06f, 0.06f, 0.88f), ColRed);
                GUI.Label(kdPill, "KNOCKED DOWN", sCenterBold);
                return;
            }

            if (player.Now == Player.State.InCar && Campaign.Owns(Weapon.Charges))
            {
                DrawRect(new Rect(cx - 2f, cy - 2f, 4f, 4f), new Color(0, 0, 0, 0.5f));   // where a click plants a charge
                DrawRect(new Rect(cx - 1f, cy - 1f, 2f, 2f), new Color(1f, 1f, 1f, 0.8f));
            }
            if (!player.Aiming) return;

            if (player.Gun && player.Gun.InReach)
            {
                var prompt = new Rect(cx - 116, cy + 60, 232, 30);
                DrawPanel(prompt, ColGlassDark, ColAmber);
                GUI.Label(prompt, "[E]  OPERATE HOWITZER", sCenterBold);
                return;
            }

            if (player.Climbing) return;
            if (!Weapons.Holstered)
            {
                bool targetHit = weapons && weapons.AimedDestructible;
                Color retCol = targetHit ? ColAmber : new Color(1f, 1f, 1f, 0.88f);

                // Subtle dark shadow + crisp center dot
                DrawRect(new Rect(cx - 2f, cy - 2f, 4f, 4f), new Color(0, 0, 0, 0.65f));
                DrawRect(new Rect(cx - 1f, cy - 1f, 2f, 2f), retCol);

                if (weapons && weapons.Now == Weapon.Rockets)
                {
                    float g = reticleSpread;
                    float len = weapons.IsZoomed ? 14f : 10f;
                    // Shadow
                    Color shCol = new Color(0, 0, 0, 0.5f);
                    foreach (int side in new[] { -1, 1 })
                    {
                        DrawRect(new Rect(cx + side * g - (side > 0 ? 0 : len) - 1, cy - 1.5f, len + 2, 3f), shCol);
                        DrawRect(new Rect(cx - 1.5f, cy + side * g - (side > 0 ? 0 : len) - 1, 3f, len + 2), shCol);
                    }
                    // Bright ticks
                    foreach (int side in new[] { -1, 1 })
                    {
                        DrawRect(new Rect(cx + side * g - (side > 0 ? 0 : len), cy - 0.75f, len, 1.5f), retCol);
                        DrawRect(new Rect(cx - 0.75f, cy + side * g - (side > 0 ? 0 : len), 1.5f, len), retCol);
                    }

                    // Reload progress bar under reticle
                    if (!weapons.Loaded)
                    {
                        var rb = new Rect(cx - 32f, cy + 32f, 64f, 5f);
                        DrawRect(rb, new Color(0, 0, 0, 0.65f));
                        DrawRect(new Rect(rb.x + 1f, rb.y + 1f, (rb.width - 2f) * weapons.ReloadProgress, rb.height - 2f), ColAmber);
                    }
                }
                else
                {
                    // C4 corner brackets
                    float b = 12f, arm = 5f;
                    DrawRect(new Rect(cx - b, cy - b, arm, 1.5f), retCol);
                    DrawRect(new Rect(cx - b, cy - b, 1.5f, arm), retCol);
                    DrawRect(new Rect(cx + b - arm, cy - b, arm, 1.5f), retCol);
                    DrawRect(new Rect(cx + b - 1.5f, cy - b, 1.5f, arm), retCol);
                    DrawRect(new Rect(cx - b, cy + b - 1.5f, arm, 1.5f), retCol);
                    DrawRect(new Rect(cx - b, cy + b - arm, 1.5f, arm), retCol);
                    DrawRect(new Rect(cx + b - arm, cy + b - 1.5f, arm, 1.5f), retCol);
                    DrawRect(new Rect(cx + b - 1.5f, cy + b - arm, 1.5f, arm), retCol);
                }
            }

            // Contextual interaction prompt (enter rally car or locked parked car)
            if (player.NearCar)
            {
                string cname = player.NearCar.name;
                var pill = new Rect(cx - 110f, cy + 78f, 220f, 30f);
                DrawPanel(pill, ColGlassDark, ColTeal);
                GUI.Label(pill, $"<color=#38D9C0>[E]</color>  DRIVE {cname.ToUpperInvariant()}", sCenterBold);
            }
            else if (ParkedCarManager.Instance && ParkedCarManager.Instance.LockedNoticeRemaining > 0f)
            {
                float alpha = Mathf.Clamp01(ParkedCarManager.Instance.LockedNoticeRemaining / 0.4f);
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, alpha);
                var pill = new Rect(cx - 215f, cy + 78f, 430f, 32f);
                DrawPanel(pill, ColGlassDark, new Color(ColRed.r, ColRed.g, ColRed.b, 0.9f));
                GUI.Label(pill, $"<color=#FF6B57>{ParkedCarManager.Instance.LockedNoticeText}</color>", sCenterBold);
                GUI.color = prev;
            }
            else if (player.Now == Player.State.OnFoot && !player.Flying && ParkedCarManager.Instance &&
                     ParkedCarManager.Instance.TryGetNearestParkedCar(player.Position, 2.2f, out string parkedName, out _))
            {
                var pill = new Rect(cx - 125f, cy + 78f, 250f, 30f);
                DrawPanel(pill, ColGlassDark, ColAmber);
                GUI.Label(pill, $"<color=#F5A623>[E]</color>  {parkedName.ToUpperInvariant()}", sCenterBold);
            }
        }

        // ------------------------------------------------------------------ Bottom-Left Minimal Controls Bar
        void DrawControlsFooter(float sh, Player player, bool driving, bool flying, Weapons weapons, ChargePlacer placer)
        {
            var car = driving ? player.Car : null;
            string hints = driving
                ? "<color=#38D9C0>[WASD]</color> Drive   <color=#38D9C0>[SPACE]</color> Brake   <color=#38D9C0>[SHIFT]</color> Handbrake   <color=#38D9C0>[E]</color> Exit   <color=#F5A623>[MOUSE]</color> Look   <color=#F5A623>[WHEEL]</color> Zoom   <color=#F5A623>[M]</color> Map   <color=#A3B5CC>[H]</color> Help"
                : flying
                ? "<color=#F5A623>[RMB+WASD/QE]</color> Fly   <color=#F5A623>[LMB]</color> Fire/Plant   <color=#F5A623>[TAB]</color> Drop   <color=#F5A623>[M]</color> Map   <color=#A3B5CC>[H]</color> Help"
                : player && player.Latched
                ? (player.RidingDebris
                    ? "<color=#38D9C0>[HOLD SPACE]</color> Riding piece (release to fling)   <color=#F5A623>[WASD]</color> Swing   <color=#FF6B2B>[F]</color> Detonate C4"
                    : "<color=#52DB75>[HOLD W + SPACE]</color> Climb building   <color=#38D9C0>[SPACE]</color> Release   <color=#FF6B2B>[F]</color> Detonate C4")
                : player && player.Tumbling
                ? "<color=#F5A623>[WASD]</color> Steer & spin   <color=#38D9C0>[HOLD SPACE]</color> Latch onto building or flying piece"
                : player && player.Now == Player.State.Splatted
                ? $"<color=#FF5555>{(player.Boned ? "VAPORIZED!" : "SPLATTED!")}</color>  Frozen for {player.SplatRemaining:0.0} s   ·   Move mouse to orbit camera"
                : player && player.Now == Player.State.Down
                ? "<color=#38D9C0>[HOLD SPACE]</color> Latch onto nearby building/piece   Getting up once still"
                : player && player.CanTumble
                ? "<color=#F5A623>[WASD]</color> Steer   <color=#F5A623>[T]</color> Go limp and tumble"
                : player && player.Climbing
                ? "<color=#F5A623>[W + SPACE]</color> Hold to climb over the edge   Release to drop"
                : Weapons.Holstered
                ? "<color=#F5A623>[W + SPACE]</color> Hold against a wall to climb   <color=#F5A623>[3]</color> Draw   <color=#A3B5CC>[H]</color> Help"
                : "<color=#F5A623>[LMB]</color> Fire/Plant   <color=#F5A623>[RMB]</color> Aim   <color=#F5A623>[1/2]</color> Weapon   <color=#F5A623>[3]</color> Holster   <color=#38D9C0>[SHIFT]</color> Boost   <color=#F5A623>[TAB]</color> Fly   <color=#A3B5CC>[H]</color> Help";

            if (Campaign.Active && Weapons.Holstered) hints = "<color=#F5A623>[LMB]</color> Swing   " + hints;
            if (car && car.GetComponent<BombJeep>()) hints = "<color=#FF6B2B>[F]</color> Detonate   " + hints;
            if (!SessionManager.AllowFlight) hints = hints.Replace("<color=#F5A623>[TAB]</color> Fly   ", "");
            var r = new Rect(14f, sh - 34f, Mathf.Max(520f, sSmall.CalcSize(new GUIContent(hints)).x + 22f), 24f);
            DrawPanel(r, new Color(0.05f, 0.07f, 0.10f, 0.72f), new Color(1, 1, 1, 0.10f));
            GUI.Label(new Rect(r.x + 10f, r.y, r.width - 16f, r.height), hints, sSmall);
        }

        // ------------------------------------------------------------------ Full Map & Fast-Travel Modal (M)
        void DrawFullMapOverlay(float sw, float sh)
        {
            // Dim backdrop
            DrawRect(new Rect(0, 0, sw, sh), new Color(0.02f, 0.03f, 0.05f, 0.76f));

            float modalW = Mathf.Min(sw - 60f, 940f);
            float modalH = Mathf.Min(sh - 60f, 560f);
            var modal = new Rect((sw - modalW) * 0.5f, (sh - modalH) * 0.5f, modalW, modalH);
            DrawPanel(modal, ColGlassDark, ColAmber);

            // Top bar
            GUI.Label(new Rect(modal.x + 18f, modal.y + 12f, 400f, 24f), "CEDAR RAPIDS  ·  GIS MAP & FAST TRAVEL", sTitle);
            GUI.Label(new Rect(modal.x + modal.width - 280f, modal.y + 14f, 220f, 20f),
                SessionManager.AllowTravel ? "<color=#A3B5CC>Click map or landmark to travel</color>" : Campaign.Active ? "No fast travel in the campaign" : "Fast travel disabled by host", sBoldRight);
            if (DrawStyledButton(new Rect(modal.xMax - 46f, modal.y + 10f, 34f, 26f), "✕", false, true))
                MapOpen = false;

            DrawRect(new Rect(modal.x + 14f, modal.y + 44f, modal.width - 28f, 1f), ColBorder);

            // Left sidebar: Landmarks
            float sideW = 224f;
            float contentY = modal.y + 54f;
            float contentH = modal.height - 68f;
            GUI.Label(new Rect(modal.x + 18f, contentY, sideW, 18f), "<color=#F5A623>LANDMARKS</color>", sSmall);

            var player = Player.Instance;
            float by = contentY + 22f;
            float listH = (modal.yMax - 36f) - by;
            int landmarkCount = 0;
            foreach (var lm in Landmarks)
                if (PlayableArea.Contains(lm.XZ.x, lm.XZ.y)) landmarkCount++;
            float rowStep = Mathf.Min(41f, listH / Mathf.Max(1, landmarkCount));
            float btnH = Mathf.Max(26f, rowStep - 4f);
            foreach (var lm in Landmarks)
            {
                if (!PlayableArea.Contains(lm.XZ.x, lm.XZ.y)) continue;
                var br = new Rect(modal.x + 16f, by, sideW - 8f, btnH);
                string txt = btnH >= 32f ? $"{lm.Name}\n<size=10><color=#8E9EB3>{lm.District}</color></size>" : lm.Name;
                if (DrawStyledButton(br, txt, false))
                {
                    Vector3 target = PlayableArea.Active && player && lm.Name == "Alliant Tower"
                        ? player.DowntownStart : new Vector3(lm.XZ.x, 0, lm.XZ.y);
                    FastTravel(player, target.x, target.z, lm.Yaw, nearLandmark: true);
                }
                by += rowStep;
            }

            // Legend at bottom of sidebar
            string markLegend = DevWheel.ToolsVisible && DevWheel.ActiveMarks.Count > 0 ? $"  <color=#F25C54>◆</color> Marks ({DevWheel.ActiveMarks.Count})" : "";
            GUI.Label(new Rect(modal.x + 18f, modal.yMax - 30f, sideW + 40f, 20f),
                $"<color=#FFFFFF>▲</color> You  <color=#38D9C0>●</color> Cars  <color=#F5A623>◆</color> Landmarks{markLegend}", sSmall);

            // Right side: GIS map cropped to the playable area.
            float availW = modal.width - sideW - 36f;
            float availH = contentH;
            Rect world = MapBounds;
            float aspect = world.width / world.height;
            float mw = availW, mh = mw / aspect;
            if (mh > availH) { mh = availH; mw = mh * aspect; }
            var mapRect = new Rect(modal.x + sideW + 22f + (availW - mw) * 0.5f, contentY + (availH - mh) * 0.5f, mw, mh);

            if (mapTex)
            {
                GUI.DrawTextureWithTexCoords(mapRect, mapTex, MapUVs(world));
                DrawOutline(mapRect, ColBorder, 1f);

                Func<float, float, Vector2> w2s = (wx, wz) => new Vector2(
                    mapRect.x + ((wx - world.xMin) / world.width) * mapRect.width,
                    mapRect.y + (1f - (wz - world.yMin) / world.height) * mapRect.height);

                // Landmarks
                foreach (var lm in Landmarks)
                {
                    if (!PlayableArea.Contains(lm.XZ.x, lm.XZ.y)) continue;
                    var sp = w2s(lm.XZ.x, lm.XZ.y);
                    DrawTinted(new Rect(sp.x - 5f, sp.y - 5f, 10f, 10f), diamondTex, ColAmber);
                }

                // Cars
                if (player && player.AllCars != null)
                {
                    foreach (var c in player.AllCars)
                    {
                        if (!c || !PlayableArea.Contains(c.transform.position)) continue;
                        var sp = w2s(c.transform.position.x, c.transform.position.z);
                        DrawTinted(new Rect(sp.x - 4f, sp.y - 4f, 8f, 8f), circleTex, ColTeal);
                    }
                }

                // Dev Wheel scenery marks
                if (DevWheel.ToolsVisible)
                {
                    var marks = DevWheel.ActiveMarks;
                    for (int i = 0; i < marks.Count; i++)
                    {
                        var m = marks[i];
                        if (!PlayableArea.Contains(m.worldPos)) continue;
                        var sp = w2s(m.worldPos.x, m.worldPos.z);
                        DrawTinted(new Rect(sp.x - 5f, sp.y - 5f, 10f, 10f), diamondTex, DevWheel.CategoryColor(m.category));
                    }
                }

                var boosts = Match.Boosts;
                if (boosts)
                    for (int i = 0; i < Boosts.Count; i++)
                    {
                        if (!boosts.There(i)) continue;
                        var sp = w2s(boosts.At(i).x, boosts.At(i).z);
                        DrawTinted(new Rect(sp.x - 6f, sp.y - 6f, 12f, 12f), diamondTex, Boosts.Gold);
                    }

                DrawRoute((wx, wz) => w2s(wx, wz), 3f);
                MultiplayerHUD.Map(mapRect, world, true);
                // Player
                if (player)
                {
                    var position = MapPosition(player);
                    var sp = w2s(position.x, position.z);
                    var cam = Camera.main ? Camera.main : FindAnyObjectByType<Camera>();
                    float yaw = cam ? cam.transform.eulerAngles.y : 0f;
                    DrawMapArrow(sp, yaw, 9f);
                }

                var e = Event.current;
                if (e.type == EventType.MouseDown && e.button == 0 && mapRect.Contains(e.mousePosition))
                {
                    float u = (e.mousePosition.x - mapRect.x) / mapRect.width;
                    float v = 1f - (e.mousePosition.y - mapRect.y) / mapRect.height;
                    FastTravel(player, world.xMin + u * world.width, world.yMin + v * world.height, 0f);
                    e.Use();
                }
            }
            if (travelFailed)
                GUI.Label(new Rect(mapRect.x, modal.y + 30f, mapRect.width, 14f),
                    "<color=#F5A623>No safe landing at that location</color>", sCenter);
        }

        void FastTravel(Player player, float x, float z, float yaw, bool nearLandmark = false)
        {
            travelFailed = !player || !player.TryTeleportTo(new Vector3(x, 0f, z), yaw, nearLandmark);
            if (!travelFailed) MapOpen = false;
        }

        void DrawMapArrow(Vector2 point, float yaw, float radius)
        {
            var matrix = GUI.matrix;
            // Rotate in map coordinates before applying the display scale.
            GUI.matrix = matrix * Matrix4x4.Translate(point) *
                         Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, yaw)) * Matrix4x4.Translate(-point);
            DrawTinted(new Rect(point.x - radius, point.y - radius, radius * 2f, radius * 2f), arrowTex, Color.white);
            GUI.matrix = matrix;
        }

        // ------------------------------------------------------------------ Controls Cheat Sheet (H)
        void DrawHelpModal(float sw, float sh)
        {
            float w = 380f, h = 558f;
            var r = new Rect(14f, sh - h - 44f, w, h);
            DrawPanel(r, ColGlassDark, ColAmber);
            float x = r.x + 14f, y = r.y + 10f;
            GUI.Label(new Rect(x, y, w - 28f, 20f), "CONTROLS  <color=#8E9EB3>(Press H to hide)</color>", sTitle);
            y += 26f;
            string[] lines =
            {
                "<color=#F5A623>WASD / Space / Shift</color>   Run, Jump, Boost (also in the air and on walls)",
                "<color=#F5A623>3</color>   Holster or draw your weapon",
                "<color=#F5A623>Hold W + Space</color>   Climb a wall",
                "<color=#F5A623>In air: T</color>   Go limp. Use WASD to steer and spin",
                "<color=#38D9C0>While ragdolling: Hold Space</color>   Latch onto building/debris (<color=#52DB75>+ W</color> to climb)",
                "<color=#F5A623>1 / 2 / Scroll</color>         Switch RPG-7 & C4 Charges",
                "<color=#F5A623>Left / Right Click</color>     Fire or Plant / Zoom Aim",
                "<color=#F5A623>Rocket jump</color>   Jump and fire the RPG at your feet",
                "<color=#52DB75>Goal</color>   Most points in 5 minutes. Enter starts a match",
                "<color=#52DB75>Gold beams</color>   Roof multipliers, up to x5. Dying loses them",
                "<color=#52DB75>Runs (solo)</color>   Chain tricks, land on your feet: a few style points",
                "<color=#F5A623>G</color>                      Practice bot for aerials (solo)",
                "<color=#F5A623>F</color>                      Detonate Armed C4 Charges",
                "<color=#38D9C0>E</color>                      Enter / Exit Rally Car",
                "<color=#38D9C0>WASD / Space / Shift</color>   Drive, Brake, Handbrake",
                "<color=#38D9C0>Mouse / Scroll</color>         In a vehicle: look around, zoom. Click plants C4",
                "<color=#38D9C0>C / Q / V / B</color>          Cycle View, Look Left / Right / Back",
                "<color=#F5A623>Tab</color>                    Free-Fly Camera / Drop Here",
                "<color=#F5A623>.</color>                      Next song",
                "<color=#F5A623>F6</color>                     Cycle Time of Day (Midday / Dusk)",
                "<color=#F5A623>M / F9 / Esc</color>           Map & Fast Travel / Hide HUD / Menu",
                "<color=#F25C54>Middle Click (Hold/Tap)</color> Dev Scenery Wheel & Note",
                "<color=#F25C54>F8</color>                     Show / Hide Dev Tools (wheel, pins)",
            };
            foreach (var ln in lines)
            {
                GUI.Label(new Rect(x, y, w - 28f, 20f), ln, sBody);
                y += 22f;
            }
        }

        // ------------------------------------------------------------------ Drawing Primitives
        public void DrawPanel(Rect r, Color fill, Color border)
        {
            DrawRect(r, fill);
            DrawOutline(r, border, 1f);
        }

        public static void DrawRect(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        public static void DrawOutline(Rect r, Color c, float t)
        {
            DrawRect(new Rect(r.x, r.y, r.width, t), c);
            DrawRect(new Rect(r.x, r.yMax - t, r.width, t), c);
            DrawRect(new Rect(r.x, r.y, t, r.height), c);
            DrawRect(new Rect(r.xMax - t, r.y, t, r.height), c);
        }

        void DrawTinted(Rect r, Texture2D tex, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, tex ? tex : Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void DrawKeycap(Rect r, string key, bool active)
        {
            DrawRect(r, active ? ColAmber : ColKeyBg);
            DrawOutline(r, active ? ColAmber : ColBorder, 1f);
            var old = sKey.normal.textColor;
            sKey.normal.textColor = active ? new Color(0.05f, 0.06f, 0.08f, 1f) : ColText;
            GUI.Label(r, key, sKey);
            sKey.normal.textColor = old;
        }

        bool DrawStyledButton(Rect r, string label, bool active, bool center = false)
        {
            bool hover = r.Contains(Event.current.mousePosition);
            Color bg = active ? new Color(0.24f, 0.17f, 0.06f, 0.95f)
                     : hover  ? new Color(0.16f, 0.21f, 0.28f, 0.95f)
                     :          new Color(0.09f, 0.12f, 0.17f, 0.90f);
            DrawPanel(r, bg, hover || active ? ColAmber : ColBorder);
            var st = center ? sCenterBold : (active ? sBtnActive : sBody);
            GUI.Label(new Rect(r.x + (center ? 0 : 10f), r.y, r.width - (center ? 0 : 14f), r.height), label, st);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        // ------------------------------------------------------------------ Procedural UI Sprites (zero external assets)
        static Texture2D BuildRoundedTexture(int size, int radius, Color col)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(0, Mathf.Max(radius - x, x - (size - 1 - radius)));
                    float dy = Mathf.Max(0, Mathf.Max(radius - y, y - (size - 1 - radius)));
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(radius + 0.5f - d);
                    px[y * size + x] = new Color(col.r, col.g, col.b, col.a * a);
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D BuildArrowTexture(int s)
        {
            var t = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float nx = (x / (float)(s - 1)) * 2f - 1f;
                    float ny = (y / (float)(s - 1)) * 2f - 1f; // +1 = top (forward/north)
                    // Sharp chevron pointing up (+y)
                    bool inside = ny < 0.85f && ny > -0.75f && Mathf.Abs(nx) < (0.85f - ny) * 0.55f && ny > Mathf.Abs(nx) * 0.55f - 0.55f;
                    px[y * s + x] = inside ? Color.white : Color.clear;
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D BuildDiamondTexture(int s)
        {
            var t = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var px = new Color[s * s];
            float h = (s - 1) * 0.5f;
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = (Mathf.Abs(x - h) + Mathf.Abs(y - h)) / h;
                    px[y * s + x] = new Color(1, 1, 1, Mathf.Clamp01((0.92f - d) * 6f));
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D BuildCircleTexture(int s)
        {
            var t = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var px = new Color[s * s];
            float h = (s - 1) * 0.5f;
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(h, h)) / h;
                    px[y * s + x] = new Color(1, 1, 1, Mathf.Clamp01((0.92f - d) * 6f));
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }
    }
}
