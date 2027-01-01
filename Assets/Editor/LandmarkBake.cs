using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower.EditorTools
{
    // Leave the authoring scene untouched and ship dormant fracture geometry with the player.
    public sealed class LandmarkBake : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null) return;
            int count = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var building in root.GetComponentsInChildren<BreakableBuilding>(true))
                    if (building.core)
                    {
                        building.BakeLandmark();
                        count++;
                    }
                    else if (building.name == ParkingRamp3.Target) ParkingRamp3.Bake(building);
            Debug.Log($"Baked {count} destructible landmarks in {scene.name}");
        }
    }
}
