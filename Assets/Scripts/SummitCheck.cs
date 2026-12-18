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

    IEnumerator Start()
    {
        Application.runInBackground = true;
        Application.logMessageReceived += Listen;
        yield return new WaitForSeconds(2);
        var player = Player.Instance;
        player.keyboard = false;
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
        var damaged = FindObjectsByType<BreakableBuilding>().Count(b => b.Ready && b.Graph && b.Graph.Standing < b.Graph.pieces.Length);
        int collapsed = FindObjectsByType<BreakableBuilding>().Count(b => b.Collapsed);
        Check(collapsed >= 50, $"distant buildings collapsed {collapsed}");
        Check(damaged > 0, $"damaged buildings {damaged}");
        player.UseCar();
        Check(player.Now == Player.State.OnFoot, "exit");
        Application.logMessageReceived -= Listen;
        Application.Quit(failed ? 1 : 0);
    }
}




