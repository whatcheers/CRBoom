using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower.EditorTools
{
    /// <summary>Builds the game with real windows and rooms downtown (RealRooms) and a street reflection in their glass.</summary>
    public static class RealWindows
    {
        const float ProbeCell = 200;

        static bool HasWindows(MeshRenderer r) => r && r.sharedMaterials.Any(m => m && (m.name.StartsWith("Facade_") || m.name.StartsWith("Detailed_Glass")));

        /// <summary>The downtown buildings. The outer tiles have no wall coordinates to line rooms up with.</summary>
        static BreakableBuilding[] Downtown() => Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Exclude)
            .Where(b => b.name != "Cedar Rapids City Hall" && b.name != "U.S. District Court Northern District of Iowa" && b.transform.root.name.StartsWith("downtown_cedar_rapids") && (HasWindows(b.GetComponent<MeshRenderer>()) || HasWindows(b.details))).ToArray();

        /// <summary>Opens the windows of every downtown building and the tower, and adds the street reflections for their glass.</summary>
        static void Apply(BreakableBuilding[] chosen)
        {
            var root = new GameObject("Window reflections").AddComponent<WindowReflections>();
            root.probes = chosen.Select(b => b.GetComponent<MeshRenderer>().bounds.center)
                .GroupBy(c => new Vector2Int(Mathf.FloorToInt(c.x / ProbeCell), Mathf.FloorToInt(c.z / ProbeCell)))
                .Select(g => Probe(g.Key, root.transform)).Where(p => p).ToArray();
            Debug.Log($"Real windows: {chosen.Length} buildings, {root.probes.Length} reflection spots");
            RealRooms.Apply(chosen, root.transform);
            RealRooms.ApplyTower(root.transform);
        }

        // Over the street nearest the middle of this part of town
        static ReflectionProbe Probe(Vector2Int cell, Transform parent)
        {
            var mid = new Vector3((cell.x + .5f) * ProbeCell, 0, (cell.y + .5f) * ProbeCell);
            Vector3? street = null;
            float best = float.MaxValue;
            for (float x = -ProbeCell / 2; x <= ProbeCell / 2; x += 5)
                for (float z = -ProbeCell / 2; z <= ProbeCell / 2; z += 5)
                {
                    float d = x * x + z * z;
                    if (d >= best || !Physics.Raycast(mid + new Vector3(x, 250, z), Vector3.down, out var hit, 400)) continue;
                    if (hit.collider.name == "Roads") { best = d; street = hit.point + Vector3.up * 7; }
                }
            if (street == null) { Debug.LogWarning("No street for a reflection at " + mid); return null; }
            var go = new GameObject($"Reflection {cell.x} {cell.y}");
            go.transform.SetParent(parent);
            go.transform.position = street.Value;
            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = 256;
            probe.hdr = true;
            probe.boxProjection = true;
            probe.nearClipPlane = .3f; probe.farClipPlane = 1500;
            probe.shadowDistance = 80;
            probe.blendDistance = 40;
            probe.center = new Vector3(mid.x, street.Value.y + 45, mid.z) - street.Value;
            probe.size = new Vector3(ProbeCell + 100, 120, ProbeCell + 100);      // past the edge, for buildings that straddle it
            return probe;
        }

        /// <summary>
        /// Texture streaming picks a size from how large the texture lies on each mesh. Imported models know that. Meshes made
        /// by script say 1 until they are measured, and their walls would stay blurred.
        /// </summary>
        static void MeasureTextures()
        {
            int measured = 0, total = 0;
            var seen = new HashSet<Mesh>();
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include))
            {
                if (!r.TryGetComponent(out MeshFilter f) || !f.sharedMesh || !seen.Add(f.sharedMesh)) continue;
                if (!r.sharedMaterials.Any(m => m && m.name.StartsWith("Facade_"))) continue;
                total++;
                if (!Mathf.Approximately(f.sharedMesh.GetUVDistributionMetric(0), 1)) continue;
                f.sharedMesh.RecalculateUVDistributionMetric(0);
                EditorUtility.SetDirty(f.sharedMesh);
                measured++;
            }
            if (measured > 0) AssetDatabase.SaveAssets();
            var values = seen.Where(m => m).Select(m => m.GetUVDistributionMetric(0)).OrderBy(x => x).ToArray();
            Debug.Log($"Texture streaming: {total} facade meshes, {measured} measured now, middle value {values[values.Length / 2]:F0}");
        }

        /// <summary>Builds the game with real windows. They go on a copy, so the saved scene keeps its painted ones.</summary>
        public static bool Build(string exe, string sourceScene = DowntownSceneBuilder.ScenePath, BuildOptions options = BuildOptions.None)
        {
            var scene = EditorSceneManager.OpenScene(sourceScene);
            Physics.SyncTransforms();
            // Same scene name, because some scripts look for it
            const string temp = RealRooms.Folder + "/DowntownWalk.unity";
            CedarRally.EditorTools.NetworkCarSpawns.Prepare(sourceScene, temp);    // eight cars, one per player
            Apply(Downtown());
            MeasureTextures();
            EditorSceneManager.SaveScene(scene, temp, true);
            try
            {
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { temp }, locationPathName = exe, target = BuildTarget.StandaloneWindows64, targetGroup = BuildTargetGroup.Standalone, options = options });
                Debug.Log($"Game build {report.summary.result}: {report.summary.totalErrors} errors, {report.summary.totalSize >> 20} MB, {report.summary.outputPath}");
                return report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
            }
            finally
            {
                AssetDatabase.DeleteAsset(temp);
                EditorSceneManager.OpenScene(sourceScene);                         // drops the changes
            }
        }

        [MenuItem("Alliant Tower/Build Real Rooms Test")]
        public static void BuildRoomsTest()
        {
            bool ok = Build("Build/RoomTest/CRBoom.exe");
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>Batch: makes the rooms and checks them without building the game.</summary>
        public static void CheckRooms()
        {
            EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            Physics.SyncTransforms();
            var chosen = Downtown();
            var before = new Dictionary<Renderer, Mesh>();
            foreach (var b in chosen)
            {
                before[b.GetComponent<MeshRenderer>()] = b.GetComponent<MeshFilter>().sharedMesh;
                if (b.details) before[b.details] = b.details.GetComponent<MeshFilter>().sharedMesh;
            }
            Apply(chosen);
            RealRooms.Check(chosen, before);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}
