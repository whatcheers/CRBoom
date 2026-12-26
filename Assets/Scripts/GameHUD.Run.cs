using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The jump being scored: only in the air, and for a moment after.</summary>
    public partial class GameHUD
    {
        const float ResultFor = 2.5f, TrickFor = 1.2f;
        const int LeastRun = 150;                                                 // a hop is not worth a number
        readonly RunScore run = new RunScore();

        /// <summary>The score being kept for the local player.</summary>
        public static RunScore Run => Instance ? Instance.run : null;

        void DrawRun(float sw, float top)
        {
            var at = new Rect(0, top, sw, 46);
            var under = new Rect(0, top + 42, sw, 28);
            if (RunScore.Playing && run.Active && run.Total >= LeastRun)
            {
                Ui.Over(at, $"{run.Total:N0}", 46, run.Draining ? Ui.Red : Ui.Sun, TextAnchor.MiddleCenter);
                bool trick = run.LastTrick != null && run.LastWasNew && run.SinceTrick < TrickFor;
                Ui.Over(under, trick ? Ui.Calm(run.LastTrick) : $"{launchMeter.Height:0} m up", Ui.Body, Ui.Cream, TextAnchor.MiddleCenter);
            }
            else if (RunScore.Playing && !run.Active && run.Ended != RunScore.Result.None && run.SinceEnd < ResultFor)
            {
                bool lost = run.Ended == RunScore.Result.Lost;
                float fade = Mathf.Clamp01((ResultFor - run.SinceEnd) * 2);
                Ui.Over(at, lost ? $"Lost {run.EndedWith:N0}" : $"{run.EndedWith:N0}", 46, Ui.Fade(lost ? Ui.Red : Ui.Cream, fade), TextAnchor.MiddleCenter);
                if (run.NewBest && !lost) Ui.Over(under, "New best", Ui.Body, Ui.Fade(Ui.Sun, fade), TextAnchor.MiddleCenter);
            }
            else if (!RunScore.Playing && launchMeter.Active && launchMeter.Height > 8)
                Ui.Over(at, $"{launchMeter.Height:0} m up", 34, Ui.Cream, TextAnchor.MiddleCenter);
        }
    }
}
