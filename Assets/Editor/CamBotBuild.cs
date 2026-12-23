using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace CedarRally.EditorTools
{
    /// <summary>Makes Resources/CamBotGiant from the CamBot model: full size, its own material, and the clips on CamBotRig.</summary>
    public static class CamBotBuild
    {
        const string Model = "Assets/CamBot/CamBot.fbx";
        const string Textures = "Assets/CamBot/CamBot_";
        const string Detail = "Assets/DowntownWalk/textures/Detail_Panels.png";
        const string Folder = "Assets/Generated/CamBot";
        const string Prefab = "Assets/Resources/CamBotGiant.prefab";
        const float DetailMetres = 4f, Glow = 2f;                                 // one detail tile; eye brightness

        public static void Build()
        {
            try
            {
                Make();
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                else throw;
            }
        }

        static void Make()
        {
            AssetDatabase.Refresh();
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
            if (!asset) throw new System.InvalidOperationException("Missing " + Model);
            var clips = AssetDatabase.LoadAllAssetsAtPath(Model).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToArray();
            AnimationClip Clip(string name) => clips.FirstOrDefault(c => c.name.EndsWith(name, System.StringComparison.Ordinal))
                ?? throw new System.InvalidOperationException($"No {name} clip, only: {string.Join(", ", clips.Select(c => c.name))}");
            if (!AssetDatabase.IsValidFolder("Assets/Generated")) AssetDatabase.CreateFolder("Assets", "Generated");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Generated", "CamBot");
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");

            var go = new GameObject("CamBotGiant");
            try
            {
                go.transform.localScale = Vector3.one * CamBotRig.Scale;
                var pivot = new GameObject("Pivot").transform;                    // the rig turns this; the clips cannot
                pivot.SetParent(go.transform, false);
                var model = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                model.transform.SetParent(pivot, false);
                if (!model.TryGetComponent(out Animator animator)) animator = model.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.applyRootMotion = false;

                var names = model.GetComponentsInChildren<Transform>().Select(t => t.name).ToHashSet();
                var missing = new[] { "hips", "eye", "thigh_L", "shin_L", "foot_L", "thigh_R", "shin_R", "foot_R", "hand_L", "hand_R", "CamBot_foot_L", "CamBot_foot_R" }
                    .Where(n => !names.Contains(n)).ToArray();
                if (missing.Length > 0) throw new System.InvalidOperationException($"Missing {string.Join(", ", missing)} in {string.Join(", ", names)}");

                var skin = Skin();
                var filters = model.GetComponentsInChildren<MeshFilter>();
                if (filters.Length == 0) throw new System.InvalidOperationException("No meshes in " + Model);
                foreach (var filter in filters)
                {
                    var renderer = filter.GetComponent<MeshRenderer>();
                    renderer.sharedMaterials = Enumerable.Repeat(skin, filter.sharedMesh.subMeshCount).ToArray();
                    Vector3 s = filter.transform.lossyScale;
                    filter.sharedMesh = Save(Detailed(filter.sharedMesh, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z))), filter.name);
                }

                var rig = go.AddComponent<CamBotRig>();
                rig.idle = Clip("Idle");
                rig.walk = Clip("Walk");
                rig.alert = Clip("Alert");
                rig.smash = Clip("Smash");

                var bounds = filters.Select(f => f.GetComponent<Renderer>().bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
                if (!PrefabUtility.SaveAsPrefabAsset(go, Prefab)) throw new System.InvalidOperationException("Could not save " + Prefab);
                AssetDatabase.SaveAssets();
                Debug.Log($"CamBotBuild: {Prefab}, {filters.Length} parts, {bounds.size.y:F1} m tall, clips " +
                    string.Join(", ", new[] { rig.idle, rig.walk, rig.alert, rig.smash }.Select(c => $"{c.name} {c.length:F2} s")));
            }
            finally { Object.DestroyImmediate(go); }
        }

        static Material Skin()
        {
            const string path = Folder + "/CamBot.mat";
            var skin = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!skin) AssetDatabase.CreateAsset(skin = new Material(Shader.Find("Standard")), path);
            Texture2D Load(string file) => AssetDatabase.LoadAssetAtPath<Texture2D>(file)
                ?? throw new System.InvalidOperationException("Missing " + file);
            skin.color = Color.white;
            skin.mainTexture = Load(Textures + "BaseColor.png");
            skin.SetTexture("_MetallicGlossMap", Load(Textures + "MetallicSmoothness.png"));
            skin.EnableKeyword("_METALLICGLOSSMAP");
            skin.SetTexture("_EmissionMap", Load(Textures + "Emission.png"));
            skin.SetColor("_EmissionColor", Color.white * Glow);
            skin.EnableKeyword("_EMISSION");
            skin.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            var detail = AssetDatabase.LoadAssetAtPath<Texture2D>(Detail);
            if (detail)
            {
                skin.SetTexture("_DetailAlbedoMap", detail);
                skin.SetTextureScale("_DetailAlbedoMap", Vector2.one / DetailMetres);
                skin.SetFloat("_UVSec", 1);
                skin.EnableKeyword("_DETAIL_MULX2");
            }
            else Debug.LogWarning("CamBotBuild: no " + Detail);
            EditorUtility.SetDirty(skin);
            return skin;
        }

        // A copy with each triangle on its own corners, and a second UV set in metres laid on from whichever side it faces most
        static Mesh Detailed(Mesh source, Vector3 scale)
        {
            Vector3[] vertices = source.vertices, normals = source.normals;
            Vector4[] tangents = source.tangents;
            Vector2[] uv = source.uv;
            var subs = Enumerable.Range(0, source.subMeshCount).Select(source.GetTriangles).ToArray();
            var corners = subs.SelectMany(t => t).ToArray();
            if (corners.Length == 0) throw new System.InvalidOperationException("Cannot read mesh " + source.name);
            var metres = new Vector2[corners.Length];
            for (int i = 0; i < corners.Length; i += 3)
            {
                Vector3 a = Vector3.Scale(vertices[corners[i]], scale), b = Vector3.Scale(vertices[corners[i + 1]], scale), c = Vector3.Scale(vertices[corners[i + 2]], scale);
                Vector3 n = Vector3.Cross(b - a, c - a);
                float x = Mathf.Abs(n.x), y = Mathf.Abs(n.y), z = Mathf.Abs(n.z);
                for (int k = 0; k < 3; k++)
                {
                    Vector3 v = k == 0 ? a : k == 1 ? b : c;
                    metres[i + k] = x >= y && x >= z ? new Vector2(v.z, v.y) : y >= z ? new Vector2(v.x, v.z) : new Vector2(v.x, v.y);
                }
            }
            T[] Pick<T>(T[] from) => from.Length == 0 ? from : corners.Select(i => from[i]).ToArray();
            var mesh = new Mesh
            {
                name = source.name, indexFormat = corners.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                vertices = Pick(vertices), normals = Pick(normals), tangents = Pick(tangents), uv = Pick(uv), uv2 = metres,
                subMeshCount = subs.Length
            };
            for (int s = 0, at = 0; s < subs.Length; at += subs[s++].Length)
                mesh.SetTriangles(Enumerable.Range(at, subs[s].Length).ToArray(), s);
            mesh.RecalculateBounds();
            return mesh;
        }

        // Written over the last build's, so the prefab keeps pointing at the same asset
        static Mesh Save(Mesh mesh, string name)
        {
            string path = $"{Folder}/{name}.asset";
            mesh.name = name;
            var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (!old) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            EditorUtility.CopySerialized(mesh, old);
            Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(old);
            return old;
        }
    }
}
