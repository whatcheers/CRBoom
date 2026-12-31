using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>Menu: Alliant Tower / Build Windows Game. Writes Build/CRBoom/CRBoom.exe, which runs without Unity.</summary>
    public static class GameBuilder
    {
        [MenuItem("Alliant Tower/Build Windows Game")]
        public static void Build() => BuildWindows("Build/CRBoom/CRBoom.exe");
        /// <summary>The unfinished story campaign, for tests only: the game people play stays as it is.</summary>
        public static void BuildStory() => BuildWindows("Build/CRBoomStory/CRBoom.exe");

        /// <summary>The digging test at Greene Square. The site only wakes up beside a file called dirt.txt, so the normal game never has it.</summary>
        public static void BuildDirt()
        {
            System.IO.Directory.CreateDirectory("Build/CRBoomDirt");
            System.IO.File.WriteAllText("Build/CRBoomDirt/dirt.txt", "Turns on the digging test at Greene Square.");
            BuildWindows("Build/CRBoomDirt/CRBoom.exe");
        }

        [MenuItem("Alliant Tower/Build Reduced Windows Preview")]
        public static void BuildReducedPreview() => BuildWindows("Build/CRBoomReduced/CRBoom.exe");

        static void BuildWindows(string exe)
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!Resources.Load<GameObject>("Weapons/Charge"))
            {
                CedarRally.EditorTools.WeaponSetup.BuildCharge();
                if (!Resources.Load<GameObject>("Weapons/Charge"))
                    throw new UnityEditor.Build.BuildFailedException("Missing Weapons/Charge after C4 setup");
            }
            ReducedSceneBuilder.Generate();
            bool ok = RealWindows.Build(exe, sourceScene: ReducedSceneBuilder.ScenePath);
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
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
