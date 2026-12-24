using System.Collections.Generic;
using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The match: clock, points, multiplier, health, hits, deaths and the final table.</summary>
    public partial class GameHUD
    {
        const float FeedFor = 6f, MarkFor = .22f, HurtFor = .45f, BannerFor = 2.2f;
        readonly List<Match.Fighter> standing = new();
        float lastHealth = Match.FullHealth, hurtAt = -99, markAt = -99, killAt = -99;
        int lastHits, lastKill = -1;
        ushort feedSerial;
        float feedAt = -99;
        Match.Kill mine;

        void DrawMatch(float sw, float sh, Player player, Camera cam)
        {
            if (!Match.Exists || !player) return;
            float now = Time.unscaledTime;
            var me = Match.Of(player.PlayerId);
            if (me.health < lastHealth - .5f) hurtAt = now;
            lastHealth = me.health;
            if (me.hits > lastHits) markAt = now;
            lastHits = me.hits;
            var kills = Match.Kills;
            if (kills.Count > 0 && kills[kills.Count - 1].serial != feedSerial)
            {
                feedSerial = kills[kills.Count - 1].serial;
                feedAt = now;
                foreach (var k in kills)
                    if (k.credited && k.by == player.PlayerId && k.serial > lastKill) { mine = k; killAt = now; lastKill = k.serial; }
            }
            else if (kills.Count == 0) lastKill = -1;
            sRun ??= new GUIStyle(sBigNum) { alignment = TextAnchor.MiddleLeft };

            if (now < hurtAt + HurtFor)
            {
                var red = new Color(ColRed.r, ColRed.g, ColRed.b, .38f * (1 - (now - hurtAt) / HurtFor));
                DrawRect(new Rect(0, 0, sw, 26), red);
                DrawRect(new Rect(0, sh - 26, sw, 26), red);
                DrawRect(new Rect(0, 26, 26, sh - 52), red);
                DrawRect(new Rect(sw - 26, 26, 26, sh - 52), red);
            }
            if (now < markAt + MarkFor) DrawHitMark(sw / 2, sh / 2, now < killAt + MarkFor ? ColRed : Color.white);

            Standings();
            DrawScore(new Rect(sw / 2 - 200, 80, 400, 62), me);
            if (Match.Active || me.health < Match.FullHealth) DrawHealth(new Rect(14, sh - 110, 268, 42), me);
            DrawFeed(sw, now);
            if (cam && !Match.Over) DrawPointers(sw, sh, player, cam);

            float safe = me.back > 0 ? 0 : Match.SafeLeft(player.PlayerId);
            if (Match.Active && safe > 0)
            {
                var bar = new Rect(sw / 2 - 90, sh * .62f, 180, 24);
                DrawPanel(bar, ColGlassDark, ColGreen);
                GUI.Label(bar, $"PROTECTED  {safe:0.0}", sCenterBold);
                DrawRect(new Rect(bar.x, bar.yMax, bar.width * Mathf.Clamp01(safe / 2), 3), ColGreen);
            }
            if (me.back > 0) DrawDeath(sw, sh, player.PlayerId);
            else if (now < killAt + BannerFor)
                Centre(new Rect(0, sh * .28f, sw, 36), $"{Match.Verb(mine.cause)}  {Match.NameOf(mine.victim)}" + (mine.points > 0 ? $"   +{mine.points}" : ""), 26, ColAmber);
            if (Match.Over) DrawTable(sw / 2 - 230, sh * .24f);
        }

        void Standings()
        {
            standing.Clear();
            standing.AddRange(Match.Fighters);
            standing.Sort((a, b) => a.score != b.score ? b.score.CompareTo(a.score) : a.deaths != b.deaths ? a.deaths.CompareTo(b.deaths) : a.id.CompareTo(b.id));
        }

        void DrawScore(Rect box, Match.Fighter me)
        {
            if (Match.Over) return;
            if (!Match.Active)
            {
                var hint = new Rect(box.x + 40, box.y, box.width - 80, 28);
                DrawPanel(hint, ColGlassDark, ColAmber);
                GUI.Label(hint, Match.CanStart ? "<color=#F5A623>[ENTER]</color>  START A MATCH" + (SessionManager.Online ? "" : $"   <color=#A3B5CC>{BotSkill.Names[BotSkill.Level]}</color>") : "WAITING FOR THE HOST TO START", sCenterBold);
                return;
            }
            float left = Match.Left;
            DrawPanel(box, ColGlassDark, left < 30 ? ColRed : ColAmber);
            Big(new Rect(box.x + 16, box.y + 4, 150, 32), $"{me.score:N0}", 26, ColText);
            Centre(new Rect(box.x, box.y + 4, box.width, 32), $"{(int)left / 60}:{(int)left % 60:00}", 26, left < 30 ? ColRed : ColText);
            for (int i = 1; i <= Match.MostMultiplier; i++)
                DrawRect(new Rect(box.xMax - 116 + i * 12, box.y + 16, 9, 11), i <= me.multiplier ? Boosts.Gold : new Color(1, 1, 1, .14f));
            Big(new Rect(box.xMax - 40, box.y + 4, 40, 32), $"x{me.multiplier}", 22, me.multiplier > 1 ? Boosts.Gold : ColMuted);
            string rival = "";
            foreach (var f in standing) if (f.id != me.id) { rival = $"{Match.NameOf(f.id)}  {f.score:N0}" + (f.multiplier > 1 ? $"  <color=#FFC729>x{f.multiplier}</color>" : ""); break; }
            GUI.Label(new Rect(box.x + 16, box.y + 37, 160, 18), $"KILLS {me.kills}   DEATHS {me.deaths}", sSmall);
            GUI.Label(new Rect(box.xMax - 242, box.y + 37, 230, 18), rival, sBoldRight);
        }

        void DrawHealth(Rect box, Match.Fighter me)
        {
            float share = Mathf.Clamp01(me.health / Match.FullHealth);
            Color ink = share > .5f ? ColGreen : share > .25f ? ColAmber : ColRed;
            DrawPanel(box, ColGlassDark, ink);
            Big(new Rect(box.x + 12, box.y + 5, 60, 32), $"{Mathf.CeilToInt(me.health)}", 26, ink);
            var bar = new Rect(box.x + 74, box.y + 15, box.width - 88, 12);
            DrawRect(bar, new Color(0, 0, 0, .55f));
            DrawRect(new Rect(bar.x + 1, bar.y + 1, (bar.width - 2) * share, bar.height - 2), ink);
        }

        void DrawHitMark(float x, float y, Color ink)
        {
            var old = GUI.matrix;
            GUIUtility.RotateAroundPivot(45, GUI.matrix.MultiplyPoint(new Vector3(x, y)));
            foreach (int side in new[] { -1, 1 })
            {
                DrawRect(new Rect(x + side * 13 - 5, y - 1, 10, 2), ink);
                DrawRect(new Rect(x - 1, y + side * 13 - 5, 2, 10), ink);
            }
            GUI.matrix = old;
        }

        void DrawFeed(float sw, float now)
        {
            if (now > feedAt + FeedFor) return;
            float y = 250;
            foreach (var k in Match.Kills)
            {
                string text = k.credited ? $"{Match.NameOf(k.by)}  <color=#F5A623>{Match.Verb(k.cause)}</color>  {Match.NameOf(k.victim)}"
                    : $"{Match.NameOf(k.victim)}  <color=#F25C54>{(k.cause == Match.Cause.Fall ? "FELL" : "DIED")}</color>";
                var row = new Rect(sw - 394, y, 380, 22);
                DrawRect(row, ColGlass);
                GUI.Label(new Rect(row.x, row.y, row.width - 8, row.height), text, sBoldRight);
                y += 24;
            }
        }

        void DrawPointers(float sw, float sh, Player player, Camera cam)
        {
            var boosts = Match.Boosts;
            if (boosts && Match.Active && Match.Of(player.PlayerId).multiplier < Match.MostMultiplier)
            {
                int n = boosts.Nearest(player.Position);
                if (n >= 0) Pointer(cam, boosts.At(n) + Vector3.up * 1.5f, "+1 MULTIPLIER", Boosts.Gold, sw, sh, -1);
            }
            var bot = Match.Active ? Rival.Body : PracticeBot.Body;
            if (bot && !bot.Dead) Pointer(cam, bot.Position + Vector3.up * 2.2f, Match.NameOf(bot.PlayerId) + (Match.SafeLeft(bot.PlayerId) > 0 ? " SAFE" : ""), ColRed, sw, sh, Match.Of(bot.PlayerId).health / Match.FullHealth);
        }

        void Pointer(Camera cam, Vector3 at, string name, Color ink, float w, float h, float health)
        {
            var p = cam.WorldToViewportPoint(at);
            bool behind = p.z <= 0;
            string label = $"{name}   {Vector3.Distance(cam.transform.position, at):0} m";
            float wide = Mathf.Max(220, sCenterBold.CalcSize(new GUIContent(label)).x + 20);   // a long landmark name still fits
            float x = Mathf.Clamp(behind ? (p.x > .5f ? 0 : w) : p.x * w, wide / 2 + 7, w - wide / 2 - 7);
            float y = Mathf.Clamp(behind ? h * .5f : (1 - p.y) * h - 26, 190, h - 150);
            var box = new Rect(x - wide / 2, y, wide, 20);
            DrawRect(box, ColGlass);
            DrawRect(new Rect(box.x, box.y, 3, box.height), ink);
            GUI.Label(box, label, sCenterBold);
            if (health >= 0) DrawRect(new Rect(box.x, box.yMax, box.width * Mathf.Clamp01(health), 3), ink);
        }

        void DrawDeath(float sw, float sh, ulong id)
        {
            string how = "YOU DIED";
            foreach (var k in Match.Kills)
                if (k.victim == id) how = k.credited ? $"{Match.Verb(k.cause)} BY {Match.NameOf(k.by)}" : k.cause == Match.Cause.Fall ? "YOU FELL" : "YOU DIED";
            Centre(new Rect(0, sh * .36f, sw, 40), how, 30, ColRed);
            Centre(new Rect(0, sh * .36f + 40, sw, 26), $"Back in {Match.Wait(id):0.0}", 18, ColText);
        }

        // Nothing but the result, off to one side, and the city
        void DrawOverview(float sw, float sh)
        {
            sRun ??= new GUIStyle(sBigNum) { alignment = TextAnchor.MiddleLeft };
            Standings();
            DrawTable(14, 14);
            var sign = new Rect(sw / 2 - 270, 14, 540, 34);
            if (sw >= 1500) DrawPanel(sign, ColGlassDark, ColAmber);
            if (sw >= 1500) Centre(sign, GameMenu.Tagline, 18, ColText);
            var foot = new Rect(sw / 2 - 330, sh - 44, 660, 30);
            DrawPanel(foot, ColGlassDark, ColAmber);
            GUI.Label(foot, $"MOUSE  Look      WHEEL  Zoom      WASD  Move      SPACE  Back to the street      <color=#F5A623>{Mathf.CeilToInt(MatchOverview.Left)}</color>", sCenterBold);
        }

        void DrawTable(float left, float top)
        {
            int rows = Mathf.Min(8, standing.Count);
            var box = new Rect(left, top, 460, 116 + rows * 28);
            DrawPanel(box, ColGlassDark, ColAmber);
            Centre(new Rect(box.x, box.y + 8, box.width, 34), standing.Count > 0 ? $"{Match.NameOf(standing[0].id)} {(Match.NameOf(standing[0].id) == "YOU" ? "WIN" : "WINS")}" : "MATCH OVER", 26, ColAmber);
            float y = box.y + 48;
            for (int i = 0; i < rows; i++, y += 28)
            {
                var f = standing[i];
                GUI.Label(new Rect(box.x + 20, y, 180, 24), Match.NameOf(f.id), sBold);
                GUI.Label(new Rect(box.x + 200, y, 140, 24), $"{f.kills} kills   {f.deaths} deaths", sSmall);
                GUI.Label(new Rect(box.xMax - 140, y, 120, 24), $"{f.score:N0}", sBoldRight);
            }
            GUI.Label(new Rect(box.x, y + 4, box.width, 22), Match.NewBest ? "<color=#52DB75>NEW BEST SCORE</color>" : $"<color=#A3B5CC>YOUR BEST  {Match.Best:N0}</color>", sCenterBold);
            GUI.Label(new Rect(box.x, y + 30, box.width, 22), Match.CanStart ? "<color=#F5A623>[ENTER]</color>  PLAY AGAIN" : "WAITING FOR THE HOST", sCenterBold);
        }

        void Centre(Rect at, string text, int size, Color ink)
        {
            sRun.alignment = TextAnchor.MiddleCenter;
            Big(at, text, size, ink);
            sRun.alignment = TextAnchor.MiddleLeft;
        }
    }
}
