using UnityEngine;

namespace AlliantTower
{
    /// <summary>Title screen UI drawn over the live downtown Cedar Rapids cinematic camera.</summary>
    public partial class GameMenu
    {
        void DrawTitleScreen(float sw, float sh)
        {
            // Shot cross-fade veil behind UI so navigation stays crisp during camera cuts
            if (titleCamera && titleCamera.FadeAlpha > 0.005f)
                GameHUD.DrawRect(new Rect(0f, 0f, sw, sh), Ui.Fade(Ui.Night, titleCamera.FadeAlpha));

            if (page != Page.Main)
            {
                GameHUD.DrawRect(new Rect(0f, 0f, sw, sh), Ui.Fade(Ui.Night, .45f));
                switch (page)
                {
                    case Page.Settings: DrawSettings(sw, sh); break;
                    case Page.Multiplayer: DrawMultiplayer(sw, sh); break;
                    case Page.Acts: DrawActsModal(sw, sh); break;
                }
                return;
            }

            bool dev = DevWheel.ToolsVisible;
            bool hasSave = CedarRally.Campaign.Saved > 0;
            const float mw = 392f, Tall = 42f, Step = 48f;
            float foot = mw * .20f;
            int rows = (hasSave ? 8 : 7) + (dev ? 1 : 0);
            float mh = 118f + (rows * Step + 6f) + 14f + foot;
            float mx = Mathf.Clamp(sw * 0.045f, 36f, 72f);
            float my = (sh - mh) * 0.5f;
            var modal = new Rect(mx, my, mw, mh);

            Ui.Sign(modal);
            DrawSkylineFooter(modal, foot);

            float x = modal.x + 26f, bw = mw - 52f, y = modal.y + 20f;
            Ui.Text(new Rect(x, y, bw, 56f), "CRBoom", 56, Ui.Navy, TextAnchor.MiddleCenter, true);
            y += 54f;
            Ui.Text(new Rect(x, y, bw, 26f), "Iowa's most ambitious urban renewal project", 18, Ui.Teal, TextAnchor.MiddleCenter);
            y += 28f;
            GameHUD.DrawRect(new Rect(x, y, bw, 2f), Ui.Fade(Ui.River, .25f));
            y += 16f;

            // 1. Campaign / Continue
            if (!hasSave)
            {
                if (MenuButton(new Rect(x, y, bw, Tall), "Campaign", true))
                {
                    if (titleCamera) titleCamera.SnapOff();
                    Show(false);
                    CedarRally.Campaign.Begin(0);
                }
                y += Step;
            }
            else
            {
                if (MenuButton(new Rect(x, y, bw, Tall), "Continue Campaign  ·  " + CedarRally.Campaign.StageLabel(CedarRally.Campaign.Saved), true))
                {
                    if (titleCamera) titleCamera.SnapOff();
                    Show(false);
                    CedarRally.Campaign.Begin(CedarRally.Campaign.Saved);
                }
                y += Step;
                if (MenuButton(new Rect(x, y, bw, Tall), "New Campaign", false))
                {
                    if (titleCamera) titleCamera.SnapOff();
                    Show(false);
                    CedarRally.Campaign.Begin(0);
                }
                y += Step;
            }

            // 2. Free Play (smooth 0.75s glide into player, no scene reload)
            if (MenuButton(new Rect(x, y, bw, Tall), "Free Play", false))
                Show(false);
            y += Step;

            // 3. 5-Minute Match
            if (MenuButton(new Rect(x, y, bw, Tall), "5-Minute Match", false))
                StartMatchFromTitle();
            y += Step;

            // 4. CamBot Raid
            if (MenuButton(new Rect(x, y, bw, Tall), "CamBot Raid", false))
            {
                if (titleCamera) titleCamera.SnapOff();
                Show(false);
                CedarRally.Campaign.Leave();
                CedarRally.CamBotRaid.StartFresh();
            }
            y += Step;

            // 5. Multiplayer
            if (MenuButton(new Rect(x, y, bw, Tall), "Multiplayer", false))
                page = Page.Multiplayer;
            y += Step;

            // 6. Settings
            if (MenuButton(new Rect(x, y, bw, Tall), "Settings", false))
            {
                SyncDisplaySelection();
                page = Page.Settings;
            }
            y += Step;

            // Optional dev shortcut
            if (dev)
            {
                if (MenuButton(new Rect(x, y, bw, Tall), "Skip to an act   F7", false))
                    page = Page.Acts;
                y += Step;
            }

            y += 6f;
            if (MenuButton(new Rect(x, y, bw, Tall), "Quit", false, true))
                Application.Quit();
        }
    }
}
