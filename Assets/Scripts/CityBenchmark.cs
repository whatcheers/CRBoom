using System.Collections;
using System.Linq;
using AlliantTower;
using CedarRally;
using UnityEngine;
#if DEVELOPMENT_BUILD
using Unity.Profiling;
#endif

// One scenario per standalone process. Launch with -cityBench <name> -crQuality 3.
[DefaultExecutionOrder(30000)]
public sealed class CityBenchmark : MonoBehaviour
{
    enum Scenario { street, aerial, drive, wall, rockets, howitzer, rubble }
    Scenario scenario;
    Camera view;
    Vector3 target, street, forward, wall, normal;
    Rocket prefab;
    Rigidbody car;
    Vector3 roadStart, roadDirection;
    const int RoadLength = 400;
    readonly float[] roadHeight = new float[RoadLength + 1];
    bool failed;
    float elapsed;
    bool wallTrial;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        var args = System.Environment.GetCommandLineArgs();
        int i = System.Array.IndexOf(args, "-cityBench");
        if (i < 0) return;
        if (++i >= args.Length || !System.Enum.TryParse(args[i], out Scenario name) || !System.Enum.IsDefined(typeof(Scenario), name) || name.ToString() != args[i])
        {
            Debug.LogError("CITY invalid scenario");
            Application.Quit(2);
            return;
        }
        var runner = new GameObject("City benchmark").AddComponent<CityBenchmark>();
        runner.scenario = name;
        Application.logMessageReceived += runner.CheckError;
        Random.InitState(9761);
    }

    void CheckError(string message, string trace, LogType type)
    {
        if (failed || (type != LogType.Exception && type != LogType.Error && type != LogType.Assert)) return;
        failed = true;
        Application.Quit(1);
    }

    void OnDestroy() => Application.logMessageReceived -= CheckError;

    bool ValidDisplay() => !GameMenu.Open && Screen.width == 3840 && Screen.height == 2160 &&
        GraphicsPreset.Current == 3 && QualitySettings.vSyncCount == 0 && Application.targetFrameRate == -1 &&
        SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;

    IEnumerator Start()
    {
        Application.runInBackground = true;
        GameMenu.Show(false);
        yield return null;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        if (Screen.width != 3840 || Screen.height != 2160)
            Screen.SetResolution(3840, 2160, FullScreenMode.FullScreenWindow);
        yield return new WaitForSecondsRealtime(2);
        var player = Player.Instance;
        view = Camera.main;
        if (!player || !view || !ValidDisplay())
        {
            Debug.LogError($"CITY invalid startup player={player} camera={view} {Screen.width}x{Screen.height} quality={GraphicsPreset.Current} vsync={QualitySettings.vSyncCount} fps={Application.targetFrameRate}");
            yield break;
        }
        player.keyboard = false;
        if (scenario == Scenario.drive)
        {
            if (!PrepareDrive(player)) { Debug.LogError("CITY drive setup failed"); yield break; }
        }
        else
        {
            if (!player.Flying) player.ToggleFly();
            if (!player.Flying || !PrepareView()) { Debug.LogError("CITY camera setup failed"); yield break; }
            if (scenario == Scenario.rubble)
            {
                var args = System.Environment.GetCommandLineArgs();
                if (args.Contains("-rubbleProfile") && args.Contains("-rubbleControl"))
                    Debug.Log("CITY rubble control (no detonation)");
                else
                    SummitBlast.Detonate(target);
                yield return new WaitForSeconds(65);
            }
        }

        float duration = scenario switch
        {
            Scenario.drive => 10,
            Scenario.rockets => 30,
            Scenario.howitzer => 25,
            _ => 15
        };
        if (scenario == Scenario.wall && System.Environment.GetCommandLineArgs().Contains("-wallTrial"))
        {
            // Diagnostic only. A collider cannot prove that a facade is opaque.
            // Check the rendered result separately before drawing conclusions.
            yield return new WaitForSecondsRealtime(2);
            yield return new WaitForEndOfFrame();
            var args = System.Environment.GetCommandLineArgs();
            string prefix = args[System.Array.IndexOf(args, "-cityCsv") + 1];
            Capture(prefix + ".before.png");
            wallTrial = true;
            yield return new WaitForSecondsRealtime(2);
            yield return new WaitForEndOfFrame();
            Capture(prefix + ".after.png");
            yield return null;
        }
        Debug.Log($"CITY {scenario} warmup=5 duration={duration} street={street} wall={wall} target={target} drive={roadStart}");
        yield return new WaitForSecondsRealtime(5);
        if (!ValidDisplay()) { Debug.LogError("CITY display changed"); yield break; }
        var metrics = new CityMetrics();
        metrics.Begin();
        double start = Time.timeAsDouble;
        int shots = 0;
        if (scenario == Scenario.howitzer) SummitBlast.Detonate(target);
        while (elapsed < duration)
        {
            if (scenario == Scenario.rockets && shots < 100 && elapsed >= shots * .25f)
                Launch(shots++, player);
            yield return null;
            metrics.Sample();
            elapsed = (float)(Time.timeAsDouble - start);
            if (scenario == Scenario.drive) PlaceCar(Mathf.Min(elapsed / duration, 1) * RoadLength);
        }
        if (!ValidDisplay() || (scenario == Scenario.rockets && shots != 100) ||
            (scenario == Scenario.drive && (!car || Vector3.Distance(car.position, target) > .05f)))
        {
            Debug.LogError($"CITY incomplete {scenario} shots={shots}");
            yield break;
        }
        metrics.Finish();
        if (failed) yield break;
#if DEVELOPMENT_BUILD
        if (scenario == Scenario.rubble && System.Environment.GetCommandLineArgs().Contains("-drawTrial"))
        {
            yield return DrawTrial();
            if (failed) yield break;
        }
#endif
        Debug.Log($"CITY COMPLETE {scenario}");
        Application.Quit(0);
    }

