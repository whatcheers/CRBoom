using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>Menu: Alliant Tower / Build Windows Game. Writes Build/CRBoom/CRBoom.exe, which runs without Unity.</summary>
    public static class GameBuilder
    {
        [MenuItem("Alliant Tower/Build Windows Game")]
        public static void Build()
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { DowntownSceneBuilder.ScenePath },
                locationPathName = "Build/CRBoom/CRBoom.exe",
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone
            });
            Debug.Log($"Game build {report.summary.result}: {report.summary.totalErrors} errors, {report.summary.totalSize >> 20} MB, {report.summary.outputPath}");
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>Batch entry point: sets up tile materials, refreshes city tiles in DowntownWalk.unity, and builds Windows exe.</summary>
        public static void BatchRefreshAndBuild()
        {
            DowntownWalkSetup.Setup();
            EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath, OpenSceneMode.Single);
            DowntownSceneBuilder.RefreshTilesInOpenScene();
            Build();
        }
    }
}
