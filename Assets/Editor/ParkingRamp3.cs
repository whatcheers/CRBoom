using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// The 3rd Avenue Ramp: a parking garage with decks you can drive on. Every deck plank, column, band and spiral segment is a piece of its own.
    /// The shapes come from downtown-walk/scripts/ramp3_layout.py. The scene holds one mesh; the pieces are put in by LandmarkBake when the game is built.
    /// </summary>
    public static class ParkingRamp3
    {
        public const string Target = "3rd Avenue Ramp";
        const string Folder = "Assets/Landmarks/Ramp3", MeshAsset = Folder + "/Ramp3.asset";

        [Serializable] class Surface { public string name; public float[] v, n, uv; }
        [Serializable] class Part { public string kind; public int floor, min; public float[] c, f, up, size; public float health; public int[] rests; public bool anchored, ragged; public Surface[] mesh; }
        [Serializable] class Model { public Part[] parts; public Surface[] ground; }

        static Model Load() => JsonUtility.FromJson<Model>(System.IO.File.ReadAllText(Folder + "/ramp3.json"));
        static Vector3 V(float[] a, int i = 0) => new(a[i * 3], a[i * 3 + 1], a[i * 3 + 2]);

        // ---- materials ----
        static readonly Dictionary<string, (string colour, float gloss, string picture)> Looks = new()
        {
            ["Precast"] = ("ffffff", .06f, "Precast"), ["Deck"] = ("ffffff", .08f, "Deck"), ["Patch"] = ("ffffff", .08f, "Patch"), ["Under"] = ("d6d6d6", .04f, "Deck"),
            ["Ground"] = ("c8c8c4", .06f, "Patch"), ["Roof"] = ("46443e", .05f, null), ["Glass"] = ("222a2c", .75f, null), ["Frame"] = ("78786f", .3f, null),
            ["Door"] = ("5f6262", .25f, null), ["Line"] = ("dcdcd2", .1f, null), ["Lamp"] = ("faf5dc", .3f, null)
        };

        static void MakeMaterials()
        {
            foreach (var (name, look) in Looks)
            {
                string path = $"{Folder}/Ramp3_{name}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m) AssetDatabase.CreateAsset(m = new Material(Shader.Find("Standard")), path);
                ColorUtility.TryParseHtmlString("#" + look.colour, out var colour);
                m.color = colour;
                m.SetFloat("_Glossiness", look.gloss);
                if (look.picture != null)
                {
                    var picture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/{look.picture}.png");
                    if (!picture) throw new InvalidOperationException("No texture " + look.picture);
                    m.mainTexture = picture;
                }
                EditorUtility.SetDirty(m);
            }
        }

        static Material Look(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"{Folder}/Ramp3_{name}.mat");
            return m ? m : throw new InvalidOperationException("No material " + name);
        }

        // ---- meshes ----
        static (Mesh mesh, Material[] looks) Build(string name, IEnumerable<Surface> surfaces, Matrix4x4 to)
        {
            var at = new List<Vector3>(); var facing = new List<Vector3>(); var uv = new List<Vector2>();
            var groups = surfaces.GroupBy(s => s.name).ToArray();
            var tris = new List<int>[groups.Length];
            for (int g = 0; g < groups.Length; g++)
            {
                tris[g] = new List<int>();
                var known = new Dictionary<(Vector3, Vector3, Vector2), int>();
                foreach (var s in groups[g])
                    for (int i = 0; i < s.v.Length / 3; i++)
                    {
                        var key = (V(s.v, i), V(s.n, i), new Vector2(s.uv[i * 2], s.uv[i * 2 + 1]));
                        if (!known.TryGetValue(key, out int k))
                        {
                            known[key] = k = at.Count;
                            at.Add(to.MultiplyPoint3x4(key.Item1)); facing.Add(to.MultiplyVector(key.Item2).normalized); uv.Add(key.Item3);
                        }
                        tris[g].Add(k);
                    }
            }
            var mesh = new Mesh { name = name, indexFormat = at.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(at); mesh.SetNormals(facing); mesh.SetUVs(0, uv);
            mesh.subMeshCount = groups.Length;
            for (int g = 0; g < groups.Length; g++) mesh.SetTriangles(tris[g], g);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh.RecalculateUVDistributionMetric(0);
            return (mesh, groups.Select(g => Look(g.Key)).ToArray());
        }

        /// <summary>Batch: puts the garage into the saved scene in place of the plain block. Run after ramp3_layout.py.</summary>
        public static void InSavedScene()
        {
            AssetDatabase.Refresh();
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            var b = Object.FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Include).Single(x => x.name == Target);
            Install(b);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Ramp3: saved {EditorSceneManager.SaveScene(scene)}");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        /// <summary>Also called when the downtown scene is built from nothing.</summary>
        internal static void Install(BreakableBuilding b)
        {
            MakeMaterials();
            var old = b.GetComponent<Renderer>().bounds;
            var model = Load();
            var (mesh, looks) = Build(Target, model.parts.SelectMany(p => p.mesh).Concat(model.ground), b.transform.worldToLocalMatrix);
            var kept = AssetDatabase.LoadAssetAtPath<Mesh>(MeshAsset);
            if (kept) { EditorUtility.CopySerialized(mesh, kept); Object.DestroyImmediate(mesh); mesh = kept; }
            else AssetDatabase.CreateAsset(mesh, MeshAsset);
            if (b.details) { Object.DestroyImmediate(b.details.gameObject); b.details = null; }
            var solid = b.GetComponent<MeshCollider>();
            b.GetComponent<MeshFilter>().sharedMesh = mesh;
            b.GetComponent<MeshRenderer>().sharedMaterials = looks;
            solid.sharedMesh = null;
            solid.sharedMesh = mesh;
            b.type = BuildingType.Frame;
            EditorUtility.SetDirty(b.gameObject);
            EditorUtility.SetDirty(b);
            Debug.Log($"Ramp3: {model.parts.Length} parts, {mesh.vertexCount} corners, was {old}, now {b.GetComponent<Renderer>().bounds}, street {b.streetY:F2}, {b.ground.Length} ground points");
        }

        /// <summary>Only on the build's own copy of the scene.</summary>
        internal static void Bake(BreakableBuilding b)
        {
            var model = Load();
            var (root, middle) = b.StartPieces();
            var floors = new Dictionary<int, Transform>();
            var pieces = new Piece[model.parts.Length];
            for (int i = 0; i < pieces.Length; i++)
            {
                var p = model.parts[i];
                if (!floors.TryGetValue(p.floor, out var floor))
                {
                    floor = floors[p.floor] = new GameObject($"Floor {p.floor:00}").transform;
                    floor.SetParent(root, false);
                    floor.gameObject.AddComponent<FloorMesh>();
                }
                var go = new GameObject(p.kind == "Facade" ? "Wall" : p.kind);
                go.transform.SetParent(floor, false);
                go.transform.SetPositionAndRotation(V(p.c), Quaternion.LookRotation(V(p.f), V(p.up)));
                var (mesh, looks) = Build(go.name, p.mesh, go.transform.worldToLocalMatrix);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = looks;
                var box = go.AddComponent<BoxCollider>();
                box.center = Vector3.zero;
                box.size = V(p.size);
                var piece = pieces[i] = go.AddComponent<Piece>();
                piece.kind = Enum.Parse<PieceKind>(p.kind);
                piece.floor = p.floor;
                piece.minSupport = p.min;
                piece.anchored = p.anchored;
                piece.ragged = p.ragged;
                piece.maxHealth = p.health;
            }
            for (int i = 0; i < pieces.Length; i++) pieces[i].restsOn = model.parts[i].rests.Select(j => pieces[j]).ToArray();

            var pad = new GameObject("Pad");
            pad.transform.SetParent(root, true);
            pad.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var (ground, paint) = Build("Pad", model.ground, Matrix4x4.identity);
            pad.AddComponent<MeshFilter>().sharedMesh = ground;
            pad.AddComponent<MeshCollider>().sharedMesh = ground;
            pad.AddComponent<MeshRenderer>().sharedMaterials = paint;
            // Backs the thin ground up against fast debris, as under every other building
            var block = new GameObject("Debris floor");
            block.transform.SetParent(root, true);
            var turn = Quaternion.LookRotation(new Vector3(-.593f, 0, .805f));
            block.transform.SetPositionAndRotation(new Vector3(middle.x, b.streetY - .3f - 10, middle.z), turn);
            block.AddComponent<BoxCollider>().size = new Vector3(45 + 2 * BreakableBuilding.FloorMargin, 20, 93 + 2 * BreakableBuilding.FloorMargin);
            b.FinishPieces(root, pieces);
            Debug.Log($"Ramp3: baked {pieces.Length} pieces on {floors.Count} floors");
        }
    }
}
