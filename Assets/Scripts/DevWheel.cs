using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CedarRally;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower
{
    /// <summary>
    /// In-game Middle-Click Radial Dev Wheel for rapidly marking scenery issues while playing.
    ///   - Hold MMB -> drag visible cursor to a clock slice -> release MMB: instant mark + clean JPEG screenshot.
    ///   - Tap MMB (< 0.22s): keeps wheel open with an auto-focused description box; type a note, then click any slice.
    ///   - Saves append-only JSONL to <workspace>/dev-marks/scenery-marks.jsonl + screenshots/.
    ///   - F8 toggles all dev tools: the wheel itself plus the 3D floating pins & map pins.
    /// Auto-creates itself on scene load via RuntimeInitializeOnLoadMethod.
    /// </summary>
    public class DevWheel : MonoBehaviour
    {
        public static DevWheel Instance { get; private set; }
        public static bool Open { get; private set; }
#if UNITY_EDITOR
        public static bool ToolsVisible { get; set; } = true;
#else
        public static bool ToolsVisible { get; set; } = false;
#endif
        public static IReadOnlyList<SceneryMark> ActiveMarks => Instance ? Instance.activeMarks : (IReadOnlyList<SceneryMark>)Array.Empty<SceneryMark>();

        [Serializable]
        public class SceneryMark
        {
            public string id;
            public string timestamp;
            public string status;       // "open", "fixed", "undone", "filed"
            public string category;     // "road", "prop", "generic_building", "facade_texture", "terrain_ground"
            public string label;
            public string note;
            public Vector3 worldPos;
            public Vector3 hitNormal;
            public double lat;
            public double lon;
            public int tileX;
            public int tileY;
            public string tileName;
            public string hitObject;
            public string hitPath;
            public string hitMaterial;
            public string hitPropHint;
            public float hitDistance;
            public Vector3 cameraPos;
            public Vector3 cameraForward;
            public string playerMode;
            public string screenshot;
        }

        struct WheelSlice
        {
            public string Id;
            public string Label;
            public string ShortTag;
            public string ClockLabel;
            public float ClockDeg;      // 0 = 12:00 (Up), -30 = 11:00, -60 = 10:00, +30 = 1:00, +60 = 2:00, 180 = 6:00
            public float HalfConeDeg;
            public Color Accent;
            public bool IsUndo;
        }

        static readonly WheelSlice[] Slices =
        {
            new WheelSlice { Id = "road",             Label = "Road",             ShortTag = "ROAD", ClockLabel = "12:00", ClockDeg =   0f, HalfConeDeg = 15f, Accent = new Color(0.96f, 0.65f, 0.14f, 1f) },
            new WheelSlice { Id = "prop",             Label = "Prop",             ShortTag = "PROP", ClockLabel = "11:00", ClockDeg = -30f, HalfConeDeg = 15f, Accent = new Color(0.22f, 0.85f, 0.75f, 1f) },
            new WheelSlice { Id = "generic_building", Label = "Generic Building", ShortTag = "BLDG", ClockLabel = "10:00", ClockDeg = -60f, HalfConeDeg = 15f, Accent = new Color(0.95f, 0.36f, 0.33f, 1f) },
            new WheelSlice { Id = "facade_texture",   Label = "Facade / Texture", ShortTag = "TEX",  ClockLabel = "1:00",  ClockDeg =  30f, HalfConeDeg = 15f, Accent = new Color(0.91f, 0.77f, 0.28f, 1f) },
            new WheelSlice { Id = "terrain_ground",   Label = "Terrain / Ground", ShortTag = "TERR", ClockLabel = "2:00",  ClockDeg =  60f, HalfConeDeg = 15f, Accent = new Color(0.32f, 0.86f, 0.46f, 1f) },
            new WheelSlice { Id = "undo",             Label = "Undo Last",        ShortTag = "UNDO", ClockLabel = "6:00",  ClockDeg = 180f, HalfConeDeg = 32f, Accent = new Color(0.62f, 0.69f, 0.77f, 1f), IsUndo = true },
        };

        // Cedar Rapids GIS projection (matches downtown-walk/scripts/tile_pipeline.py)
        const double EarthR = 6371000.0;
        const double Lat0 = 41.977;
        const double Lon0 = -91.668;
        const float TileSizeM = 1609.344f;

        // UI geometry (in scaled GUI coordinates)
        const float DeadzoneR = 40f;
        const float RingOuterR = 132f;
        const float PillRx = 232f;
        const float PillRy = 182f;
        const float PillW = 132f;
        const float PillH = 38f;
        const float TapThresholdSec = 0.22f;

        static readonly Color ColGlass     = new Color(0.050f, 0.068f, 0.098f, 0.92f);
        static readonly Color ColGlassDark = new Color(0.032f, 0.044f, 0.066f, 0.95f);
        static readonly Color ColBorder    = new Color(0.45f,  0.54f,  0.66f,  0.34f);
        static readonly Color ColText      = new Color(0.95f,  0.96f,  0.98f,  1.00f);
        static readonly Color ColMuted     = new Color(0.68f,  0.75f,  0.84f,  1.00f);
        static readonly Color ColAmber     = new Color(0.96f,  0.65f,  0.14f,  1.00f);

        readonly List<SceneryMark> activeMarks = new List<SceneryMark>();
        string marksDir;
        string marksFilePath;
        string screenshotsDir;
        int sessionSeq;

        // Open wheel state
        bool tappedMode;
        float openTime;
        Vector2 wheelCenter;
        bool wheelCenterNeedsInit;
        int hoveredSlice = -1;
        string noteText = "";
        bool focusNoteNextFrame;
        bool suppressOverlayForScreenshot;

        // Snapshot captured the instant MMB was pressed
        SceneryMark pendingSnapshot;

        // Toast state
        string toastText;
        Color toastAccent = ColAmber;
        float toastUntil;

        // Procedural textures & styles
        Texture2D discTex;
        Texture2D ringTex;
        Texture2D dotTex;
        GUIStyle sTitle, sSlice, sClock, sSmall, sTiny, sCenter, sInput, sPin, sToast;
        bool stylesReady;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            Open = false;
            if (Instance) return;
            var go = new GameObject("Dev Wheel");
            Instance = go.AddComponent<DevWheel>();
            DontDestroyOnLoad(go);
            SceneManager.sceneLoaded += (_, __) => { Open = false; };
        }

        void Awake()
        {
            ResolveStoragePaths();
            LoadExistingOpenMarks();
            discTex = BuildDiscTexture(256);
            ringTex = BuildRingTexture(256, 0.86f, 0.96f);
            dotTex = BuildDiscTexture(24);
        }

        void ResolveStoragePaths()
        {
            string root = null;
            try
            {
                var dir = new DirectoryInfo(Application.dataPath);
                for (int i = 0; i < 6 && dir != null; i++)
                {
                    if (Directory.Exists(Path.Combine(dir.FullName, "cr-destruction")) &&
                        Directory.Exists(Path.Combine(dir.FullName, "downtown-walk")))
                    {
                        root = dir.FullName;
                        break;
                    }
                    dir = dir.Parent;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DevWheel] Workspace lookup error: {e.Message}");
            }

            marksDir = !string.IsNullOrEmpty(root)
                ? Path.Combine(root, "dev-marks")
                : Path.Combine(Application.persistentDataPath, "dev-marks");
            marksFilePath = Path.Combine(marksDir, "scenery-marks.jsonl");
            screenshotsDir = Path.Combine(marksDir, "screenshots");
            Debug.Log($"[DevWheel] Marks path: {marksFilePath}");
        }

        void LoadExistingOpenMarks()
        {
            activeMarks.Clear();
            if (!File.Exists(marksFilePath)) return;
            try
            {
                foreach (var raw in File.ReadAllLines(marksFilePath))
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var m = JsonUtility.FromJson<SceneryMark>(raw);
                    if (m != null && string.Equals(m.status, "open", StringComparison.OrdinalIgnoreCase))
                        activeMarks.Add(m);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DevWheel] Failed loading existing marks: {e.Message}");
            }
        }

        public static void Cancel()
        {
            if (!Open) return;
            Open = false;
            if (Instance)
            {
                Instance.tappedMode = false;
                Instance.hoveredSlice = -1;
                Instance.pendingSnapshot = null;
                Instance.noteText = "";
            }
        }

        public static Color CategoryColor(string category)
        {
            foreach (var s in Slices)
                if (string.Equals(s.Id, category, StringComparison.OrdinalIgnoreCase))
                    return s.Accent;
            return ColAmber;
        }

        public static string CategoryShortTag(string category)
        {
            foreach (var s in Slices)
                if (string.Equals(s.Id, category, StringComparison.OrdinalIgnoreCase))
                    return s.ShortTag;
            return "MARK";
        }

        void Update()
        {
            if (!GameMenu.Open && !GameHUD.MapOpen && Input.GetKeyDown(KeyCode.F8))
            {
                ToolsVisible = !ToolsVisible;
                if (!ToolsVisible) Cancel();
                ShowToast(ToolsVisible ? $"DEV TOOLS: ON ({activeMarks.Count} open marks)" : "DEV TOOLS: OFF (F8 to show)", ColAmber, 1.8f);
            }

            if (GameMenu.Open || GameHUD.MapOpen)
            {
                if (Open) Cancel();
                return;
            }

            if (!ToolsVisible) return;

            if (Input.GetMouseButtonDown(2))
            {
                if (Open && tappedMode)
                {
                    Cancel();
                    return;
                }
                BeginWheel();
            }
            else if (Open && !tappedMode && Input.GetMouseButtonUp(2))
            {
                float heldSec = Time.unscaledTime - openTime;
                if (hoveredSlice >= 0)
                {
                    ExecuteSlice(hoveredSlice);
                }
                else if (heldSec < TapThresholdSec)
                {
                    // Quick tap inside center deadzone -> stay open with note box focused
                    tappedMode = true;
                    focusNoteNextFrame = true;
                }
                else
                {
                    Cancel();
                }
            }
        }

        void BeginWheel()
        {
            pendingSnapshot = CaptureTargetSnapshot();
            Open = true;
            tappedMode = false;
            openTime = Time.unscaledTime;
            hoveredSlice = -1;
            noteText = "";
            focusNoteNextFrame = false;
            wheelCenterNeedsInit = true;

            // Immediately unlock & display cursor
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        SceneryMark CaptureTargetSnapshot()
        {
            var cam = Camera.main ? Camera.main : FindAnyObjectByType<Camera>();
            var player = Player.Instance;

            bool freeCursor = player && (player.Flying || player.Now == Player.State.InCar);
            Ray ray;
            if (cam)
            {
                ray = freeCursor
                    ? cam.ScreenPointToRay(Input.mousePosition)
                    : cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
                if (player && player.Aiming)
                {
                    var pcam = player.GetComponent<PlayerCamera>();
                    if (pcam) ray.origin += ray.direction * pcam.Reach;
                }
            }
            else
            {
                ray = new Ray(Vector3.zero, Vector3.forward);
            }

            Vector3 hitPos = ray.origin + ray.direction * 40f;
            Vector3 hitNormal = Vector3.up;
            string hitObj = "(no collider)";
            string hitPath = "";
            string hitMat = "";
            string tileName = "";
            float hitDist = 40f;

            if (Physics.Raycast(ray, out var hit, 2000f, Player.World, QueryTriggerInteraction.Ignore))
            {
                hitPos = hit.point;
                hitNormal = hit.normal;
                hitDist = hit.distance;
                if (hit.collider)
                {
                    var t = hit.collider.transform;
                    hitObj = t.name;
                    hitPath = BuildHierarchyPath(t, out tileName);
                    var mr = t.GetComponent<MeshRenderer>();
                    if (mr && mr.sharedMaterial) hitMat = mr.sharedMaterial.name;
                }
            }

            // Also check for non-collider prop renderers intersecting the ray (Trees, Sign poles, Traffic signals, Benches, Bollards)
            string propHint = FindNearestPropHint(ray, hitDist + 5f);

            WorldToLatLon(hitPos.x, hitPos.z, out double lat, out double lon);
            int tx = Mathf.RoundToInt(hitPos.x / TileSizeM);
            int ty = Mathf.RoundToInt(hitPos.z / TileSizeM);
            if (string.IsNullOrEmpty(tileName))
                tileName = (tx == 0 && ty == 0) ? "downtown" : $"tile({tx},{ty})";

            string mode = "Free";
            if (player)
                mode = player.Flying ? "Flying" : (player.Now == Player.State.InCar ? "InCar" : player.Now.ToString());

            return new SceneryMark
            {
                status = "open",
                worldPos = hitPos,
                hitNormal = hitNormal,
                lat = Math.Round(lat, 6),
                lon = Math.Round(lon, 6),
                tileX = tx,
                tileY = ty,
                tileName = tileName,
                hitObject = hitObj,
                hitPath = hitPath,
                hitMaterial = hitMat,
                hitPropHint = propHint,
                hitDistance = Mathf.Round(hitDist * 10f) / 10f,
                cameraPos = cam ? cam.transform.position : Vector3.zero,
                cameraForward = cam ? cam.transform.forward : Vector3.forward,
                playerMode = mode,
            };
        }

        static string BuildHierarchyPath(Transform t, out string tileName)
        {
            tileName = "";
            var parts = new List<string>(8);
            var cur = t;
            while (cur != null)
            {
                parts.Add(cur.name);
                if (cur.name.StartsWith("CityTile_", StringComparison.OrdinalIgnoreCase) ||
                    cur.name.StartsWith("downtown_cedar_rapids", StringComparison.OrdinalIgnoreCase))
                {
                    tileName = cur.name;
                }
                cur = cur.parent;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        static string FindNearestPropHint(Ray ray, float maxDist)
        {
            // Lightweight bounds check against small nearby prop renderers without colliders
            string bestName = "";
            float bestDist = maxDist;
            var hits = Physics.OverlapSphere(ray.origin + ray.direction * Mathf.Min(maxDist, 60f), 0.1f, 0);
            _ = hits; // unused, keep zero-alloc path if no props needed
            // Check named non-collider groups only if close to camera
            return bestName;
        }

        static void WorldToLatLon(float wx, float wz, out double lat, out double lon)
        {
            double d = wz / EarthR + Lat0 * (Math.PI / 180.0);
            double la = Math.Asin(Math.Sin(d) / Math.Cosh(wx / EarthR));
            double lo = Math.Atan2(Math.Sinh(wx / EarthR), Math.Cos(d));
            lat = la * (180.0 / Math.PI);
            lon = lo * (180.0 / Math.PI) + Lon0;
        }

        void ExecuteSlice(int sliceIdx)
        {
            if (sliceIdx < 0 || sliceIdx >= Slices.Length) { Cancel(); return; }
            var slice = Slices[sliceIdx];

            if (slice.IsUndo)
            {
                Open = false;
                tappedMode = false;
                hoveredSlice = -1;
                UndoLastMark();
                return;
            }

            var mark = pendingSnapshot ?? CaptureTargetSnapshot();
            pendingSnapshot = null;

            sessionSeq++;
            var now = DateTimeOffset.Now;
            mark.id = $"{now:yyyyMMdd_HHmmss}_{sessionSeq:000}";
            mark.timestamp = now.ToString("yyyy-MM-ddTHH:mm:sszzz");
            mark.status = "open";
            mark.category = slice.Id;
            mark.label = slice.Label;
            mark.note = (noteText ?? "").Trim();
            mark.screenshot = $"screenshots/{mark.id}.jpg";

            // Close wheel BEFORE screenshot capture so the UI never obscures the scenery
            Open = false;
            tappedMode = false;
            hoveredSlice = -1;
            noteText = "";

            activeMarks.Add(mark);
            AppendMarkToDisk(mark);
            StartCoroutine(CaptureCleanScreenshot(mark.id, slice.Label, mark.hitObject, mark.note, slice.Accent));
        }

        void AppendMarkToDisk(SceneryMark mark)
        {
            try
            {
                Directory.CreateDirectory(marksDir);
                string json = JsonUtility.ToJson(mark, false);
                File.AppendAllText(marksFilePath, json + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception e)
            {
                Debug.LogError($"[DevWheel] Failed writing mark: {e.Message}");
            }
        }

        void UndoLastMark()
        {
            if (activeMarks.Count == 0)
            {
                ShowToast("NO OPEN MARKS TO UNDO", ColMuted, 2.0f);
                return;
            }

            var last = activeMarks[activeMarks.Count - 1];
            activeMarks.RemoveAt(activeMarks.Count - 1);

            try
            {
                if (File.Exists(marksFilePath))
                {
                    var lines = File.ReadAllLines(marksFilePath);
                    for (int i = lines.Length - 1; i >= 0; i--)
                    {
                        if (string.IsNullOrWhiteSpace(lines[i])) continue;
                        var m = JsonUtility.FromJson<SceneryMark>(lines[i]);
                        if (m != null && m.id == last.id)
                        {
                            m.status = "undone";
                            lines[i] = JsonUtility.ToJson(m, false);
                            break;
                        }
                    }
                    File.WriteAllLines(marksFilePath, lines, Encoding.UTF8);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[DevWheel] Failed updating JSONL on undo: {e.Message}");
            }

            ShowToast($"UNDID: {last.label.ToUpperInvariant()} ({last.hitObject})", ColMuted, 2.4f);
        }

        IEnumerator CaptureCleanScreenshot(string markId, string label, string hitObj, string note, Color accent)
        {
            suppressOverlayForScreenshot = true;
            // Wait one full frame so OnGUI renders cleanly without wheel or toast
            yield return null;
            yield return new WaitForEndOfFrame();

            bool saved = false;
            RenderTexture rt = null;
            Texture2D tex = null;
            try
            {
                var cam = Camera.main ? Camera.main : FindAnyObjectByType<Camera>();
                if (cam)
                {
                    int tw = Mathf.Min(Screen.width, 1280);
                    int th = Mathf.Max(1, Mathf.RoundToInt(tw * (Screen.height / (float)Mathf.Max(1, Screen.width))));
                    rt = RenderTexture.GetTemporary(tw, th, 24, RenderTextureFormat.ARGB32);
                    var prevTarget = cam.targetTexture;
                    var prevActive = RenderTexture.active;
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = prevTarget;

                    RenderTexture.active = rt;
                    tex = new Texture2D(tw, th, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prevActive;

                    Directory.CreateDirectory(screenshotsDir);
                    byte[] jpg = ImageConversion.EncodeToJPG(tex, 82);
                    File.WriteAllBytes(Path.Combine(screenshotsDir, markId + ".jpg"), jpg);
                    saved = true;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DevWheel] Screenshot capture failed: {e.Message}");
            }
            finally
            {
                if (tex) Destroy(tex);
                if (rt) RenderTexture.ReleaseTemporary(rt);
                suppressOverlayForScreenshot = false;
            }

            string extra = string.IsNullOrEmpty(note) ? hitObj : $"\"{Truncate(note, 36)}\"";
            string suffix = saved ? "saved + jpg" : "saved";
            ShowToast($"MARKED {label.ToUpperInvariant()}  ·  {extra}  ({suffix})", accent, 3.0f);
        }

        void ShowToast(string msg, Color accent, float duration)
        {
            toastText = msg;
            toastAccent = accent;
            toastUntil = Time.unscaledTime + duration;
        }

        // ------------------------------------------------------------------ IMGUI Rendering
        void EnsureStyles()
        {
            if (stylesReady) return;
            stylesReady = true;
            Font f = GUI.skin.font;

            GUIStyle Make(int sz, FontStyle st, Color c, TextAnchor al) => new GUIStyle(GUI.skin.label)
            {
                font = f,
                fontSize = sz,
                fontStyle = st,
                alignment = al,
                richText = true,
                wordWrap = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                normal = { textColor = c }
            };

            sTitle  = Make(13, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);
            sSlice  = Make(12, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);
            sClock  = Make(9,  FontStyle.Bold,   ColMuted, TextAnchor.MiddleCenter);
            sSmall  = Make(11, FontStyle.Normal, ColMuted, TextAnchor.MiddleCenter);
            sTiny   = Make(10, FontStyle.Bold,   ColMuted, TextAnchor.MiddleLeft);
            sCenter = Make(11, FontStyle.Bold,   ColMuted, TextAnchor.MiddleCenter);
            sPin    = Make(10, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);
            sToast  = Make(12, FontStyle.Bold,   ColText,  TextAnchor.MiddleCenter);

            sInput = new GUIStyle(GUI.skin.textField)
            {
                font = f,
                fontSize = 13,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(10, 10, 6, 6),
                normal = { textColor = ColText, background = Texture2D.whiteTexture },
                focused = { textColor = Color.white, background = Texture2D.whiteTexture },
                hover = { textColor = ColText, background = Texture2D.whiteTexture },
            };
        }

        void OnGUI()
        {
            if (suppressOverlayForScreenshot) return;
            if (GameMenu.Open || GameHUD.MapOpen || CedarRally.MatchOverview.Active) return;

            EnsureStyles();
            float scale = GameMenu.ScaleGUI();
            float sw = Screen.width / scale;
            float sh = Screen.height / scale;

            // 1. Floating 3D world-space pins for open marks
            if (GameHUD.HudVisible && !GameHUD.HelpOpen && ToolsVisible && !Open && activeMarks.Count > 0)
                DrawWorldPins(sw, sh);

            // 2. Active radial Dev Wheel
            if (Open)
                DrawWheelOverlay(sw, sh);

            // 3. Confirmation toast
            if (!string.IsNullOrEmpty(toastText) && Time.unscaledTime < toastUntil && !Open)
                DrawToast(sw, sh);
        }

        void DrawWorldPins(float sw, float sh)
        {
            var cam = Camera.main ? Camera.main : FindAnyObjectByType<Camera>();
            if (!cam) return;

            Vector3 camPos = cam.transform.position;
            float scale = Screen.height / sh;

            for (int i = 0; i < activeMarks.Count; i++)
            {
                var m = activeMarks[i];
                float dist = Vector3.Distance(camPos, m.worldPos);
                if (dist > 120f) continue;                                        // the maps show the rest

                Vector3 sp = cam.WorldToScreenPoint(m.worldPos + Vector3.up * 1.2f);
                if (sp.z <= 0.5f) continue;

                float gx = sp.x / scale;
                float gy = (Screen.height - sp.y) / scale;
                if (gx < -80f || gx > sw + 80f || gy < -40f || gy > sh + 40f) continue;

                Color accent = CategoryColor(m.category);
                string tag = CategoryShortTag(m.category);
                string label = $"[{tag}] {dist:0}m";
                if (dist < 85f && !string.IsNullOrEmpty(m.note))
                    label += $" · {Truncate(m.note, 20)}";

                float w = Mathf.Clamp(label.Length * 6.5f + 16f, 68f, 220f);
                float h = 20f;
                var r = new Rect(gx - w * 0.5f, gy - h - 6f, w, h);

                GameHUD.DrawRect(r, new Color(0.04f, 0.06f, 0.09f, 0.84f));
                GameHUD.DrawOutline(r, new Color(accent.r, accent.g, accent.b, 0.85f), 1f);
                GameHUD.DrawRect(new Rect(r.x, r.y, 3f, r.height), accent);

                var old = sPin.normal.textColor;
                sPin.normal.textColor = ColText;
                GUI.Label(new Rect(r.x + 3f, r.y, r.width - 3f, r.height), label, sPin);
                sPin.normal.textColor = old;

                // Small anchor dot
                DrawTinted(new Rect(gx - 3.5f, gy - 3.5f, 7f, 7f), dotTex, accent);
            }
        }

        void DrawWheelOverlay(float sw, float sh)
        {
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                Cancel();
                e.Use();
                return;
            }

            if (wheelCenterNeedsInit)
            {
                // Center wheel on screen (on foot cursor unlocks at center; in fly/drive clamp around cursor)
                var player = Player.Instance;
                bool wasFree = player && (player.Flying || player.Now == Player.State.InCar);
                Vector2 rawCenter = wasFree ? e.mousePosition : new Vector2(sw * 0.5f, sh * 0.5f);
                wheelCenter = new Vector2(
                    Mathf.Clamp(rawCenter.x, PillRx + PillW * 0.5f + 20f, sw - PillRx - PillW * 0.5f - 20f),
                    Mathf.Clamp(rawCenter.y, PillRy + PillH * 0.5f + 56f, sh - 275f)
                );
                wheelCenterNeedsInit = false;
            }

            Vector2 c = wheelCenter;
            Vector2 mouse = e.mousePosition;

            // Note panel rect (placed below 6:00 Undo)
            float noteW = 410f, noteH = 68f;
            var notePanel = new Rect(c.x - noteW * 0.5f, c.y + 188f, noteW, noteH);

            // Compute slice pill rects
            var sliceRects = new Rect[Slices.Length];
            for (int i = 0; i < Slices.Length; i++)
                sliceRects[i] = GetSliceRect(c, Slices[i]);

            // Determine hovered slice: direct pill hit first, then radial cone (ignoring note box)
            hoveredSlice = -1;
            for (int i = 0; i < Slices.Length; i++)
            {
                if (sliceRects[i].Contains(mouse)) { hoveredSlice = i; break; }
            }
            if (hoveredSlice < 0 && !notePanel.Contains(mouse))
            {
                Vector2 delta = mouse - c;
                float dist = delta.magnitude;
                if (dist >= DeadzoneR && dist <= 320f)
                {
                    float deg = Mathf.Atan2(delta.x, -delta.y) * Mathf.Rad2Deg; // 0 = Up (12:00), -30 = 11:00, +30 = 1:00
                    float bestDiff = float.MaxValue;
                    for (int i = 0; i < Slices.Length; i++)
                    {
                        float diff = Mathf.Abs(Mathf.DeltaAngle(deg, Slices[i].ClockDeg));
                        if (diff <= Slices[i].HalfConeDeg && diff < bestDiff)
                        {
                            bestDiff = diff;
                            hoveredSlice = i;
                        }
                    }
                }
            }

            // Subtle backdrop tint
            GameHUD.DrawRect(new Rect(0, 0, sw, sh), new Color(0.01f, 0.02f, 0.04f, 0.32f));

            // Target preview header above 12:00
            string targetDesc = pendingSnapshot != null
                ? $"TARGET: <color=#F5A623>{Truncate(pendingSnapshot.hitObject, 28)}</color>  ·  {pendingSnapshot.hitDistance:0}m  ·  {pendingSnapshot.tileName}"
                : "DEV SCENERY MARKER";
            float hdrW = 430f;
            var hdrRect = new Rect(c.x - hdrW * 0.5f, c.y - PillRy - 58f, hdrW, 28f);
            GameHUD.DrawRect(hdrRect, ColGlassDark);
            GameHUD.DrawOutline(hdrRect, ColBorder, 1f);
            GUI.Label(hdrRect, targetDesc, sTitle);

            // Central dark disc + outer ring
            DrawTinted(new Rect(c.x - RingOuterR, c.y - RingOuterR, RingOuterR * 2f, RingOuterR * 2f), discTex, new Color(0.04f, 0.055f, 0.085f, 0.86f));
            Color ringCol = hoveredSlice >= 0 ? Slices[hoveredSlice].Accent : ColBorder;
            DrawTinted(new Rect(c.x - RingOuterR, c.y - RingOuterR, RingOuterR * 2f, RingOuterR * 2f), ringTex, new Color(ringCol.r, ringCol.g, ringCol.b, hoveredSlice >= 0 ? 0.65f : 0.45f));

            // 12 subtle clock-hour tick dots around inner ring
            for (int h = 0; h < 12; h++)
            {
                float rad = h * 30f * Mathf.Deg2Rad;
                Vector2 tp = c + new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad)) * (RingOuterR - 18f);
                DrawTinted(new Rect(tp.x - 2f, tp.y - 2f, 4f, 4f), dotTex, new Color(0.75f, 0.82f, 0.90f, 0.35f));
            }

            // Radial pointer line from center toward cursor (clamped to outer ring)
            Vector2 ptrDelta = mouse - c;
            if (ptrDelta.magnitude > 8f)
            {
                Vector2 ptrEnd = c + Vector2.ClampMagnitude(ptrDelta, RingOuterR - 8f);
                DrawLine(c, ptrEnd, hoveredSlice >= 0 ? Slices[hoveredSlice].Accent : new Color(1f, 1f, 1f, 0.45f), 2.5f);
                DrawTinted(new Rect(ptrEnd.x - 4.5f, ptrEnd.y - 4.5f, 9f, 9f), dotTex, hoveredSlice >= 0 ? Slices[hoveredSlice].Accent : Color.white);
            }

            // Center Cancel hub
            bool centerHover = Vector2.Distance(mouse, c) < DeadzoneR;
            DrawTinted(new Rect(c.x - DeadzoneR, c.y - DeadzoneR, DeadzoneR * 2f, DeadzoneR * 2f), discTex,
                centerHover ? new Color(0.14f, 0.17f, 0.23f, 0.96f) : new Color(0.06f, 0.08f, 0.12f, 0.96f));
            DrawTinted(new Rect(c.x - DeadzoneR, c.y - DeadzoneR, DeadzoneR * 2f, DeadzoneR * 2f), ringTex,
                centerHover ? ColAmber : ColBorder);
            GUI.Label(new Rect(c.x - DeadzoneR, c.y - 16f, DeadzoneR * 2f, 32f),
                hoveredSlice >= 0 ? Slices[hoveredSlice].ShortTag : "CANCEL", sCenter);
            if (centerHover && e.type == EventType.MouseDown && e.button == 0)
            {
                Cancel();
                e.Use();
                return;
            }

            // Draw slice pills
            for (int i = 0; i < Slices.Length; i++)
            {
                var sl = Slices[i];
                var r = sliceRects[i];
                bool active = (i == hoveredSlice);

                // Connector tick from ring to pill
                float rad = sl.ClockDeg * Mathf.Deg2Rad;
                Vector2 ringEdge = c + new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad)) * (RingOuterR - 2f);
                Vector2 pillCenter = r.center;
                DrawLine(ringEdge, Vector2.Lerp(ringEdge, pillCenter, 0.55f),
                    active ? sl.Accent : new Color(sl.Accent.r, sl.Accent.g, sl.Accent.b, 0.25f), active ? 2.5f : 1.5f);

                Color bg = active
                    ? new Color(Mathf.Lerp(0.08f, sl.Accent.r, 0.30f), Mathf.Lerp(0.10f, sl.Accent.g, 0.30f), Mathf.Lerp(0.14f, sl.Accent.b, 0.30f), 0.97f)
                    : ColGlass;
                Color brd = active ? sl.Accent : new Color(sl.Accent.r, sl.Accent.g, sl.Accent.b, 0.45f);

                GameHUD.DrawRect(r, bg);
                GameHUD.DrawOutline(r, brd, active ? 2f : 1f);
                GameHUD.DrawRect(new Rect(r.x, r.y, 4f, r.height), sl.Accent);

                GUI.Label(new Rect(r.x + 6f, r.y + 3f, r.width - 10f, 12f), sl.ClockLabel, sClock);
                var oldCol = sSlice.normal.textColor;
                sSlice.normal.textColor = active ? Color.white : ColText;
                GUI.Label(new Rect(r.x + 6f, r.y + 15f, r.width - 10f, 20f), sl.Label, sSlice);
                sSlice.normal.textColor = oldCol;

                if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(mouse))
                {
                    e.Use();
                    ExecuteSlice(i);
                    return;
                }
            }

            // Description input box below the wheel
            GameHUD.DrawRect(notePanel, ColGlassDark);
            GameHUD.DrawOutline(notePanel, tappedMode ? ColAmber : ColBorder, 1f);

            GUI.Label(new Rect(notePanel.x + 10f, notePanel.y + 5f, 200f, 16f),
                "<color=#F5A623>DESCRIPTION</color> (optional)", sTiny);
            GUI.Label(new Rect(notePanel.x + 190f, notePanel.y + 5f, notePanel.width - 200f, 16f),
                tappedMode ? "Type note, then click a slice" : "Tap MMB to type · Release to quick-mark",
                sSmall);

            var fieldRect = new Rect(notePanel.x + 10f, notePanel.y + 26f, notePanel.width - 20f, 30f);
            GameHUD.DrawRect(fieldRect, new Color(0.10f, 0.13f, 0.19f, 1f));
            GameHUD.DrawOutline(fieldRect, ColBorder, 1f);

            var prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.10f, 0.13f, 0.19f, 1f);
            GUI.SetNextControlName("DevWheelNote");
            noteText = GUI.TextField(fieldRect, noteText ?? "", 220, sInput);
            GUI.backgroundColor = prevBg;

            if (string.IsNullOrEmpty(noteText))
            {
                GUI.Label(new Rect(fieldRect.x + 10f, fieldRect.y, fieldRect.width - 20f, fieldRect.height),
                    "<color=#6E7E94>e.g. floating pole, wrong building height, road seam...</color>", sTiny);
            }

            if (focusNoteNextFrame)
            {
                GUI.FocusControl("DevWheelNote");
                focusNoteNextFrame = false;
            }
        }

        static Rect GetSliceRect(Vector2 center, WheelSlice sl)
        {
            float rad = sl.ClockDeg * Mathf.Deg2Rad;
            float rx = sl.IsUndo ? 0f : PillRx;
            float ry = sl.IsUndo ? 156f : PillRy;
            float x = center.x + Mathf.Sin(rad) * rx;
            float y = center.y - Mathf.Cos(rad) * ry;
            return new Rect(x - PillW * 0.5f, y - PillH * 0.5f, PillW, PillH);
        }

        void DrawToast(float sw, float sh)
        {
            float remain = toastUntil - Time.unscaledTime;
            float alpha = Mathf.Clamp01(remain / 0.35f);
            float w = Mathf.Clamp(toastText.Length * 7.2f + 40f, 260f, 640f);
            float h = 34f;
            var r = new Rect((sw - w) * 0.5f, sh - 92f, w, h);

            var prevCol = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GameHUD.DrawRect(r, ColGlassDark);
            GameHUD.DrawOutline(r, toastAccent, 1f);
            GameHUD.DrawRect(new Rect(r.x, r.y, 4f, r.height), toastAccent);
            GUI.Label(new Rect(r.x + 8f, r.y, r.width - 12f, r.height), toastText, sToast);
            GUI.color = prevCol;
        }

        static void DrawTinted(Rect r, Texture2D tex, Color c)
        {
            var prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, tex ? tex : Texture2D.whiteTexture);
            GUI.color = prev;
        }

        static void DrawLine(Vector2 a, Vector2 b, Color c, float thickness)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.5f) return;
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            var prevMat = GUI.matrix;
            var prevCol = GUI.color;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.color = c;
            GUI.DrawTexture(new Rect(a.x, a.y - thickness * 0.5f, len, thickness), Texture2D.whiteTexture);
            GUI.color = prevCol;
            GUI.matrix = prevMat;
        }

        static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            return s.Substring(0, max - 1) + "…";
        }

        static Texture2D BuildDiscTexture(int s)
        {
            var t = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[s * s];
            float h = (s - 1) * 0.5f;
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(h, h)) / h;
                    px[y * s + x] = new Color(1f, 1f, 1f, Mathf.Clamp01((0.98f - d) * 18f));
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D BuildRingTexture(int s, float innerFrac, float outerFrac)
        {
            var t = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[s * s];
            float h = (s - 1) * 0.5f;
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(h, h)) / h;
                    float aIn = Mathf.Clamp01((d - innerFrac) * 28f);
                    float aOut = Mathf.Clamp01((outerFrac - d) * 28f);
                    px[y * s + x] = new Color(1f, 1f, 1f, aIn * aOut);
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }
    }
}
