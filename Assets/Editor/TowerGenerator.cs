using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower.EditorTools
{
    /// <summary>Menu: Alliant Tower / Generate Demo Scene. Rebuilds the scene and its generated assets from scratch.</summary>
    public static class TowerGenerator
    {
        const string Folder = "Assets/Generated";
        const string ScenePath = Folder + "/AlliantTowerDemo.unity";
        const float ColliderGap = .03f;   // pulled in on every side so loose pieces do not start out jammed into their neighbours

        [MenuItem("Alliant Tower/Generate Demo Scene")]
        public static void Generate()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("Leave play mode first."); return; }
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            PlayerSettings.colorSpace = ColorSpace.Linear;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();

            var tower = MakeMaterial("Tower", "Alliant/VertexColor", Color.white);
            var ground = MakeMaterial("Ground", "Alliant/VertexColor", new Color(.36f, .38f, .34f, .1f));
            var charge = MakeMaterial("Charge", "Alliant/VertexColor", new Color(1f, .12f, .05f, .5f));
            var dust = MakeMaterial("Dust", "Alliant/Dust", Color.white);

            var structure = BuildTower(tower);
            BuildSurroundings(ground);
            new GameObject("Debris Manager").AddComponent<DebrisManager>();
            new GameObject("Dust").AddComponent<DustEmitter>().material = dust;
            BuildPlayer(structure, charge);

            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Debug.Log($"Alliant Tower: {structure.pieces.Length} pieces on {TowerLayout.Floors} floors, {TowerLayout.Top / .3048f:0} ft to the top of the rear core. Press Play.");
            EnableLegacyInput();
        }

        // The controls use UnityEngine.Input, which throws if the project is set to the new Input System only
        static void EnableLegacyInput()
        {
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            var handler = settings.FindProperty("activeInputHandler");            // 0 old, 1 new, 2 both
            if (handler == null || handler.intValue != 1) return;
            handler.intValue = 2;
            settings.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.LogWarning("Turned on the Input Manager for the demo controls. Restart the editor once before pressing Play.");
        }

        static StructureGraph BuildTower(Material material)
        {
            var specs = new TowerLayout().Pieces;
            var root = new GameObject("Alliant Tower");
            var floors = new Transform[TowerLayout.RoofGroup + 1];
            for (int f = 1; f < floors.Length; f++)
            {
                var go = new GameObject(f == TowerLayout.RoofGroup ? "Roof" : $"Floor {f:00}");
                go.transform.SetParent(root.transform, false);
                go.AddComponent<FloorMesh>();
                floors[f] = go.transform;
            }

            var meshes = new Dictionary<string, Mesh>();
            string meshPath = Folder + "/TowerMeshes.asset";
            AssetDatabase.DeleteAsset(meshPath);
            var pieces = new Piece[specs.Count];
            for (int i = 0; i < specs.Count; i++)
            {
                var s = specs[i];
                string key = PieceMeshes.Key(s);
                if (!meshes.TryGetValue(key, out var mesh))
                {
                    mesh = PieceMeshes.Build(s);
                    if (meshes.Count == 0) AssetDatabase.CreateAsset(mesh, meshPath);
                    else AssetDatabase.AddObjectToAsset(mesh, meshPath);
                    meshes[key] = mesh;
                }
                var go = new GameObject(s.name);
                go.transform.SetParent(floors[s.floor], false);
                go.transform.SetPositionAndRotation(s.center, Quaternion.Euler(0, s.yaw, 0));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = material;
                go.AddComponent<BoxCollider>().size = s.size - Vector3.one * (2 * ColliderGap);
                var p = pieces[i] = go.AddComponent<Piece>();
                p.kind = s.kind;
                p.floor = s.floor;
                p.maxHealth = Health(s.kind);
                p.minSupport = s.minSupport;
                p.anchored = s.anchored;
            }
            for (int i = 0; i < specs.Count; i++) pieces[i].restsOn = System.Array.ConvertAll(specs[i].restsOn, j => pieces[j]);

            var graph = root.AddComponent<StructureGraph>();
            graph.pieces = pieces;
            return graph;
        }

        static float Health(PieceKind kind)
        {
            switch (kind)
            {
                case PieceKind.Facade: return 60f;
                case PieceKind.Column: return 200f;
                case PieceKind.Slab: return 220f;
                case PieceKind.Core: return 380f;
                default: return 200f;
            }
        }

        static void BuildSurroundings(Material groundMaterial)
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground";
            ground.transform.position = new Vector3(0, -10f, 0);                  // thick, so fast debris cannot tunnel through
            ground.transform.localScale = new Vector3(2000, 20, 2000);
            ground.GetComponent<MeshRenderer>().sharedMaterial = groundMaterial;

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, .96f, .88f);
            sun.intensity = 1.2f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(42, -35, 0);

            RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.55f, .62f, .72f);
            RenderSettings.ambientEquatorColor = new Color(.45f, .47f, .49f);
            RenderSettings.ambientGroundColor = new Color(.22f, .21f, .19f);
        }

        static void BuildPlayer(StructureGraph structure, Material charge)
        {
            var rig = new GameObject("Player");
            rig.transform.position = new Vector3(95, 45, -125);                   // river side, 3rd Ave corner
            rig.transform.rotation = Quaternion.LookRotation(new Vector3(0, 40, 5) - rig.transform.position);
            rig.AddComponent<FlyCamera>();

            var go = new GameObject("Camera") { tag = "MainCamera" };
            go.transform.SetParent(rig.transform, false);
            var cam = go.AddComponent<Camera>();
            cam.nearClipPlane = .3f;
            cam.farClipPlane = 3000f;
            go.AddComponent<AudioListener>();
            go.AddComponent<CameraShake>();

            var placer = rig.AddComponent<ChargePlacer>();
            placer.cam = cam;
            placer.structure = structure;
            placer.chargeMaterial = charge;
        }

        static Material MakeMaterial(string name, string shaderName, Color tint)
        {
            var shader = Shader.Find(shaderName);
            if (!shader) throw new FileNotFoundException($"Shader '{shaderName}' is missing or did not compile.");
            var m = new Material(shader) { enableInstancing = true };
            if (m.HasProperty("_Color")) m.color = tint;
            string path = $"{Folder}/{name}.mat";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
