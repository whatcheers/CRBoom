using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>Dedicated tabbed Settings submenu (Display, Audio, Gameplay) shared by Title Screen and Pause Menu.</summary>
    public partial class GameMenu
    {
        enum SettingsTab { Display, Audio, Gameplay }

        SettingsTab settingsTab = SettingsTab.Display;
        readonly List<Vector2Int> resolutions = new List<Vector2Int>();
        int selResIdx;
        int selModeIdx; // 0 = Fullscreen, 1 = Windowed
        bool selVsync;
        int selQuality;

        static readonly FullScreenMode[] Modes = { FullScreenMode.FullScreenWindow, FullScreenMode.Windowed };   // never exclusive: the game dies (swapchain 887a0001) when another window opens over it
        static readonly string[] ModeLabels = { "Fullscreen", "Windowed" };
        static readonly string[] TabLabels = { "Display", "Audio", "Gameplay" };

        const string PrefW = "CRBoom_ResW", PrefH = "CRBoom_ResH", PrefMode = "CRBoom_Mode", PrefVsync = "CRBoom_VSync";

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
                if (!Application.isBatchMode && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-keepWindow") < 0)
                    Screen.SetResolution(w, h, Modes[m]);   // a test run must not take over the screen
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

        void DrawSettings(float sw, float sh)
        {
            const float mw = 520f, mh = 560f;
            float foot = mw * .18f;
            var modal = new Rect((sw - mw) * 0.5f, (sh - mh) * 0.5f, mw, mh);
            Ui.Sign(modal);
            DrawSkylineFooter(modal, foot);

            float x = modal.x + 28f, bw = mw - 56f, y = modal.y + 14f;
            Ui.Text(new Rect(x, y, bw, 46f), "Settings", 42, Ui.Navy, TextAnchor.MiddleCenter, true);
            y += 50f;

            float tabGap = 6f;
            float tabW = (bw - tabGap * 2f) / 3f;
            for (int i = 0; i < 3; i++)
            {
                if (MenuButton(new Rect(x + i * (tabW + tabGap), y, tabW, 38f), TabLabels[i], (int)settingsTab == i))
                    settingsTab = (SettingsTab)i;
            }
            y += 48f;
            GameHUD.DrawRect(new Rect(x, y, bw, 2f), Ui.Fade(Ui.River, .25f));
            y += 14f;

            float footerY = modal.y + 408f;

            switch (settingsTab)
            {
                case SettingsTab.Display:
                    DrawDisplayTab(x, bw, y, footerY);
                    break;
                case SettingsTab.Audio:
                    DrawAudioTab(x, bw, y, footerY);
                    break;
                case SettingsTab.Gameplay:
                    DrawGameplayTab(x, bw, y, footerY);
                    break;
            }
        }

        void DrawDisplayTab(float x, float bw, float y, float footerY)
        {
            Ui.Text(new Rect(x, y, bw, 22f), "Window mode", 21, Ui.Teal);
            y += 24f;
            float each = (bw - 6f) * 0.5f;
            for (int i = 0; i < ModeLabels.Length; i++)
                if (MenuButton(new Rect(x + i * (each + 6f), y, each, 40f), ModeLabels[i], selModeIdx == i)) selModeIdx = i;
            y += 48f;

            Ui.Text(new Rect(x, y, bw, 22f), "Resolution", 21, Ui.Teal);
            y += 24f;
            const float Arrow = 44f;
            if (MenuButton(new Rect(x, y, Arrow, 40f), "<", false)) selResIdx = (selResIdx - 1 + resolutions.Count) % resolutions.Count;
            var pick = resolutions[Mathf.Clamp(selResIdx, 0, resolutions.Count - 1)];
            Ui.Text(new Rect(x + Arrow, y, bw - Arrow * 2f, 40f), $"{pick.x} × {pick.y}", 26, Ui.Navy, TextAnchor.MiddleCenter, true);
            if (MenuButton(new Rect(x + bw - Arrow, y, Arrow, 40f), ">", false)) selResIdx = (selResIdx + 1) % resolutions.Count;
            y += 48f;

            Ui.Text(new Rect(x, y, bw, 22f), "Graphics", 21, Ui.Teal);
            y += 24f;
            float qw = (bw - 18f) / 4f;
            for (int i = 0; i < GraphicsPreset.Labels.Length; i++)
                if (MenuButton(new Rect(x + i * (qw + 6f), y, qw, 40f), Ui.Calm(GraphicsPreset.Labels[i]), selQuality == i)) selQuality = i;
            y += 50f;

            if (MenuButton(new Rect(x, y, bw, 40f), selVsync ? "VSync on" : "VSync off", false)) selVsync = !selVsync;

            float half = (bw - 8f) * 0.5f;
            if (MenuButton(new Rect(x, footerY, half, 42f), "Apply", true)) ApplyDisplay();
            if (MenuButton(new Rect(x + half + 8f, footerY, half, 42f), "Back", false)) { PlayerPrefs.Save(); page = Page.Main; }
        }

        void DrawAudioTab(float x, float bw, float y, float footerY)
        {
            y += 8f;
            GameAudio.Volume = VolumeSlider(x, bw, y, "Sound", GameAudio.Volume);
            y += 54f;
            CedarRally.GameMusic.Volume = VolumeSlider(x, bw, y, "Music", CedarRally.GameMusic.Volume);
            y += 54f;

            GameHUD.DrawRect(new Rect(x, y, bw, 2f), Ui.Fade(Ui.River, .20f));
            y += 16f;

            Ui.Text(new Rect(x, y, bw, 24f), "Now playing", 21, Ui.Teal);
            y += 26f;
            string trackTitle = CedarRally.GameMusic.CurrentTitle ?? (CedarRally.GameMusic.Volume <= 0f ? "Muted" : "Off (get in a car)");
            Ui.Text(new Rect(x, y, bw, 46f), trackTitle, 22, Ui.Navy, TextAnchor.UpperLeft, false, true);
            y += 52f;

            if (MenuButton(new Rect(x, y, 160f, 38f), "Next song", false))
                CedarRally.GameMusic.Skip();

            if (MenuButton(new Rect(x, footerY, bw, 42f), "Back", false)) { PlayerPrefs.Save(); page = Page.Main; }
        }

        void DrawGameplayTab(float x, float bw, float y, float footerY)
        {
            float half = (bw - 14f) * 0.5f;
            float quarter = (half - 6f) * 0.5f;

            // Row 1: Speed units | HUD visibility
            Ui.Text(new Rect(x, y, half, 22f), "Speed units", 21, Ui.Teal);
            Ui.Text(new Rect(x + half + 14f, y, half, 22f), "HUD", 21, Ui.Teal);
            y += 24f;
            if (MenuButton(new Rect(x, y, quarter, 38f), "mph", GameHUD.UseMph)) GameHUD.UseMph = true;
            if (MenuButton(new Rect(x + quarter + 6f, y, quarter, 38f), "km/h", !GameHUD.UseMph)) GameHUD.UseMph = false;
            float hx = x + half + 14f;
            if (MenuButton(new Rect(hx, y, quarter, 38f), "On", GameHUD.HudVisible)) GameHUD.HudVisible = true;
            if (MenuButton(new Rect(hx + quarter + 6f, y, quarter, 38f), "Off", !GameHUD.HudVisible)) GameHUD.HudVisible = false;
            y += 52f;

            // Row 2: Rival difficulty
            Ui.Text(new Rect(x, y, bw, 22f), "Rival difficulty", 21, Ui.Teal);
            y += 24f;
            float third = (bw - 12f) / 3f;
            for (int i = 0; i < 3; i++)
                if (MenuButton(new Rect(x + i * (third + 6f), y, third, 38f), Ui.Calm(CedarRally.BotSkill.Names[i]), CedarRally.BotSkill.Level == i))
                    CedarRally.BotSkill.Level = i;
            y += 52f;

            // Row 3: Time of Day (2x2 grid for generous label space, live preview behind menu)
            Ui.Text(new Rect(x, y, bw, 22f), "Time of Day", 21, Ui.Teal);
            y += 24f;
            float todW = (bw - 8f) * 0.5f;
            for (int i = 0; i < AtmosphereController.PresetCount; i++)
            {
                int col = i % 2;
                int row = i / 2;
                string label = Ui.Place(AtmosphereController.PresetName(i));
                if (MenuButton(new Rect(x + col * (todW + 8f), y + row * 46f, todW, 38f), label, AtmosphereController.PresetIndex == i))
                    AtmosphereController.SetPreset(i);
            }

            if (MenuButton(new Rect(x, footerY, bw, 42f), "Back", false)) { PlayerPrefs.Save(); page = Page.Main; }
        }

        float VolumeSlider(float x, float bw, float y, string label, float value)
        {
            Ui.Text(new Rect(x, y, 76f, 32f), label, 22, Ui.Teal);
            var track = new Rect(x + 80f, y, bw - 138f, 32f);
            Ui.Round(new Rect(track.x, y + 12f, track.width, 8f), Ui.Fade(Ui.River, .25f), 4);
            if (value > .01f) Ui.Round(new Rect(track.x, y + 12f, Mathf.Max(8f, track.width * value), 8f), Ui.River, 4);
            Ui.Dot(track.x + 9f + (track.width - 18f) * value, y + 16f, Ui.Cream, 8, Ui.Navy);
            float next = GUI.HorizontalSlider(track, value, 0f, 1f, GUIStyle.none, GUIStyle.none);
            Ui.Text(new Rect(x + bw - 52f, y, 52f, 32f), $"{Mathf.RoundToInt(next * 100f)}%", 21, Ui.Navy, TextAnchor.MiddleRight, true);
            return next;
        }
    }
}
