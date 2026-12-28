using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CedarRally;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AlliantTower.EditorTools
{
    /// <summary>Import settings for the campaign's models.</summary>
    public sealed class CampaignModels : AssetPostprocessor
    {
        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith("Assets/Campaign/") && !assetPath.StartsWith("Assets/Resources/Campaign/")) return;
            var m = (ModelImporter)assetImporter;
            m.isReadable = true;                                                  // cut and collided with while the game runs
            m.importAnimation = m.importCameras = m.importLights = m.importBlendShapes = false;
            m.animationType = ModelImporterAnimationType.None;
            m.generateSecondaryUV = false;
            m.addCollider = false;
        }
    }

    /// <summary>Puts the Penford plant and the data center into the built city: each model takes the place of the plain building on the same outline.
    /// Lists: Assets/Campaign/buildings.txt (map id, x, ground, z, file, turn) and conveyors.txt. The scene file itself is not changed.
    /// The id "new" stands on open ground: a plain building is copied to carry the model.</summary>
    public sealed class CampaignSite : IProcessSceneWithReport
    {
        const string Folder = "Assets/Campaign/";
        const float Near = 14;                                                    // m between the middles
        public int callbackOrder => -50;                                          // before landmarks are baked and the city is numbered

        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || scene.name != "DowntownWalk" || !File.Exists(Folder + "buildings.txt")) return;
            var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<BreakableBuilding>(true)).ToList();
            var taken = new HashSet<BreakableBuilding>();
            int done = 0;
            foreach (var line in File.ReadAllLines(Folder + "buildings.txt"))
            {
                var p = line.Split(' ');
                if (p.Length < 5) continue;
                var at = new Vector3(F(p[1]), F(p[2]), F(p[3]));
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + p[4]);
                float Off(BreakableBuilding b) { var c = b.GetComponent<MeshRenderer>().bounds.center; return new Vector2(c.x - at.x, c.z - at.z).magnitude; }
                var old = all.FirstOrDefault(b => p[0].Length > 6 && b.name.Contains(p[0])) ?? all.Where(b => !taken.Contains(b) && !b.core).OrderBy(Off).FirstOrDefault();
                float yaw = (p.Length > 5 ? F(p[5]) : 0) + (p[4].StartsWith("Penford/") ? 180f : 0);
                bool copy = model && p[0] == "new" && old && Off(old) > Near;
                if (copy) old = Copy(all.Where(b => !taken.Contains(b) && !b.core).OrderBy(b => b.interior ? 1 : 0).ThenBy(Off).First(), at, model, yaw, scene);
                if (!model || !old || !copy && Off(old) > Near) { Debug.LogWarning($"CAMPAIGN SITE no place for {p[4]}: model {(bool)model}, nearest {(old ? $"{old.name} {Off(old):0.0} m" : "none")}"); continue; }
                taken.Add(old);
                Replace(old, model, at, yaw);
                if (p[4].StartsWith("DataCenter"))
                {
                    var life = old.gameObject.AddComponent<DataCenter>();
                    life.at = at;
                    life.yaw = yaw;
                }
                done++;
            }
            int spans = 0;
            foreach (var line in File.ReadAllLines(Folder + "conveyors.txt"))
            {
                var p = line.Split(' ');
                var model = p.Length < 8 ? null : AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "Penford/" + p[0]);
                if (!model) continue;
                BreakableBuilding By(float x, float z) => all.OrderBy(b => b.GetComponent<MeshRenderer>().bounds.SqrDistance(new Vector3(x, b.GetComponent<MeshRenderer>().bounds.center.y, z))).First();
                var go = Object.Instantiate(model, new Vector3(F(p[1]), F(p[2]), F(p[3])), Quaternion.Euler(0, 180, 0) * model.transform.rotation);
                go.name = "Penford conveyor";
                SceneManager.MoveGameObjectToScene(go, scene);
                var skin = go.GetComponentInChildren<MeshFilter>();
                var c = skin.gameObject.AddComponent<Conveyor>();
                c.a = By(F(p[4]), F(p[5]));
                c.b = By(F(p[6]), F(p[7]));
                skin.gameObject.AddComponent<MeshCollider>().sharedMesh = skin.sharedMesh;
                spans++;
            }
            Debug.Log($"CAMPAIGN SITE {done} buildings replaced, {spans} conveyors");
        }

        static BreakableBuilding Copy(BreakableBuilding like, Vector3 at, GameObject model, float yaw, Scene scene)
        {
            var go = Object.Instantiate(like.gameObject, like.transform.parent);
            if (!like.transform.parent) SceneManager.MoveGameObjectToScene(go, scene);
            go.name = "Data center";
            go.transform.SetPositionAndRotation(at, Quaternion.identity);
            var b = go.GetComponent<BreakableBuilding>();
            b.streetY = at.y;
            // What is not part of the copy still belongs to the one it was copied from
            if (b.details && !b.details.transform.IsChildOf(go.transform)) b.details = null;
            if (b.interior && !b.interior.transform.IsChildOf(go.transform)) b.interior = null;
            // The ground round the walls, from the model's outline
            var body = model.GetComponentsInChildren<MeshFilter>(true).First(f => !f.name.StartsWith("Detail"));
            var place = Matrix4x4.TRS(at, Quaternion.Euler(0, yaw, 0), Vector3.one) * body.transform.localToWorldMatrix;
            b.ground = body.sharedMesh.vertices.Select(v => place.MultiplyPoint3x4(v)).Where(v => v.y < at.y).Select(v => new Vector3(v.x, at.y, v.z)).Distinct().ToArray();
            return b;
        }

        static void Replace(BreakableBuilding b, GameObject model, Vector3 at, float yaw)
        {
            var place = Matrix4x4.TRS(at, Quaternion.Euler(0, yaw, 0), Vector3.one);
            var parts = model.GetComponentsInChildren<MeshFilter>(true);
            var detail = parts.FirstOrDefault(f => f.name.StartsWith("Detail"));
            var body = parts.First(f => f != detail);
            var filter = b.GetComponent<MeshFilter>();
            float bottom = b.GetComponent<MeshRenderer>().bounds.min.y;
            filter.sharedMesh = Moved(body, place * body.transform.localToWorldMatrix, b.transform, at.y - .9f, Mathf.Min(bottom, at.y - 1));
            b.GetComponent<MeshRenderer>().sharedMaterials = body.GetComponent<MeshRenderer>().sharedMaterials;
            var shell = b.GetComponent<MeshCollider>();
            shell.sharedMesh = null;
            shell.sharedMesh = filter.sharedMesh;
            if (b.interior) { Object.DestroyImmediate(b.interior.gameObject == b.gameObject ? (Object)b.interior : b.interior.gameObject); b.interior = null; }
            if (b.details) Object.DestroyImmediate(b.details.gameObject);
            b.details = null;
            if (detail)
            {
                var go = new GameObject(b.name + " details");
                go.transform.SetParent(b.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = Moved(detail, place * detail.transform.localToWorldMatrix, go.transform, float.MinValue, 0);
                b.details = go.AddComponent<MeshRenderer>();
                b.details.sharedMaterials = detail.GetComponent<MeshRenderer>().sharedMaterials;
                go.isStatic = b.gameObject.isStatic;
            }
        }

        // The foundation is let down as far as the building before it reached: the ground falls away on some sides
        static Mesh Moved(MeshFilter from, Matrix4x4 toWorld, Transform into, float below, float bottom)
        {
            var mesh = Object.Instantiate(from.sharedMesh);
            mesh.name = from.name;
            var toLocal = into.worldToLocalMatrix;
            var verts = mesh.vertices;
            var normals = mesh.normals;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 w = toWorld.MultiplyPoint3x4(verts[i]);
                if (w.y < below) w.y = bottom;
                verts[i] = toLocal.MultiplyPoint3x4(w);
                if (i < normals.Length) normals[i] = toLocal.MultiplyVector(toWorld.MultiplyVector(normals[i])).normalized;
            }
            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
