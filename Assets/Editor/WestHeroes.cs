using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>The buildings on 1st Avenue West that were modelled from the county photos (downtown-walk/scripts/build_west_firstave_blender.py).</summary>
    public static class WestHeroes
    {
        const string Dir = "Assets/DowntownWalk/Tiles/West", Look = "Hero_WestFA_";

        /// <summary>Batch: puts the rebuilt buildings into the saved scene, without building the scene again.</summary>
        public static void InSavedScene()
        {
            AssetDatabase.Refresh();
            DowntownWalkSetup.SetupNamed(Dir, Look);
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            var tile = scene.GetRootGameObjects().Single(g => g.name == DowntownSceneBuilder.TilePrefix + "tile_west");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "/tile_west.fbx").GetComponentsInChildren<MeshRenderer>(true);
            var there = tile.GetComponentsInChildren<MeshFilter>(true);
            int lost = there.Count(f => !f.sharedMesh);
            if (lost > 0) throw new System.InvalidOperationException($"{lost} meshes of the West tile are gone");
            var heroes = model.Where(r => r.sharedMaterials.Any(m => m && m.name.StartsWith(Look))).ToArray();
            if (heroes.Length == 0) throw new System.InvalidOperationException("No rebuilt buildings in the model");
            var all = tile.GetComponentsInChildren<BreakableBuilding>(true);
            foreach (var r in heroes)
            {
                var b = all.Single(x => x.name == r.name);
                if (r.sharedMaterials.Any(m => !m || m.name.StartsWith(Look) && !m.mainTexture)) throw new System.InvalidOperationException(r.name + " has a material without a texture");
                var look = b.GetComponent<MeshRenderer>();
                look.sharedMaterials = r.sharedMaterials;                         // the scene keeps a list of its own
                b.GetComponent<MeshFilter>().sharedMesh = b.GetComponent<MeshCollider>().sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
            }
            Physics.SyncTransforms();
            foreach (var r in heroes)
            {
                var b = all.Single(x => x.name == r.name);
                DowntownSceneBuilder.SampleGround(b, b.GetComponent<Renderer>().bounds);
                BuildingTypeSetup.Sort(b);
                EditorUtility.SetDirty(b.gameObject);
                Debug.Log($"West hero {b.name}: {b.GetComponent<Renderer>().bounds}, street {b.streetY:F2}, {b.ground.Length} ground points, {b.transform.childCount} children, details {(b.details ? b.details.name : "none")}, {b.type}");
            }
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"West heroes: {heroes.Length} buildings, {there.Length} meshes in the tile, saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}
