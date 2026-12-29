using System;
using AlliantTower;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CedarRally.EditorTools
{
    public static class CarRadioCheck
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        public static void ConfigureMusicImports()
        {
            int updated = 0;
            foreach (string file in GameMusic.TrackFiles)
            {
                string path = $"Assets/Resources/Music/{file}.mp3";
                var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                Require(importer != null, $"Missing AudioImporter for {path}");

                var settings = importer.defaultSampleSettings;
                bool dirty = false;

                if (settings.loadType != AudioClipLoadType.CompressedInMemory)
                {
                    settings.loadType = AudioClipLoadType.CompressedInMemory;
                    dirty = true;
                }
                if (settings.compressionFormat != AudioCompressionFormat.Vorbis)
                {
                    settings.compressionFormat = AudioCompressionFormat.Vorbis;
                    dirty = true;
                }
                if (Mathf.Abs(settings.quality - 0.6f) > 0.001f)
                {
                    settings.quality = 0.6f;
                    dirty = true;
                }
                if (settings.preloadAudioData)
                {
                    settings.preloadAudioData = false;
                    dirty = true;
                }
                if (!importer.loadInBackground)
                {
                    importer.loadInBackground = true;
                    dirty = true;
                }

                if (dirty)
                {
                    importer.defaultSampleSettings = settings;
                    importer.SaveAndReimport();
                    updated++;
                }
            }
            Debug.Log($"CarRadioCheck: configured imports (updated {updated}/{GameMusic.TrackFiles.Length})");
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run in batchmode only.");

            ConfigureMusicImports();

            // 1. Verify all tracks load from Resources/Music with valid duration.
            string[] files = GameMusic.TrackFiles;
            Require(files.Length == 19, $"Expected 19 tracks, got {files.Length}");
            foreach (string file in files)
            {
                var clip = Resources.Load<AudioClip>("Music/" + file);
                Require(clip != null, $"Failed to load Music/{file}");
                Require(clip.length > 10f, $"Track {file} too short: {clip.length:F2}s");
            }
            Debug.Log($"CarRadioCheck: all {files.Length} clips loaded and valid");

            // 2. Ring buffer fractional delay math test.
            var ring = new RadioRingBuffer();
            const int n = 2048;
            var input = new float[n * 2];
            input[100 * 2] = 1f;
            input[100 * 2 + 1] = 1f;
            ring.Write(input, 2);
            int w = ring.WritePos;
            float exact = ring.ReadInterpolated(w, n - 100f);
            Require(Mathf.Abs(exact - 1f) < 1e-4f, $"Ring buffer exact impulse mismatch: {exact}");
            float half = ring.ReadInterpolated(w, n - 100.5f);
            Require(Mathf.Abs(half - 0.5f) < 1e-4f, $"Ring buffer fractional interp mismatch: {half}");
            float zero = ring.ReadInterpolated(w, 50f);
            Require(Mathf.Abs(zero) < 1e-5f, $"Ring buffer unexpected signal: {zero}");
            Require(!float.IsNaN(exact) && !float.IsNaN(half) && !float.IsNaN(zero), "Ring buffer returned NaN");
            Debug.Log("CarRadioCheck: ring buffer math OK");

            // 3. Shared BlastPaths.Trace tests with mock car collider + brick building wall.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var carGo = new GameObject("MockRallyCar");
            carGo.layer = 0;
            var carCol = carGo.AddComponent<BoxCollider>();
            Vector3 bounds = new Vector3(1.76f, 1.40f, 4.35f);
            carCol.center = new Vector3(0f, bounds.y * 0.5f, 0f);
            carCol.size = bounds;

            var wall = new GameObject("Brick").AddComponent<BoxCollider>();
            wall.size = new Vector3(1f, 40f, 80f);
            wall.transform.position = new Vector3(20.5f, 0f, 15f);
            Physics.SyncTransforms();

            var echoes = new BlastPaths.Echo[CarRadioAcoustics.Reflections];

            // Chase view: unobstructed direct sound, valid side-wall echo.
            Vector3 chasePos = new Vector3(0f, 2.15f, -6.2f);
            float wetChase = CarRadioAcoustics.TraceForCar(carGo.transform, bounds, chasePos, echoes, out int countChase, out float obChase, out bool cabinChase, false);
            Require(!cabinChase, "Chase view misclassified as cabin");
            Require(obChase == 0f, $"Mock car self-occluded chase view: ob={obChase}");
            Require(countChase >= 1 && wetChase > 0f, $"Expected brick wall echo in chase view: count={countChase}, wet={wetChase}");
            float probeDirect = Vector3.Distance(CarRadioAcoustics.ProbePosition(carGo.transform, bounds), chasePos);
            float delayMs = (echoes[0].distance - probeDirect) * 1000f / CarRadioAcoustics.SpeedOfSound;
            Require(delayMs > 0f && delayMs < 2000f, $"Unexpected chase echo delay: {delayMs:F2} ms");
            Require(Mathf.Abs(echoes[0].cutoff - 4900f) < 100f, $"Expected brick cutoff ~4900 Hz, got {echoes[0].cutoff}");
            float openCutoff = CarRadioAcoustics.ComputeDirectCutoff(14500f, obChase, Vector3.Distance(CarRadioAcoustics.SpeakerPosition(carGo.transform, bounds), chasePos));
            Debug.Log($"CarRadioCheck chase: count={countChase} delay={delayMs:F2}ms wet={wetChase:F3} cutoff={echoes[0].cutoff:F0}Hz openLPF={openCutoff:F0}Hz");

            // Cockpit view: 0 obstruction and classified as in-cabin.
            Vector3 cockpitPos = new Vector3(0f, 1.25f, 0.1f);
            CarRadioAcoustics.TraceForCar(carGo.transform, bounds, cockpitPos, echoes, out int countCockpit, out float obCockpit, out bool cabinCockpit, true);
            Require(cabinCockpit, "Cockpit view not classified as cabin");
            Require(obCockpit == 0f, $"Cockpit view obstructed: ob={obCockpit}");
            Debug.Log($"CarRadioCheck cockpit: count={countCockpit} ob={obCockpit}");

            // Obstructed chase view: wall placed directly between car and chase camera.
            wall.transform.SetPositionAndRotation(new Vector3(0f, 10f, -3f), Quaternion.Euler(0f, 90f, 0f));
            Physics.SyncTransforms();
            CarRadioAcoustics.TraceForCar(carGo.transform, bounds, chasePos, echoes, out _, out float obBlocked, out _, false);
            Require(obBlocked > 0f, "Blocking wall failed to obstruct direct radio sound");
            float blockedCutoff = CarRadioAcoustics.ComputeDirectCutoff(14500f, obBlocked, Vector3.Distance(CarRadioAcoustics.SpeakerPosition(carGo.transform, bounds), chasePos));
            Require(blockedCutoff < openCutoff, $"Expected lower LPF cutoff when blocked ({blockedCutoff:F0} >= {openCutoff:F0})");
            Debug.Log($"CarRadioCheck obstructed: ob={obBlocked:F2} blockedLPF={blockedCutoff:F0}Hz");

            Debug.Log("CarRadioCheck PASS");
        }
    }
}
