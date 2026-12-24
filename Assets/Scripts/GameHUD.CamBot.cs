using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The fight against the giant CamBot: how far he has to go, what is left of him, whose the districts are, and where to aim.</summary>
    public partial class GameHUD
    {
        const float NewsFor = 3.5f;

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

            // His armour, his eye's three lives, and the districts still yours
            var state = new Rect(box.x, box.yMax + 4, box.width, 44);
            DrawPanel(state, ColGlassDark, ColBorder);
            GUI.Label(new Rect(state.x + 10, state.y + 2, 80, 20), "ARMOUR", sCenterBold);
            var bar = new Rect(state.x + 96, state.y + 8, 110, 8);
            DrawRect(bar, new Color(0, 0, 0, .55f));
            DrawRect(new Rect(bar.x, bar.y, bar.width * fight.ArmourShare, bar.height), fight.PanelGone ? ColMuted : ColAmber);
            GUI.Label(new Rect(state.x + 212, state.y + 2, 40, 20), "EYE", sCenterBold);
            for (int i = 0; i < CamBotFight.EyesToBreak; i++)
                DrawRect(new Rect(state.x + 256 + i * 18, state.y + 6, 13, 12), i < CamBotFight.EyesToBreak - fight.EyesBroken ? ColRed : new Color(1, 1, 1, .15f));
            GUI.Label(new Rect(state.x + 10, state.y + 22, 80, 20), "DISTRICTS", sCenterBold);
            var districts = CamBotRaid.Districts;
            for (int i = 0; i < districts.Count; i++)
                DrawRect(new Rect(state.x + 96 + i * 42, state.y + 27, 38, 10), districts[i].lost ? ColRed : ColGreen);

            if (Time.time < fight.NewsAt + NewsFor) Centre(new Rect(0, sh * .24f, sw, 40), fight.News, 28, ColAmber);
            else if (CamBotLaser.Now && CamBotLaser.Now.Hunting)
                Centre(new Rect(0, sh * .24f, sw, 40), CamBotLaser.Now.State == CamBotLaser.Phase.Charging ? "HE SEES YOU, MOVE" : "LASER, RUN", 28, ColRed);
            else if (fight.EyeIsOpen) Centre(new Rect(0, sh * .24f, sw, 40), $"HIS EYE IS OPEN   {fight.DownLeft:0}", 28, ColRed);
            if (Time.time < fight.CountedAt + MarkFor) DrawHitMark(sw / 2, sh / 2, ColAmber);

            if (fight.EyeIsOpen) Pointer(cam, fight.Eye, "SHOOT THE EYE", ColRed, sw, sh, fight.EyeShare);
            else
                for (int i = 0; i < 2; i++) Pointer(cam, fight.Knee(i), "KNEE", ColAmber, sw, sh, fight.KneeShare(i));

            // Only the next building he will come for, so the screen stays clear
            foreach (var d in districts)
            {
                if (d.lost) continue;
                Pointer(cam, d.top, "YOUR DISTRICT", ColGreen, sw, sh, -1);
                break;
            }
        }
    }
}
