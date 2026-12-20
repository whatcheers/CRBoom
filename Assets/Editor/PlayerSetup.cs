using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CedarRally.EditorTools
{
    public static class PlayerSetup
    {
        const string Model = "Assets/Player/BlueSuit.fbx";

        public static Player Build()
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(Model);
            if (!importer) throw new System.InvalidOperationException("Missing " + Model);
            var names = AssetDatabase.LoadAssetAtPath<GameObject>(Model).GetComponentsInChildren<Transform>()
                .Select(t => t.name).ToHashSet();
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = false;
            importer.optimizeGameObjects = false;
            var description = importer.humanDescription;
            description.human = HumanTrait.BoneName.Select((name, i) => new HumanBone
            {
                humanName = name, boneName = ((HumanBodyBones)i).ToString(),
                limit = new HumanLimit { useDefaultValues = true }
            }).Where(b => names.Contains(b.boneName)).ToArray();
            importer.humanDescription = description;
            const string facePath = "Assets/Player/BlueSuitFace.mat";
            var face = AssetDatabase.LoadAssetAtPath<Material>(facePath);
            if (!face)
            {
                face = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(face, facePath);
            }
            face.color = Color.white;
            face.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Player/BlueSuitFace.png");
            face.SetFloat("_Glossiness", .14f);
            EditorUtility.SetDirty(face);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Face"), face);
            importer.SaveAndReimport();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(Model).OfType<Avatar>().FirstOrDefault();
            if (!avatar || !avatar.isValid || !avatar.isHuman)
                throw new System.InvalidOperationException("Invalid Humanoid rig in " + Model);
            var go = Object.Instantiate(asset);
            go.name = "Player";
            foreach (var skin in go.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.updateWhenOffscreen = true;
            if (!go.TryGetComponent(out Animator animator)) animator = go.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;

            var body = go.AddComponent<CharacterController>();
            body.height = PlayerWalk.Height;
            body.radius = PlayerWalk.Radius;
            body.center = Vector3.up * (PlayerWalk.Height / 2 + body.skinWidth);
            body.stepOffset = .45f;
            body.slopeLimit = 50;
            go.AddComponent<PlayerWalk>();
            go.AddComponent<PlayerRagdoll>();
            go.AddComponent<PlayerCamera>();
            return go.AddComponent<Player>();
        }
    }
}
