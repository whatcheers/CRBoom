using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The run being scored, under the launch card, and how the last one ended.</summary>
    public partial class GameHUD
    {
        const float ResultFor = 4f, TrickFor = 1.6f;
        readonly RunScore run = new RunScore();
        GUIStyle sRun;

        /// <summary>The score being kept for the local player.</summary>
        public static RunScore Run => Instance ? Instance.run : null;

        void DrawRun()
        {
            if (!RunScore.Playing) return;
            sRun ??= new GUIStyle(sBigNum) { alignment = TextAnchor.MiddleLeft };
            var box = new Rect(14f, 120f, 268f, 58f);
            if (run.Active)
            {
                Color edge = run.Draining ? ColRed : run.Total > run.Best && run.Best > 0 ? ColGreen : ColAmber;
                DrawPanel(box, ColGlassDark, edge);
                Big(new Rect(box.x + 14f, box.y + 2f, box.width, 34f), $"{run.Total:N0}", 28, edge);
                GUI.Label(new Rect(box.x + 14f, box.y + 36f, box.width - 20f, 18f),
                    $"{Mathf.RoundToInt(run.Points):N0}  x  {run.Multiplier:0.0}" +
                    (run.Draining ? "   <color=#F25C54>LET GO!</color>" : run.Best > 0 ? $"   <color=#A3B5CC>BEST {run.Best:N0}</color>" : ""), sBold);
                if (run.LastTrick != null && run.SinceTrick < TrickFor)
                    Big(new Rect(box.x + 2f, box.yMax + 4f, 400f, 26f),
                        $"{run.LastTrick}  +{run.LastWorth}{(run.LastWasNew ? "" : "  (repeat)")}", 18, run.LastWasNew ? ColTeal : ColMuted);
                return;
            }
            if (run.Ended == RunScore.Result.None || run.SinceEnd > ResultFor)
            {
                if (run.Best > 0) GUI.Label(new Rect(28f, 118f, 250f, 20f), $"<color=#A3B5CC>BEST RUN</color>  <color=#F5A623>{run.Best:N0}</color>", sBold);
                return;
            }
            bool lost = run.Ended == RunScore.Result.Lost;
            Color ink = lost ? ColRed : run.NewBest ? ColGreen : ColAmber;
            DrawPanel(box, ColGlassDark, ink);
            Big(new Rect(box.x + 14f, box.y + 2f, box.width, 34f), lost ? $"LOST  {run.EndedWith:N0}" : $"BANKED  {run.EndedWith:N0}", 24, ink);
            GUI.Label(new Rect(box.x + 14f, box.y + 36f, box.width - 20f, 18f),
                lost ? "So close. Go again." : run.Style > 0 ? $"<color=#38D9C0>Style  +{run.Style}</color>" : run.Held >= .5f ? $"<color=#38D9C0>Water held {run.Held:0} s</color>" :
                    (run.NewBest ? "<color=#52DB75>NEW BEST</color>   " : "") +
                    (run.Ended == RunScore.Result.Rough ? "Crash landing: half" : "Clean landing"), sBold);
        }

        void Big(Rect at, string text, int size, Color ink)
        {
            sRun.fontSize = size;
            sRun.normal.textColor = new Color(0, 0, 0, .8f);
            GUI.Label(new Rect(at.x + 1.5f, at.y + 1.5f, at.width, at.height), text, sRun);
            sRun.normal.textColor = ink;
            GUI.Label(at, text, sRun);
        }
    }
}
