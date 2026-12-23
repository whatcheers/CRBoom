using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// Paving at the 3rd Ave end of the Alliant Tower. The ground is cut out along the map outline of the building, which has a
    /// 3.6 x 16.5 m entrance bay there that the breakable tower does not have. That left an open strip 2.8 m wide beside the wall.
    /// This fills it at the height of the sidewalk around it. The pad and the debris floor below stay as they are.
    /// </summary>
    static class TowerApron
    {
        const string Name = "Tower sidewalk", MeshPath = "Assets/Generated/Downtown/TowerApron.asset";
        const float Glass = 36.88f;                                               // just inside the ground floor windows
        const float Wall = 37.47f;                                                // just outside the wall panels, so their colliders never touch the paving's
        const float Edge = 40.42f, South = 2.035f, North = 17.4f;                 // the open strip, in the tower's own frame
        // The rest of the hole's edge along this wall, x and z: a slot in front of the windows, and the two rounded corners
        static readonly Vector2[] Slot = { new(37.13f, -10.55f), new(37.15f, 1.56f), new(37.18f, 1.68f), new(37.31f, 1.87f), new(37.57f, South) };
        static readonly Vector2[] Corner = { new(37.38f, North), new(37.2f, 17.44f), new(37.05f, 17.53f), new(36.93f, 17.66f), new(Glass, 17.8f) };

        internal class Shape
        {
            public readonly List<Vector3> at = new();
            public readonly List<int> triangles = new();

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing)
            {
                int i = at.Count;
                at.Add(a); at.Add(b); at.Add(c); at.Add(d);
                bool flip = Vector3.Dot(Vector3.Cross(b - a, c - a) + Vector3.Cross(c - a, d - a), facing) < 0;
                triangles.AddRange(flip ? new[] { i, i + 2, i + 1, i, i + 3, i + 2 } : new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
        }

        /// <param name="ground">Height of the ground at x, z, all in the tower's frame.</param>
        internal static void Build(Func<float, float, float> ground, out Shape seen, out Shape solid)
        {
            const float off = .04f;                                               // heights are read this far outside the hole
            seen = new Shape();
            solid = new Shape();

            var slot = new List<Vector3>();
            for (int i = 0; i <= 12; i++)
            {
                var p = Vector2.Lerp(Slot[0], Slot[1], i / 12f);
                slot.Add(new Vector3(p.x, ground(p.x + off, p.y - off), p.y));
            }
            for (int i = 2; i < Slot.Length; i++) slot.Add(new Vector3(Slot[i].x, ground(Slot[i].x + off, Slot[i].y - off), Slot[i].y));
            var corner = new List<Vector3>();
            foreach (var p in Corner) corner.Add(new Vector3(p.x, ground(p.x + off, p.y + off), p.y));
            Strip(seen, slot, slot.ConvertAll(p => new Vector3(Glass, p.y, p.z)));
            Strip(seen, corner, corner.ConvertAll(p => new Vector3(Glass, p.y, p.z)));

            const int rows = 16;
            float atSouth = slot[slot.Count - 1].y, atNorth = corner[0].y;
            List<Vector3> outer = new(), glass = new(), wall = new();
            for (int i = 0; i <= rows; i++)
            {
                float t = i / (float)rows, z = Mathf.Lerp(South, North, t);
                float inside = i == 0 ? South - off : i == rows ? North + off : z;
                var o = new Vector3(Edge, ground(Edge + off, inside), z);
                var g = new Vector3(Glass, Mathf.Lerp(atSouth, atNorth, t), z);
                outer.Add(o);
                glass.Add(g);
                wall.Add(Vector3.Lerp(g, o, (Wall - Glass) / (Edge - Glass)));
            }
            Strip(seen, outer, glass);
            Strip(solid, outer, wall);

            // A lip that dips under the paving and grass around it, so no crack shows where the heights differ by a few millimetres
            Lip(seen, outer, new Vector3(.1f, -.06f, 0));
            Lip(seen, new List<Vector3> { glass[0], outer[0] }, new Vector3(0, -.06f, -.1f));
            Lip(seen, new List<Vector3> { glass[rows], outer[rows] }, new Vector3(0, -.06f, .1f));
            Lip(seen, slot, new Vector3(.1f, -.06f, 0));
            Lip(seen, corner, new Vector3(.05f, -.06f, .05f));
            // Closed towards the building, down to the pad: seen once the wall is gone
            foreach (var edge in new[] { slot, glass, corner })
                for (int i = 1; i < edge.Count; i++)
                {
                    Vector3 a = new(Glass, edge[i - 1].y, edge[i - 1].z), b = new(Glass, edge[i].y, edge[i].z);
                    seen.Quad(a, b, new Vector3(Glass, -.02f, b.z), new Vector3(Glass, -.02f, a.z), Vector3.left);
                }
        }

        static void Strip(Shape s, List<Vector3> outer, List<Vector3> inner)
        {
            for (int i = 1; i < outer.Count; i++) s.Quad(inner[i - 1], outer[i - 1], outer[i], inner[i], Vector3.up);
        }

        static void Lip(Shape s, List<Vector3> edge, Vector3 by)
        {
            for (int i = 1; i < edge.Count; i++) s.Quad(edge[i - 1], edge[i], edge[i] + by, edge[i - 1] + by, Vector3.up);
        }

        /// <summary>Lays the paving, or lays it again. The ground's colliders must be in the scene.</summary>
        public static void Lay(Transform tower)
        {
            var old = tower.Find(Name);
            if (old) Object.DestroyImmediate(old.gameObject);
            Physics.SyncTransforms();
            Build((x, z) => Ground(tower, x, z), out var seen, out var solid);

            AssetDatabase.DeleteAsset(MeshPath);
            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.CreateAsset(store, MeshPath);
            var go = new GameObject(Name);
            go.transform.SetParent(tower, false);
            go.AddComponent<MeshFilter>().sharedMesh = Save(seen, Name, tower, store);
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/DowntownWalk/Materials/Ground_Sidewalks.mat");
            go.AddComponent<MeshCollider>().sharedMesh = Save(solid, Name + " (solid)", tower, store);
            Debug.Log($"Tower sidewalk: {seen.triangles.Count / 3} triangles");
        }

        static float Ground(Transform tower, float x, float z)
        {
            var from = tower.TransformPoint(new Vector3(x, 0, z));
            float best = float.MinValue;
            foreach (var hit in Physics.RaycastAll(new Vector3(from.x, 200, from.z), Vector3.down, 400))
                if (hit.collider.name is "Sidewalks" or "Ground base") best = Mathf.Max(best, hit.point.y);
            if (Mathf.Abs(best - from.y) > .6f) throw new InvalidOperationException($"Tower sidewalk: no ground beside the hole at {x:F2}, {z:F2} (found {best}). Has the downtown ground changed?");
            return best - from.y;
        }

        static Mesh Save(Shape s, string name, Transform tower, MeshStore store)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(s.at);
            // The city's ground repeats its textures every 10 m from the map's origin, so the paving joints run on
            mesh.SetUVs(0, s.at.ConvertAll(p => { var w = tower.TransformPoint(p); return new Vector2(w.x, w.z) * .1f; }));
            mesh.SetTriangles(s.triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.RecalculateUVDistributionMetric(0);                              // for texture streaming, see RealWindows.MeasureTextures
            AssetDatabase.AddObjectToAsset(mesh, store);
            return mesh;
        }

        /// <summary>Batch: puts the paving into the saved scene, without building the scene again.</summary>
        public static void InSavedScene()
        {
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath);
            Lay(Object.FindAnyObjectByType<StructureGraph>().transform);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            bool ok = EditorSceneManager.SaveScene(scene);
            Debug.Log($"Tower sidewalk saved {ok}");
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
