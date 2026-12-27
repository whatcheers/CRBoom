using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The campaign: what to do next, where it is, the package's lean, what people say, and the final assessment.</summary>
    public partial class GameHUD
    {
        const float AimFor = 10, ProgressFor = 5;                                 // s a new objective, and news about it, stay up
        string shownAim, shownDetail;
        float aimUntil;

        void DrawCampaign(float sw, float sh, Player player, Camera cam)
        {
            if (!player) return;
            float now = Time.unscaledTime;
            if (Campaign.Loading) { Ui.Over(new Rect(0, sh * .42f, sw, 50), "Loading the city", 38, Ui.Cream, TextAnchor.MiddleCenter); return; }

            var self = Match.Of(player.PlayerId);
            DrawHurt(sw, sh, self);
            if (Campaign.Accomplished) { DrawAccomplished(sw, sh); return; }
            bool story = DrawStory(sw, sh);                                        // cutscenes talk too
            if (Campaign.Watching) return;
            if (Campaign.Skippable)
            {
                const string Skip = "ENTER  Skip drive";
                float w = Ui.LineWidth(Skip, 23, false);
                Ui.Sign(new Rect(sw - w - 40 - MapEdge, MapEdge, w + 40, 46));
                Ui.Line(sw - w - 20 - MapEdge, MapEdge + 23, Skip, 23, Ui.Navy, false);
            }

            bool brief = now < Campaign.BriefUntil && Campaign.Title != null;
            if (Campaign.Objective != shownAim) { shownAim = Campaign.Objective; shownDetail = Campaign.Detail; aimUntil = now + AimFor; }
            else if (Campaign.Detail != shownDetail) { shownDetail = Campaign.Detail; aimUntil = Mathf.Max(aimUntil, now + ProgressFor); }
            if (brief) aimUntil = Mathf.Max(aimUntil, Campaign.BriefUntil + ProgressFor);   // still to be read after the title
            // The opening teaches, so there it stays. Later the map (M) has it whenever it is wanted
            if (!brief && (now < aimUntil || Campaign.Now == Campaign.Mission.Course)) DrawAim(MapEdge, MapEdge, 1);
            if (Campaign.Load) DrawLean(new Rect(sw / 2 - 150, MapEdge + 114, 300, 12), Campaign.Load);   // clear of the objective, which can reach past the middle

            if (cam && !player.Dead) foreach (var m in Campaign.Marks) Marker(cam, m.at, Ui.Place(m.name), m.good ? Ui.Green : Ui.Sun, sw, sh);
            if (cam && !player.Dead && Campaign.HasLauncher && !Campaign.Endless && Campaign.Rockets == 0)
            {
                var crate = AmmoCrate.Nearest(player.Position, 60);
                if (crate) Marker(cam, crate.transform.position + Vector3.up * 1.2f, "Rockets", Ui.River, sw, sh, always: true);
            }

            if (brief)
            {
                float wide = Mathf.Max(Ui.Width(Campaign.Title, 50, true), Ui.Width(Campaign.Line, 27)) + 90;
                var box = new Rect(sw / 2 - wide / 2, sh * .22f, wide, string.IsNullOrEmpty(Campaign.Line) ? 86 : 124);
                Ui.Sign(box);
                Ui.Text(new Rect(box.x, box.y + 12, box.width, 58), Campaign.Title, 50, Ui.Navy, TextAnchor.MiddleCenter, true);
                Ui.Text(new Rect(box.x, box.y + 72, box.width, 34), Campaign.Line, 27, Ui.Teal, TextAnchor.MiddleCenter);
            }
            else if (!story && now < Campaign.NoteUntil && !string.IsNullOrEmpty(Campaign.Note)) DrawNote(sw, sh, Campaign.Note);

            DrawHealth(sh, self, 0);
            if (self.back > 0) DrawDeath(sw, sh, player.PlayerId);
        }

        /// <summary>The objective, and how far along it is.</summary>
        float DrawAim(float x, float y, float alpha)
        {
            if (string.IsNullOrEmpty(Campaign.Objective)) return 0;
            bool more = !string.IsNullOrEmpty(Campaign.Detail);
            float wide = Mathf.Max(Ui.LineWidth(Campaign.Objective, 27, true), more ? Ui.LineWidth(Campaign.Detail, 23, false) : 0) + 40;
            var box = new Rect(x, y, wide, more ? 92 : 58);
            Ui.Sign(box, alpha);
            Ui.Line(box.x + 20, box.y + 27, Campaign.Objective, 27, Ui.Navy, true);
            if (more) Ui.Line(box.x + 20, box.y + 62, Campaign.Detail, 23, Ui.Teal, false);
            return box.height;
        }

        void DrawNote(float sw, float sh, string note)
        {
            // "Otto: Good. It is in." Who is speaking stands apart
            int colon = note.IndexOf(": ", System.StringComparison.Ordinal);
            if (colon > 0 && colon < 18) note = $"<color={Ui.Tag(Ui.Teal)}>{note.Substring(0, colon)}</color>   {note.Substring(colon + 2)}";
            float wide = Mathf.Min(Ui.Width(note, 27) + 4, 720), high = Ui.Height(note, 27, wide);
            var box = new Rect(sw / 2 - wide / 2 - 26, sh - 66 - high - 24, wide + 52, high + 30);
            Ui.Sign(box);
            Ui.Text(new Rect(box.x + 26, box.y + 11, wide, high), note, 27, Ui.Navy, TextAnchor.MiddleCenter, false, true);
        }

        void DrawLean(Rect bar, TallLoad load)
        {
            float lean = Mathf.Clamp(load.Lean, -1, 1), much = Mathf.Abs(lean), half = bar.width / 2, x = bar.x + half;
            Color ink = load.Tipped || much > .75f ? Ui.Red : much > .45f ? Ui.Sun : Ui.Cream;
            Ui.Round(bar, Ui.Fade(Ui.Night, .7f), 6);
            if (much > .01f) Ui.Round(lean > 0 ? new Rect(x - half * much, bar.y, half * much, bar.height) : new Rect(x, bar.y, half * much, bar.height), ink, 0);   // positive leans left
            Ui.Round(new Rect(x - 1.5f, bar.y - 5, 3, bar.height + 10), Ui.Cream, 1.5f);
        }

        // The last words, alone over the city
        void DrawAccomplished(float sw, float sh)
        {
            const string Words = "MISSION ACCOMPLISHED";
            float seen = Mathf.Clamp01((8 - (Time.unscaledTime - Campaign.AccomplishedAt)) / 2);   // gone by the time the view is his
            if (seen > 0) Ui.Over(new Rect(0, sh * .3f, sw, 110), Words, Mathf.Min(92, 92 * (sw - 80) / Ui.Width(Words, 92, true)), Ui.Fade(Ui.Cream, seen), TextAnchor.MiddleCenter);
            if (!Campaign.MayLeave) return;
            const string Go = "WASD to fly   Mouse to look   Q and E down and up      ENTER  Back to the city";
            float w = Ui.LineWidth(Go, 23, false);
            Ui.Sign(new Rect(sw / 2 - w / 2 - 20, sh - 92, w + 40, 46));
            Ui.Line(sw / 2 - w / 2, sh - 69, Go, 23, Ui.Navy, false);
        }

        // The way to go, on either map
        void DrawRoute(System.Func<float, float, Vector2?> toScreen, float size)
        {
            var route = Campaign.Route;
            if (!Campaign.Active || route == null) return;
            for (int i = 0; i < route.Count; i++)
            {
                Vector3 a = route[i], b = route[Mathf.Min(i + 1, route.Count - 1)];
                int steps = Mathf.Max(1, (int)(Vector3.Distance(a, b) / 14));
                for (int k = 0; k < steps; k++)
                {
                    var at = Vector3.Lerp(a, b, k / (float)steps);
                    var sp = toScreen(at.x, at.z);
                    if (sp.HasValue) DrawRect(new Rect(sp.Value.x - size / 2, sp.Value.y - size / 2, size, size), Ui.Sun);
                }
            }
        }
    }
}
