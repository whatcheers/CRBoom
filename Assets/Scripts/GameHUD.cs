using System;
using CedarRally;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// What is drawn over the game. The reticle and a small map are always there; everything else comes with its moment and goes again.
    /// The look is in Ui.cs, the reasons in 3d-render/hud-design/RESEARCH.md. M opens the big map, H the controls, F9 hides it all.
    /// Auto-creates itself on scene load via RuntimeInitializeOnLoadMethod.
    /// </summary>
    public partial class GameHUD : MonoBehaviour
    {
        public static GameHUD Instance { get; private set; }
        public static bool HudVisible { get; set; } = true;
        const string UseMphPref = "CRBoom_UseMph";
        static bool useMph = true, useMphLoaded;
        public static bool UseMph
        {
            get
            {
                if (!useMphLoaded) { useMph = PlayerPrefs.GetInt(UseMphPref, 1) != 0; useMphLoaded = true; }
                return useMph;
            }
            set
            {
                useMphLoaded = true;
                if (useMph == value) return;
                useMph = value;
                PlayerPrefs.SetInt(UseMphPref, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }
        public static bool MapOpen { get; set; }
        public static bool HelpOpen { get; set; }
        public static bool BlocksGameplay => MapOpen || DevWheel.Open || MatchOverview.Active || Campaign.Watching;

        // Bounds of the source GIS texture, including the area beyond the reduced scene.
        // make_minimap_texture.py writes them beside the picture; without that file, the six first tiles.
        const float TileH = 804.672f;
        static Rect GisBounds = Rect.MinMaxRect(-3f * TileH, -3f * TileH, 3f * TileH, TileH);
        [Serializable] class MapMeta { public float min_x, min_z, max_x, max_z; }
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
            // Southeast expansion: car parks and roads from the map, so there is room to land. Shown once their tile is built
            new Landmark("Clark Field (Coe)",        "Mound View",     915f,  1532f,   0f),
            new Landmark("Van Vechten Park",         "Southeast",    2248f,  -678f, 160f),
            new Landmark("Jones Park",               "Southwest",    1259f, -2977f,   0f),
            new Landmark("Tait Cummins",             "Southwest",    2379f, -3498f, 330f),
            new Landmark("Prairie Park Fishery",     "Southeast",    2793f, -2720f, 135f),
            new Landmark("Sac & Fox Trail",          "Southeast",    3857f, -3273f,  60f),
            new Landmark("C.J. Moyna Quarry",        "Southeast",    4894f, -3706f, 110f),
            new Landmark("Prairie Creek Park",       "Southwest",     861f, -4330f, 270f),
            new Landmark("US 30 / C Street",         "Southwest",    2531f, -5535f, 180f),
        };

        const float MapEdge = 28, MapSize = 168;                                  // the small map: from the corner, and across
        const float NameFor = 1.6f;                                               // s the name of a weapon shows after changing to it

        Texture2D mapTex;
        bool travelFailed;
        float reticleSpread = 16f;
        readonly LaunchMeter launchMeter = new LaunchMeter();
        string held;
        float heldAt = -99;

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
            SceneManager.sceneLoaded += (_, __) => { MapOpen = false; HelpOpen = false; if (Instance) { Instance.launchMeter.Reset(); Instance.run.Reset(); Instance.freeSince = -1; } };
        }

        void Awake()
        {
            mapTex = Resources.Load<Texture2D>("UI/cedar_rapids_map");
            if (mapTex) mapTex.wrapMode = TextureWrapMode.Clamp;
            var meta = Resources.Load<TextAsset>("UI/cedar_rapids_map_meta");
            if (meta)
            {
                var m = JsonUtility.FromJson<MapMeta>(meta.text);
                if (m != null && m.max_x > m.min_x && m.max_z > m.min_z) GisBounds = Rect.MinMaxRect(m.min_x, m.min_z, m.max_x, m.max_z);
                else Debug.LogWarning("[GameHUD] cedar_rapids_map_meta.json has no usable bounds; using the six first tiles.");
            }
            run.Load();
        }

        void Update()
        {
            if (Keys.Down(Bind.Hud) && !DevWheel.Open && !GameMenu.OnTitle) HudVisible = !HudVisible;
            if (Keys.Down(Bind.Help) && !GameMenu.Open && !DevWheel.Open) HelpOpen = !HelpOpen;
            if (Keys.Down(Bind.Map) && !GameMenu.Open && !DevWheel.Open)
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

        void OnGUI()
        {
            float scale = GameMenu.ScaleGUI();
            float sw = Screen.width / scale;
            float sh = Screen.height / scale;

            if (GameMenu.Open) return;
            // Only the map has anything to click. The rest is drawn once a frame, not again for every key and mouse event.
            if (!MapOpen && Event.current.type != EventType.Repaint) return;
            if (MapOpen) { DrawFullMap(sw, sh); return; }
            travelFailed = false;
            if (HudVisible) Draw(sw, sh);
        }

        void Draw(float sw, float sh)
        {
            if (MatchOverview.Active) { DrawOverview(sw, sh); return; }

            var player = Player.Instance;
            var weapons = Weapons.Instance;
            var placer = ChargePlacer.Instance;
            var cam = Camera.main ? Camera.main : FindAnyObjectByType<Camera>();
            bool flying = player && player.Flying;
            bool driving = player && !flying && player.Now == Player.State.InCar && player.Car;

            MultiplayerHUD.Draw(cam, sw, sh);
            if (player && player.Now == Player.State.Artillery)
            {
                DrawGun(sw, sh, player.Gun, cam);
                if (Campaign.Active) DrawCampaign(sw, sh, player, cam);
                if (HelpOpen) DrawHelp(sw, sh);
                return;
            }
            if (player && player.Now == Player.State.InMachine) { player.Machine.DrawHud(sw, sh); return; }
            if (CamBotRaid.Active && !Campaign.Watching) DrawCamBot(sw, sh, cam);
            if (Campaign.Active) DrawCampaign(sw, sh, player, cam);
            else if (!CamBotRaid.Active) DrawMatch(sw, sh, player, cam);
            if (Campaign.Loading || Campaign.Watching || Campaign.Accomplished) return;

            Vector3 at = player ? MapPosition(player) : cam ? cam.transform.position : Vector3.zero;
            DrawMinimap(new Rect(MapEdge, sh - MapEdge - MapSize, MapSize, MapSize), at, cam ? cam.transform.eulerAngles.y : 0, player);
            if (player && !player.Dead && !flying) DrawRun(sw, CamBotRaid.Active || Match.Active ? 124 : 60);
            if (driving) { if (!player.IsPassenger) DrawDriving(sw, sh, player.Car); }
            else DrawHeld(sw, sh, flying);
            DrawCharges(sw, driving ? sh - 150 : sh - 48, placer, driving ? player.Car : null);
            DrawCentre(sw / 2, sh / 2, player, weapons);
            if (HelpOpen) DrawHelp(sw, sh);
        }

        // ------------------------------------------------------------------ The howitzer
        void DrawGun(float sw, float sh, SummitGun gun, Camera cam)
        {
            var p = cam.WorldToViewportPoint(gun.Impact);
            float x = Mathf.Clamp(p.x * sw, 20, sw - 20);
            float y = Mathf.Clamp((1 - p.y) * sh, 70, sh - 104);
            Color ink = gun.HasTarget ? Ui.Sun : Ui.Red;
            for (int i = -1; i <= 1; i += 2)
            {
                Tick(x + i * 17, y, 14, 2, ink);
                Tick(x, y + i * 17, 2, 14, ink);
            }
            Tick(x, y, 3, 3, ink);
            var line = new Rect(0, sh - 84, sw, 40);
            if (!gun.Ready && float.IsInfinity(gun.Remaining)) { if (!Campaign.Active) Ui.Prompt(sw / 2, sh - 60, Keys.Label(Bind.Reload), "Reload"); }   // the story has one shot
            else
            {
                Ui.Over(line, gun.HasTarget ? $"{gun.Range:N0} m" : "Out of range", 36, gun.HasTarget ? Ui.Cream : Ui.Red, TextAnchor.MiddleCenter);
                if (!gun.Ready)
                {
                    loadFrom = Mathf.Max(loadFrom, gun.Remaining);
                    Ui.Bar(new Rect(sw / 2 - 90, sh - 38, 180, 8), 1 - gun.Remaining / loadFrom, Ui.Sun);
                }
                else loadFrom = .1f;
            }
            if (Ui.Teach("gun")) Ui.Prompt(sw - 90, sh - 60, Keys.Label(Bind.Use), "Leave");
        }
        float loadFrom = .1f;

        // ------------------------------------------------------------------ The small map, bottom left
        void DrawMinimap(Rect frame, Vector3 pos, float yaw, Player player)
        {
            if (!mapTex) return;
            var mapRect = new Rect(frame.x + 3, frame.y + 3, frame.width - 6, frame.height - 6);
            Ui.Round(new Rect(frame.x - 2, frame.y, frame.width + 4, frame.height + 4), Ui.Fade(Ui.Night, .35f), 11);
            Rect world = MapBounds;
            float left = Mathf.Clamp(pos.x - MinimapSpanM * .5f, world.xMin, world.xMax - MinimapSpanM);
            float low = Mathf.Clamp(pos.z - MinimapSpanM * .5f, world.yMin, world.yMax - MinimapSpanM);
            var view = new Rect(left, low, MinimapSpanM, MinimapSpanM);
            GUI.DrawTextureWithTexCoords(mapRect, mapTex, MapUVs(view));

            Func<float, float, Vector2?> toScreen = (wx, wz) =>
            {
                float nx = (wx - view.xMin) / view.width, ny = 1f - (wz - view.yMin) / view.height;
                if (nx < .03f || nx > .97f || ny < .03f || ny > .97f) return null;
                return new Vector2(mapRect.x + nx * mapRect.width, mapRect.y + ny * mapRect.height);
            };
            DrawRoute(toScreen, 3f);
            DrawPlaces(toScreen, player, 4f);
            // Where to go stays on the edge of the map while it is further off
            if (Campaign.Active)
                foreach (var m in Campaign.Marks)
                    Ui.Diamond(Mathf.Clamp(mapRect.x + (m.at.x - view.xMin) / view.width * mapRect.width, mapRect.x + 8, mapRect.xMax - 8),
                        Mathf.Clamp(mapRect.yMax - (m.at.z - view.yMin) / view.height * mapRect.height, mapRect.y + 8, mapRect.yMax - 8), m.good ? Ui.Green : Ui.Sun, 6);
            if (!Campaign.Active) MultiplayerHUD.Map(mapRect, view, false);
            var here = toScreen(pos.x, pos.z);
            if (here.HasValue) Ui.Arrow(here.Value, yaw, 11);
            Ui.Round(frame, Ui.Cream, 9, 4);
        }

        // Cars, multipliers, the rival and dev marks, on either map
        void DrawPlaces(Func<float, float, Vector2?> toScreen, Player player, float half, bool big = false)
        {
            void Put(Vector3 at, Color c, bool diamond, float size)
            {
                var sp = toScreen(at.x, at.z);
                if (!sp.HasValue) return;
                if (diamond) Ui.Diamond(sp.Value.x, sp.Value.y, c, size); else Ui.Dot(sp.Value.x, sp.Value.y, c, size);
            }
            if (Campaign.Active && !big)
            {
                foreach (var person in StoryPerson.All)
                    if (person && person.isActiveAndEnabled) Put(person.transform.position, Ui.Green, false, half);
                var bot = CamBotFight.Now;
                if (bot && !bot.Beaten) Put(bot.transform.position, Ui.Red, false, half + 3);
                return;
            }
            if (player && player.AllCars != null)
                foreach (var c in player.AllCars)
                    if (c && PlayableArea.Contains(c.transform.position)) Put(c.transform.position, Ui.River, false, half);
            if (big && DevWheel.ToolsVisible)
                foreach (var m in DevWheel.ActiveMarks)
                    if (PlayableArea.Contains(m.worldPos)) Put(m.worldPos, DevWheel.CategoryColor(m.category), true, half);
            var boosts = Match.Boosts;
            if (boosts && !Campaign.Active && !CamBotRaid.Active)
                for (int i = 0; i < Boosts.Count; i++) if (boosts.There(i)) Put(boosts.At(i), Ui.Sun, true, half + 1);
            var foe = Match.Active ? Rival.Body : PracticeBot.Body;
            if (foe && !foe.Dead) Put(foe.Position, Ui.Red, false, half + 1);
            if (CamBotRaid.Active && CamBotRaid.Bot) Put(CamBotRaid.Bot.Position, Ui.Red, false, half + 3);
        }

        // ------------------------------------------------------------------ Bottom right
        // What is in the hands, for a moment after changing it. The reticle tells rockets from charges after that
        void DrawHeld(float sw, float sh, bool flying)
        {
            var w = Weapons.Instance;
            string name = !w || flying || Player.Instance && Player.Instance.Now != Player.State.OnFoot ? held
                : Weapons.Holstered ? Campaign.Active ? "Crowbar" : "Hands"
                : w.Now == Weapon.Rockets ? "RPG-7" : Campaign.Active && Campaign.C5 ? "C5" : "C4";
            if (name != held) { if (held != null) heldAt = Time.unscaledTime; held = name; }
            float left = heldAt + NameFor - Time.unscaledTime;
            if (left > 0) Ui.Over(new Rect(sw - 428, sh - 118, 400, 40), held, 32, Ui.Fade(Ui.Cream, Mathf.Clamp01(left * 3)), TextAnchor.MiddleRight);
        }

        // Charges waiting, and the key that sets them off
        void DrawCharges(float sw, float middle, ChargePlacer placer, RallyCar car)
        {
            int armed = placer ? placer.ArmedCount : 0;
            bool jeep = car && car.GetComponent<BombJeep>();
            if (armed == 0 && !jeep) return;
            string count = armed > 0 ? armed.ToString() : "", press = Keys.Label(Bind.Detonate);
            float wide = armed > 0 ? Ui.Width(count, Ui.Large, true) + 14 : 0, key = Ui.KeyWidth(press);
            Ui.Key(sw - 28 - wide - key, middle, press);
            Ui.Over(new Rect(sw - 28 - wide + 14, middle - 26, wide, 48), count, Ui.Large, Ui.Cream);
        }

        void DrawDriving(float sw, float sh, RallyCar car)
        {
            float right = sw - 32;
            string unit = UseMph ? "mph" : "km/h", speed = Mathf.RoundToInt(car.speedKmh * (UseMph ? .621371f : 1)).ToString();
            float unitWide = Ui.Width(unit, Ui.Body);
            Ui.Over(new Rect(right - unitWide, sh - 78, unitWide + 4, 32), unit, Ui.Body, Ui.Cream, TextAnchor.MiddleLeft, false);
            Ui.Over(new Rect(right - unitWide - 210, sh - 126, 200, 88), speed, 88, Ui.Cream, TextAnchor.MiddleRight);
            string gear = car.reverse ? "R" : car.currentGear <= 0 ? "N" : car.currentGear.ToString();
            Ui.Over(new Rect(right - 204, sh - 84, 40, 44), gear, Ui.Large, car.reverse ? Ui.Red : Ui.Sun);
            float revs = car.engineRpm / Mathf.Max(car.physics?.engine?.rpmLimit ?? 8000f, 1000f);
            Ui.Bar(new Rect(right - 204, sh - 36, 204, 8), revs, revs > .88f ? Ui.Red : Ui.Cream);
            if (!string.IsNullOrEmpty(car.label))
                Ui.Over(new Rect(right - 260, sh - 154, 260, 26), car.label, Ui.Small, Ui.Fade(Ui.Cream, 0.8f), TextAnchor.MiddleRight);
        }

        // ------------------------------------------------------------------ Middle of the screen
        static void Tick(float x, float y, float w, float h, Color ink)
        {
            DrawRect(new Rect(x - w / 2 - 1, y - h / 2 - 1, w + 2, h + 2), Ui.Fade(Ui.Night, .55f * ink.a));
            DrawRect(new Rect(x - w / 2, y - h / 2, w, h), ink);
        }

        void DrawCentre(float cx, float cy, Player player, Weapons weapons)
        {
            if (!player || player.Flying || player.Dead) return;                  // DrawMatch says when he is back
            float below = cy + 96;
            if (player.Now == Player.State.Splatted)
            {
                Ui.Over(new Rect(cx - 100, below - 24, 200, 48), $"{Mathf.CeilToInt(player.SplatRemaining)}", Ui.Large, Ui.Cream, TextAnchor.MiddleCenter);
                return;
            }
            if (player.Now == Player.State.Down)
            {
                if (player.Latched) { if (player.CanClimbFromLatch && Ui.Teach("climb")) Ui.Prompt(cx, below, Keys.Label(Bind.Forward), "Climb"); }
                else if (player.CanLatch && Ui.Teach("latch")) Ui.Prompt(cx, below, Keys.Label(Bind.Jump), "Hold on");
                return;
            }
            if (player.Now == Player.State.InCar && Campaign.Owns(Weapon.Charges)) Tick(cx, cy, 3, 3, Ui.Cream);   // where a click plants a charge
            if (player.IsPassenger && !player.PassengerLocked) Ui.Prompt(cx, below, Keys.Label(Bind.Use), "Get out");
            if (!player.Aiming) return;
            if (player.Gun && player.Gun.InReach) { Ui.Prompt(cx, below, Keys.Label(Bind.Use), "Howitzer"); return; }
            if (player.Climbing) return;
            if (!Weapons.Holstered && weapons) DrawReticle(cx, cy, weapons);

            if (HeavyMachine.InReach(player) is { } machine) Ui.Prompt(cx, below, Keys.Label(Bind.Use), machine.Label);
            else if (player.NearCar) Ui.Prompt(cx, below, Keys.Label(Bind.Use), player.NearCar.Invites ? "Ride" : "Drive");
            else if (player.NearParkedCarDrivable && !string.IsNullOrEmpty(player.NearParkedCarName))
                Ui.Prompt(cx, below, Keys.Label(Bind.Use), $"Drive {player.NearParkedCarName}");
            else if (ParkedCarManager.Instance && ParkedCarManager.Instance.LockedNoticeRemaining > 0f)
                Ui.Over(new Rect(cx - 100, below - 16, 200, 32), "Locked", Ui.Body, Ui.Fade(Ui.Cream, Mathf.Clamp01(ParkedCarManager.Instance.LockedNoticeRemaining / .4f)), TextAnchor.MiddleCenter);
        }

        void DrawReticle(float cx, float cy, Weapons weapons)
        {
            Color ink = weapons.AimedDestructible ? Ui.Sun : Ui.Cream;
            Tick(cx, cy, 2, 2, ink);
            if (weapons.Now != Weapon.Rockets)
            {
                const float b = 12, arm = 6;                                      // corners, for something to stick on
                for (int x = -1; x <= 1; x += 2)
                    for (int y = -1; y <= 1; y += 2)
                    {
                        Tick(cx + x * (b - arm / 2), cy + y * b, arm, 2, ink);
                        Tick(cx + x * b, cy + y * (b - arm / 2), 2, arm, ink);
                    }
                return;
            }
            float len = weapons.IsZoomed ? 14 : 10, mid = reticleSpread + len / 2;
            for (int side = -1; side <= 1; side += 2)
            {
                Tick(cx + side * mid, cy, len, 2, ink);
                Tick(cx, cy + side * mid, 2, len, ink);
            }
            if (!weapons.Loaded) Ui.Bar(new Rect(cx - 34, cy + 44, 68, 6), weapons.ReloadProgress, Ui.Sun);

            // Rockets left, beside the aim where the eyes are. Only the campaign counts them
            if (!Campaign.Active || !Campaign.HasLauncher || Campaign.Endless) return;
            for (int i = 0; i < Campaign.FullRockets; i++)
            {
                var slot = new Rect(cx + 44 + i * 10, cy + 16, 6, 16);
                Ui.Round(new Rect(slot.x - 1, slot.y - 1, 8, 18), Ui.Fade(Ui.Night, .6f), 3);
                Ui.Round(slot, i < Campaign.Rockets ? Ui.Cream : Campaign.Rockets == 0 ? Ui.Fade(Ui.Red, .8f) : Ui.Fade(Ui.Cream, .22f), 2);
            }
            int spare = Campaign.Rockets - Campaign.FullRockets;
            if (spare > 0) Ui.Over(new Rect(cx + 48 + Campaign.FullRockets * 10, cy + 10, 80, 28), $"+{spare}", Ui.Small, Ui.Cream);
        }

        // ------------------------------------------------------------------ The big map and fast travel (M)
        void DrawFullMap(float sw, float sh)
        {
            DrawRect(new Rect(0, 0, sw, sh), Ui.Fade(Ui.Night, .7f));
            float w = Mathf.Min(sw - 60f, 1240f), h = Mathf.Min(sh - 60f, 780f);
            var sign = new Rect((sw - w) / 2, (sh - h) / 2, w, h);
            Ui.Sign(sign);
            var player = Player.Instance;
            Ui.Text(new Rect(sign.x + 26, sign.y + 12, 400, 50), "Cedar Rapids", 42, Ui.Navy, TextAnchor.MiddleLeft, true);
            if (DrawButton(new Rect(sign.xMax - 62, sign.y + 18, 40, 38), "X", true)) MapOpen = false;
            if (travelFailed) Ui.Text(new Rect(sign.x + 300, sign.y + 12, w - 400, 50), "Nowhere safe to land there", 25, Ui.Red, TextAnchor.MiddleRight);

            // Places
            float side = 250, y = sign.y + 76, bottom = sign.yMax - 28;
            int places = 0;
            foreach (var lm in Landmarks) if (PlayableArea.Contains(lm.XZ.x, lm.XZ.y)) places++;
            if (Campaign.Active) DrawAimIn(new Rect(sign.x + 24, y, side, bottom - y));
            else
            {
                float step = Mathf.Min(48f, (bottom - y) / Mathf.Max(1, places));
                foreach (var lm in Landmarks)
                {
                    if (!PlayableArea.Contains(lm.XZ.x, lm.XZ.y)) continue;
                    if (DrawButton(new Rect(sign.x + 24, y, side, step - 6), lm.Name, false, SessionManager.AllowTravel))
                    {
                        Vector3 target = PlayableArea.Active && player && lm.Name == "Alliant Tower"
                            ? player.DowntownStart : new Vector3(lm.XZ.x, 0, lm.XZ.y);
                        FastTravel(player, target.x, target.z, lm.Yaw, nearLandmark: true);
                    }
                    y += step;
                }
            }

            // The map, cropped to the playable area
            if (!mapTex) return;
            var room = new Rect(sign.x + side + 48, sign.y + 76, w - side - 74, h - 76 - 28);
            Rect world = MapBounds;
            float aspect = world.width / world.height, mw = room.width, mh = mw / aspect;
            if (mh > room.height) { mh = room.height; mw = mh * aspect; }
            var mapRect = new Rect(room.x + (room.width - mw) / 2, room.y + (room.height - mh) / 2, mw, mh);
            GUI.DrawTextureWithTexCoords(mapRect, mapTex, MapUVs(world));
            DrawOutline(mapRect, Ui.Navy, 2);

            Func<float, float, Vector2?> at = (wx, wz) => new Vector2(
                mapRect.x + (wx - world.xMin) / world.width * mapRect.width,
                mapRect.y + (1f - (wz - world.yMin) / world.height) * mapRect.height);
            if (Event.current.type == EventType.Repaint)
            {
                if (!Campaign.Active)
                    foreach (var lm in Landmarks)
                        if (PlayableArea.Contains(lm.XZ.x, lm.XZ.y)) { var sp = at(lm.XZ.x, lm.XZ.y).Value; Ui.Dot(sp.x, sp.y, Ui.Cream, 4); }
                DrawRoute(at, 4f);
                DrawPlaces(at, player, 5f, true);
                if (Campaign.Active)
                    foreach (var m in Campaign.Marks)
                    {
                        var sp = at(m.at.x, m.at.z).Value;
                        if (!mapRect.Contains(sp)) continue;
                        Ui.Diamond(sp.x, sp.y, m.good ? Ui.Green : Ui.Sun, 9);
                        if (Campaign.Marks.Count == 1) Ui.Over(new Rect(sp.x - 150, sp.y + 10, 300, 28), Ui.Place(m.name), Ui.Small, Ui.Cream, TextAnchor.MiddleCenter);
                    }
                MultiplayerHUD.Map(mapRect, world, true);
                if (player)
                {
                    var p = MapPosition(player);
                    var cam = Camera.main ? Camera.main : FindAnyObjectByType<Camera>();
                    Ui.Arrow(at(p.x, p.z).Value, cam ? cam.transform.eulerAngles.y : 0f, 14);
                }
            }

            var e = Event.current;
            if (e.type != EventType.MouseDown || e.button != 0 || !mapRect.Contains(e.mousePosition)) return;
            float u = (e.mousePosition.x - mapRect.x) / mapRect.width, v = 1f - (e.mousePosition.y - mapRect.y) / mapRect.height;
            FastTravel(player, world.xMin + u * world.width, world.yMin + v * world.height, 0f);
            e.Use();
        }

        // The objective, in the column beside the big map
        void DrawAimIn(Rect at)
        {
            if (string.IsNullOrEmpty(Campaign.Objective)) return;
            string text = Campaign.Objective + (string.IsNullOrEmpty(Campaign.Detail) ? "" : $"\n\n<color={Ui.Tag(Ui.Teal)}>{Campaign.Detail}</color>");
            Ui.Text(at, text, 28, Ui.Navy, TextAnchor.UpperLeft, false, true);
        }

        void FastTravel(Player player, float x, float z, float yaw, bool nearLandmark = false)
        {
            travelFailed = !player || !player.TryTeleportTo(new Vector3(x, 0f, z), yaw, nearLandmark);
            if (!travelFailed) MapOpen = false;
        }

        // ------------------------------------------------------------------ Controls (H)
        static (string key, string what)[] Controls()
        {
            static string K(Bind b) => Keys.Label(b);
            return new[]
            {
                (K(Bind.Boost), "Boost"), ($"{K(Bind.Forward)} + {K(Bind.Jump)}", "Climb a wall"), (K(Bind.Tumble), "Go limp in the air"), ($"Hold {K(Bind.Jump)}", "Grab on while tumbling"),
                ($"{K(Bind.Rockets)}  {K(Bind.Charges)}  {K(Bind.Holster)}", "Rockets, charges, holster"), (K(Bind.Fire), "Fire, plant"), (K(Bind.Zoom), "Zoom"), ("Scroll", "Zoom / First person"), (K(Bind.Detonate), "Set off charges"),
                (K(Bind.Use), "Get in, get out"), (K(Bind.Brake), "Brake"), (K(Bind.Handbrake), "Handbrake"), ($"{K(Bind.CarView)}  {K(Bind.LookLeft)}  {K(Bind.LookRight)}  {K(Bind.LookBack)}", "Views from the car"),
                ("Enter", "Start a match"), (K(Bind.Map), "Map"), (K(Bind.Bot), "Practice bot"), (K(Bind.Fly), "Fly"), (K(Bind.NextSong), "Next song"), (K(Bind.TimeOfDay), "Time of day"), (K(Bind.Hud), "Hide all this"), ("F7", "Skip to an act"),
            };
        }

        void DrawHelp(float sw, float sh)
        {
            const float Row = 34, Column = 400;
            var controls = Controls();
            int half = (controls.Length + 1) / 2;
            var box = new Rect(sw / 2 - Column - 20, sh / 2 - half * Row / 2 - 50, Column * 2 + 40, half * Row + 100);
            Ui.Sign(box);
            Ui.Text(new Rect(box.x + 30, box.y + 14, 300, 48), "Controls", 38, Ui.Navy, TextAnchor.MiddleLeft, true);
            for (int i = 0; i < controls.Length; i++)
            {
                float x = box.x + 30 + i / half * Column, y = box.y + 72 + i % half * Row;
                Ui.Text(new Rect(x, y, 130, Row), controls[i].key, Mathf.Min(24, 24 * 126 / Ui.Width(controls[i].key, 24, true)), Ui.Navy, TextAnchor.MiddleLeft, true);
                Ui.Text(new Rect(x + 132, y, 260, Row), controls[i].what, 24, Ui.Teal);
            }
        }

        // ------------------------------------------------------------------ Drawing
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

        static bool DrawButton(Rect r, string label, bool centre, bool works = true)
        {
            bool hover = works && r.Contains(Event.current.mousePosition);
            Ui.Round(r, hover ? Ui.River : Ui.Fade(Ui.River, .14f), 5);
            Ui.Text(new Rect(r.x + (centre ? 0 : 14), r.y, r.width - (centre ? 0 : 14), r.height), label, 23, hover ? Ui.Cream : Ui.Navy, centre ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft, true);
            return works && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }
    }
}
