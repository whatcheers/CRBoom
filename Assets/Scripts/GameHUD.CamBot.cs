using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The fight against the giant CamBot: what is left of him, how far he is from the tree, and which building is next.</summary>
    public partial class GameHUD
    {
        void DrawCamBot(float sw, float sh, Camera cam)
        {
            var bot = CamBotRaid.Bot;
            if (!bot) return;
            var fight = CamBotFight.Now;
            bool lost = CamBotRaid.TreeDown, won = CamBotRaid.Won;
            if (lost || won)
            {
                Ui.Over(new Rect(0, 24, sw, 44), lost ? "The tree is down" : "CamBot is down", 38, lost ? Ui.Red : Ui.Cream, TextAnchor.MiddleCenter);
                return;
            }
            if (!fight || !cam) return;

            // His armour, and his eye's three lives; the one he has now drains as it is hurt
            Ui.Over(new Rect(0, 18, sw, 36), "CamBot", 30, Ui.Cream, TextAnchor.MiddleCenter);
            Ui.Bar(new Rect(sw / 2 - 180, 58, 360, 10), fight.ArmourShare, Ui.Red);
            int eyes = CamBotFight.EyesToBreak - fight.EyesBroken;
            for (int i = 0; i < CamBotFight.EyesToBreak; i++)
                Ui.Dot(sw / 2 + (i - 1) * 30, 87, i < eyes - 1 ? Ui.Red : i == eyes - 1 ? Color.Lerp(Ui.Night, Ui.Red, .25f + .75f * fight.EyeShare) : Ui.Night, 8, Ui.Cream);
            if (Time.time < fight.CountedAt + MarkFor) DrawHitMark(sw / 2, sh / 2, Ui.Sun);

            Marker(cam, FiveSeasonsTree.Position + Vector3.up * 14, "Tree", Ui.Green, sw, sh, always: true, metres: CamBotRaid.ToTree);
            // Only the next building he will come for, by the name people know it by
            foreach (var d in CamBotRaid.Districts)
            {
                if (d.lost) continue;
                if (!string.IsNullOrEmpty(d.name)) Marker(cam, d.top, d.name, Ui.Green, sw, sh);
                break;
            }
        }
    }
}
