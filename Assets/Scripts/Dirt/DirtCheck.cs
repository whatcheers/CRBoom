using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Hidden test of the digging site: CRBoom.exe -batchmode -dirtTest folder. Drives by itself, times whole frames at 1080p, writes report.txt and pictures.</summary>
    public sealed partial class DirtCheck : MonoBehaviour
    {
        string folder; bool townOnly, without, rubbleOnly; int collections; readonly StringBuilder report = new(); readonly List<float> times = new(); readonly List<double> own = new(); bool offscreen, shot; int drawn, faults; const int Passes = 3; Camera cam; RenderTexture target;
        DirtSite Site => DirtSite.Active; Bulldozer Dozer => Bulldozer.Active;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, "-dirtTest"); if (i < 0 || i + 1 >= a.Length) return;
            new GameObject("Dirt check").AddComponent<DirtCheck>().Set(a[i + 1], Array.IndexOf(a, "-dirtTown") > 0, Array.IndexOf(a, "-dirtOff") > 0, Array.IndexOf(a, "-rubbleTest") > 0);
        }

        void Set(string to, bool town, bool none, bool rubble) { folder = to; townOnly = town; without = none; rubbleOnly = rubble; }
        void Say(string s) { report.AppendLine(s); Debug.Log("DIRT " + s); }
        void Pass(bool ok, string what) => Say((ok ? "PASS " : "FAIL ") + what);
        void Count(Camera c) { if (c == cam) drawn++; }
        void Hear(string message, string trace, LogType type) { if (type == LogType.Log) return;
            string m = message.ToLowerInvariant();
            if (type == LogType.Exception || type == LogType.Assert || m.Contains("more uavs") ||
                m.Contains("computeshader") || m.Contains("compute shader") || m.Contains("dispatch") || m.Contains("gpu error"))
                if (faults++ < 5) Say("FAIL " + message + " " + trace.Split('\n')[0]); }

        IEnumerator Start()
        {
            Application.runInBackground = true; Application.logMessageReceived += Hear; GameMenu.Show(false); QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            float began = Time.realtimeSinceStartup; while (!(Site && Site.Ready) && Time.realtimeSinceStartup - began < 40) yield return null;
            if (!Site || !Site.Ready) { Say("FAIL the site did not start"); Finish(); yield break; }
            var you = Player.Instance;
            if (Environment.GetCommandLineArgs().Contains("-depthTrial")) { yield return DepthTrial(you); Finish(); yield break; }
            if (Environment.GetCommandLineArgs().Contains("-digDemo")) { yield return DigDemo(you); Finish(); yield break; }
            if (DirtSite.Soaking) { yield return Endurance(you); Finish(); yield break; }
            if (Environment.GetCommandLineArgs().Contains("-excavatorTest")) { yield return ExcavatorTrial(you); Finish(); yield break; }
            if (Environment.GetCommandLineArgs().Contains("-worldTest")) { yield return World(you); Finish(); yield break; }
            if (Environment.GetCommandLineArgs().Contains("-wreckTest")) { yield return Wreck(you); Finish(); yield break; }
            if (Environment.GetCommandLineArgs().Contains("-pagingTest")) { yield return Site.PagingCheck(Pass); Finish(); yield break; }
            if (Environment.GetCommandLineArgs().Contains("-heavyTest"))
            {
                you.keyboard = false;
                Dozer.Remote = true;
                you.EnterMachine(Dozer);
                yield return new WaitForSeconds(3);
                yield return HeavyTest();
                Finish();
                yield break;
            }
            if (!Application.isBatchMode)
            {
                // The way a player meets it: beside the bulldozer, E, instruments
                yield return new WaitForSeconds(2); you.TryTeleportTo(Site.StartSpot + Quaternion.Euler(0, Site.StartYaw, 0) * new Vector3(-3.4f, 0, -1), Site.StartYaw); yield return new WaitForSeconds(1); Pass(HeavyMachine.InReach(you) == Dozer, $"stands beside the bulldozer, {Vector3.Distance(you.Position, Dozer.transform.position):0.0} m from its middle, {you.Now}"); yield return Screenshot("0-prompt");
                you.UseCar(); yield return new WaitForSeconds(1.5f); Pass(you.Now == Player.State.InMachine && Dozer.Driver == you, "E climbs in"); yield return Screenshot("0-seat");
                you.UseCar(); yield return new WaitForSeconds(.5f); Pass(you.Now == Player.State.OnFoot, "E climbs out");
            }
            if (rubbleOnly) { you.keyboard = false; cam = Camera.main; target = new RenderTexture(1920, 1080, 24); offscreen = Application.isBatchMode; if (offscreen) cam.targetTexture = target; yield return RubbleTest(you); Finish(); yield break; }
            if (townOnly) { you.keyboard = false; cam = Camera.main; target = new RenderTexture(1920, 1080, 24); Site.Frozen = Site.Hidden = without; Say(without ? "Without dirt" : "With dirt"); yield return Town(you); Finish(); yield break; }
            you.keyboard = false; cam = Camera.main; target = new RenderTexture(1920, 1080, 24); offscreen = Application.isBatchMode; if (offscreen) cam.targetTexture = target; Camera.onPostRender += Count;
            Dozer.Remote = true; you.EnterMachine(Dozer); yield return new WaitForSeconds(4);
            Say($"{Screen.width} x {Screen.height}, {(offscreen ? "no window: frame times mean nothing" : "window")}, quality {GraphicsPreset.Current}, {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}; bulldozer stands {Dozer.transform.position.y - Site.Soil.TopAt(Dozer.transform.position):0.00} m over the lawn");
            double all = Kept(); Shot("1-start");
            var machine = Dozer.transform;
            Shot("D8H", machine.TransformPoint(new Vector3(-6.5f, 2.45f, 5.8f)), machine.TransformPoint(new Vector3(0, 1.5f, .85f)));
            if (Environment.GetCommandLineArgs().Contains("-d8Photos"))
            {
                Dozer.Put(Site.StartSpot + machine.forward * 6, Site.StartYaw);
                var sound = machine.GetComponent<BulldozerEngine>(); sound.Peak = 0;
                yield return Drive(.8f, 0, .14f, false);
                yield return new WaitForSeconds(1); Pass(sound.Peak > .05f, $"engine sound plays, peak {sound.Peak:0.00}");
                var centre = machine.TransformPoint(new Vector3(0,1.53f,.45f));
                cam.fieldOfView = 38;
                Shot("profile", machine.TransformPoint(new Vector3(-8.8f,1.6f,.45f)), centre);
                Shot("three-quarter", machine.TransformPoint(new Vector3(6.65f,3.25f,6.45f)),centre);
                Shot("rear", machine.TransformPoint(new Vector3(-6.3f,3.6f,-5.35f)),centre);
                Pass(faults == 0, $"{faults} exceptions");
                Finish();
                yield break;
            }
            Site.Frozen = Site.Hidden = true; yield return Drive(1, 0, .35f, false); yield return Sample(3, "Game without soil"); Site.Hidden = false; yield return Sample(3, "Soil drawn, not moving"); Site.Hidden = true; Site.Frozen = false; yield return Sample(3, "Soil working, not drawn"); Site.Hidden = false; yield return Sample(3, "Soil, standing");
            var ahead = Quaternion.Euler(0, Site.StartYaw, 0); times.Clear(); own.Clear();
            for (int pass = 0; pass < Passes; pass++)
            {
                var from = Site.StartSpot + ahead * new Vector3(pass == 0 ? 0 : pass == 1 ? 2.2f : pass == 2 ? -2.2f : .6f, 0, 3); from.y = Site.Soil.TopAt(from) + .05f; Dozer.Put(from, Site.StartYaw); yield return Drive(.8f, 0, .02f, false);
                float far = 0, t = 0, load = 0, minUp = 1;
                while (far < 19 && t < 13) { yield return Step(1, .03f, true); t += Time.deltaTime; far = Vector3.Dot(Dozer.transform.position - from, ahead * Vector3.forward); minUp = Mathf.Min(minUp, Dozer.transform.up.y); load = Mathf.Max(load, Dozer.BladeLoad); if (pass == 0 && t > 3.5f && t - Time.deltaTime <= 3.5f) Shot("2-push"); }
                Pass(minUp > 0, $"pass {pass + 1} minimum upright {minUp:0.00}");
                Say($"Pass {pass + 1}: {far:0.0} m in {t:0.0} s, most on the blade {load / 1000:0} kN, height {Dozer.transform.position.y - Site.StartSpot.y:0.00}, upright {Dozer.transform.up.y:0.00}"); Shot($"{3 + pass}-road");
            }
            Report("Whole game while pushing"); yield return Drive(5, -1, .5f, false);
            var soil = Site.Soil; double now = Kept(), road = soil.Volume((x, z) => !Site.IsLawn(x, z));
            // What people and cars stand on must be what is seen
            yield return Drive(2, 0, .5f, false); var (n, off, wrong) = Surfaces(new Rect(355, 141, 50, 50));
            Say($"Standing surface against soil: {n} spots, worst {off * 100:0} cm, {wrong} over 6 cm");
            you.UseCar(); yield return new WaitForSeconds(.5f); Pass(you.Now == Player.State.OnFoot && !Dozer.Driver, $"climbs out, now {you.Now} at {you.Position}");
            var hill = Highest(); you.TryTeleportTo(hill, 0); yield return new WaitForSeconds(1.5f); float foot = you.Position.y - soil.TopAt(you.Position); Pass(Mathf.Abs(foot) < .25f, $"stands on the dirt heap, {you.Position.y - Site.StartSpot.y:0.00} m over the lawn, feet {foot:0.00} m off the soil"); Shot("6-on-foot", hill + new Vector3(4, 3, 5), hill + Vector3.up);
            double end = Kept(); Say($"Volume {all:0.00} m3 at the start, {now:0.00} after pushing, {end:0.00} at the end; {Site.OpenSquares} squares open, {Site.SolidSquares} with their own surface; {road:0.0} m3 on road and sidewalk");
            Pass(Math.Abs(now - all) < .1 && Math.Abs(end - all) < .1, "volume kept"); Pass(road >= 7, $"{road:0.0} m3 pushed off the lawn in {Passes} passes"); yield return Charges(you); yield return Town(you); Pass(faults == 0, $"{faults} exceptions"); Finish();
        }

        // Real C4, thrown by hand and set off as a player does it: one on a fresh pile, one on the lawn, then three together
        IEnumerator Endurance(Player you)
        {
            string csv = Path.Combine(folder, "telemetry.csv");
            File.WriteAllText(csv, "seconds,cycle,site,open,waiting,evictions,restores,storageErrors,exceptions,allocatedMiB,reservedMiB,p95ms,maxms,travelMetres,peakBladeN,minUp,liveGrains,volumeDeltaM3\n");
            var locations = new List<Vector3> { Site.StartSpot };
            var random = new System.Random(5);
            for (int i = 0; i < 5000 && locations.Count < 24; i++)
            {
                if (i % 40 == 0) yield return null;
                var g = Site.City.Work(DirtSite.DownX + random.Next(4,122), DirtSite.DownZ + random.Next(4,122));
                if (g == null || g.lawn < 10000 || g.kind[8256] is 0 or > 127) continue;
                var at = new Vector3(Site.City.corner.x + (g.x + .5f) * 12.8f, g.height[8256], Site.City.corner.y + (g.z + .5f) * 12.8f);
                if (locations.Any(v => (v-at).sqrMagnitude < 110*110) || Physics.Raycast(at + Vector3.up*.5f, Vector3.up, 40, Player.World)) continue;
                locations.Add(at);
            }
            Pass(locations.Count >= 10, $"found {locations.Count} work sites");
            you.keyboard = false; Dozer.Remote = true; you.EnterMachine(Dozer);
            Application.targetFrameRate = 30;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int cycle = 0, pushes = 0, blocked = 0, tipped = 0;
            double initial = Kept();
            while (watch.Elapsed.TotalSeconds < 7200)
            {
                int index = cycle % locations.Count;
                var at = locations[index];
                Site.Prepare(at);
                if (Site.Soil.Has(at)) at.y = Site.Soil.TopAt(at) + .05f;
                Dozer.Put(at, Site.StartYaw + 90 * ((cycle / locations.Count) % 4));
                float peak = 0, upright = 1, travel = 0;
                times.Clear();
                double start = watch.Elapsed.TotalSeconds;
                while (watch.Elapsed.TotalSeconds - start < 18)
                {
                    double t = watch.Elapsed.TotalSeconds - start;
                    Dozer.Throttle = t < 2 ? 0 : t < 11 ? 1 : t < 16 ? -1 : 0;
                    Dozer.Lift = Mathf.Clamp(((t < 11 ? -.08f : .45f) - Dozer.BladeEdge) * 12, -1, 1);
                    yield return null;
                    times.Add(Time.unscaledDeltaTime * 1000);
                    peak = Mathf.Max(peak, Dozer.BladeLoad);
                    travel = Mathf.Max(travel, Vector3.Distance(at, Dozer.transform.position));
                    upright = Mathf.Min(upright, Dozer.transform.up.y);
                }
                times.Sort();
                if (travel > 2 && peak > 1000) pushes++;
                if (upright <= 0) tipped++;
                if (!Site.Soil.Has(at)) blocked++;
                cycle++;
                long allocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() >> 20;
                long reserved = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() >> 20;
                double delta = Kept() - initial;
                File.AppendAllText(csv, FormattableString.Invariant($"{watch.Elapsed.TotalSeconds:F1},{cycle},{index},{Site.OpenSquares},{Site.Waiting},{Site.Evictions},{Site.Restores},{Site.StorageFailures},{faults},{allocated},{reserved},{times[(int)(times.Count*.95)]:F2},{times[^1]:F2},{travel:F2},{peak:F0},{upright:F3},{Site.Soil.LiveNow()},{delta:F4}\n"));
            }
            Pass(pushes >= cycle / 2, $"{pushes} loaded pushes in {cycle} runs over {watch.Elapsed.TotalHours:F3} hours, {tipped} rollovers");
            Pass(Site.Evictions > 0 && Site.Restores > 0, $"{Site.Evictions} evictions, {Site.Restores} restores");
            Pass(blocked == 0 && Site.StorageFailures == 0 && faults == 0, $"{blocked} unavailable sites, {Site.StorageFailures} archive errors, {faults} exceptions");
            Pass(Math.Abs(Kept() - initial) < .1, $"volume drift {Kept()-initial:F4} m3");
        }

        IEnumerator HeavyTest()
        {
            var cars = ParkedCarManager.Instance;
            int wrecks = cars ? cars.Wrecked : 0;
            var start = Site.StartSpot;
            float yaw = Site.StartYaw + 180;
            var forward = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            Dozer.Put(start, yaw);
            var at = start + forward * 5;
            at.y = Site.Soil.TopAt(at);
            if (cars && cars.TestParkedCar(at, Quaternion.Euler(0, yaw + 90, 0)))
            {
                Rigidbody car = null;
                float peak = 0;
                Dozer.Throttle = .85f;
                for (float elapsed = 0; elapsed < 5; elapsed += Time.fixedDeltaTime)
                {
                    yield return new WaitForFixedUpdate();
                    if (!car)
                        foreach (var c in Physics.OverlapSphere(at + Vector3.up, 2))
                            if (c.attachedRigidbody && c.attachedRigidbody.name == "BrokenParkedCar")
                                car = c.attachedRigidbody;
                    if (car) peak = Mathf.Max(peak, car.position.y - at.y);
                }
                float moved = car ? Vector3.Dot(car.position - at, forward) : 0;
                Pass(car && moved > 4 && peak < 1.5f, $"sideways sedan push {moved:F2} m, rise {peak:F2} m");
                if (car) car.gameObject.SetActive(false);

                Dozer.Put(start, yaw);
                for (int i = 0; i < 3; ++i)
                {
                    var slot = at + forward * (2.3f * i);
                    if (Site.Contains(slot)) slot.y = Site.Soil.TopAt(slot);
                    if (!cars.TestParkedCar(slot, Quaternion.Euler(0, yaw + 90, 0)))
                        Say("FAIL could not place pileup sedan");
                }
                yield return new WaitForSeconds(5);
                var pile = Physics.OverlapSphere(at + forward * 9, 9)
                    .Select(c => c.attachedRigidbody).Where(r => r && r.name == "BrokenParkedCar").Distinct().ToArray();
                float far = pile.Length == 0 ? 0 : pile.Max(r => Vector3.Dot(r.position - at, forward));
                Pass(pile.Length == 3 && far > 6 && cars.Wrecked == wrecks,
                    $"pushed {pile.Length} sedans, front moved {far - 4.6f:F2} m, wreck count change {cars.Wrecked - wrecks}");
                foreach (var r in pile) r.gameObject.SetActive(false);

                var stop = new GameObject("Rigid test barrier").AddComponent<BoxCollider>();
                stop.size = new Vector3(8, 5, .5f);
                stop.transform.SetPositionAndRotation(at + Vector3.up, Quaternion.Euler(0, yaw, 0));
                Dozer.Put(start, yaw);
                Dozer.Throttle = 1;
                yield return new WaitForSeconds(4);
                float travel = Vector3.Dot(Dozer.Body.position - start, forward);
                float speed = Vector3.Dot(Dozer.Body.linearVelocity, forward);
                Pass(travel > 1 && travel < 3 && Mathf.Abs(speed) < .25f,
                    $"rigid barrier stopped tracks after {travel:F2} m, forward speed {speed:F2} m/s");
                Destroy(stop.gameObject);
            }
            else Say("FAIL could not place parked sedan");
            Dozer.Throttle = 0;

            // Choose a street-level facade with room for the tracks. Leave preparation
            // to the machine so the test also covers the transition from the intact mesh.
            foreach (var b in FindObjectsByType<BreakableBuilding>(FindObjectsSortMode.None)
                .Where(x => !x.whole && !x.sturdy && !x.Started && x.GetComponent<Renderer>())
                .OrderBy(x => (x.GetComponent<Renderer>().bounds.center - start).sqrMagnitude))
            {
                var bounds = b.GetComponent<Renderer>().bounds;
                var dir = Vector3.ProjectOnPlane(start - bounds.center, Vector3.up).normalized;
                var origin = bounds.center + dir * (bounds.extents.magnitude + 8);
                origin.y = b.streetY + 1.6f;
                if (!Physics.Raycast(origin, -dir, out var hit, bounds.extents.magnitude + 9, Player.World)
                    || hit.collider.GetComponentInParent<BreakableBuilding>() != b || Mathf.Abs(hit.normal.y) > .1f) continue;
                var normal = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
                if (!Physics.Raycast(hit.point + normal * 5 + Vector3.up, Vector3.down, out var road, 5, Player.World)
                    || road.normal.y < .95f) continue;
                var face = Quaternion.LookRotation(-normal);
                if (Physics.CheckBox(road.point + Vector3.up * 1.6f, new Vector3(1.7f, 1.25f, 3.5f), face, Player.World)) continue;
                Dozer.Put(road.point + Vector3.up * .05f, face.eulerAngles.y);
                yield return new WaitForSeconds(.6f);
                var tool = Dozer.GetComponent<HeavyEquipment>();
                int before = tool.BrokenFragments;
                Dozer.Throttle = 1;
                float lateral = 0;
                for (float t = 0; t < 10; t += Time.fixedDeltaTime)
                {
                    yield return new WaitForFixedUpdate();
                    var offset = Dozer.Body.position - hit.point;
                    lateral = Mathf.Max(lateral, Mathf.Abs(Vector3.Dot(offset, face * Vector3.right)));
                    if (Vector3.Dot(offset, -normal) > 1) break;
                }
                Dozer.Throttle = 0;
                float depth = Vector3.Dot(hit.point - Dozer.Body.position, normal);
                int broken = tool.BrokenFragments - before;
                if (depth <= 0)
                {
                    Say($"Stopped with slip {Dozer.Slip:F2}, strain {Dozer.Strain:F2}, soil {Dozer.BladeLoad:F0} N");
                    foreach (var box in Dozer.GetComponentsInChildren<BoxCollider>())
                    foreach (var c in Physics.OverlapBox(box.transform.TransformPoint(box.center), box.size * .5f + Vector3.one * .08f, box.transform.rotation).Take(12))
                    {
                        var p = c.GetComponent<Piece>();
                        Say($"Near {box.name} found {c.name} at {c.bounds.center} kind {p?.kind} broken {p?.IsBroken}");
                    }
                }
                Pass(b.Ready && tool.LastBreach == b && broken > 0 && depth > 0 && lateral < 1.4f && Dozer.transform.up.y > .8f,
                    $"{b.name} at {hit.point} ready={b.Ready}, {broken} fragments, {tool.BrokenColumns} columns, chassis {depth:F2} m past facade, lateral drift {lateral:F2} m");
                yield break;
            }
            Say("FAIL no accessible facade");
        }

        IEnumerator Charges(Player you)
        {
            Site.Restart(); Dozer.Remote = false; yield return new WaitForSeconds(1); var soil = Site.Soil; double all = Kept(); var c4 = ChargePlacer.Instance; var pile = new Vector3(375.5f, 0, 171.3f); var lawn = new Vector3(366, 0, 176);
            you.TryTeleportTo(Site.StartSpot + new Vector3(-6, .2f, -14), 0); yield return new WaitForSeconds(.5f);
            foreach (var (name, spots) in new[] { ("7-pile", new[] { pile }), ("8-lawn", new[] { lawn }), ("9-three", new[] { lawn + new Vector3(-3, 0, 6), lawn + new Vector3(1, 0, 7), lawn + new Vector3(5, 0, 6) }) })
            {
                var set = new List<Explosive>(); foreach (var s in spots) c4.Place(new Ray(new Vector3(s.x + .3f, soil.TopAt(s) + 1.6f, s.z + .3f), Vector3.down), set, you);
                Pass(set.Count == spots.Length, $"{name}: {set.Count} C4 stuck to the dirt"); var at = spots[spots.Length / 2]; float before = soil.TopAt(at); var eye = new Vector3(at.x - 13, Site.StartSpot.y + 5, at.z - 12); var aim = new Vector3(at.x, before + 2, at.z);
                yield return null; c4.Trigger(set); times.Clear(); own.Clear(); double most = 0; float t = 0; int shots = 0; float[] when = { .12f, .45f, 1f, 2.2f, 7f };
                while (t < 7.2f) { yield return Step(0, .35f, true); t += Time.deltaTime; if (shots < when.Length && t > when[shots]) { if (shots < 3) most = Math.Max(most, soil.Thrown().air); Shot($"{name}-{shots++}", eye, aim); } }
                Report(name); float hole = before - soil.TopAt(at); bool down = Physics.Raycast(new Vector3(at.x, soil.TopAt(at) + 1, at.z), Vector3.down, out var hit, 5, Player.World, QueryTriggerInteraction.Ignore);
                Say($"{name}: {most:0.0} m3 in the air, hole {hole:0.00} m, solid ground {(down ? hit.point.y - soil.TopAt(at) : 99):0.00} m off it"); Pass(most > 5 && hole > .5f && down && Mathf.Abs(hit.point.y - soil.TopAt(at)) < .1f, name + " throws dirt and leaves a hole one can stand in");
            }
            // Close up, where the looks count: the crater, dirt on the road, and right down to the hard bottom
            var near = pile + Vector3.up * soil.TopAt(pile); Shot("10-near", near + new Vector3(-5, 2.8f, -4), near); var road = new Vector3(381, 0, 178); road.y = soil.TopAt(road); Shot("10-road", road + new Vector3(-3, 1.7f, 2.5f), road + new Vector3(1.5f, 0, 0));
            var deep = lawn + new Vector3(8, 0, -13); for (int i = 0; i < 4; i++) { deep.y = soil.TopAt(deep); DirtSite.Blast(deep, 8, 14); yield return new WaitForSeconds(3); }
            deep.y = soil.TopAt(deep); Shot("10-bottom", deep + new Vector3(-3.5f, 4.5f, -3), deep); Say($"Four C4 in one hole: {Site.StartSpot.y - deep.y:0.00} m deep");
            yield return new WaitForSeconds(6); var (air, gone) = soil.Thrown(); double end = Kept(); Say($"After nine C4: volume {all:0.00} -> {end + gone:0.00} m3, {gone:0.00} of it lost where no square opened, {Site.OpenSquares} squares open, {air:0.00} still up"); Pass(Math.Abs(end + gone - all) < .1 && gone < .4 && air < .01, "no dirt lost in the blasts");
            you.TryTeleportTo(new Vector3(lawn.x, soil.TopAt(lawn) + .1f, lawn.z), 0); yield return new WaitForSeconds(1.5f); Say($"Standing in the crater: feet {you.Position.y - soil.TopAt(you.Position):0.00} m off the soil, {you.Position.y - Site.StartSpot.y:0.00} m from the lawn");
        }

        // Soil as it is now, less what was laid when squares opened. It should not change
        double Kept() => Site.Soil.Volume((x, z) => true) - Site.Soil.Laid;

        // What people and cars stand on must be what is seen
        (int spots, float worst, int wrong) Surfaces(Rect area)
        {
            int n = 0, wrong = 0; float off = 0; var soil = Site.Soil;
            for (int i = 0; i < 900; i++)
            {
                var p = new Vector3(area.xMin + (i % 30 + .5f) * area.width / 30, 0, area.yMin + (i / 30 + .5f) * area.height / 30); if (!soil.Has(p)) continue; float top = soil.TopAt(p); p.y = top + 6;
                if ((p - Dozer.transform.position).sqrMagnitude < 64 || !Physics.Raycast(p, Vector3.down, out var hit, 12, Player.World, QueryTriggerInteraction.Ignore) || hit.point.y > top + 1.2f || hit.collider.name.StartsWith("Broken") || hit.collider.name.StartsWith("Landscape") || hit.collider.attachedRigidbody) continue;      // a bench, a tree, wreckage
                float e = Mathf.Abs(hit.point.y - top); n++; if (e > .1f) { wrong++; if (wrong < 4) Debug.Log($"DIRT off by {e:0.00} at {p}: {hit.collider.name} {hit.point.y:0.00}, soil {top:0.00}, bed {soil.BedAt(p):0.00}, cover {soil.CoverAt(p):x}"); } off = Mathf.Max(off, e);
            }
            return (n, off, wrong);
        }

        // Lawns all over downtown: a blast from each weapon, the way the game sets it off
        IEnumerator Town(Player you)
        {
            Site.Restart(); yield return new WaitForSeconds(1); var soil = Site.Soil; double all = Kept(); var random = new System.Random(5); var places = new List<Vector3>(); int tried = 0;
            while (places.Count < 9 && tried++ < 4000)
            {
                var g = Site.City.Work(DirtSite.DownX + random.Next(4, 122), DirtSite.DownZ + random.Next(4, 122)); if (g == null || g.lawn < 9000) continue; var at = new Vector3(Site.City.corner.x + (g.x + (float)random.NextDouble()) * 12.8f, 0, Site.City.corner.y + (g.z + (float)random.NextDouble()) * 12.8f);
                int cx = (int)((at.x - Site.City.corner.x) / .1f) - g.x * 128, cz = (int)((at.z - Site.City.corner.y) / .1f) - g.z * 128; if (cx is < 0 or > 127 || cz is < 0 or > 127 || g.kind[cx + cz * 128] is 0 or > 127) continue;
                at.y = g.height[cx + cz * 128]; if (places.Any(p => (p - at).sqrMagnitude < 120 * 120) || Physics.Raycast(at + Vector3.up * .5f, Vector3.up, 40, Player.World)) continue; places.Add(at);
            }
            Pass(places.Count == 9, $"{places.Count} lawns found in {tried} tries"); string[] weapons = { "C4", "rocket", "CamBot's foot", "CamBot's laser", "rocket", "C4", "thrown car", "C4", "howitzer" };
            for (int i = 0; i < places.Count; i++)
            {
                var at = places[i]; var eye = at + new Vector3(-11, 7, -10); you.TryTeleportTo(at + new Vector3(-15, .5f, -3), 0); var t = cam.transform; yield return new WaitForSeconds(.6f); float before = soil.Has(at) ? soil.TopAt(at) : at.y; times.Clear(); own.Clear(); Site.WorstOpen = Site.WorstDig = 0; collections = GC.CollectionCount(0);
                switch (weapons[i])
                {
                    case "rocket": new GameObject("Test rocket").AddComponent<Rocket>().Explode(at + Vector3.up * Rocket.StandOff); break;
                    case "howitzer": SummitBlast.Detonate(at); break;
                    case "C4": var set = new List<Explosive>(); ChargePlacer.Instance.Place(new Ray(at + new Vector3(.2f, 1.6f, .2f), Vector3.down), set, you); ChargePlacer.Instance.Trigger(set); break;
                    default: CityLifeManager.Instance.Blast(at, weapons[i] == "CamBot's foot" ? 12 : 6, weapons[i] == "CamBot's laser" ? 10 : weapons[i] == "thrown car" ? 12 : 14); break;
                }
                float s = 0; bool up = false; while (s < (i == 8 ? 11 : 5)) { yield return Step(0, .35f, true); s += Time.deltaTime; if (!up && s > .5f) { up = true; if (i is 0 or 2 or 8) Shot($"11-{i}-up", eye, at + Vector3.up * 2); } }
                Report($"Lawn {i + 1}, {weapons[i]} at {at.x:0}, {at.z:0}"); float hole = before - soil.TopAt(at); var (n, off, wrong) = Surfaces(new Rect(at.x - 13, at.z - 13, 26, 26)); Shot($"11-{i}-after", eye, at);
                Pass(hole > .25f && wrong <= n / 50, $"{weapons[i]} left a hole of {hole:0.00} m; surface checked at {n} spots, {wrong} over 10 cm, worst {off * 100:0} cm; {Site.OpenSquares} squares open, opening took {Site.WorstOpen:0.0} ms at most");
            }
            // A stand-in for CamBot: his laser four times a second along a lawn, and a footstep every second
            { var from = places[3]; you.TryTeleportTo(from + new Vector3(-14, .5f, -3), 0); yield return new WaitForSeconds(1.5f); times.Clear(); own.Clear(); Site.WorstDig = 0; collections = GC.CollectionCount(0); float s = 0, laser = 0, foot = 0; Array.Clear(Site.Parts, 0, 5);
              while (s < 9) { yield return Step(0, .35f, true); s += Time.deltaTime; if (s > 7) continue; var on = from + new Vector3(s * 2.5f, 0, Mathf.Sin(s) * 4); on.y = soil.Has(on) ? soil.TopAt(on) : Site.City.HeightAt(on.x, on.z) ?? from.y; if (s > laser) { laser += .25f; CityLifeManager.Instance.Blast(on, 6, 10); } if (s > foot) { foot += 1; on.z += 6; CityLifeManager.Instance.Blast(on, 12, 14); } }
              Report("CamBot stand-in"); Say("CamBot stand-in, main thread: " + string.Join(", ", new[] { "opening", "solver", "reading", "surfaces", "drawing" }.Select((n, k) => $"{n} {Site.Parts[k] / times.Count:0.00}")) + " ms"); Shot("13-cambot", from + new Vector3(-9, 9, -12), from + new Vector3(8, 0, 2)); }
            if (without) yield break;
            yield return new WaitForSeconds(6); var (air, gone) = soil.Thrown(); double end = Kept(); Pass(Math.Abs(end + gone - all) < .5, $"all over town: dirt changed by {end + gone - all:0.00} m3, {gone:0.00} m3 lost where no square opened, {air:0.00} still up");
            // The bulldozer somewhere else, across the edges of squares, and back again
            var spot = places[1]; Dozer.Remote = true; you.EnterMachine(Dozer); all = Kept(); float back = soil.TopAt(places[0]); Dozer.Put(spot + new Vector3(-8, .4f, 0), 90); yield return Drive(1.5f, 0, .02f, false); times.Clear(); own.Clear(); var began = Dozer.transform.position;
            yield return Drive(9, 1, -.08f, true); Report("Bulldozer on another lawn"); Shot("12-elsewhere"); float far = Vector3.Distance(began, Dozer.transform.position); yield return Drive(4, -1, .5f, false); you.UseCar(); Dozer.Put(Site.StartSpot, Site.StartYaw); yield return Drive(3, 0, .35f, false);
            Shot("14-return", places[0] + new Vector3(4, 5, 6), places[0]);
            double after = Kept();
            var returned = soil.Thrown();
            Say($"Return air {air:0.000} -> {returned.air:0.000} m3, escaped {gone:0.000} -> {returned.gone:0.000} m3, total change {after - all + returned.gone - gone:0.000000} m3");
            Pass(far > 8 && Math.Abs(after - all) < .3, $"drove {far:0.0} m on another lawn and came back; dirt changed by {after - all:0.00} m3; the first hole moved {Mathf.Abs(soil.TopAt(places[0]) - back) * 100:0.0} cm");
        }

        Vector3 Highest()
        {
            var s = Site.Soil; float most = 0; Vector3 best = default;
            foreach (var p in s.Open) for (int i = 0; i < DirtSim.PageSize; i++) { var at = s.origin + new Vector3(p.x * 128 + i % 128 + .5f, 0, p.z * 128 + i / 128 + .5f) * s.cell; if (p.tops[i] <= most || !Site.IsLawn(at.x, at.z) || (at - Dozer.transform.position).sqrMagnitude < 700 && new Vector2(at.x - Dozer.transform.position.x, at.z - Dozer.transform.position.z).sqrMagnitude < 30) continue; most = p.tops[i]; best = at; }
            best.y = s.origin.y + most * s.cell; return best;
        }

        // Run the same timed pass with and without -flatBed. The separate -pitTrial
        // exercises a prepared excavation and is excluded from the A/B timings.
        IEnumerator DepthTrial(Player you)
        {
            bool pit = Environment.GetCommandLineArgs().Contains("-pitTrial");
            var soil = Site.Soil;
            var ground = Site.StartSpot;
            var yaw = Quaternion.Euler(0, Site.StartYaw, 0);
            var forward = yaw * Vector3.forward;
            Time.captureFramerate = 30;
            you.keyboard = false;
            Dozer.Remote = true;
            you.EnterMachine(Dozer);
            cam = Camera.main;
            target = new RenderTexture(3840, 2160, 24);
            cam.targetTexture = target;
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            yield return new WaitForSeconds(1);
            var start = ground;
            start.y = soil.TopAt(start) + .05f;
            Dozer.Put(start, Site.StartYaw);
            Say($"Start ground {ground.y:F3}, surface {start.y-.05f:F3}, bed {soil.BedAt(start):F3}, {SystemInfo.graphicsDeviceName}");

            // Read back the rendered target itself to include GPU work in each wall interval.
            void RenderFrame()
            {
                var pos = Dozer.transform.position;
                cam.transform.position = pos + yaw * new Vector3(-5, 3.2f, 5.7f);
                cam.transform.LookAt(pos + yaw * new Vector3(0, .8f, 1.8f));
                cam.Render();
                var previous = RenderTexture.active;
                RenderTexture.active = target;
                pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                RenderTexture.active = previous;
            }
            for (int i = 0; i < 90; i++)
            {
                Dozer.Lift = Mathf.Clamp((.02f - Dozer.BladeEdge) * 12, -1, 1);
                yield return null;
                RenderFrame();
            }
            // Compare the surface before and after at the same world coordinates.
            var samples = new Vector3[50 * 150];
            for (int i = 0; i < samples.Length; i++)
            {
                var p = start + yaw * new Vector3((i%50-24.5f)*.1f, 0, 2 + (i/50)*.1f);
                p.y = soil.TopAt(p);
                samples[i] = p;
            }
            int count = pit ? 65 : 180;
            var elapsed = new double[count];
            var cpu = new double[count];
            int peak = 0;
            float upright = 1, force = 0;
            double initial = Kept() + soil.Thrown().gone;
            var from = Dozer.transform.position;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            double last = 0;
            for (int i = 0; i < count; i++)
            {
                Dozer.Throttle = 1;
                Dozer.Lift = Mathf.Clamp((-.14f - Dozer.BladeEdge) * 12, -1, 1);
                yield return null;
                RenderFrame();
                cpu[i] = Site.Cost;
                peak = Math.Max(peak, soil.LiveNow());
                upright = Mathf.Min(upright, Dozer.transform.up.y);
                force = Mathf.Max(force, Dozer.BladeLoad);
                double now = watch.Elapsed.TotalMilliseconds;
                elapsed[i] = now - last;
                last = now;
            }
            Dozer.Throttle = Dozer.Lift = 0;
            float travel = Vector3.Dot(Dozer.transform.position - from, forward);
            double removed = 0;
            float cut = 0;
            foreach (var p in samples)
            {
                float top = soil.TopAt(p);
                if (top >= p.y || !soil.Has(p)) continue;
                removed += (p.y - top) * .01;
                if (p.y - top > .05f) cut = Mathf.Max(cut, ground.y - top);
            }
            Array.Sort(elapsed);
            double drift = Kept() + soil.Thrown().gone - initial;
            Say(FormattableString.Invariant($"3840x2160 frames={count} wall_ms={last/count:F3} p95_ms={elapsed[(int)Math.Ceiling(.95*count)-1]:F3} soil_ms={cpu.Average():F3} peak_grains={peak} travel_m={travel:F3} displaced_m3={removed:F4} deepest_m={cut:F3} delta_m3={drift:F6} force_N={force:F0} upright={upright:F3}"));
            Pass(travel > (pit ? .5f : 4) && upright > .7f && removed > .01 && force > 0, "D8 advanced upright and displaced soil");
            Pass(Math.Abs(drift) < .1, "D8 soil balance");
            Destroy(pixel);
            cam.targetTexture = null;
            target.Release();
            Destroy(target);
            target = new RenderTexture(1920, 1080, 24);
            offscreen = true;
            var end = Dozer.transform.position;
            Shot("push", end + yaw * new Vector3(-5,3.2f,5.7f), end + yaw * new Vector3(0,.8f,1.8f));
            if (pit)
            {
                Pass(ground.y-start.y > 2 && cut > 2, "D8 cuts below two metres");
                Shot("pit", ground + yaw * new Vector3(-5,6,-5), start + forward*2);
                var hole = start + forward*3;
                for (int i = 0; i < 4; i++)
                {
                    hole.y = soil.TopAt(hole);
                    DirtSite.Blast(hole, 8, 14);
                    yield return new WaitForSeconds(3);
                    if (soil.TopAt(hole) - soil.BedAt(hole) < .02f) break;
                }
                yield return new WaitForSeconds(6);
                var low = hole;
                float gap = float.MaxValue;
                int exposed = 0;
                for (int x = -15; x <= 15; x++)
                for (int z = -15; z <= 15; z++)
                {
                    var p = hole + new Vector3(x+.5f,0,z+.5f)*soil.cell;
                    p.y = soil.TopAt(p);
                    float d = p.y - soil.BedAt(p);
                    if (d < .02f) exposed++;
                    if (d < gap) { gap = d; low = p; }
                }
                Pass(exposed > 0 && gap >= -.005f, $"bed depth {ground.y-soil.BedAt(low):F3} m, minimum clearance {gap:F4} m, {exposed} exposed samples");
                bool hit = Physics.Raycast(low + Vector3.up*.5f, Vector3.down, out var contact, 1, Player.World, QueryTriggerInteraction.Ignore);
                Pass(hit && Mathf.Abs(contact.point.y-low.y)<.1f, $"ground contact {hit}, error {contact.point.y-low.y:F3} m");
                var (air, gone) = soil.Thrown();
                double change = Kept() + gone - initial;
                Pass(Math.Abs(change)<.1 && gone<.4 && air<.01, $"blast balance {change:F5} m3, escaped {gone:F5}, aloft {air:F5}");
                Shot("rock", low + yaw * new Vector3(-1.6f,3,-2), low);
            }
            Pass(faults == 0, $"{faults} faults");
        }

        // -dirtTest <folder> -digDemo. Render directly so the instrument overlay stays out of frame.
        IEnumerator DigDemo(Player you)
        {
            const int fps = 30;
            Time.captureFramerate = fps;
            you.keyboard = false;
            Dozer.Remote = true;
            you.EnterMachine(Dozer);
            cam = Camera.main;
            target = new RenderTexture(1920, 1080, 24);
            cam.targetTexture = target;
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            yield return new WaitForSeconds(2);
            var start = Dozer.transform.position;
            var yaw = Quaternion.Euler(0, Site.StartYaw, 0);
            var forward = yaw * Vector3.forward;
            float travel = 0, peak = 0;
            int maxMats = 0;
            var soil = Site.Soil;
            var deep = new Vector3(374, 0, 163);
            double initial = Kept();
            for (int frame = 0; frame < 16 * fps; frame++)
            {
                float t = frame / (float)fps;
                Dozer.Throttle = t >= 1.4f && t < 11 && travel < 15 ? 1 : 0;
                float blade = t < .45f ? .35f : travel < 5 ? -.14f : -.02f;
                Dozer.Lift = Mathf.Clamp((blade - Dozer.BladeEdge) * 12, -1, 1);
                yield return null;
                travel = Vector3.Dot(Dozer.transform.position - start, forward);
                peak = Mathf.Max(peak, Dozer.BladeLoad);
                if (frame % fps == 0 && frame < 13*fps) maxMats = Math.Max(maxMats, soil.MatCount());
                if (frame % fps == 0) Say($"Demo {t}s travel {travel:F2} m, edge {Dozer.BladeEdge:F2} m, load {Dozer.BladeLoad:F0} N");

                // Hold the horizon steady as the tracks cross uneven ground.
                var anchor = start + forward * travel;
                Vector3 eye, aim;
                if (t < 2)
                {
                    eye = new Vector3(-7 + .6f*t, 3.6f - .4f*t, 7.8f);
                    aim = new Vector3(0, 1.1f, 1.9f);
                }
                else if (t < 4)
                {
                    eye = new Vector3(-3.39f, .74f + .18f*(t-2), 5.32f);
                    aim = new Vector3(-1.5f, .23f, 4.02f);
                }
                else if (t < 7)
                {
                    eye = new Vector3(-4.6f, 1.35f + .25f*(t-2.5f), 6.6f + .25f*(t-2.5f));
                    aim = new Vector3(-.5f, .83f, 3.45f);
                }
                else if (t < 10)
                {
                    eye = new Vector3(4.35f + .32f*(t-7), 4.8f, -6.55f + .4f*(t-7));
                    aim = new Vector3(0, .45f, -1.8f);
                }
                else if (t < 13)
                {
                    anchor = start + forward * (5.2f + .52f*(t-10));
                    eye = new Vector3(-2.63f, .54f, -.46f);
                    aim = new Vector3(-1.84f, -.07f, .34f);
                }
                else
                {
                    if (frame == 13 * fps)
                    {
                        // Excavate between shots with the same charges as the dirt regression.
                        Site.Prepare(deep);
                        float surface = soil.TopAt(deep);
                        for (int i = 0; i < 4; i++)
                        {
                            deep.y = soil.TopAt(deep);
                            DirtSite.Blast(deep, 8, 14);
                            yield return new WaitForSeconds(3);
                        }
                        yield return new WaitForSeconds(6);
                        float minGap = float.MaxValue;
                        int exposed = 0;
                        var centre = deep;
                        for (int x = -15; x <= 15; x++)
                        for (int z = -15; z <= 15; z++)
                        {
                            var p = centre + new Vector3(x + .5f, 0, z + .5f) * soil.cell;
                            float gap = soil.TopAt(p) - soil.BedAt(p);
                            minGap = Mathf.Min(minGap, gap);
                            if (gap < .02f)
                            {
                                if (exposed == 0 || (p-centre).sqrMagnitude < (deep-centre).sqrMagnitude) deep = p;
                                exposed++;
                            }
                        }
                        deep.y = soil.TopAt(deep);
                        Pass(minGap >= -.005f && exposed > 0, $"floor clearance {minGap:F3} m, exposed {exposed} samples, depth {surface-deep.y:F2} m");
                        var (air, gone) = soil.Thrown();
                        double delta = Kept() + gone - initial;
                        Pass(Math.Abs(delta) < .1 && gone < .4 && air < .01, $"soil change {delta:F4} m3, escaped {gone:F4}, airborne {air:F4}");
                    }
                    anchor = deep;
                    float zoom = Mathf.SmoothStep(1, .42f, (t-13)/3);
                    eye = new Vector3(-1.9f, 5.5f, -2.5f) * zoom;
                    aim = Vector3.zero;
                }
                cam.fieldOfView = 42;
                cam.transform.position = anchor + yaw * eye;
                cam.transform.LookAt(anchor + yaw * aim);
                cam.Render();
                var previous = RenderTexture.active;
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                RenderTexture.active = previous;
                File.WriteAllBytes(Path.Combine(folder, $"dig{frame:D4}.jpg"), pixels.EncodeToJPG(96));
            }
            Destroy(pixels);
            Pass(maxMats > 0, $"torn sod peak {maxMats} live mats");
            Pass(travel > 6 && peak > 0 && faults == 0, $"demo travel {travel:F1} m, peak {peak:F0} N, faults {faults}");
        }

        IEnumerator Step(float throttle, float blade, bool timed)
        {
            Dozer.Throttle = throttle; Dozer.Lift = Mathf.Clamp((blade - Dozer.BladeEdge) * 12, -1, 1); yield return null; if (offscreen) cam.Render(); if (offscreen) Site.Soil.WaitForCard(); if (shot) shot = false; else if (timed) { times.Add(Time.unscaledDeltaTime * 1000); own.Add(Site.Cost); if (Time.unscaledDeltaTime > .06f) Say($"  slow frame: {Time.unscaledDeltaTime * 1000:0} ms, {times.Count} frames in, dirt on the main thread {Site.Cost:0.0} ms, {Site.OpenSquares} squares, {GC.CollectionCount(0) - collections} collections"); }
        }
        IEnumerator Drive(float seconds, float throttle, float blade, bool timed) { for (float t = 0; t < seconds; t += Time.deltaTime) yield return Step(throttle, blade, timed); }
        IEnumerator Sample(float seconds, string what) { times.Clear(); own.Clear(); drawn = 0; yield return Drive(seconds, 0, .35f, true); Report(what); }
        void Report(string what)
        {
            if (times.Count < 5) { Say(what + ": too few frames"); return; }
            var t = times.Skip(2).OrderBy(x => x).ToArray(); Say($"{what}: {1000 / t.Average():0} fps, mean {t.Average():0.0} ms, median {(t[(t.Length - 1) / 2] + t[t.Length / 2]) * .5f:0.000} ms, 95% {t[(int)(t.Length * .95f)]:0.0}, 99% {t[(int)(t.Length * .99f)]:0.0}, worst {t[^1]:0.0}; {t.Length} frames, main thread {own.Average():0.0} ms, at most {own.Max():0.0}, digging {Site.WorstDig:0.0}, {GC.CollectionCount(0) - collections} collections, {Site.Soil.LiveNow()} grains");
        }

        // Prototype check: blow 2 C4 against the nearest building facade and verify GPU masonry rubble sprays, settles, and can be approached with the bulldozer
        IEnumerator RubbleTest(Player you)
        {
            BreakableBuilding bld = null; float bestDist = 80f;
            foreach (var cand in FindObjectsByType<BreakableBuilding>(FindObjectsSortMode.None))
            {
                if (!cand || cand.whole || !cand.TryGetComponent<Renderer>(out var r)) continue;
                float d = Vector3.Distance(new Vector3(r.bounds.center.x, 0, r.bounds.center.z), new Vector3(Site.StartSpot.x, 0, Site.StartSpot.z));
                if (d < bestDist) { bestDist = d; bld = cand; }
            }
            Pass(bld != null, bld ? $"found building {bld.name} at {bestDist:0.0} m" : "no BreakableBuilding within 80 m of Greene Square");
            if (!bld) yield break;

            var b = bld.GetComponent<Renderer>().bounds;
            var aimBase = new Vector3(b.center.x, b.min.y + 3.0f, b.center.z);
            var fromDir = new Vector3(Site.StartSpot.x - b.center.x, 0, Site.StartSpot.z - b.center.z);
            if (fromDir.sqrMagnitude < 1f) fromDir = Vector3.forward;
            fromDir.Normalize();
            var col = bld.GetComponent<Collider>();
            Vector3 wallPt = col ? col.ClosestPoint(aimBase + fromDir * 40f) : aimBase + fromDir * (Mathf.Max(b.extents.x, b.extents.z));
            wallPt.y = b.min.y + 2.8f;
            Vector3 normal = new Vector3(wallPt.x - b.center.x, 0, wallPt.z - b.center.z);
            if (normal.sqrMagnitude < 0.1f) normal = fromDir;
            normal.Normalize();
            if (Physics.Raycast(wallPt + fromDir * 25f, -fromDir, out var hitWall, 35f, Player.World, QueryTriggerInteraction.Ignore) && hitWall.collider.GetComponentInParent<BreakableBuilding>() == bld)
            {
                wallPt = hitWall.point;
                var hn = new Vector3(hitWall.normal.x, 0, hitWall.normal.z);
                if (hn.sqrMagnitude > 0.1f) normal = hn.normalized;
            }
            Vector3 tangent = Vector3.Cross(Vector3.up, normal).normalized;
            Vector3 eye = wallPt + normal * 12f + tangent * 6f + Vector3.up * 4.5f;
            Vector3 aim = wallPt + Vector3.up * 1.5f;

            you.TryTeleportTo(wallPt + normal * 26f, 0);
            bld.Prepare();
            float wait = 0; while (!bld.Ready && wait < 10f) { wait += Time.deltaTime; yield return null; }
            Pass(bld.Ready, $"building ready in {wait:0.0} s");

            var c4 = ChargePlacer.Instance;
            var set = new List<Explosive>();
            foreach (float side in new[] { -2.0f, 2.0f })
            {
                var p = wallPt + tangent * side + normal * 1.8f;
                c4.Place(new Ray(p, -normal), set, you);
            }
            Say($"Placed {set.Count} C4 on {bld.name} wall at {wallPt}");
            yield return null;
            if (set.Count > 0) c4.Trigger(set);
            else Explosive.Damage(wallPt, 8f, 500f, 14f, null);

            yield return new WaitForSeconds(0.35f);
            Shot("rubble-0-blast", eye, aim);
            yield return new WaitForSeconds(4.15f);
            Shot("rubble-1-settled", eye, aim);

            var dozerSpot = wallPt + normal * 11f + tangent * 4f;
            float gy = Site.Soil.Has(dozerSpot) ? Site.Soil.TopAt(dozerSpot) : (Site.City.HeightAt(dozerSpot.x, dozerSpot.z) ?? b.min.y);
            dozerSpot.y = gy + 0.15f;
            float yaw = Mathf.Atan2(-normal.x, -normal.z) * Mathf.Rad2Deg;
            Dozer.Remote = true;
            you.EnterMachine(Dozer);
            Dozer.Put(dozerSpot, yaw);
            yield return Drive(3.0f, 1f, 0.05f, false);
            Shot("rubble-2-dozer", eye, wallPt + Vector3.up * 0.5f);

            var soil = Site.Soil;
            var facade = soil.Masonry();
            Say($"Facade masonry requested={facade.requested} accepted={facade.accepted} rejected={facade.rejected} air={facade.air} deposited={facade.deposited} escaped={facade.escaped}");
            Pass(Site.RubbleBursts > 0 && facade.accepted > 200, "GPU accepted over 200 facade grains");
            Pass(facade.deposited > 0, "facade masonry settled");

            // Isolate the blade from the wall and falling pieces. Follow the same seeds
            // before and after a push through a known pile on level ground.
            Site.Restart();
            Dozer.Remote = true;
            yield return Drive(1.5f, 0, .01f, false);
            var forward = Quaternion.Euler(0, Site.StartYaw, 0) * Vector3.forward;
            var pile = Site.StartSpot + forward * 4;
            pile.y = soil.TopAt(pile) + .55f;
            for (int i = 0; i < 4; i++)
                soil.SpawnRubble(pile, new Vector3(.55f, .15f, .55f), Vector3.zero, .2f, Color.gray, 380);
            yield return Drive(3, 0, .01f, false);
            var resting = soil.MasonryPositions();
            yield return Drive(.6f, 0, .01f, false);
            var before = soil.MasonryPositions();
            foreach (var id in before.Keys.ToArray())
                if (!resting.TryGetValue(id, out var previous) || Vector3.Distance(previous, before[id]) > .05f)
                    before.Remove(id);
            Pass(before.Count > 200, $"{before.Count} masonry grains moved under 5 cm in the stationary control");
            var start = Dozer.transform.position;
            Shot("rubble-3-rest", pile + new Vector3(-4, 3, 4), pile);
            yield return Drive(1.8f, 1, -.04f, false);
            var after = soil.MasonryPositions();
            int moved = before.Count(p => after.TryGetValue(p.Key, out var dest) && Vector3.Dot(dest - p.Value, forward) > .25f);
            Pass(Vector3.Dot(Dozer.transform.position - start, forward) > 1 && moved >= 10,
                $"blade moved {moved} of {before.Count} settled masonry grains forward over 25 cm");
            Shot("rubble-4-pushed", pile + new Vector3(-4, 3, 4), pile);
            Site.Restart();
            yield return Drive(1, 0, .35f, false);
            double initial = Kept();
            soil.TestFlightLimit(1);
            int admitted = soil.SpawnRubble(pile, Vector3.one, Vector3.zero, 1, Color.gray, 380);
            soil.Blast(pile, 1);
            yield return Drive(.5f, 0, .35f, false);
            double delta = Kept() + soil.Thrown().gone - initial;
            soil.TestFlightLimit(DirtSim.FlyRoom);
            Pass(admitted == 0 && soil.Masonry().rejected == 380 && Math.Abs(delta) < soil.GrainVolume * .5,
                $"capacity fallback and conservation, change {delta:0.000000} m3");
            Pass(faults == 0, $"{faults} exceptions");
        }

        void Shot(string name, Vector3? from = null, Vector3? at = null)
        {
            shot = true; var t = cam.transform; var (p, r) = (t.position, t.rotation); var d = Dozer.transform;
            t.position = from ?? d.TransformPoint(new Vector3(-7.5f, 5, 7)); t.LookAt(at ?? d.TransformPoint(new Vector3(0, .6f, 1.5f))); cam.targetTexture = target; cam.Render(); if (!offscreen) cam.targetTexture = null;
            RenderTexture.active = target; var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); tex.Apply(); File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), tex.EncodeToJPG(88)); RenderTexture.active = null; Destroy(tex); t.SetPositionAndRotation(p, r);
        }
        IEnumerator Screenshot(string name)
        {
            yield return new WaitForEndOfFrame(); var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); tex.Apply(); File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), tex.EncodeToJPG(88)); Destroy(tex);
        }
        void Finish() { File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString()); Application.Quit(); }
        void OnDestroy() { Application.logMessageReceived -= Hear; Camera.onPostRender -= Count; if (target) target.Release(); }
    }
}
