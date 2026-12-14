using UnityEditor;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Ensures CityLife shaders (CRBoom/CityLifeInstanced and CRBoom/CedarRiverWater) are backed by
    /// Material assets inside Assets/Resources/CityLife so Unity always compiles and includes them
    /// in standalone Windows builds.
    /// </summary>
    public static class CityLifeSetup
    {
        const string Folder = "Assets/Resources/CityLife";

        [MenuItem("Alliant Tower/Setup City Life Materials")]
        public static void Setup()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder("Assets/Resources", "CityLife");

            EnsureMaterial(Folder + "/CityLifeInstanced.mat", "CRBoom/CityLifeInstanced", true);
            EnsureMaterial(Folder + "/CityLifeFoliage.mat", "CRBoom/CityLifeFoliage", true);
            EnsureMaterial(Folder + "/CedarRiverWater.mat", "CRBoom/CedarRiverWater", false);

            // Also ensure Skybox/Procedural is referenced in Resources so AtmosphereController always finds it in standalone builds
            EnsureMaterial(Folder + "/ProceduralSkybox.mat", "Skybox/Procedural", false);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CityLifeSetup] Saved shader material assets in " + Folder);
        }

        static void EnsureMaterial(string path, string shaderName, bool instancing)
        {
            var sh = Shader.Find(shaderName);
            if (!sh) { Debug.LogError("[CityLifeSetup] Shader not found: " + shaderName); return; }
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat = new Material(sh) { enableInstancing = instancing };
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = sh;
                mat.enableInstancing = instancing;
                EditorUtility.SetDirty(mat);
            }
        }
    }
}
