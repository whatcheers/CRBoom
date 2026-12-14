using UnityEditor;
using UnityEngine;

namespace CedarRally.EditorTools
{
    /// <summary>Builds the player from Assets/Player: a Microsoft Rocketbox person and clips made for the same skeleton. CarSceneSetup calls it.</summary>
    public static class PlayerSetup
    {
        const string Dir = "Assets/Player/", Model = Dir + "Male_Adult_20.fbx";

        // Clip name in the game, file it comes from
        static readonly (string name, string file)[] Clips = { ("idle", "idle"), ("walk", "walk"), ("run", "run"), ("rise", "crouch_out") };

        public static Player Build()
        {
            var model = (ModelImporter)AssetImporter.GetAtPath(Model);
            model.animationType = ModelImporterAnimationType.Legacy;
            model.importAnimation = false;
            foreach (string part in new[] { "body", "head" })
                model.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "m027_" + part), Skin(part));
            model.SaveAndReimport();

            var go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Model));
            go.name = "Player";
            foreach (var skin in go.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.updateWhenOffscreen = true;   // a ragdoll leaves its usual bounds

            if (!go.TryGetComponent(out Animation clips)) clips = go.AddComponent<Animation>();
            clips.playAutomatically = false;
            clips.cullingType = AnimationCullingType.AlwaysAnimate;
            foreach (var (name, file) in Clips) clips.AddClip(Clip(name, file), name);

            var body = go.AddComponent<CharacterController>();
            body.height = PlayerWalk.Height;
            body.radius = PlayerWalk.Radius;
            body.center = Vector3.up * (PlayerWalk.Height / 2 + body.skinWidth);
            body.stepOffset = .45f;
            body.slopeLimit = 50;

            var skeleton = go.transform.Find("Bip01");
            var walk = go.AddComponent<PlayerWalk>();
            walk.root = skeleton;
            walk.walkStride = Stride("walk", "walk");
            walk.runStride = Stride("run", "run");
            go.AddComponent<PlayerRagdoll>().skeleton = skeleton;
            go.AddComponent<PlayerCamera>();
            return go.AddComponent<Player>();
        }

        // The clip has to carry its name in the game already: Unity stores a copy in the scene otherwise
        static AnimationClip Clip(string name, string file)
        {
            string path = $"{Dir}Animations/{file}.fbx";
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            if (importer.animationType != ModelImporterAnimationType.Legacy || importer.clipAnimations.Length != 1 || importer.clipAnimations[0].name != name)
            {
                importer.animationType = ModelImporterAnimationType.Legacy;
                importer.SaveAndReimport();
                var takes = importer.defaultClipAnimations;
                takes[0].name = name;
                importer.clipAnimations = new[] { takes[0] };
                importer.SaveAndReimport();
            }
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path)) if (asset is AnimationClip c && !c.name.StartsWith("__")) return c;
            throw new System.Exception("No animation in " + path);
        }

        // How far the clip carries him in one loop
        static float Stride(string name, string file)
        {
            var along = AnimationUtility.GetEditorCurve(Clip(name, file), EditorCurveBinding.FloatCurve("Bip01", typeof(Transform), "m_LocalPosition.z"));
            float stride = along.keys[along.length - 1].value - along.keys[0].value;
            Debug.Log($"Player clip {file}: {stride:F2} m in {along.keys[along.length - 1].time:F2} s");
            return stride;
        }

        static Material Skin(string part)
        {
            string bumps = $"{Dir}Textures/{part}_normal.png";
            var importer = (TextureImporter)AssetImporter.GetAtPath(bumps);
            if (importer.textureType != TextureImporterType.NormalMap) { importer.textureType = TextureImporterType.NormalMap; importer.SaveAndReimport(); }
            string path = $"{Dir}{part}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
            m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Dir}Textures/{part}_color.png");
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(bumps));
            m.EnableKeyword("_NORMALMAP");
            m.SetFloat("_Glossiness", part == "head" ? .3f : .12f);
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