#if DEVELOPMENT_BUILD
    IEnumerator DrawTrial()
    {
        const int warmup = 15, frames = 60;
        using var draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        using var triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        float scale = Time.timeScale;
        try
        {
            Time.timeScale = 0;
            elapsed = 15f; // LateUpdate reapplies this exact final rubble pose every frame.
            for (int phase = 0; phase < 3; ++phase)
            {
                bool combined = phase != 1;
                int blocks = CityBlockBatch.SetCombined(combined);
                if (blocks == 0) throw new System.InvalidOperationException("No live city blocks for draw trial");
                for (int i = 0; i < warmup; ++i) yield return null;
                long calls = 0, tris = 0;
                double start = Time.realtimeSinceStartupAsDouble;
                for (int i = 0; i < frames; ++i)
                {
                    yield return null;
                    calls += draws.LastValue;
                    tris += triangles.LastValue;
                }
                double ms = (Time.realtimeSinceStartupAsDouble - start) * 1000 / frames;
                Debug.Log(System.FormattableString.Invariant($"CITY drawTrial phase={phase + 1} combined={combined} blocks={blocks} frames={frames} draws={(double)calls / frames:F2} triangles={(double)tris / frames:F2} frame_ms={ms:F3}"));
            }
        }
        finally
        {
            CityBlockBatch.SetCombined(true);
            Time.timeScale = scale;
        }
    }
