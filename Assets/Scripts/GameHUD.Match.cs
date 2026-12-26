using System.Collections.Generic;
using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The match: clock, points, multiplier, health, hits, deaths and the final table.</summary>
    public partial class GameHUD
    {
        const float FeedFor = 5f, MarkFor = .22f, HurtFor = .6f, BannerFor = 1.8f, InviteFor = 12f;
        readonly List<Match.Fighter> standing = new();
        float lastHealth = Match.FullHealth, hurtAt = -99, markAt = -99, killAt = -99, freeSince = -1;
        int lastHits, lastKill = -1;
        ushort feedSerial;
        float feedAt = -99;
        Match.Kill mine;

        // Follows what happened since the last look, whether or not anything is drawn
        void DrawHurt(float sw, float sh, Match.Fighter me)
        {
            float now = Time.unscaledTime;
            if (me.health < lastHealth - .5f) hurtAt = now;
            lastHealth = me.health;
            if (now < hurtAt + HurtFor) Ui.Edges(sw, sh, Ui.Fade(Ui.Red, .6f * (1 - (now - hurtAt) / HurtFor)));
        }

        void DrawMatch(float sw, float sh, Player player, Camera cam)
        {
            if (!Match.Exists || !player) return;
            float now = Time.unscaledTime;
            var me = Match.Of(player.PlayerId);
            DrawHurt(sw, sh, me);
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
            if (now < markAt + MarkFor) DrawHitMark(sw / 2, sh / 2, now < killAt + MarkFor ? Ui.Red : Ui.Cream);

            Standings();
            if (Match.Active) DrawScore(sw, me);
            else if (!Match.Over && Match.CanStart && !player.Flying)
            {
                if (freeSince < 0) freeSince = now;
                if (now < freeSince + InviteFor) Ui.Prompt(sw / 2, sh - 60, "Enter", "Start a match");
            }
            DrawHealth(sh, me, me.back > 0 ? 0 : Match.SafeLeft(player.PlayerId));
            if (standing.Count > 2) DrawFeed(sw, now);                            // with one rival, the middle of the screen says it
            if (cam && !Match.Over) DrawPointers(sw, sh, player, cam);

            if (me.back > 0) DrawDeath(sw, sh, player.PlayerId);
            else if (now < killAt + BannerFor)
                Ui.Over(new Rect(0, sh * .3f, sw, 40), Ui.Calm(Match.Verb(mine.cause)) + (standing.Count > 2 ? "  " + Ui.Calm(Match.NameOf(mine.victim)) : "") + (mine.points > 0 ? $"  +{mine.points}" : ""), 34, Ui.Sun, TextAnchor.MiddleCenter);
            if (Match.Over) DrawTable(sw / 2 - 230, sh * .24f);
        }

        void Standings()
        {
            standing.Clear();
            standing.AddRange(Match.Fighters);
            standing.Sort((a, b) => a.score != b.score ? b.score.CompareTo(a.score) : a.deaths != b.deaths ? a.deaths.CompareTo(b.deaths) : a.id.CompareTo(b.id));
        }

        void DrawScore(float sw, Match.Fighter me)
        {
            float left = Match.Left;
            var box = new Rect(sw / 2 - 170, 20, 340, 60);
            Ui.Sign(box);
            var row = new Rect(box.x, box.y, 116, box.height - 6);
            Ui.Text(row, $"{me.score:N0}", 32, Ui.Navy, TextAnchor.MiddleCenter, true);
            Ui.Text(new Rect(box.x, box.y, box.width, row.height), $"{(int)left / 60}:{(int)left % 60:00}", 38, left < 30 ? Ui.Red : Ui.Navy, TextAnchor.MiddleCenter, true);
            foreach (var f in standing)
            {
                if (f.id == me.id) continue;
                Ui.Text(new Rect(box.xMax - row.width, box.y, row.width, row.height), $"{f.score:N0}", 32, Ui.Red, TextAnchor.MiddleCenter, true);
                if (f.multiplier > 1) Ui.Over(new Rect(box.xMax - row.width, box.yMax + 4, row.width, 30), $"x{f.multiplier}", 27, Ui.Red, TextAnchor.MiddleCenter);
                break;
            }
            if (me.multiplier > 1) Ui.Over(new Rect(box.x, box.yMax + 4, row.width, 30), $"x{me.multiplier}", 27, Ui.Sun, TextAnchor.MiddleCenter);
        }

        // Above the map, and only while there is something to know
        void DrawHealth(float sh, Match.Fighter me, float safe)
        {
            if (me.back > 0 || me.health >= Match.FullHealth - .5f && safe <= 0) return;
            float share = Mathf.Clamp01(me.health / Match.FullHealth), y = sh - MapEdge - MapSize - 22;
            Color ink = safe > 0 ? Ui.River : share > .3f ? Ui.Cream : Ui.Red;
            Ui.Over(new Rect(MapEdge, y - 44, MapSize, 42), $"{Mathf.CeilToInt(me.health)}", Ui.Large, safe > 0 ? Ui.Cream : ink);
            Ui.Bar(new Rect(MapEdge, y, MapSize, 9), safe > 0 ? safe / 2 : share, ink);
        }

        void DrawHitMark(float x, float y, Color ink)
        {
            var old = GUI.matrix;
            GUI.matrix = old * Matrix4x4.Translate(new Vector3(x, y)) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, 45));
            for (int side = -1; side <= 1; side += 2)
            {
                DrawRect(new Rect(side * 16 - 7, -2, 14, 4), Ui.Fade(Ui.Night, .6f));
                DrawRect(new Rect(-2, side * 16 - 7, 4, 14), Ui.Fade(Ui.Night, .6f));
                DrawRect(new Rect(side * 16 - 6, -1, 12, 2), ink);
                DrawRect(new Rect(-1, side * 16 - 6, 2, 12), ink);
            }
            GUI.matrix = old;
        }

        void DrawFeed(float sw, float now)
        {
            if (now > feedAt + FeedFor) return;
            float y = 24;
            foreach (var k in Match.Kills)
            {
                string text = k.credited ? $"{Ui.Calm(Match.NameOf(k.by))}  {Match.Verb(k.cause).ToLowerInvariant()}  {Ui.Calm(Match.NameOf(k.victim))}"
                    : $"{Ui.Calm(Match.NameOf(k.victim))}  {(k.cause == Match.Cause.Fall ? "fell" : "died")}";
                Ui.Over(new Rect(sw - 528, y, 500, 26), text, Ui.Small, Ui.Fade(Ui.Cream, Mathf.Clamp01(feedAt + FeedFor - now)), TextAnchor.MiddleRight, false);
                y += 27;
            }
        }

        void DrawPointers(float sw, float sh, Player player, Camera cam)
        {
            var boosts = Match.Boosts;
            if (boosts && Match.Active && Match.Of(player.PlayerId).multiplier < Match.MostMultiplier)
            {
                int n = boosts.Nearest(player.Position);
                if (n >= 0) Marker(cam, boosts.At(n) + Vector3.up * 1.5f, null, Ui.Sun, sw, sh, always: true);
            }
            var bot = Match.Active ? Rival.Body : PracticeBot.Body;
            if (bot && !bot.Dead) Marker(cam, bot.Position + Vector3.up * 2.4f, null, Ui.Red, sw, sh, Match.Of(bot.PlayerId).health / Match.FullHealth, Match.SafeLeft(bot.PlayerId) > 0);
        }

        /// <summary>A diamond over something in the city. What it is and how far away shows as you look toward it, or always.</summary>
        void Marker(Camera cam, Vector3 at, string name, Color ink, float w, float h, float health = -1, bool safe = false, bool always = false, float metres = -1)
        {
            var p = cam.WorldToViewportPoint(at);
            bool behind = p.z <= 0;
            float x = behind ? (p.x > .5f ? 0 : w) : p.x * w, y = behind ? h * .5f : (1 - p.y) * h;
            bool off = behind || x < 40 || x > w - 40 || y < 120 || y > h - 60;
            x = Mathf.Clamp(x, 40, w - 40);
            y = Mathf.Clamp(y, 120, h - 60);
            if (x < MapEdge + MapSize + 20 && y > h - MapEdge - MapSize - 90) y = h - MapEdge - MapSize - 90;   // not over the map
            var held = Weapons.Instance;
            float seen = held && held.IsZoomed ? .4f : 1;                         // out of the way while taking aim
            ink = Ui.Fade(ink, seen);
            Ui.Diamond(x, y, ink, off ? 7 : 9);
            if (health >= 0)
            {
                Ui.Bar(new Rect(x - 30, y + 17, 60, 6), health, safe ? Ui.River : ink);
                return;
            }
            bool looking = !off && Mathf.Abs(x - w / 2) < w * .14f && Mathf.Abs(y - h / 2) < h * .3f;
            if (!looking && !always) return;
            string far = $"{(metres >= 0 ? metres : Vector3.Distance(cam.transform.position, at)):0} m";
            string text = string.IsNullOrEmpty(name) ? far : $"{name}  {far}";
            float wide = Ui.Width(text, Ui.Small) / 2 + 12;
            Ui.Over(new Rect(Mathf.Clamp(x, wide, w - wide) - 250, y + 13, 500, 26), text, Ui.Small, Ui.Fade(Ui.Cream, seen), TextAnchor.MiddleCenter, false);
        }

        void DrawDeath(float sw, float sh, ulong id)
        {
            string how = "You died";
            foreach (var k in Match.Kills)
                if (k.victim == id) how = k.credited ? $"{Ui.Calm(Match.Verb(k.cause))} by {Match.NameOf(k.by).ToLowerInvariant()}" : k.cause == Match.Cause.Fall ? "You fell" : "You died";
            Ui.Over(new Rect(0, sh * .34f, sw, 50), how, 44, Ui.Red, TextAnchor.MiddleCenter);
            Ui.Over(new Rect(0, sh * .34f + 52, sw, 36), $"{Mathf.CeilToInt(Match.Wait(id))}", 32, Ui.Cream, TextAnchor.MiddleCenter);
        }

        // Nothing but the result, off to one side, and the city
        void DrawOverview(float sw, float sh)
        {
            Standings();
            DrawTable(MapEdge, MapEdge);
            Ui.Prompt(sw / 2, sh - 52, "Space", $"Back to the street  {Mathf.CeilToInt(MatchOverview.Left)}");
        }

        void DrawTable(float left, float top)
        {
            int rows = Mathf.Min(8, standing.Count);
            var box = new Rect(left, top, 460, 158 + rows * 38);
            Ui.Sign(box);
            string first = standing.Count > 0 ? Match.NameOf(standing[0].id) : null;
            Ui.Text(new Rect(box.x, box.y + 10, box.width, 48), first == null ? "Match over" : first == "YOU" ? "You win" : Ui.Calm(first) + " wins", 40, Ui.Navy, TextAnchor.MiddleCenter, true);
            float y = box.y + 66;
            for (int i = 0; i < rows; i++, y += 38)
            {
                var f = standing[i];
                bool me = Match.NameOf(f.id) == "YOU";
                if (me) DrawRect(new Rect(box.x + 14, y, box.width - 28, 36), Ui.Fade(Ui.River, .16f));
                Ui.Text(new Rect(box.x + 26, y, 190, 36), Ui.Calm(Match.NameOf(f.id)), 25, Ui.Navy, TextAnchor.MiddleLeft, me);
                Ui.Text(new Rect(box.x + 210, y, 130, 36), $"{f.kills} / {f.deaths}", 22, Ui.Teal, TextAnchor.MiddleCenter);
                Ui.Text(new Rect(box.xMax - 146, y, 120, 36), $"{f.score:N0}", 27, Ui.Navy, TextAnchor.MiddleRight, true);
            }
            Ui.Text(new Rect(box.x + 26, y + 6, 200, 28), Match.NewBest ? "New best score" : $"Best  {Match.Best:N0}", 22, Match.NewBest ? Ui.Red : Ui.Teal);
            if (!Match.CanStart) return;
            float w = Ui.LineWidth("ENTER  Play again", 23, true);
            Ui.Line(box.xMax - 26 - w, y + 48, "ENTER  Play again", 23, Ui.Navy, true);
        }
    }
}
