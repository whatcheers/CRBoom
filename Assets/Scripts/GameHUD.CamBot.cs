using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>One line while the giant CamBot is on his way.</summary>
    public partial class GameHUD
    {
        void DrawCamBot(float sw)
        {
            if (!CamBotRaid.Bot) return;
            var line = new Rect(sw / 2 - 160, 80, 320, 28);
            DrawPanel(line, ColGlassDark, CamBotRaid.TreeDown ? ColRed : ColAmber);
            GUI.Label(line, CamBotRaid.TreeDown ? "THE TREE IS DOWN" : $"CAMBOT {CamBotRaid.ToTree:0} m FROM THE TREE", sCenterBold);
        }
    }
}
