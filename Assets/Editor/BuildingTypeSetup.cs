using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>Makes Resources/BuildingTypes.asset and tells every building in the city what type it is, by its walls, height and size.</summary>
    public static class BuildingTypeSetup
    {
        const string Path = "Assets/Resources/BuildingTypes.asset";

        /// <summary>Makes the settings if there are none. What somebody tuned by hand stays.</summary>
        public static void Ensure()
        {
            if (AssetDatabase.LoadAssetAtPath<BuildingTypes>(Path)) return;
            var concrete = AssetDatabase.LoadAssetAtPath<Material>("Assets/Generated/BrokenWall.mat");
            var pad = AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Sidewalks.mat");
            Material Broken(string name, Color color)
            {
                var m = new Material(concrete) { color = color };
                AssetDatabase.CreateAsset(m, $"Assets/Generated/{name}.mat");
                return m;
            }
            var wood = Broken("BrokenWood", new Color(.6f, .52f, .42f));
            var brick = Broken("BrokenBrick", new Color(.5f, .37f, .32f));
            var all = ScriptableObject.CreateInstance<BuildingTypes>();
            all.types = new[]
            {
                new BuildingTypes.Settings { name = "Frame (offices, landmarks)", broken = concrete, pad = pad },
                new BuildingTypes.Settings { name = "House (wood)", broken = wood, pad = pad, column = 150, slab = 180, storeyFails = .25f, crushResistance = .7f },
                new BuildingTypes.Settings { name = "Brick", broken = brick, pad = pad },
                new BuildingTypes.Settings { name = "Shed (light steel)", broken = concrete, pad = pad, column = 200, slab = 200, storeyFails = .28f, crushResistance = .8f },
                new BuildingTypes.Settings { name = "Mill (large pieces)", broken = concrete, pad = pad, maxPieces = 900 }
            };
            AssetDatabase.CreateAsset(all, Path);
            AssetDatabase.SaveAssets();
        }

        internal static void Sort(BreakableBuilding b)
        {
            if (b.type == BuildingType.Mill) return;                              // set by hand where it is built
            b.type = TypeOf(b);
            EditorUtility.SetDirty(b);
        }

        static BuildingType TypeOf(BreakableBuilding b)
        {
            var looks = b.GetComponent<MeshRenderer>().sharedMaterials.Where(m => m).Select(m => m.name).ToArray();
            if (b.core || looks.Any(n => n.StartsWith("Hero"))) return BuildingType.Frame;
            float high = b.GetComponent<MeshRenderer>().bounds.max.y - b.streetY, roof = RoofArea(b);
            bool brick = looks.Any(n => n.Contains("Brick")), siding = looks.Any(n => n.Contains("Siding"));
            if (siding && !brick && high < 15 && roof < 900) return BuildingType.House;
            if (brick && high < 25 && roof < 4000) return BuildingType.Brick;
            if (high < 14 && roof >= 900) return BuildingType.Shed;
            return BuildingType.Frame;
        }

        static float RoofArea(BreakableBuilding b)
        {
            var mesh = b.GetComponent<MeshFilter>().sharedMesh;
            var at = mesh.vertices.Select(b.transform.TransformPoint).ToArray();
            var t = mesh.triangles;
            float area = 0;
            for (int i = 0; i < t.Length; i += 3)
            {
                var n = Vector3.Cross(at[t[i + 1]] - at[t[i]], at[t[i + 2]] - at[t[i]]) / 2;
                if (n.y > .3f * n.magnitude) area += n.y;
            }
            return area;
        }

        [MenuItem("Alliant Tower/Sort Buildings Into Types")]
        public static void SortSavedScene()
        {
            Ensure();
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            var all = Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var b in all)
            {
                if (b.name.StartsWith("Quaker Oats")) b.type = BuildingType.Mill;
                else Sort(b);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"TYPES {string.Join(", ", all.GroupBy(b => b.type).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))}, saved {EditorSceneManager.SaveScene(scene)}");
        }
    }
}
