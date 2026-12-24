using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The fight against the giant CamBot: how far he has to go, what is left of him, and which building is next.</summary>
    public partial class GameHUD
    {
        void DrawCamBot(float sw, float sh, Camera cam)
        {
            var bot = CamBotRaid.Bot;
            if (!bot) return;
            var fight = CamBotFight.Now;
            bool lost = CamBotRaid.TreeDown, won = CamBotRaid.Won;
            var box = new Rect(sw / 2 - 160, 80, 320, 28);
            DrawPanel(box, ColGlassDark, lost ? ColRed : won ? ColGreen : ColAmber);
            GUI.Label(box, lost ? "THE TREE IS DOWN" : won ? "CAMBOT IS DOWN, THE TREE STANDS" : $"CAMBOT {CamBotRaid.ToTree:0} m FROM THE TREE", sCenterBold);
            if (!fight || lost || won || !cam) return;

            // His armour and his eye's three lives; the one he has now drains as it is hurt
            var state = new Rect(box.x, box.yMax + 4, box.width, 24);
            DrawPanel(state, ColGlassDark, ColBorder);
            GUI.Label(new Rect(state.x + 10, state.y + 2, 80, 20), "ARMOUR", sCenterBold);
            var bar = new Rect(state.x + 96, state.y + 8, 110, 8);
            DrawRect(bar, new Color(0, 0, 0, .55f));
            DrawRect(new Rect(bar.x, bar.y, bar.width * fight.ArmourShare, bar.height), ColAmber);
            GUI.Label(new Rect(state.x + 212, state.y + 2, 40, 20), "EYE", sCenterBold);
            int eyes = CamBotFight.EyesToBreak - fight.EyesBroken;
            for (int i = 0; i < CamBotFight.EyesToBreak; i++)
            {
                var mark = new Rect(state.x + 256 + i * 18, state.y + 6, 13, 12);
                DrawRect(mark, new Color(1, 1, 1, .15f));
                if (i < eyes) DrawRect(new Rect(mark.x, mark.y, mark.width * (i == eyes - 1 ? fight.EyeShare : 1), mark.height), ColRed);
            }
            if (Time.time < fight.CountedAt + MarkFor) DrawHitMark(sw / 2, sh / 2, ColAmber);

            // Only the next building he will come for, by the name people know it by
            foreach (var d in CamBotRaid.Districts)
            {
                if (d.lost) continue;
                if (!string.IsNullOrEmpty(d.name)) Pointer(cam, d.top, d.name.ToUpperInvariant(), ColGreen, sw, sh, -1);
                break;
            }
        }
    }
}
