using System;
using System.Collections;
using System.Linq;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // Hidden test of the excavator: -dirtTest folder -excavatorTest [-part look|dig|wall]
    public sealed partial class DirtCheck
    {
        Excavator Digger => Excavator.Active;
        void Levers(float throttle = 0, float turn = 0, float swing = 0, float lift = 0, float fold = 0, float curl = 0) { Digger.Throttle = throttle; Digger.Turn = turn; Digger.Swing = swing; Digger.Lift = lift; Digger.Fold = fold; Digger.Curl = curl; }
        IEnumerator Frames(float seconds, bool timed = false) { for (float t = 0; t < seconds; t += Time.deltaTime) { yield return null; if (offscreen) { cam.Render(); Site.Soil.WaitForCard(); } if (shot) shot = false; else if (timed) { times.Add(Time.unscaledDeltaTime * 1000); own.Add(Site.Cost); } } }
        /// <summary>Brings the arm to these angles, as a driver would; NaN leaves a joint alone.</summary>
        float Highest(Vector3 at) { float top = -99; for (int x = -6; x <= 6; x++) for (int z = -6; z <= 6; z++) top = Mathf.Max(top, Site.Soil.TopAt(at + new Vector3(x * .5f, 0, z * .5f))); return top; }
        IEnumerator Reach(float swing, float boom, float fold, float curl, float limit = 9)
        {
            var goal = new Vector4(swing, boom, fold, curl); float t = 0;
            for (; t < limit; t += Time.deltaTime)
            {
                var l = Vector4.zero; bool done = true; var at = Digger.Joints;
                for (int j = 0; j < 4; j++) { if (float.IsNaN(goal[j])) continue; float off = goal[j] - at[j]; if (Mathf.Abs(off) > 1.2f) { done = false; l[j] = Mathf.Clamp(off / 9, -1, 1); } }
                Levers(0, 0, l.x, l.y, l.z, l.w); if (done) break; yield return Frames(.001f, true);
            }
            Levers(); if (t >= limit) Say($"  arm stopped at {Digger.Joints} on its way to {goal}");
        }
        float Teeth => Digger.transform.InverseTransformPoint(Digger.TeethAt).y;
        Vector3 Beside(float x, float y, float z) => Digger.transform.TransformPoint(new Vector3(x, y, z));
        /// <summary>m3 of soil that lies inside the bucket now.</summary>
        double InBucket()
        {
            var (at, turn, half) = Site.Soil.HoldBox; var back = Quaternion.Inverse(new Quaternion(turn.x, turn.y, turn.z, turn.w)); int n = 0;
            foreach (var p in Site.Soil.Positions()) { var q = back * (p - (Vector3)at); if (Mathf.Abs(q.x) < half.x && Mathf.Abs(q.y) < half.y && Mathf.Abs(q.z) < half.z) n++; } return n * Site.Soil.GrainVolume;
        }

        IEnumerator ExcavatorTrial(Player you)
        {
            var args = Environment.GetCommandLineArgs(); int k = Array.IndexOf(args, "-part"); string part = k > 0 ? args[k + 1] : "dig"; const float No = float.NaN;
            if (!Digger) { Pass(false, "there is an excavator"); yield break; }
            you.keyboard = false; cam = Camera.main; target = new RenderTexture(1920, 1080, 24); offscreen = Application.isBatchMode; if (offscreen) cam.targetTexture = target;
            var home = Digger.transform.position; float turn = Site.StartYaw; Say($"Excavator at {home}, {Vector3.Distance(home, Site.StartSpot):0.0} m from the bulldozer"); yield return Frames(2);
            Pass(Mathf.Abs(Digger.transform.position.y - home.y) < .2f && Digger.transform.up.y > .99f, $"stands level, moved {Vector3.Distance(Digger.transform.position, home):0.00} m, upright {Digger.transform.up.y:0.000}");
            you.TryTeleportTo(Beside(-2.6f, .1f, 0), turn); yield return new WaitForSeconds(1); Pass(HeavyMachine.InReach(you) == Digger, $"in reach on foot, {you.Now}");
            you.UseCar(); yield return null; Pass(you.Now == Player.State.InMachine && Digger.Driver == you, "E climbs in"); Digger.Remote = true; yield return Frames(1);
            if (part == "look")
            {
                var c = Beside(0, 1.6f, 1.6f); cam.fieldOfView = 42;
                Shot("a-left", Beside(-12, 2.6f, 2.5f), Beside(0, 2, 2.5f)); Shot("b-front", Beside(-7, 3.2f, 9.5f), c); Shot("c-right", Beside(8.5f, 3.4f, 6), c); Shot("d-rear", Beside(-6.5f, 4, -7), c); Shot("e-tracks", Beside(-5, 1.1f, 3.6f), Beside(-1, .7f, 0)); Shot("f-bucket", Digger.WorkPoint + Digger.transform.TransformDirection(new Vector3(-3.4f, 1.2f, 1.8f)), Digger.WorkPoint);
                yield return Frames(.2f); yield return Screenshot("g-driver"); Digger.Cab(true); yield return Frames(.3f); yield return Screenshot("h-cab"); Digger.Cab(false);
                yield return Reach(0, 10, 30, 20); Shot("i-reach", Beside(-14, 3, 5), Beside(0, 2, 5)); yield return Reach(70, 55, 60, 110); Shot("j-high", Beside(-8, 3, -10), Beside(2, 3, 0)); yield return Reach(0, 34, 118, 62);
            }
            else if (part == "wall") yield return Demolish(you);
            else
            {
                double all = Kept(); Site.Frozen = Site.Hidden = true; yield return Frames(3, true); Report("Game without soil"); Site.Frozen = Site.Hidden = false; times.Clear(); own.Clear();
                float worst = 0, tilt = 1; var hole = Vector3.zero; double best = 0;
                double lifted = 0, delivered = 0, remaining = 0;
                int peakLinks = 0;
                for (int scoop = 0; scoop < 4; scoop++)
                {
                    yield return Reach(0, 20, 52, 20); for (float t = 0; t < 4 && Teeth > -.35f - .25f * scoop; t += Time.deltaTime) { Levers(lift: -.8f); yield return Frames(.001f, true); } Levers(); if (scoop == 0) Shot("1-teeth", Beside(-6, 2.2f, 7), Digger.WorkPoint);
                    // Pull the stick in and roll the bucket up behind it
                    for (float t = 0; t < 2.6f; t += Time.deltaTime) { Levers(0, 0, 0, t > 1.1f ? .4f : Teeth < -.5f - .25f * scoop ? .3f : 0, 1, t > .8f ? .7f : .25f); worst = Mathf.Max(worst, Digger.DigForce); tilt = Mathf.Min(tilt, Digger.transform.up.y); if (scoop == 0 && t > 1.3f && t - Time.deltaTime <= 1.3f) Shot("2-dig", Beside(-6, 2.2f, 7), Digger.WorkPoint); yield return Frames(.001f, true); }
                    hole = Digger.WorkPoint; yield return Reach(No, 36, No, 104); yield return Frames(.6f, true); double has = InBucket(); best = Math.Max(best, has);
                    int links = Site.Soil.BondCount(true);
                    peakLinks = Math.Max(links, peakLinks);
                    Say($"Intact soil links after lift: {links} in bucket, {Site.Soil.BondCount()} in active terrain including bucket");
                    if (scoop < 2) { Shot($"3-full-{scoop}", Digger.WorkPoint + Digger.transform.TransformDirection(new Vector3(-3.6f, 2.2f, 1.6f)), Digger.WorkPoint); }
                    float swingStart = Time.time;
                    yield return Reach(85, 38, 80, No); double carried = InBucket(); var spot = Digger.WorkPoint; float before = Site.Soil.TopAt(spot), high = Highest(spot);
                    lifted += has;
                    delivered += carried;
                    Say($"Loaded swing {Time.time - swingStart:F2} s to {Digger.Joints.x:F1} degrees, retained {carried / Math.Max(.001, has):P1}");
                    Say($"Scoop {scoop + 1}: {has:0.00} m3 in the bucket, {carried:0.00} after the swing, scale says {Digger.Load / 1000:0.00} t, ground under the load {before - home.y:0.00} m"); if (scoop == 0) { Pass(carried > .6f, "carries its load"); Pass(Mathf.Abs(before - home.y) < .35f, "a load in the air is not ground"); Shot("4-carry", Beside(9, 4.5f, 9), Digger.WorkPoint); }
                    for (float t = 0; t < 2; t += Time.deltaTime) { Levers(curl: -1); if (scoop == 0 && t > .9f && t - Time.deltaTime <= .9f) Shot("5-pour", Beside(10, 3, 7), Digger.WorkPoint); yield return Frames(.001f, true); }
                    Levers(); yield return Frames(1.8f, true);
                    double left = InBucket();
                    remaining += left;
                    Say($"  left in the bucket {left:0.00} m3, heap {Highest(spot) - high:+0.00;-0.00} m");
                    if (scoop == 0)
                    {
                        Pass(left < carried * .5, "majority of first load releases");
                        yield return Frames(2);
                        var samples = Enumerable.Range(0, 441).Select(i => spot + new Vector3(i % 21 - 10, 0, i / 21 - 10) * .2f).ToArray();
                        var settled = samples.Select(p => Site.Soil.TopAt(p)).ToArray();
                        yield return Frames(3);
                        var drift = samples.Select((p, i) => Mathf.Abs(Site.Soil.TopAt(p) - settled[i])).OrderBy(x => x).ToArray();
                        Pass(drift[418] < .05f, $"dump settles, p95 height change over 3 seconds {drift[418]:F3} m");
                    }
                }
                Pass(peakLinks > 0, $"bonded soil survives lift, peak {peakLinks} links");
                Pass(lifted > 0 && delivered >= lifted * .65, $"four swings retained {delivered / Math.Max(.001, lifted):P1} of {lifted:F2} m3");
                Pass(remaining < delivered * .1, $"four dumps left {remaining:F3} m3 total");
                Report("Whole game while digging"); Pass(best > .5, $"best load {best:0.00} m3"); Pass(tilt > .9f, $"most on the bucket {worst / 1000:0} kN, least upright {tilt:0.00}");
                yield return Reach(0, 34, 118, 62); yield return Frames(2); Shot("6-trench", Beside(-7, 6, 8), Beside(0, -.5f, 6)); Shot("7-all", Beside(13, 8, 11), Beside(3, 0, 3)); double now = Kept(); Pass(Math.Abs(now - all) < .1, $"volume kept, {now - all:0.000} m3 off");
                // Standing on the bucket, then driving away
                // Clear the spoil pile and parked dozer before slewing in either direction.
                yield return Reach(0, 50, 90, 60);
                yield return Reach(150, 50, 90, 60);
                yield return Reach(150, 20, 90, 60); var flat = Digger.transform.up.y; Levers(lift: -1); yield return Frames(3); Levers(); Say($"Pushing down behind: upright {flat:0.000} to {Digger.transform.up.y:0.000}, height {Digger.transform.position.y - home.y:0.00} m");
                yield return Reach(No, 50, 90, 60);
                yield return Reach(0, 50, 90, 60);
                yield return Reach(0, 34, 118, 62);
                var from = Digger.transform.position; Levers(throttle: -1); yield return Frames(4); Levers(turn: 1); float y0 = Digger.transform.eulerAngles.y; yield return Frames(2); Levers(); Pass(Vector3.Distance(from, Digger.transform.position) > 4, $"drove {Vector3.Distance(from, Digger.transform.position):0.0} m and turned {Mathf.DeltaAngle(y0, Digger.transform.eulerAngles.y):0} degrees"); yield return Frames(1);
                // The soil goes over to the bulldozer and back
                you.UseCar(); Digger.Remote = false; yield return new WaitForSeconds(.5f); Pass(you.Now == Player.State.OnFoot, $"climbs out, {you.Now}"); Dozer.Remote = true; you.EnterMachine(Dozer);
                float load = 0;
                for (float t = 0; t < 4; t += Time.deltaTime)
                {
                    yield return Step(1, -.06f, false);
                    load = Mathf.Max(load, Dozer.BladeLoad);
                }
                Pass(load > 3000, $"bulldozer pushes soil after it, peak {load / 1000:0} kN, final {Dozer.BladeLoad / 1000:0} kN"); yield return Drive(1, 0, .4f, false); now = Kept(); Pass(Math.Abs(now - all) < .1, $"volume kept, {now - all:0.000} m3 off");
            }
            var sound = Digger.GetComponent<ExcavatorEngine>(); Pass(sound.Peak > .05f, $"sound plays, peak {sound.Peak:0.00}, {Digger.Knocks} knocks"); Pass(faults == 0, $"{faults} exceptions");
        }

        IEnumerator Demolish(Player you)
        {
            // A wall with open ground in front of it
            BreakableBuilding house = null; Vector3 stand = default, wall = default, outward = default; float best = float.MaxValue;
            foreach (var b in FindObjectsByType<BreakableBuilding>(FindObjectsSortMode.None))
            {
                if (!b || b.whole || b.sturdy || !b.TryGetComponent<Renderer>(out var r)) continue; var c = r.bounds.center; float d = Vector3.Distance(c, Site.StartSpot); if (d > best || d > 260) continue;
                for (int i = 0; i < 16; i++)
                {
                    var way = Quaternion.Euler(0, i * 22.5f, 0) * Vector3.forward; if (Site.City.HeightAt(c.x, c.z) is not { } y) break; var from = new Vector3(c.x, y + 1.5f, c.z) + way * (r.bounds.extents.magnitude + 12);
                    if (!Physics.Raycast(from, -way, out var hit, 60, Player.World, QueryTriggerInteraction.Ignore) || !hit.collider.transform.IsChildOf(b.transform) || Vector3.Dot(hit.normal, way) < .85f) continue;
                    var at = hit.point + hit.normal * 7.5f; if (Site.City.HeightAt(at.x, at.z) is not { } g || Physics.CheckBox(new Vector3(at.x, g + 2.6f, at.z), new Vector3(3.2f, 2, 3.2f), Quaternion.identity, Player.World, QueryTriggerInteraction.Ignore)) continue;
                    best = d; house = b; stand = new Vector3(at.x, g + .1f, at.z); wall = hit.point; outward = hit.normal; break;
                }
            }
            if (!house) { Pass(false, "found a wall to break"); yield break; }
            outward.y = 0; Digger.Put(stand, Quaternion.LookRotation(-outward).eulerAngles.y); yield return Frames(1.5f); Say($"Wall of {house.name} at {wall}"); Shot("w0", Beside(-9, 5, -4), wall);
            int hits0 = Digger.WallHits; times.Clear(); own.Clear(); yield return Reach(0, 25, 110, 60);
            for (int pass = 0; pass < 3; pass++) { float side = (pass - 1) * 18; yield return Reach(side, 25, 105, 50, 5); for (float t = 0; t < 4; t += Time.deltaTime) { Levers(fold: -1, lift: -.15f); yield return Frames(.001f, true); } Shot($"w{pass + 1}", Beside(-9, 5, -4), wall); }
            Levers(); Report("Breaking a wall"); Pass(Digger.WallHits > hits0 + 2, $"{Digger.WallHits - hits0} bites out of the wall"); Pass(Digger.transform.up.y > .9f, $"still upright {Digger.transform.up.y:0.00}"); yield return Frames(3); Shot("w4", Beside(-9, 5, -4), wall);
        }
    }
}
