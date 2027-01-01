using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CedarRally;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower
{
    // Frame times without a window: -batchmode -tileFps. Draws 4K frames into a texture and reads a pixel back, so the graphics card's time counts.
    // Every place is timed twice each: as it is, with far neighbourhoods drawn too, and with them but without what stands on the Southwest tile (F9).
    // With a folder after -tileFps it also saves the first two as pictures.
    public sealed class TileFps : MonoBehaviour
    {
        const int Headings = 6, Warm = 8, Timed = 24;
        static readonly (string name, float x, float z, float up)[] Places =
        {
            ("Greene Square", 363, 150, 0), ("downtown street", -20, 60, 0), ("downtown air", -20, 60, 90),
            ("West 1st Avenue", -1300, -450, 0), ("West air", -1609, 0, 90),
            ("F9 stadium", -1567, -992, 0), ("F9 middle", -1609, -1609, 0), ("F9 air", -1609, -1609, 90),
            ("F9 border with downtown side", -1000, -954, 0),
        };
        int renders;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Environment.GetCommandLineArgs().Contains("-tileFps")) new GameObject("Tile FPS").AddComponent<TileFps>();
        }

        IEnumerator Start()
        {
            Application.runInBackground = true; GameMenu.Show(false); QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            yield return new WaitForSecondsRealtime(4);
            var player = Player.Instance; player.keyboard = false;
            var cam = Camera.main; var target = new RenderTexture(3840, 2160, 24); cam.targetTexture = target;
            var pixel = new Texture2D(1, 1, TextureFormat.RGB24, false);
            Action<ScriptableRenderContext, Camera> count = (_, c) => { if (c == cam) renders++; };
            Camera.CameraCallback old = c => { if (c == cam) renders++; };
            RenderPipelineManager.endCameraRendering += count; Camera.onPostRender += old;
            float h = PlayableArea.HalfTile; var tile = Rect.MinMaxRect(-3 * h, -3 * h, -h, -h);
            Debug.Log($"TILEFPS {SystemInfo.graphicsDeviceName} quality {GraphicsPreset.Current} {target.width}x{target.height}");
            var saved = new HashSet<(string, int, int)>(); var args = Environment.GetCommandLineArgs(); int at = Array.IndexOf(args, "-tileFps") + 1;
            string folder = at < args.Length && !args[at].StartsWith("-") ? args[at] : null;
            foreach (var p in Places)
            {
                bool went = player.TryTeleportTo(new Vector3(p.x, 0, p.z), 0, nearLandmark: true);
                yield return new WaitForSecondsRealtime(3);     // pictures stream in
                var eye = player.Position + Vector3.up * (1.7f + p.up);
                Renderer[] On(Rect where) => FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.enabled && where.Contains(new Vector2(r.bounds.center.x, r.bounds.center.z)) && r.bounds.size.x < 2 * h + 50).ToArray();
                Renderer[] there = On(tile);
                var times = new[] { new List<double>(), new List<double>(), new List<double>() }; renders = 0; int frames = 0;
                foreach (int hidden in new[] { 0, 1, 2, 2, 1, 0 })
                {
                    foreach (var r in there) if (r) r.enabled = hidden < 2;
                    CityBlockBatch.Limited = hidden == 0;
                    for (int turn = 0; turn < Headings; turn++)
                        for (int i = 0; i < Warm + Timed; i++)
                        {
                            var clock = System.Diagnostics.Stopwatch.StartNew();
                            yield return null;
                            cam.transform.SetPositionAndRotation(eye, Quaternion.Euler(p.up > 0 ? 25 : 0, turn * 360f / Headings, 0));
                            cam.Render(); frames++;
                            var before = RenderTexture.active; RenderTexture.active = target;
                            pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false); RenderTexture.active = before;
                            if (i == Warm && hidden < 2 && folder != null && saved.Add((p.name, turn, hidden))) { Save(target, $"{folder}/{p.name}-{turn}-{(hidden == 0 ? "limit" : "all")}.png"); continue; }
                            if (i >= Warm) times[hidden].Add(clock.Elapsed.TotalMilliseconds);
                        }
                }
                Debug.Log(FormattableString.Invariant($"TILEFPS {p.name} went={went} at={player.Position.x:F0},{player.Position.z:F0} F9 objects={there.Length} renders={(float)renders / frames:F2} | as it is {Line(times[0])} | far drawn too {Line(times[1])} | far drawn too, without F9 {Line(times[2])}"));
            }
            RenderPipelineManager.endCameraRendering -= count; Camera.onPostRender -= old;
            Debug.Log("TILEFPS COMPLETE"); Application.Quit(0);
        }

        static void Save(RenderTexture from, string file)
        {
            var before = RenderTexture.active; RenderTexture.active = from;
            var t = new Texture2D(from.width, from.height, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, from.width, from.height), 0, 0, false);
            RenderTexture.active = before; System.IO.File.WriteAllBytes(file, t.EncodeToPNG()); Destroy(t);
        }

        static string Line(List<double> ms)
        {
            double mean = ms.Average(); var s = ms.OrderBy(x => x).ToArray();
            return FormattableString.Invariant($"fps={1000 / mean:F1} ms={mean:F2} p95={s[(int)(s.Length * .95)]:F2}");
        }
    }
}
