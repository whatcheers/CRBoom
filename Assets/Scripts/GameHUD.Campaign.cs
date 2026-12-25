using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The campaign: what to do next, where it is, the package's lean, the countdown and the final assessment.</summary>
    public partial class GameHUD
    {
        void DrawCampaign(float sw, float sh, Player player, Camera cam)
        {
            if (!player) return;
            sRun ??= new GUIStyle(sBigNum) { alignment = TextAnchor.MiddleLeft };
            float now = Time.unscaledTime;
            if (Campaign.Loading) { Centre(new Rect(0, sh * .4f, sw, 40), "LOADING THE CITY", 24, ColText); return; }

            var self = Match.Of(player.PlayerId);
            if (self.health < lastHealth - .5f) hurtAt = now;
            lastHealth = self.health;
            if (now < hurtAt + HurtFor)
            {
                var red = new Color(ColRed.r, ColRed.g, ColRed.b, .38f * (1 - (now - hurtAt) / HurtFor));
                DrawRect(new Rect(0, 0, sw, 26), red);
                DrawRect(new Rect(0, sh - 26, sw, 26), red);
                DrawRect(new Rect(0, 26, 26, sh - 52), red);
                DrawRect(new Rect(sw - 26, 26, 26, sh - 52), red);
            }
            if (Campaign.Result != null) { DrawAssessment(sw, sh, Campaign.Result); return; }
            if (Campaign.Watching) return;

            float top = CamBotRaid.Active ? 142 : 80;
            if (!string.IsNullOrEmpty(Campaign.Objective))
            {
                bool more = !string.IsNullOrEmpty(Campaign.Detail);
                float wide = Mathf.Max(360, Mathf.Max(sCenterBold.CalcSize(new GUIContent(Campaign.Objective)).x, more ? sCenter.CalcSize(new GUIContent(Campaign.Detail)).x : 0) + 44);
                var box = new Rect(sw / 2 - wide / 2, top, wide, more ? 50 : 30);
                DrawPanel(box, ColGlassDark, ColAmber);
                GUI.Label(new Rect(box.x, box.y + 4, box.width, 22), Campaign.Objective, sCenterBold);
                if (more) GUI.Label(new Rect(box.x, box.y + 25, box.width, 20), $"<color=#A3B5CC>{Campaign.Detail}</color>", sCenter);
                top = box.yMax + 6;
            }
            if (Campaign.Load) DrawLean(new Rect(sw / 2 - 150, top + 4, 300, 26), Campaign.Load);

            if (cam && !player.Dead) foreach (var m in Campaign.Marks) Pointer(cam, m.at, m.name, m.good ? ColGreen : ColAmber, sw, sh, -1);
            if (cam && !player.Dead && Campaign.HasLauncher && !Campaign.Endless && Campaign.Rockets == 0)
            {
                var crate = AmmoCrate.Nearest(player.Position, 60);
                if (crate) Pointer(cam, crate.transform.position + Vector3.up * 1.2f, "ROCKETS", ColTeal, sw, sh, -1);
            }

            if (now < Campaign.BriefUntil && Campaign.Title != null)
            {
                var band = new Rect(0, sh * .3f, sw, 104);
                DrawRect(band, new Color(.02f, .03f, .05f, .78f));
                DrawRect(new Rect(0, band.y, sw, 2), ColAmber);
                Centre(new Rect(0, band.y + 14, sw, 40), Campaign.Title, 34, ColText);
                Centre(new Rect(0, band.y + 60, sw, 28), Campaign.Line, 19, ColAmber);
            }
            else if (now < Campaign.NoteUntil && Campaign.Note != null)
            {
                float wide = Mathf.Min(sw - 40, sBigNum.fontSize > 0 ? Campaign.Note.Length * 11 + 70 : 700);
                wide = Mathf.Min(wide, 820);                                      // a long message runs to more lines
                sRun.fontSize = 19;
                sRun.wordWrap = true;
                float high = Mathf.Max(34, sRun.CalcHeight(new GUIContent(Campaign.Note), wide - 24) + 6);
                var box = new Rect(sw / 2 - wide / 2, sh * .66f, wide, high + (Campaign.Radio ? 24 : 6));
                DrawPanel(box, ColGlassDark, Campaign.Radio ? ColTeal : ColGreen);
                if (Campaign.Radio) GUI.Label(new Rect(box.x, box.y + 5, box.width, 16), "<color=#38D9C0>RADIO</color>", sCenter);
                Centre(new Rect(box.x + 12, box.yMax - high - 3, box.width - 24, high), Campaign.Note, 19, ColText);
                sRun.wordWrap = false;
            }

            DrawHealth(new Rect(14, sh - 110, 268, 42), self);
            if (self.back > 0) DrawDeath(sw, sh, player.PlayerId);
        }

        void DrawLean(Rect box, TallLoad load)
        {
            float lean = Mathf.Clamp(load.Lean, -1, 1), much = Mathf.Abs(lean);
            Color ink = load.Tipped || much > .75f ? ColRed : much > .45f ? ColAmber : ColGreen;
            DrawPanel(box, ColGlassDark, ink);
            var bar = new Rect(box.x + 12, box.y + 9, box.width - 24, 8);
            DrawRect(bar, new Color(0, 0, 0, .55f));
            float half = bar.width / 2, x = bar.x + half;
            DrawRect(new Rect(x - 1, bar.y - 3, 2, bar.height + 6), ColMuted);
            DrawRect(lean > 0 ? new Rect(x - half * much, bar.y, half * much, bar.height) : new Rect(x, bar.y, half * much, bar.height), ink);   // positive leans left
        }

        void DrawAssessment(float sw, float sh, Campaign.Tally t)
        {
            var box = new Rect(sw / 2 - 290, sh * .24f, 580, 286);
            DrawPanel(box, ColGlassDark, ColAmber);
            Centre(new Rect(box.x, box.y + 14, box.width, 34), "MUNICIPAL ASSESSMENT", 26, ColText);
            float y = box.y + 66;
            foreach (var (name, value) in new[] { ("Buildings lost", $"{t.buildings:N0}"), ("Vehicles destroyed", $"{t.vehicles:N0}"), ("Cost of damage", $"${t.cost:N0}") })
            {
                GUI.Label(new Rect(box.x + 60, y, 260, 26), name, sBold);
                GUI.Label(new Rect(box.xMax - 320, y, 260, 26), value, sBoldRight);
                y += 34;
            }
            DrawRect(new Rect(box.x + 40, y + 4, box.width - 80, 1), ColBorder);
            Centre(new Rect(box.x, y + 16, box.width, 28), "TREE OF FIVE SEASONS INTACT.", 20, ColGreen);
            Centre(new Rect(box.x, y + 44, box.width, 28), "MISSION ACCOMPLISHED.", 20, ColGreen);
            GUI.Label(new Rect(box.x, box.yMax - 32, box.width, 22), "<color=#F5A623>[ENTER]</color>  Back to the city", sCenterBold);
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
                    if (sp.HasValue) DrawRect(new Rect(sp.Value.x - size / 2, sp.Value.y - size / 2, size, size), ColAmber);
                }
            }
        }
    }
}
