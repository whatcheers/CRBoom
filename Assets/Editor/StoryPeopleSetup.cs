using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CedarRally.EditorTools
{
    /// <summary>Imports the campaign's people as Humanoids on the player's skeleton and saves Resources/Story prefabs. Models come from cr-destruction/story_people.</summary>
    public static class StoryPeopleSetup
    {
        const string Source = "Assets/Characters/Story/", Target = "Assets/Resources/Story";
        const string RivalModel = "Assets/Player/Rival/BlackJacket.fbx";
        static readonly string[] People = { "Otto", "OttoGown", "Medic", "Worker" };
        static readonly HumanBodyBones[] StoryBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
            HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
        };

        public static void Build()
        {
            AssetDatabase.Refresh();
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder(Target)) AssetDatabase.CreateFolder("Assets/Resources", "Story");
            MayorFromRival();
            foreach (string name in People) Person(name);
            AssetDatabase.SaveAssets();
            Debug.Log("StoryPeopleSetup: saved Mayor (BlackJacket), " + string.Join(", ", People));
        }

        public static void BuildMayor()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder(Target)) AssetDatabase.CreateFolder("Assets/Resources", "Story");
            MayorFromRival();
            AssetDatabase.SaveAssets();
        }

        static void MayorFromRival()
        {
            RivalSetup.Build();
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(RivalModel);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(RivalModel).OfType<Avatar>().FirstOrDefault();
            if (!asset || !avatar || !avatar.isValid || !avatar.isHuman)
                throw new System.InvalidOperationException("Invalid Humanoid rig in " + RivalModel);

            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            try
            {
                go.name = "Mayor";
                if (!go.TryGetComponent(out Animator animator)) animator = go.AddComponent<Animator>();
                animator.avatar = avatar;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.applyRootMotion = false;

                foreach (var bone in StoryBones)
                    if (!animator.GetBoneTransform(bone))
                        throw new System.InvalidOperationException($"Missing required StoryPerson bone {bone} in {RivalModel}");

                var skins = go.GetComponentsInChildren<SkinnedMeshRenderer>();
                if (skins.Length == 0)
                    throw new System.InvalidOperationException("No SkinnedMeshRenderer in " + RivalModel);

                int matCount = 0;
                bool hasFace = false;
                foreach (var skin in skins)
                {
                    skin.updateWhenOffscreen = true;
                    var mats = skin.sharedMaterials;
                    if (mats == null || mats.Length == 0)
                        throw new System.InvalidOperationException("No materials on SkinnedMeshRenderer in " + RivalModel);
                    foreach (var m in mats)
                    {
                        if (!m) throw new System.InvalidOperationException("Null material on SkinnedMeshRenderer in " + RivalModel);
                        if (m.name == "BlackJacketFace") hasFace = true;
                        matCount++;
                    }
                }
                if (!hasFace)
                    throw new System.InvalidOperationException("BlackJacketFace material not found on " + RivalModel);

                string prefab = Target + "/Mayor.prefab";
                var saved = PrefabUtility.SaveAsPrefabAsset(go, prefab);
                if (!saved) throw new System.InvalidOperationException("Could not save " + prefab);
                Debug.Log($"StoryPeopleSetup: saved Mayor prefab from BlackJacket.fbx with {matCount} materials");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        static void Person(string person)
        {
            string model = Source + person + ".fbx", look = Source + person + ".mat", picture = Source + person + ".png";
            var importer = AssetImporter.GetAtPath(model) as ModelImporter;
            if (!importer) throw new System.InvalidOperationException("Missing " + model);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(picture);
            if (!texture) throw new System.InvalidOperationException("Missing " + picture);
            var names = AssetDatabase.LoadAssetAtPath<GameObject>(model).GetComponentsInChildren<Transform>()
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

            // One material: face, colours and cloth share the texture
            var material = AssetDatabase.LoadAssetAtPath<Material>(look);
            if (!material)
            {
                material = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, look);
            }
            material.color = Color.white;
            material.mainTexture = texture;
            material.SetFloat("_Glossiness", .14f);
            EditorUtility.SetDirty(material);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), person), material);
            importer.SaveAndReimport();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(model);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(model).OfType<Avatar>().FirstOrDefault();
            if (!avatar || !avatar.isValid || !avatar.isHuman)
                throw new System.InvalidOperationException("Invalid Humanoid rig in " + model);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            go.name = person;
            foreach (var skin in go.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                skin.updateWhenOffscreen = true;
                if (skin.sharedMaterials.Any(m => m != material))
                    throw new System.InvalidOperationException("Material not applied in " + model);
            }
            if (!go.TryGetComponent(out Animator animator)) animator = go.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;
            string prefab = Target + "/" + person + ".prefab";
            var saved = PrefabUtility.SaveAsPrefabAsset(go, prefab);
            Object.DestroyImmediate(go);
            if (!saved) throw new System.InvalidOperationException("Could not save " + prefab);
        }
    }
}
