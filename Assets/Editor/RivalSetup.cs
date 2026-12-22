using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CedarRally.EditorTools
{
    /// <summary>Imports the BlackJacket rival model as a Humanoid and saves the Resources/RivalBody prefab that Rival swaps in for the player's body.</summary>
    public static class RivalSetup
    {
        const string Model = "Assets/Player/Rival/BlackJacket.fbx";
        const string FaceMat = "Assets/Player/Rival/BlackJacketFace.mat";
        const string Prefab = "Assets/Resources/RivalBody.prefab";

        public static void Build()
        {
            AssetDatabase.Refresh();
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
            var face = AssetDatabase.LoadAssetAtPath<Material>(FaceMat);
            if (!face)
            {
                face = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(face, FaceMat);
            }
            face.color = Color.white;
            face.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Player/Rival/BlackJacketFace.png");
            face.SetFloat("_Glossiness", .14f);
            EditorUtility.SetDirty(face);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Face"), face);
            importer.SaveAndReimport();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(Model).OfType<Avatar>().FirstOrDefault();
            if (!avatar || !avatar.isValid || !avatar.isHuman)
                throw new System.InvalidOperationException("Invalid Humanoid rig in " + Model);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            go.name = "RivalBody";
            foreach (var skin in go.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.updateWhenOffscreen = true;
            if (!go.TryGetComponent(out Animator animator)) animator = go.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.applyRootMotion = false;
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
            var saved = PrefabUtility.SaveAsPrefabAsset(go, Prefab);
            Object.DestroyImmediate(go);
            if (!saved) throw new System.InvalidOperationException("Could not save " + Prefab);
            AssetDatabase.SaveAssets();
            Debug.Log("RivalSetup: BlackJacket humanoid ok, prefab " + Prefab + ", children: " +
                string.Join(",", saved.transform.Cast<Transform>().Select(t => t.name)));
        }
    }
}
