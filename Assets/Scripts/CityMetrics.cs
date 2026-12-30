using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using Stopwatch = System.Diagnostics.Stopwatch;

// Buffer value types during the run. Format and write only after the last sample.
public class CityMetrics
{
    public enum Callback { AudiE2, CarRam, CityLifeManager, DebrisManager, FlockCameras, Pack3FlavorManager, PlayerRagdoll, RallyCar, RiverPhysics, CamBotCrush, CamBotLaser, CamBotRig, Thrown, TallLoad, BombJeep, StoryDrive, NetworkVehicle }
    static readonly long[] callbackTicks = new long[Enum.GetNames(typeof(Callback)).Length];
    static bool measuringCallbacks;
#if DEVELOPMENT_BUILD
    public enum DebrisSection { AdvanceFlights, SettleFar, Trim, CheckSupports, FreezeResting }
    static readonly long[] debrisTicks = new long[Enum.GetNames(typeof(DebrisSection)).Length];
    static readonly int[] debrisCalls = new int[debrisTicks.Length];
    static bool inDebrisFixedUpdate;
    static int currentSection = -1;

    // Main thread only. Exclude nested work (Trim can call FreezeResting).
    public readonly struct DebrisTimer : IDisposable
    {
        readonly int section, parent;
        readonly long start;

        public DebrisTimer(DebrisSection section)
        {
            this.section = (int)section;
            parent = currentSection;
            start = inDebrisFixedUpdate ? Stopwatch.GetTimestamp() : 0;
            if (start != 0) currentSection = this.section;
        }

        public void Dispose()
        {
            if (start == 0) return;
            long elapsed = Stopwatch.GetTimestamp() - start;
            debrisTicks[section] += elapsed;
            debrisCalls[section]++;
            if (parent >= 0) debrisTicks[parent] -= elapsed;
            currentSection = parent;
        }
    }
#endif

    public readonly struct CallbackTimer : IDisposable
    {
        readonly Callback callback;
        readonly long start;

        public CallbackTimer(Callback callback)
        {
            this.callback = callback;
            start = measuringCallbacks ? Stopwatch.GetTimestamp() : 0;
#if DEVELOPMENT_BUILD
            if (callback == Callback.DebrisManager) inDebrisFixedUpdate = measuringCallbacks;
#endif
        }

        public void Dispose()
        {
            if (start != 0) callbackTicks[(int)callback] += Stopwatch.GetTimestamp() - start;
#if DEVELOPMENT_BUILD
            if (callback == Callback.DebrisManager) inDebrisFixedUpdate = false;
#endif
        }
    }

    struct Row
    {
        public double frame, cpu, gpu;
        public long? draws, triangles, ram;
        public double? physics;
        public int? visible, bodies;
    }

    readonly List<Row> rows = new List<Row>(16384);
    readonly FrameTiming[] timing = new FrameTiming[1];
    ProfilerRecorder draws, triangles, ram;
    PlayerLoopSystem originalLoop;
    bool timingPhysics;
    long physicsStart, physicsTicks;
    string path;
    bool capture;
    ulong lastTimestamp;
    RubbleProfile profile;

