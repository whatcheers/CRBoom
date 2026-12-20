using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally.EditorTools
{
    [BuildCallbackVersion(3)]
    public sealed class NetworkBuild : IProcessSceneWithReport
    {
        public int callbackOrder => 100;
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (scene.name != "DowntownWalk") return;
            var root = new GameObject("Network build identity");
            SceneManager.MoveGameObjectToScene(root, scene);
            var identity = root.AddComponent<NetworkBootstrap>();
            T[] Sorted<T>() where T : Component => scene.GetRootGameObjects()
                .SelectMany(go => go.GetComponentsInChildren<T>(true))
                .OrderBy(item => CityManifestBuilder.Key(item), System.StringComparer.Ordinal).ToArray();
            identity.buildings = Sorted<AlliantTower.BreakableBuilding>();
            identity.graphs = Sorted<AlliantTower.StructureGraph>();
            identity.bridges = Sorted<AlliantTower.Skywalk>();
            var city = AssetDatabase.GetAssetDependencyHash(scene.path);
            foreach (var file in Directory.GetFiles("Assets/Resources/CityLife", "*.bytes").OrderBy(f => f, System.StringComparer.Ordinal))
                city.Append(File.ReadAllBytes(file));
            identity.city = city.ToString();
            if (report != null)
            {
                if (NetworkCarSpawns.Ready(scene)) NetworkCarSpawns.EnsureEight(scene);
                else Debug.LogWarning("CRNET reserve cars not added: call NetworkCarSpawns.Prepare before building for eight players");
                var manifest = CityManifestBuilder.Generate(scene, identity.city);
                var json = JsonUtility.ToJson(manifest);
                city.Append(json);
                identity.city = city.ToString();
                File.WriteAllText("Library/CityManifest.json", json);
                Debug.Log($"CRNET manifest {manifest.elements.Length} elements, hash {identity.city}");
            }
            var physics = new Hash128();
            foreach (var file in Directory.GetFiles("Assets/CarPhysics", "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(".meta")).OrderBy(f => f, System.StringComparer.Ordinal))
            {
                physics.Append(file);
                physics.Append(File.ReadAllBytes(file));
            }
            physics.Append(Time.fixedDeltaTime);
            identity.physics = physics.ToString();
        }

        public static void BuildProbe()
        {
            EditorTests.PlayerCommandChecks.Run();
            WorldStateCheck.Run();
            var hello = NetworkProtocol.Hello("game", "city", "physics");
            if (NetworkProtocol.Reject(hello, hello, 7, 8) != null ||
                NetworkProtocol.Reject(hello, hello, 8, 8) != "Session full" ||
                NetworkProtocol.Reject(hello, NetworkProtocol.Hello("game", "other", "physics"), 1, 8) != "City content mismatch" ||
                NetworkProtocol.Reject(hello, NetworkProtocol.Hello("game", "city", "other"), 1, 8) != "Vehicle physics mismatch" ||
                NetworkProtocol.Reject(hello, null, 1, 8) == null)
                throw new BuildFailedException("Connection approval checks failed");
            Debug.Log("CRNET preflight checks passed");
            NetworkCarSpawns.Prepare(AlliantTower.EditorTools.ReducedSceneBuilder.ScenePath);
            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new[] { AlliantTower.EditorTools.ReducedSceneBuilder.ScenePath },
                locationPathName = (System.Environment.GetEnvironmentVariable("CRNET_OUT") ?? "Build/NetworkProbe") + "/CRBoom.exe",
                options = BuildOptions.CleanBuildCache,
                target = BuildTarget.StandaloneWindows64
            });
            Debug.Log("CRNET build result " + result.summary.result);
            EditorApplication.Exit(result.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}


