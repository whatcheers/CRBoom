using UnityEditor;
using UnityEditor.Build;

namespace AlliantTower.EditorTools
{
    public static class CityBenchmarkBuild
    {
        public static void Build()
        {
            bool previous = PlayerSettings.enableFrameTimingStats;
            try
            {
                PlayerSettings.enableFrameTimingStats = true;
                ReducedSceneBuilder.Generate();
                bool profile = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-rubbleDevelopment") >= 0;
                if (!RealWindows.Build("Build/Benchmark/CRBoom.exe", ReducedSceneBuilder.ScenePath,
                    profile ? BuildOptions.Development : BuildOptions.None))
                    throw new BuildFailedException("Benchmark player build failed");
            }
            finally
            {
                PlayerSettings.enableFrameTimingStats = previous;
            }
        }
    }
}
