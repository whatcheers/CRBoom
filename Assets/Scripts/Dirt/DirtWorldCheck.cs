using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // Hidden tests of digging outside downtown (-worldTest, with -part 0 or 1 for half of the tiles) and of the bulldozer and the frame time in a wrecked street (-wreckTest)
    public sealed partial class DirtCheck
    {
        const float TileSize = PlayableArea.HalfTile * 2;
        void Ready(Player you) { you.keyboard = false; cam = Camera.main; target = new RenderTexture(1920, 1080, 24); offscreen = Application.isBatchMode; if (offscreen) cam.targetTexture = target; Camera.onPostRender += Count; }
        static int Part() { var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, "-part"); return i > 0 ? int.Parse(a[i + 1]) : -1; }

        /// <summary>Open lawn near a place, or nothing. With a border: right on it.</summary>
        Vector3? LawnNear(Vector3 about, float reach, System.Random random, bool along = false)
        {
            var city = Site.City;
            for (int i = 0; i < 1500; i++)
            {
                float x = about.x + (along ? 0 : ((float)random.NextDouble() * 2 - 1) * reach), z = about.z + ((float)random.NextDouble() * 2 - 1) * reach; int sx = Mathf.FloorToInt((x - city.corner.x) / 12.8f), sz = Mathf.FloorToInt((z - city.corner.y) / 12.8f); if (!city.Inside(sx, sz)) continue;
                var g = city.Work(sx, sz); if (g == null || g.lawn < 9000) continue; int cx = Mathf.Clamp((int)((x - city.corner.x - sx * 12.8f) / .1f), 0, 127), cz = Mathf.Clamp((int)((z - city.corner.y - sz * 12.8f) / .1f), 0, 127), k = cx + cz * 128; if (g.kind[k] is 0 or > 127) continue;
                var at = new Vector3(x, g.height[k], z); if (!PlayableArea.Contains(at) || Physics.Raycast(at + Vector3.up * .5f, Vector3.up, 40, Player.World) || Physics.CheckSphere(at + Vector3.up * 2.6f, 2, Player.World)) continue; return at;
            }
            return null;
        }
        bool IsTileLoaded(Vector3 at) => Site.City.Loaded(Mathf.FloorToInt((at.x - Site.City.corner.x) / 12.8f), Mathf.FloorToInt((at.z - Site.City.corner.y) / 12.8f));
        float Stand(Vector3 at) { float best = float.MinValue; foreach (var h in Physics.RaycastAll(at + Vector3.up * 3, Vector3.down, 12, Player.World, QueryTriggerInteraction.Ignore)) if (!h.collider.attachedRigidbody) best = Mathf.Max(best, h.point.y); return best; }
        IEnumerator Frames(float seconds) { for (float s = 0; s < seconds; s += Time.unscaledDeltaTime) { yield return null; times.Add(Time.unscaledDeltaTime * 1000); own.Add(Site.Cost); } }

        /// <summary>Says where the ground is off, and counts the spots where the map has no ground at all, under buildings mostly.</summary>
        int Off(Rect area)
        {
            int none = 0, said = 0; for (int i = 0; i < 900; i++)
            {
                var p = new Vector3(area.xMin + (i % 30 + .5f) * area.width / 30, 0, area.yMin + (i / 30 + .5f) * area.height / 30); if (!Site.Soil.Has(p)) continue; float top = Site.Soil.TopAt(p); if (Site.City.HeightAt(p.x, p.z) == null) { none++; continue; } p.y = top + 6; var hits = Physics.RaycastAll(p, Vector3.down, 12, Player.World, QueryTriggerInteraction.Ignore); if (hits.Length == 0 || Mathf.Abs(hits.Max(h => h.point.y) - top) < .1f) continue;
                if (said++ < 3) Say($"  off at {p.x:0.0}, {p.z:0.0}: soil {top:0.00}, lawn {Site.IsLawn(p.x, p.z)}, map {Site.City.HeightAt(p.x, p.z):0.00}, under it " + string.Join(", ", hits.Select(h => $"{h.collider.name} {h.point.y:0.00}")));
            }
            return none;
        }

        IEnumerator World(Player you)
        {
            Ready(you); var random = new System.Random(5); int part = Part(), n = 0, dug = 0, asked = 0; yield return new WaitForSeconds(2);
            if (part == 0) { bool there = you.TryTeleportTo(new Vector3(275, 3, -455), 0); yield return new WaitForSeconds(4); var from = new Vector3(220.9f, 35.7f, -405.9f); Say($"courthouse picture, player at {you.Position} {there}"); Shot("k-courthouse", from, from + new Vector3(.5174f, -.1475f, -.843f)); }
            var list = new List<(string name, Vector3 at, float reach, bool along)>();
            for (int z = -3; z <= 0; z++) for (int x = -1; x <= 4; x++) if ((x, z) != (0, 0)) list.Add(($"tile {x},{z}", new Vector3(x * TileSize, 0, z * TileSize), 700, false)); list.Add(("tile 1,1", new Vector3(TileSize, 0, TileSize), 700, false)); list.Add(("tile 1,1 north end", new Vector3(TileSize, 0, 2300), 90, false));
            // Far away, in a tile nobody has been near: the hole must come once the ground is read
            if (part != 1) { var at = new Vector3(6231, 42.7f, -331); bool read = IsTileLoaded(at); CityLifeManager.Instance.Blast(at, 8, 14); for (float s = 0; s < 14 && !Site.Soil.Has(at); s += Time.unscaledDeltaTime) yield return null; yield return Frames(2); float deep = Site.Soil.Has(at) ? at.y - Site.Soil.TopAt(at) : 0; Pass(!read && deep > .25f, $"blast from {Vector3.Distance(at, you.Position):0} m away in a tile not read before ({!read}): hole {deep:0.00} m"); }
            list.Insert(0, ("the marker", new Vector3(1408.6f, 0, -1569.7f), .5f, false)); list.Add(("odd grass", new Vector3(638, 0, -919), 24, false)); list.Add(("border south", new Vector3(804.7f, 0, -1500), 600, true)); list.Add(("border east", new Vector3(804.7f, 0, 0), 700, true)); list.Add(("border far", new Vector3(4023.4f, 0, -1500), 700, true));
            foreach (var (name, about, reach, along) in list)
            {
                if (part >= 0 && n++ % 2 != part) continue; float t0 = Time.realtimeSinceStartup; times.Clear(); own.Clear(); while (!(IsTileLoaded(about) && IsTileLoaded(about + Vector3.right * 13)) && Time.realtimeSinceStartup - t0 < 20) yield return Frames(.01f);
                float took = Time.realtimeSinceStartup - t0, worst = times.Count > 0 ? times.Max() : 0, ours = own.Count > 0 ? (float)own.Max() : 0; if (LawnNear(about, reach, random, along) is not { } at) { if (PlayableArea.Contains(about)) Pass(false, $"{name}: inside the map, but no lawn can be dug there"); else Say($"SKIP {name}: no open lawn to dig (loaded in {took:0.0} s)"); continue; }
                asked++; you.TryTeleportTo(at + new Vector3(-9, .5f, -3), 0); yield return new WaitForSeconds(.4f); float before = Stand(at); times.Clear(); own.Clear();
                CityLifeManager.Instance.Blast(at, 8, 14); yield return Frames(4); float top = Site.Soil.Has(at) ? Site.Soil.TopAt(at) : at.y, floor = Stand(at); var (spots, off, wrong) = Surfaces(new Rect(at.x - 10, at.z - 10, 20, 20)); if (wrong > 0) wrong = Mathf.Max(0, wrong - Off(new Rect(at.x - 10, at.z - 10, 20, 20))); bool ok = at.y - top > .25f && before - floor > .25f && wrong <= spots / 50; if (ok) dug++;
                Pass(ok, $"{name} at {at.x:0}, {at.z:0}, height {at.y:0.0}: hole {at.y - top:0.00} m, ground to stand on sank {before - floor:0.00} m, {wrong} of {spots} spots off (worst {off * 100:0} cm); tile ready in {took:0.0} s, worst frame meanwhile {worst:0} ms ({ours:0.0} ours); blast worst {times.Max():0} ms");
                if (name.StartsWith("the") || name.StartsWith("border") || asked % 4 == 0) Shot("w-" + name.Replace(' ', '-').Replace(',', '_'), at + new Vector3(-9, 6, -9), at);
            }
            // The bulldozer out there
            if (part != 0) { while (!IsTileLoaded(new Vector3(1400, 0, -1570))) yield return null; if (LawnNear(new Vector3(1409, 0, -1570), 60, random) is { } at) { Site.Prepare(at); yield return null; Dozer.Put(at + Vector3.up * .3f, 90); Dozer.Remote = true; you.EnterMachine(Dozer); yield return Drive(2, 0, .02f, false); double all = Kept(); var from = Dozer.transform.position; yield return Drive(7, 1, -.08f, false); Shot("w-dozer"); float gone = Vector3.Distance(from, Dozer.transform.position), over = Dozer.transform.position.y - Site.Soil.TopAt(Dozer.transform.position); Pass(gone > 4 && Mathf.Abs(over) < 1 && Math.Abs(Kept() - all) < .1, $"bulldozer pushed {gone:0.0} m at the marker, {over:0.00} m over the soil, soil changed by {Kept() - all:0.00} m3"); } }
            // Tiles go back to sleep when nobody is near, and people can still stand there
            if (part != 0) { you.UseCar(); Dozer.Put(Site.StartSpot, Site.StartYaw); you.TryTeleportTo(Site.StartSpot + Vector3.back * 6, 0); int slept = Site.City.Slept; for (float t = 0; t < 24 && Site.City.Slept == slept; t += Time.unscaledDeltaTime) yield return null; yield return null; yield return new WaitForFixedUpdate(); float spot = Stand(new Vector3(6400, 40, -4800)); int solid = 0; for (int i = 0; i < 100; i++) if (Physics.Raycast(new Vector3(5900 + i % 10 * 100, 200, -5400 + i / 10 * 100), Vector3.down, 400, Player.World)) solid++; Pass(Site.City.Slept > 0 && solid == 100, $"{Site.City.Slept} tiles went back to sleep; ground found at {solid} of 100 spots on the far tile"); }
            Say($"{dug} of {asked} places dug; {Site.City.Awake} tiles awake, {Site.City.PieceCount} lawn pieces made, pictures off by {Site.City.MapError:0.000}, memory {UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() >> 20} MB, managed {GC.GetTotalMemory(false) >> 20} MB"); Pass(faults == 0, $"{faults} exceptions");
        }

        static (string, Vector3, Vector3)[] Places(Vector3 eye, Vector3 d) => new[] { ("street", eye + Vector3.up * 1.7f, d + Vector3.up), ("downtown from the west bank", new Vector3(-211.1f, 2.3f, -78.9f), new Vector3(-121.6f, -3.6f, -34.6f)) };
        IEnumerator Wreck(Player you)
        {
            Ready(you); var eye = new Vector3(402.2f, 2.6f, 250.1f); you.TryTeleportTo(eye, 236); yield return new WaitForSeconds(4); var d = new Vector3(388.7f, 2.7f, 240.3f); Dozer.Put(d, Site.StartYaw); yield return new WaitForSeconds(2); float start = Dozer.transform.position.y;
            var view = cam.transform; times.Clear(); own.Clear(); yield return Frames(3); Report("Street before"); Shot("k-before", view.position, view.position + view.forward * 10);
            { var (what, at, toward) = Places(eye, d)[1]; you.TryTeleportTo(at, Quaternion.LookRotation(toward - at).eulerAngles.y); yield return new WaitForSeconds(2.5f); times.Clear(); own.Clear(); yield return Frames(2.5f); Report(what + ", before"); }
            int rockets = 0, missed = 0, tests = 0; float low = start; var few = new RaycastHit[12]; var near = UnityEngine.Object.FindObjectsByType<BreakableBuilding>(FindObjectsSortMode.None).Where(b => b.TryGetComponent<MeshRenderer>(out _)).Select(b => (b, box: b.GetComponent<MeshRenderer>().bounds)).Where(b => b.box.SqrDistance(d) < 170 * 170).OrderBy(b => b.box.SqrDistance(d)).Take(14).ToArray(); times.Clear(); own.Clear();
            for (int round = 0; round < 5; round++) foreach (var (b, box) in near)
            {
                float a = round * 1.3f + rockets; var from = box.center + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 90; from.y = box.min.y + 3 + round * 2; if (Physics.Raycast(from, (box.center - from).normalized, out var hit, 120, Player.World)) { new GameObject("Test rocket").AddComponent<Rocket>().Explode(hit.point + hit.normal * .3f); rockets++; }
                for (float s = 0; s < .2f; s += Time.deltaTime) { yield return null; times.Add(Time.unscaledDeltaTime * 1000); own.Add(Site.Cost); low = Mathf.Min(low, Dozer.transform.position.y); }
                if (rockets % 12 == 0) System.Threading.Thread.Sleep(350);       // one long frame, as in a big collapse
                for (int k = -2; k <= 2; k++) { var p = Dozer.transform.TransformPoint(new Vector3(k * .5f, .1f, k)); if (Site.Contains(p)) continue; tests++; int c = Physics.RaycastNonAlloc(p + Vector3.up * 1.2f, Vector3.down, few, 6, Player.World, QueryTriggerInteraction.Ignore); bool ground = false; for (int i = 0; i < c; i++) ground |= Mathf.Abs(few[i].point.y - d.y) < .5f && few[i].normal.y > .3f; if (!ground) missed++; }
            }
            Report($"While {rockets} rockets hit {near.Length} buildings"); Pass(low > start - 1.2f, $"bulldozer in the street: began at {start:0.00}, lowest {low:0.00}, now {Dozer.transform.position.y:0.00}; the old search missed the ground {missed} of {tests} times"); yield return new WaitForSeconds(8);
            // What still stands is one mesh a floor again: the same picture, fewer draws. Then which part costs the frames
            int Drawn() => UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Count(m => m.enabled && (m.GetComponentInParent<Piece>() || m.GetComponentInParent<FloorMesh>()));
            foreach (var (what, at, toward) in Places(eye, d))
            {
                you.TryTeleportTo(at, Quaternion.LookRotation(toward - at).eulerAngles.y); yield return new WaitForSeconds(2.5f); IEnumerator Part(string n) { times.Clear(); own.Clear(); yield return Frames(2.5f); Report(what + ", " + n); }
                yield return Part("after, floors merged again"); var q = QualitySettings.shadows; QualitySettings.shadows = ShadowQuality.Disable; yield return Part("no shadows"); QualitySettings.shadows = q; Site.Hidden = Site.Frozen = true; yield return Part("no soil"); Site.Hidden = Site.Frozen = false;
            }
            { var at = eye + Vector3.up * 14 + Vector3.left * 10; var to = near[0].box.center; int now = Drawn(); Shot("k-merged", at, to); foreach (var f in UnityEngine.Object.FindObjectsByType<FloorMesh>(FindObjectsSortMode.None)) f.Split(); Shot("k-split", at, to); Say($"building pieces drawn: {now} with floors merged again, {Drawn()} without; merging held up one frame for {FloorMesh.Worst:0.0} ms at most"); }
            foreach (var (what, at, toward) in Places(eye, d)) { you.TryTeleportTo(at, Quaternion.LookRotation(toward - at).eulerAngles.y); yield return new WaitForSeconds(2.5f); times.Clear(); own.Clear(); yield return Frames(2.5f); Report(what + ", after, floors left split as before"); Shot("k-" + what.Replace(' ', '-'), cam.transform.position, cam.transform.position + cam.transform.forward * 10); }
            int bodies = UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None).Count(r => !r.isKinematic && !r.IsSleeping()); Say($"{bodies} bodies awake, {Site.OpenSquares} squares open, {Site.Evictions} put away, {Site.Waiting} waiting; {Site.RubbleBursts} rubble bursts, main thread parts {string.Join(", ", Site.Parts.Select(p => p.ToString("0")))} ms in all"); Pass(faults == 0, $"{faults} exceptions");
        }
    }
}