    public void Begin()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-cityCsv");
        if (index < 0 || index + 1 >= args.Length)
            throw new ArgumentException("Expected -cityCsv followed by an output path");
        path = Path.GetFullPath(args[index + 1]);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        rows.Clear();
        draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        ram = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "System Used Memory");
        physicsTicks = 0;
        if (Array.IndexOf(args, "-rubbleProfile") >= 0) profile = new RubbleProfile();
        timingPhysics = InstallPhysicsTimer();
        if (profile != null && !timingPhysics) throw new InvalidOperationException("Missing physics loop");
        capture = FrameTimingManager.IsFeatureEnabled();
        lastTimestamp = 0;
        if (capture) FrameTimingManager.CaptureFrameTimings();
        Debug.Log("CITY SAMPLE " + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    struct BeforePhysics { }
    struct AfterPhysics { }

    bool InstallPhysicsTimer()
    {
        originalLoop = PlayerLoop.GetCurrentPlayerLoop();
        var loop = originalLoop;
        var phases = (PlayerLoopSystem[])loop.subSystemList.Clone();
        loop.subSystemList = phases;
        int phase = Array.FindIndex(phases, p => p.type == typeof(FixedUpdate));
        if (phase < 0 || phases[phase].subSystemList == null) return false;
        var steps = new List<PlayerLoopSystem>(phases[phase].subSystemList);
        int index = steps.FindIndex(s => s.type == typeof(FixedUpdate.PhysicsFixedUpdate));
        if (index < 0) return false;
        steps.Insert(index, new PlayerLoopSystem {
            type = typeof(BeforePhysics), updateDelegate = () => physicsStart = Stopwatch.GetTimestamp()
        });
        steps.Insert(index + 2, new PlayerLoopSystem {
            type = typeof(AfterPhysics), updateDelegate = () => physicsTicks += Stopwatch.GetTimestamp() - physicsStart
        });
        phases[phase].subSystemList = steps.ToArray();
        profile?.Install(phases);
        PlayerLoop.SetPlayerLoop(loop);
        return true;
    }

    static long? Read(ProfilerRecorder counter) =>
        counter.Valid && counter.Count > 0 ? counter.LastValue : (long?)null;

    public void Sample()
    {
        var row = new Row {
            frame = Time.unscaledDeltaTime * 1000.0,
            draws = Read(draws), triangles = Read(triangles), ram = Read(ram)
        };
        // Sum all 3D physics steps between samples, including frames with no step.
        if (timingPhysics) row.physics = physicsTicks * 1000.0 / Stopwatch.Frequency;
        physicsTicks = 0;
        // FrameTimingManager returns delayed results. Never repeat a stale sample.
        if (capture)
        {
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) > 0 &&
                timing[0].frameStartTimestamp > lastTimestamp)
            {
                lastTimestamp = timing[0].frameStartTimestamp;
                row.cpu = timing[0].cpuFrameTime;
                row.gpu = timing[0].gpuFrameTime;
            }
        }
        profile?.Sample(row.cpu > 0 ? timing[0] : default);
        rows.Add(row);
    }

    static string Positive(double value) =>
        value > 0 && !double.IsInfinity(value) ? value.ToString("R", CultureInfo.InvariantCulture) : "";

    public void Finish()
    {
        Debug.Log("CITY END " + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (timingPhysics) PlayerLoop.SetPlayerLoop(originalLoop);
        draws.Dispose();
        triangles.Dispose();
        ram.Dispose();
        profile?.Finish(Path.ChangeExtension(path, ".profile.csv"));
        // Final snapshot only. Scene scans would distort the measured frame times.
        if (rows.Count > 0)
        {
            int visible = 0, awake = 0;
            foreach (var renderer in UnityEngine.Object.FindObjectsByType<Renderer>())
                if (renderer.isVisible) visible++;
            foreach (var body in UnityEngine.Object.FindObjectsByType<Rigidbody>())
                if (!body.isKinematic && !body.IsSleeping()) awake++;
            var last = rows[rows.Count - 1];
            last.visible = visible;
            last.bodies = awake;
            rows[rows.Count - 1] = last;
            Debug.Log($"CITY final snapshot only visible renderers={visible} awake dynamic bodies={awake}");
        }
        using var file = new StreamWriter(path);
        file.WriteLine("frame,frame_ms,cpu_ms,gpu_ms,draw_calls,triangles,visible_objects,physics_ms,active_bodies,ram_bytes,vram_bytes");
        int frame = 0;
        foreach (var r in rows)
        {
            file.WriteLine(FormattableString.Invariant($"{++frame},{r.frame:R},{Positive(r.cpu)},{Positive(r.gpu)},{r.draws},{r.triangles},{r.visible},{r.physics:R},{r.bodies},{r.ram},"));
        }
    }

    // Elapsed main-thread spans include blocking and native calls. They are not
    // additive with render-thread or GPU measurements. The benchmark samples
    // from a coroutine, so the late/render phases belong to the preceding frame.
    sealed class RubbleProfile
    {
        struct BeforeSpan { }
        struct AfterSpan { }
        sealed class Span
        {
            public readonly Type phase;
            public bool installed;
            public long start, ticks;
            public int calls;
            public Span(Type phase) => this.phase = phase;
            public void Begin() => start = Stopwatch.GetTimestamp();
            public void End() { ticks += Stopwatch.GetTimestamp() - start; calls++; }
        }

        readonly Span[] spans = {
            new Span(typeof(FixedUpdate.ScriptRunBehaviourFixedUpdate)),
            new Span(typeof(Update.ScriptRunBehaviourUpdate)),
            new Span(typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate)),
            new Span(typeof(PostLateUpdate.UpdateAllRenderers)),
            new Span(typeof(PostLateUpdate.FinishFrameRendering)),
            new Span(typeof(PostLateUpdate.PresentAfterDraw))
        };
        readonly List<ProfilerRecorder> counters = new List<ProfilerRecorder>();
        readonly List<ProfilerRecorder> renderMarkers = new List<ProfilerRecorder>();
        readonly List<string> columns = new List<string> {
            "fixed_steps", "reported_headers", "reported_pairs",
            "delayed_main_ms", "delayed_render_thread_ms", "delayed_present_wait_ms"
        };
        readonly List<double?> data = new List<double?>(262144);
        Physics.ContactEventDelegate contacts;
        long headers, pairs;

        public void Install(PlayerLoopSystem[] phases)
        {
            foreach (var span in spans)
            {
                columns.Add(span.phase.Name + "_ms");
                for (int i = 0; i < phases.Length; i++)
                {
                    if (phases[i].subSystemList == null) continue;
                    var steps = new List<PlayerLoopSystem>(phases[i].subSystemList);
                    int index = steps.FindIndex(s => s.type == span.phase);
                    if (index < 0) continue;
                    steps.Insert(index, new PlayerLoopSystem { type = typeof(BeforeSpan), updateDelegate = span.Begin });
                    steps.Insert(index + 2, new PlayerLoopSystem { type = typeof(AfterSpan), updateDelegate = span.End });
                    phases[i].subSystemList = steps.ToArray();
                    span.installed = true;
                    break;
                }
            }
            var markerNames = new List<string>();
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (var handle in handles)
            {
                var desc = ProfilerRecorderHandle.GetDescription(handle);
                // Development player markers. Draw work can run across workers,
                // so summed marker durations are not elapsed frame time.
                switch (desc.Name)
                {
                    case "Camera.Render":
                    case "Render.OpaqueGeometry":
                    case "Render.TransparentGeometry":
                    case "BatchRenderer.Flush":
                    case "BatchRenderer.RenderSingle":
                    case "Batch.DrawStatic":
                    case "Batch.DrawInstanced":
                    case "ScriptableRenderContextSubmit":
                    case "RenderLoop.ScheduleDraw":
                    case "RenderLoop.Draw":
                    case "RenderLoop.DrawSRPBatcher":
                    case "Gfx.WaitForRenderThread":
                    case "Gfx.WaitForGfxCommandWriteSpace":
                    case "Gfx.WaitForGfxCommandsFromMainThread":
                    case "Gfx.WaitForPresentOnGfxThread":
                        if (!markerNames.Contains(desc.Name + "_ms"))
                        {
                            markerNames.Add(desc.Name + "_ms");
                            renderMarkers.Add(ProfilerRecorder.StartNew(desc.Category, desc.Name));
                        }
                        continue;
                }
                if (!desc.Category.Equals(ProfilerCategory.Physics)) continue;
                string name = desc.Name;
                if (name.IndexOf("pair", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("contact", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if ((desc.Flags & Unity.Profiling.LowLevel.MarkerFlags.Counter) == 0) continue;
                columns.Add(name.Replace(',', '_'));
                counters.Add(ProfilerRecorder.StartNew(desc.Category, name));
            }
            columns.AddRange(markerNames);
            foreach (string name in Enum.GetNames(typeof(Callback))) columns.Add("callback_" + name + "_ms");
#if DEVELOPMENT_BUILD
            foreach (string name in Enum.GetNames(typeof(DebrisSection)))
            {
                columns.Add("dm" + name + "Ms");
                columns.Add("dm" + name + "Calls");
            }
            Array.Clear(debrisTicks, 0, debrisTicks.Length);
            Array.Clear(debrisCalls, 0, debrisCalls.Length);
#endif
            Array.Clear(callbackTicks, 0, callbackTicks.Length);
            measuringCallbacks = true;
            // Observe existing contact reports only. Counts include exits and
            // repeat across steps. Do not enable extra contacts on colliders.
            contacts = (scene, reports) => {
                headers += reports.Length;
                for (int i = 0; i < reports.Length; i++) pairs += reports[i].pairCount;
            };
            Physics.ContactEvent += contacts;
        }

        public void Sample(FrameTiming timing)
        {
            data.Add(spans[0].installed ? spans[0].calls : (double?)null);
            data.Add(headers);
            data.Add(pairs);
            headers = pairs = 0;
            data.Add(timing.cpuMainThreadFrameTime > 0 ? timing.cpuMainThreadFrameTime : (double?)null);
            data.Add(timing.cpuRenderThreadFrameTime > 0 ? timing.cpuRenderThreadFrameTime : (double?)null);
            data.Add(timing.cpuMainThreadFrameTime > 0 ? timing.cpuMainThreadPresentWaitTime : (double?)null);
            foreach (var span in spans)
            {
                data.Add(span.installed && (span.calls > 0 || span == spans[0])
                    ? span.ticks * 1000.0 / Stopwatch.Frequency : (double?)null);
                span.ticks = span.calls = 0;
            }
            foreach (var counter in counters) data.Add(Read(counter));
            foreach (var marker in renderMarkers) data.Add(Read(marker) / 1e6);
            foreach (long ticks in callbackTicks) data.Add(ticks * 1000.0 / Stopwatch.Frequency);
#if DEVELOPMENT_BUILD
            for (int i = 0; i < debrisTicks.Length; i++)
            {
                data.Add(debrisTicks[i] * 1000.0 / Stopwatch.Frequency);
                data.Add(debrisCalls[i]);
                debrisTicks[i] = debrisCalls[i] = 0;
            }
#endif
            Array.Clear(callbackTicks, 0, callbackTicks.Length);
        }

        public void Finish(string output)
        {
            measuringCallbacks = false;
            Physics.ContactEvent -= contacts;
            foreach (var counter in counters) counter.Dispose();
            foreach (var marker in renderMarkers) marker.Dispose();
            using var file = new StreamWriter(output);
            file.WriteLine("frame," + string.Join(",", columns));
            for (int i = 0; i < data.Count; i += columns.Count)
            {
                file.Write(1 + i / columns.Count);
                for (int j = 0; j < columns.Count; j++)
                {
                    file.Write(',');
                    file.Write(data[i+j]?.ToString("R", CultureInfo.InvariantCulture));
                }
                file.WriteLine();
            }
        }
    }
}
