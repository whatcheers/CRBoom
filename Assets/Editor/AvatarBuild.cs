using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using AlliantTower.EditorTools;

namespace CedarRally.EditorTools
{
    public static class AvatarBuild
    {
        public static void Install()
        {
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            var old = Object.FindObjectsByType<Player>(FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            var player = PlayerSetup.Build();
            var rig = player.GetComponentInChildren<Animator>();
            if (!rig || !rig.avatar || !rig.avatar.isValid || !rig.avatar.isHuman ||
                !player.GetComponentsInChildren<SkinnedMeshRenderer>().Any())
                throw new System.InvalidOperationException("Missing humanoid or skinned player mesh");
            player.transform.SetPositionAndRotation(old.transform.position, old.transform.rotation);
            var prefab = PrefabUtility.SaveAsPrefabAsset(player.gameObject, "Assets/Player/BlueSuitPlayer.prefab");
            if (!prefab) throw new System.InvalidOperationException("Could not save player prefab");
            player.fly = old.fly;
            player.chase = old.chase;
            player.keyboard = old.keyboard;
            if (!player.fly || !player.chase) throw new System.InvalidOperationException("Missing camera references");
            Object.DestroyImmediate(old.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new System.InvalidOperationException("Could not save downtown");
            AssetDatabase.SaveAssets();
            Debug.Log("BlueSuit installed in downtown");
        }

        // Exercise the original untrimmed scene independently of the release build.
        public static void BuildFullCheck()
        {
            var report = BuildPipeline.BuildPlayer(new[] { DowntownSceneBuilder.ScenePath },
                "Build/AvatarFull/CRBoom.exe", BuildTarget.StandaloneWindows64, BuildOptions.None);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new System.InvalidOperationException("Full scene build failed");
        }

        public static void Build()
        {
            Install();
            GameBuilder.Build();
        }
    }
}