#endif

    bool PrepareDrive(Player player)
    {
        // Mount Vernon Road centre line approaching East, inside the core map.
        const float yaw = 92.06f;
        roadDirection = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
        roadStart = new Vector3(3 * PlayableArea.HalfTile, 0, 7.90f) - roadDirection * 420;
        var vehicle = player.AllCars.Where(c => c && c.isActiveAndEnabled && !c.occupied)
            .OrderBy(c => c.name, System.StringComparer.Ordinal)
            .ThenBy(c => c.transform.position.x).ThenBy(c => c.transform.position.z).FirstOrDefault();
        if (!vehicle) return false;
        player.SetSeat(vehicle);
        vehicle.ResetState();
        if (!player.TryTeleportTo(roadStart, yaw)) return false;
        car = vehicle.GetComponent<Rigidbody>();
        vehicle.enabled = false;
        car.interpolation = RigidbodyInterpolation.None;
        car.collisionDetectionMode = CollisionDetectionMode.Discrete;
        car.isKinematic = true;
        car.detectCollisions = false;
        // Trace the road before timing. Ignore traffic and overhead structures,
        // bridging small gaps in the ground mesh at the previous elevation.
        float y = vehicle.transform.position.y - RallyCarSpawner.RideHeight - .45f;
        int gaps = 0;
        for (int i = 0; i <= RoadLength; i++)
        {
            var probe = roadStart + roadDirection * i + Vector3.up * (y + 2);
            float closest = float.PositiveInfinity;
            float next = y;
            foreach (var hit in Physics.RaycastAll(probe, Vector3.down, 4, Player.World, QueryTriggerInteraction.Ignore))
            {
                if (hit.rigidbody || hit.normal.y < .7f) continue;
                float change = Mathf.Abs(hit.point.y - y);
                if (change >= closest) continue;
                closest = change;
                next = hit.point.y;
            }
            if (float.IsInfinity(closest)) gaps++;
            y = next;
            roadHeight[i] = y + RallyCarSpawner.RideHeight;
        }
        target = RoadPoint(RoadLength);
        PlaceCar(0);
        Debug.Log($"CITY road {RoadLength}m ground gaps={gaps}");
        return true;
    }

    Vector3 RoadPoint(float metres)
    {
        int i = Mathf.Min(Mathf.FloorToInt(metres), RoadLength - 1);
        return roadStart + roadDirection * metres +
            Vector3.up * Mathf.Lerp(roadHeight[i], roadHeight[i + 1], metres - i);
    }

    void PlaceCar(float metres)
    {
        car.position = RoadPoint(metres);
        car.rotation = Quaternion.LookRotation(RoadPoint(Mathf.Min(metres + 2, RoadLength)) -
            RoadPoint(Mathf.Max(metres - 2, 0)));
    }

    bool PrepareView()
    {
        var pin = GameHUD.Landmarks[0].XZ;
        target = new Vector3(pin.x, 2.2f, pin.y);
        if (scenario == Scenario.aerial) return true;
        float best = 10;
        for (int yaw = 0; yaw < 360; yaw += 5)
        {
            var dir = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            var probe = target - dir * 82 + Vector3.up * 220;
            if (!Player.Ground(probe, 250, out var ground) || Mathf.Abs(ground.y) > 3 || !Player.Clear(ground)) continue;
            var eye = ground + Vector3.up * 1.8f;
            if (!Physics.Raycast(eye, dir, out var hit, 100, Player.World, QueryTriggerInteraction.Ignore) ||
                hit.distance <= best || Mathf.Abs(hit.normal.y) > .1f) continue;
            // Reject poles and other narrow obstructions.
            var side = Vector3.Cross(Vector3.up, hit.normal) * 2;
            if (!SamePlane(hit, side) || !SamePlane(hit, -side)) continue;
            best = hit.distance;
            street = eye;
            forward = dir;
            wall = hit.point;
            normal = hit.normal;
        }
        if (best <= 10) return false;
        if (scenario != Scenario.rockets) return true;
        prefab = Resources.Load<Rocket>("Weapons/Rocket");
        return prefab;
    }

    static bool SamePlane(RaycastHit hit, Vector3 offset) =>
        Physics.Raycast(hit.point + offset + hit.normal, -hit.normal, out var other, 1.5f, Player.World,
            QueryTriggerInteraction.Ignore) && Vector3.Dot(other.normal, hit.normal) > .95f;

    void Launch(int index, Player player)
    {
        var aim = wall + Vector3.Cross(Vector3.up, normal) * ((index % 10 - 4.5f) * 3) + Vector3.up * (index / 10 * 3);
        var from = street + forward * 2;
        var shot = Instantiate(prefab, from, Quaternion.LookRotation(aim - from));
        shot.Shooter = player;
        shot.Fuse = Vector3.Distance(from, aim) - Rocket.Nose;
    }

    static void Capture(string path)
    {
        var image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        image.Apply();
        System.IO.File.WriteAllBytes(path, image.EncodeToPNG());
        Destroy(image);
    }

    bool Covered()
    {
        for (int y = 0; y <= 8; y++)
        for (int x = 0; x <= 8; x++)
        {
            var ray = view.ViewportPointToRay(new Vector3(x / 8f, y / 8f));
            if (!Physics.Raycast(ray, out var hit, 2, Player.World, QueryTriggerInteraction.Ignore)
                || Vector3.Dot(hit.normal, normal) < .99f
                || Mathf.Abs(Vector3.Dot(hit.point - wall, normal)) > .05f) return false;
        }
        return true;
    }

    int culled;
    void LateUpdate()
    {
        if (!view) return;
        if (scenario == Scenario.drive)
        {
            if (!car) return;
            view.fieldOfView = 70;
            view.transform.SetPositionAndRotation(car.position - roadDirection * 6 + Vector3.up * 2.3f,
                Quaternion.LookRotation(roadDirection - Vector3.up * .12f));
            return;
        }
        var position = street;
        var look = forward + Vector3.up * .12f;
        switch (scenario)
        {
            case Scenario.aerial:
                position = target + Quaternion.Euler(0, elapsed * 6, 0) * new Vector3(0, 320, -320);
                look = target - position;
                break;
            case Scenario.wall:
                position = wall + normal * .65f;
                look = -normal;
                break;
            case Scenario.street:
                position += forward * Mathf.Min(30, Vector3.Distance(street, wall) - 3) * (elapsed / 15);
                break;
            case Scenario.rubble:
                position = target - Quaternion.Euler(0, elapsed * 6, 0) * forward * (82 - elapsed * 3) + Vector3.up * 8;
                look = target - position;
                break;
        }
        view.fieldOfView = 70;
        view.transform.SetPositionAndRotation(position, Quaternion.LookRotation(look));
        if (wallTrial)
        {
            view.ResetCullingMatrix();
            if (Covered())
            {
                // Limit only the culling volume. Preserve the projection and depth range.
                view.cullingMatrix = Matrix4x4.Perspective(view.fieldOfView, view.aspect,
                    view.nearClipPlane, 2f) * view.worldToCameraMatrix;
                if (++culled == 1) Debug.Log("CITY wall occlusion active");
            }
        }
    }
}

