using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AlliantTower;
using CedarRally;
using UnityEngine;

// Run the standalone player with -summitTest to exercise the live scene.
public class SummitCheck : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (System.Environment.GetCommandLineArgs().Contains("-summitTest"))
            new GameObject("Summit check").AddComponent<SummitCheck>();
    }

    int blasts;
    // Run fresh processes for each combination of -summitWide and -summitQuaker.
    // -summitFull adds a third round and tracks the final cloud through recovery.
    static bool Flag(string name) => System.Environment.GetCommandLineArgs().Contains(name);
    static void Report(int shot, string phase, List<float> samples)
    {
        if (samples.Count == 0) return;
        samples.Sort();
        float fps = 1000f / samples.Average();
        float p95 = samples[Mathf.CeilToInt(.95f * samples.Count) - 1];
        float worst = samples[samples.Count - 1];
        Debug.Log($"SUMMIT PERF shot {shot} {phase} frames {samples.Count} FPS {fps:F1} p95 {p95:F2}ms worst {worst:F2}ms target {(fps >= 60 && p95 <= 16.7f && worst < 50 ? "PASS" : "MISS")}");
    }

    void AimQuaker(SummitGun gun)
    {
        var sections = FindObjectsByType<BreakableBuilding>().Where(b => b.name.Contains("Quaker")).ToArray();
        Check(sections.Length > 0, $"Quaker sections {sections.Length}");
        if (sections.Length == 0) return;
        var bounds = sections.Select(b => b.GetComponent<MeshRenderer>().bounds).ToArray();
        var target = bounds.OrderByDescending(b => b.max.y).First().center;
        var offset = target - gun.transform.position;
        gun.Aim(Vector3.SignedAngle(gun.transform.forward, Vector3.ProjectOnPlane(offset, Vector3.up), Vector3.up), 0);
        float best = float.MaxValue, elevation = gun.Elevation;
        for (int step = -60; step <= 340; ++step)
        {
            gun.Aim(0, step * .05f - gun.Elevation);
            float error = Vector3.Distance(gun.Impact, target);
            if (gun.HasTarget && error < best) { best = error; elevation = gun.Elevation; }
        }
        gun.Aim(0, elevation - gun.Elevation);
        Check(best < 64, $"Quaker aim error {best:F1}m");
    }
    bool failed;
    void Check(bool ok, string detail)
    {
        failed |= !ok;
        Debug.Log($"SUMMIT {(ok ? "OK" : "FAIL")} {detail}");
    }

    void Listen(string message, string trace, LogType type)
    {
        if (message.StartsWith("Summit detonation")) blasts++;
        if (type == LogType.Exception) failed = true;
    }

    static void Capture(string name)
    {
        if (Flag("-summitNoCapture")) return;
        var cam = Camera.main;
        var target = cam.targetTexture;
        var active = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(1280, 720, 24);
        var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        cam.targetTexture = target;
        RenderTexture.active = active;
        RenderTexture.ReleaseTemporary(rt);
        System.IO.File.WriteAllBytes(name, tex.EncodeToPNG());
        Destroy(tex);
    }

    static bool Moved(Piece piece, Pose before) =>
        (piece.transform.position - before.position).sqrMagnitude > .04f ||
        Quaternion.Angle(piece.transform.rotation, before.rotation) > 5;

    static bool RestingWreckage(Piece piece) => piece.SummitDebris && piece.Box.enabled &&
        (piece.Resting || (piece.Body && piece.Body.IsSleeping())) &&
        piece.TryGetComponent(out MeshFilter filter) && filter.sharedMesh && filter.sharedMesh.vertexCount > 0;

    // -summitTest -summitAftermath separates the downtown benchmark from gun travel.
    IEnumerator Aftermath(Player player)
    {
        var pin = GameHUD.Landmarks[0];
        Vector3 centre = new Vector3(pin.XZ.x, 0, pin.XZ.y);
        Vector3 spawn = centre;
        float yaw = pin.Yaw;
        float best = float.NegativeInfinity;
        // The landmark pin is on a roof. Look for a clear stretch of street facing the tower.
        for (int angle = 0; angle < 360; angle += 5)
        {
            Vector3 dir = Quaternion.Euler(0, angle, 0) * Vector3.forward;
            Vector3 probe = centre - dir * 82 + Vector3.up * 220;
            if (!Player.Ground(probe, 250, out var feet) || Mathf.Abs(feet.y) > 3 || !Player.Clear(feet)) continue;
            float score = Physics.Raycast(feet + Vector3.up * 2, dir, out var obstruction, 82, Player.World,
                QueryTriggerInteraction.Ignore) ? obstruction.distance : 82;
            if (score <= best) continue;
            best = score;
            spawn = feet;
            yaw = angle;
        }
        Check(best > 10, $"street sightline {best:F1}m at {spawn}");
        player.TeleportTo(spawn, yaw);
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        yield return new WaitForSeconds(1);
        var baseline = new List<float>();
        double baselineTime = Time.realtimeSinceStartupAsDouble;
        double baselineEnd = baselineTime + 1;
        while (baselineTime < baselineEnd)
        {
            yield return null;
            double now = Time.realtimeSinceStartupAsDouble;
            baseline.Add((float)((now - baselineTime) * 1000));
            baselineTime = now;
        }
        Debug.Log($"SUMMIT display {Screen.width}x{Screen.height}");
        Report(1, "before impact", baseline);
        var cam = Camera.main;
        var street = player.Position + Vector3.up * 2.2f;
        var forward = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
        var hit = street + forward * 82;
        if (Flag("-debrisStress"))
        {
            var samples = new List<float>(8192);
            int peak = 0, shots = 0;
            double began = Time.realtimeSinceStartupAsDouble;
            double next = began;
            bool soak = Flag("-debrisSoak");
            while (shots < 100 || (soak && Time.realtimeSinceStartupAsDouble - began < 1800))
            {
                if (Time.realtimeSinceStartupAsDouble >= next)
                {
                    var rocketTarget = street + forward * best + Vector3.Cross(Vector3.up, forward)
                        * ((shots % 9 - 4) * 3) + Vector3.up * ((shots / 9 % 10) * 3);
                    new GameObject("Stress rocket").AddComponent<Rocket>().Explode(rocketTarget);
                    shots++;
                    next = Time.realtimeSinceStartupAsDouble + .25;
                }
                yield return null;
                peak = Mathf.Max(peak, CosmeticDebris.Live);
                samples.Add(Time.unscaledDeltaTime * 1000);
                if (CosmeticDebris.Live + CosmeticDebris.Pooled > 675)
                {
                    Check(false, "pool exceeded capacity");
                    break;
                }
                if (samples.Count >= 8192 || shots == 100 && !soak)
                {
                    Report(shots, "rockets", samples);
                    samples.Clear();
                    Debug.Log($"DEBRIS shots={shots} peak={peak} live={CosmeticDebris.Live} pooled={CosmeticDebris.Pooled} allocatedMB={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() >> 20}");
                }
            }
            yield return new WaitForSeconds(13);
            Check(peak > 0 && peak <= 675, $"cosmetic peak {peak}");
            Check(CosmeticDebris.Live == 0, $"remaining cosmetics {CosmeticDebris.Live}");
            Application.Quit(failed ? 1 : 0);
            yield break;
        }
        var phases = new[] { new List<float>(), new List<float>(), new List<float>() };
        var times = new[] { .3f, 1.6f, 4f, 9f, 18f, 35f, 65f };
        var released = new Dictionary<Piece, (Pose pose, Mesh mesh)>();
        var traveled = new HashSet<Piece>();
        var debris = DebrisManager.Instance;
        int peakMoving = 0;
        int index = 0;
        float start = Time.time;
        double last = Time.realtimeSinceStartupAsDouble;
        SummitBlast.Detonate(hit);
        while (index < times.Length)
        {
            yield return null;
            float age = Time.time - start;
            double now = Time.realtimeSinceStartupAsDouble;
            phases[age < 5 ? 0 : age < 20 ? 1 : 2].Add((float)(1000 * (now - last)));
            last = now;
            if (debris) peakMoving = Mathf.Max(peakMoving, debris.SummitActive + debris.SummitBallistic);
            if (age < times[index]) continue;
            if (index < 4)
            {
                foreach (var piece in FindObjectsByType<Piece>(FindObjectsSortMode.None))
                {
                    if (!piece.SummitDebris || !piece.Body) continue;
                    if (released.TryGetValue(piece, out var launch))
                    {
                        if (Moved(piece, launch.pose)) traveled.Add(piece);
                    }
                    else if (!piece.Body.isKinematic && !piece.Body.IsSleeping() &&
                        piece.TryGetComponent(out MeshFilter filter) && filter.sharedMesh)
                    {
                        released.Add(piece, (new Pose(piece.transform.position, piece.transform.rotation), filter.sharedMesh));
                    }
                }
            }
            var pose = new Pose(cam.transform.position, cam.transform.rotation);
            float fov = cam.fieldOfView;
            cam.fieldOfView = 70;
            cam.transform.SetPositionAndRotation(street, Quaternion.LookRotation(forward + Vector3.up * .12f));
            Capture($"street-{index}.png");
            cam.transform.position = street - forward * 155 + Vector3.up * 220;
            cam.transform.LookAt(hit);
            Capture($"aerial-{index}.png");
            cam.transform.SetPositionAndRotation(pose.position, pose.rotation);
            cam.fieldOfView = fov;
            Debug.Log($"SUMMIT frame {index++} age {age:F2} player {player.Position}");
            last = Time.realtimeSinceStartupAsDouble;
        }
        Report(1, "wave", phases[0]);
        Report(1, "secondary", phases[1]);
        Report(1, "recovery", phases[2]);
        var collapsed = FindObjectsByType<BreakableBuilding>().Where(b => b.Collapsed).ToArray();
        Check(collapsed.Length >= 50, $"collapsed {collapsed.Length}");
        int fractures = collapsed.Count(b => b.TryGetComponent<SummitFracture>(out _));
        var resting = FindObjectsByType<Piece>(FindObjectsSortMode.None).Where(RestingWreckage).ToArray();
        int retainedSites = resting.Select(p => p.GetComponentInParent<BreakableBuilding>())
            .Where(b => b && b.Collapsed && b.TryGetComponent<SummitFracture>(out _)).Distinct().Count();
        int movedAndRetained = resting.Count(piece => released.TryGetValue(piece, out var launch) &&
            (traveled.Contains(piece) || Moved(piece, launch.pose)) && piece.GetComponent<MeshFilter>().sharedMesh == launch.mesh);
        Check(movedAndRetained > 0, $"retained mesh after rigidbody motion {movedAndRetained}, sampled moving {released.Count}");
        Check(fractures > 0 && retainedSites >= Mathf.CeilToInt(fractures * .75f),
            $"collidable wreckage {resting.Length} pieces at {retainedSites} of {fractures} fractured building sites");
        if (debris)
            Check(debris.SummitActive + debris.SummitBallistic < peakMoving,
                $"recovered moving debris budget: peak {peakMoving}, active {debris.SummitActive}, ballistic {debris.SummitBallistic}");
        Check(player.Now == Player.State.OnFoot && Mathf.Abs(player.Position.y - street.y) < 12, $"recovery {player.Now}");
        var walk = player.GetComponent<PlayerWalk>();
        Vector3 feetAfterBlast = player.Position;
        float bestClearance = -1;
        Vector3 walkDirection = forward;
        for (int angle = 0; angle < 360; angle += 45)
        {
            Vector3 direction = Quaternion.Euler(0, angle, 0) * forward;
            float clearance = Physics.SphereCast(feetAfterBlast + Vector3.up, PlayerWalk.Radius,
                direction, out var obstruction, 5, Player.World, QueryTriggerInteraction.Ignore)
                ? obstruction.distance : 5;
            if (clearance <= bestClearance) continue;
            bestClearance = clearance;
            walkDirection = direction;
        }
        var view = player.GetComponent<PlayerCamera>();
        Vector3 input = Quaternion.Euler(0, -view.Yaw, 0) * walkDirection;
        walk.move = new Vector2(input.x, input.z);
        yield return new WaitForSeconds(2);
        walk.move = Vector2.zero;
        float walked = Vector3.ProjectOnPlane(player.Position - feetAfterBlast, Vector3.up).magnitude;
        Check(walked >= 2 && player.Now == Player.State.OnFoot, $"walked {walked:F2}m after blast");
        yield return RepeatStrike(resting, hit);
        Application.logMessageReceived -= Listen;
        Application.Quit(failed ? 1 : 0);
    }

    IEnumerator RepeatStrike(Piece[] resting, Vector3 firstImpact)
    {
        var target = resting.Where(p => p && RestingWreckage(p))
            .OrderBy(p => (p.transform.position - firstImpact).sqrMagnitude)
            .FirstOrDefault(DebrisManager.HasSupportBelow);
        Check(target, "repeat strike has supported textured wreckage");
        if (!target) yield break;

        Bounds bounds = target.Box.bounds;
        var impact = new Vector3(bounds.min.x - 1, bounds.center.y, bounds.center.z);
        var before = new Pose(target.transform.position, target.transform.rotation);
        SummitBlast.Detonate(impact);
        float end = Time.time + 2;
        while (Time.time < end && target && !Moved(target, before)) yield return null;
        Check(target && Moved(target, before), $"repeat strike moved supported wreckage at {impact}");
    }

    IEnumerator Conventional()
    {
        Vector2 pin = GameHUD.Landmarks[0].XZ;
        Vector3 centre = new Vector3(pin.x, 0, pin.y);
        var building = FindObjectsByType<BreakableBuilding>(FindObjectsSortMode.None)
            .Where(b => b.GetComponent<MeshCollider>().bounds.SqrDistance(centre) < 30 * 30)
            .OrderByDescending(b => b.GetComponent<MeshCollider>().bounds.size.y)
            .FirstOrDefault();
        Check(building, "conventional shot has a downtown target");
        if (building)
        {
            var shell = building.GetComponent<MeshCollider>();
            Bounds bounds = shell.bounds;
            Vector3 aim = new Vector3(bounds.center.x, bounds.min.y + 5, bounds.center.z);
            var ray = new Ray(aim - Vector3.forward * (bounds.extents.z + 10), Vector3.forward);
            Check(shell.Raycast(ray, out var hit, bounds.size.z + 20), "conventional shot hit the facade");
            if (hit.collider)
            {
                var charge = new GameObject("Conventional smoke-test charge");
                charge.transform.position = hit.point + hit.normal * .2f;
                charge.AddComponent<Explosive>().Detonate();
                float deadline = Time.time + 10;
                while (!building.Ready && Time.time < deadline) yield return null;
                yield return new WaitForSeconds(.5f);
                Check(building.Graph && building.Graph.pieces.Any(p => p && p.IsBroken && p.Body && !p.SummitDebris),
                    "conventional shot released structural debris");
            }
        }
        Application.logMessageReceived -= Listen;
        Application.Quit(failed ? 1 : 0);
    }

    IEnumerator Start()
    {
        Application.runInBackground = true;
        Application.logMessageReceived += Listen;
        yield return new WaitForSeconds(2);
        var player = Player.Instance;
        player.keyboard = false;
        if (Flag("-summitConventional"))
        {
            yield return Conventional();
            yield break;
        }
        if (Flag("-summitAftermath"))
        {
            yield return Aftermath(player);
            yield break;
        }
        var gun = player.Gun;
        var pin = GameHUD.Landmarks.First(x => x.Name.Contains("Trashmore"));
        player.TeleportTo(new Vector3(pin.XZ.x, 0, pin.XZ.y), pin.Yaw);
        yield return new WaitForSeconds(1);
        Debug.Log($"SUMMIT gun {gun.transform.position} arrival {player.Position}");
        Capture("arrival.png");
        yield return null;
        player.UseCar();
        yield return null;
        Check(player.Now == Player.State.Artillery, "mounted");
        var cam = Camera.main;
        Vector3 anchor = cam.transform.position;
        float wide = cam.fieldOfView;
        Debug.Log($"SUMMIT display {Screen.width}x{Screen.height} vsync {QualitySettings.vSyncCount} (uncapping benchmark)");
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        Vector3 initial = gun.Impact;
        gun.Aim(2, 1);
        yield return null;
        Check(Vector3.Distance(initial, gun.Impact) > 5, $"aim {initial} to {gun.Impact}");
        gun.Aim(-2, -1);
        bool full = Flag("-summitFull"), zoom = !Flag("-summitWide");
        if (Flag("-summitQuaker")) AimQuaker(gun);
        yield return null;
        Capture("sight.png");
        if (!zoom && !Application.isBatchMode && !Flag("-summitNoCapture"))
        {
            yield return new WaitForEndOfFrame();
            var screen = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            screen.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);
            System.IO.File.WriteAllBytes("panorama.png",screen.EncodeToPNG());
            Destroy(screen);
            yield return new WaitForSeconds(.5f);
        }
        yield return null;
        int rounds = full ? 3 : 2;
        for (int shot = 1; shot <= rounds; ++shot)
        {
            bool recovery = full && shot == rounds;
            var times = recovery ? new float[] { 0, 5, 15, 30, 90, 121 } : new float[] { 1.6f };
            var samples = new[] { new List<float>(4096), new List<float>(1024), new List<float>(4096), new List<float>(32768) };
            float start = Time.time;
            gun.Aim(0, 0);
            Check(gun.Fire() && !gun.Fire(), $"shot {shot} and breech lockout, target {gun.Impact}");
            gun.Reload();
            float drift = 0, narrow = wide, worst = 0, impact = -1, ready = -1;
            int frames = 0;
            int captured = 0;
            double begin = Time.realtimeSinceStartupAsDouble, last = begin;
            while (Time.time - start < (recovery ? 150 : 30))
            {
                gun.Zoomed = zoom && Time.time - start > 1;
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                if (blasts >= shot && impact < 0) impact = Time.time;
                float age = Time.time - impact;
                samples[impact < 0 ? 0 : age < 1 ? 1 : age < 7 ? 2 : 3].Add((float)((now - last) * 1000));
                worst = Mathf.Max(worst, (float)(now - last));
                last = now;
                frames++;
                drift = Mathf.Max(drift, Vector3.Distance(cam.transform.position, anchor));
                narrow = Mathf.Min(narrow, cam.fieldOfView);
                if (gun.Ready && ready < 0) ready = Time.time - start;
                if (impact < 0) continue;
                if (captured < times.Length && age >= times[captured])
                {
                    Capture(recovery ? $"blast{shot}-{times[captured]:0}s.png" : $"blast{shot}.png");
                    double afterCapture = Time.realtimeSinceStartupAsDouble;
                    begin += afterCapture - last;
                    last = afterCapture;
                    captured++;
                }
                if (age > (recovery ? 122 : full ? 5 : 7) && gun.Ready) break;
            }
            Report(shot, "flight", samples[0]);
            Report(shot, "impact", samples[1]);
            Report(shot, "collapse", samples[2]);
            Report(shot, "aftermath", samples[3]);
            Check(drift < 5 && (zoom ? narrow <= 15 : narrow >= 47) && impact >= 0 && ready >= 9.95f && ready < 11,
                $"shot {shot} drift {drift:F2} FOV {wide}->{narrow} blasts {blasts} reload {ready:F2}s FPS {frames/(last-begin):F1} worst {worst*1000:F1}ms");
            gun.Zoomed = false;
            yield return null;
        }
        int collapsed = FindObjectsByType<BreakableBuilding>().Count(b => b.Collapsed);
        int retained = FindObjectsByType<Piece>(FindObjectsSortMode.None).Count(RestingWreckage);
        Check(collapsed >= 50, $"distant buildings collapsed {collapsed}");
        Check(retained > 0, $"launcher left {retained} textured collidable pieces");
        player.UseCar();
        Check(player.Now == Player.State.OnFoot, "exit");
        Application.logMessageReceived -= Listen;
        Application.Quit(failed ? 1 : 0);
    }
}
