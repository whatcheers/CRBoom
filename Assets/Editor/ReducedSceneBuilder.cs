using System;
using System.Collections.Generic;
using System.Linq;
using CedarRally;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AlliantTower.EditorTools
{
    public static class ReducedSceneBuilder
    {
        public const string Folder = "Assets/Generated/Reduced";
        public const string ScenePath = Folder + "/DowntownWalk.unity";
        const string MeshPath = Folder + "/PerimeterMeshes.asset";
        const string BarrierMaterialPath = Folder + "/RoadClosure.mat";
        const float RoadSampleInset = 2f;

        static readonly string[] LandingNames =
        {
            "Ground base", "Far terrain", "Sidewalks", "Roads", "Parking lots",
            "Plazas", "Grass", "Scrub", "Bridge decks", I380Builder.RootName + " Deck",
            I380Builder.RootName + " Asphalt", "Landscape Casino", "Landscape Churches"
        };

        [MenuItem("Alliant Tower/Generate Reduced Downtown Scene")]
        public static void GenerateFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Generate();
        }

        internal static void Generate()
        {
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath, OpenSceneMode.Single);
            var bounds = PlayableArea.ReducedBounds;
            var worldRoots = scene.GetRootGameObjects().Where(IsWorldRoot).ToArray();
            if (worldRoots.Length == 0) throw new InvalidOperationException("DowntownWalk has no city roots.");
            foreach (var root in worldRoots)
                if (PrefabUtility.IsAnyPrefabInstanceRoot(root))
                    PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            var keep = new HashSet<Transform>();
            var buildings = worldRoots.SelectMany(root => root.GetComponentsInChildren<BreakableBuilding>(true)).ToArray();
            int removedBuildings = 0;
            foreach (var building in buildings)
            {
                if (!building) continue;
                var renderer = building.GetComponent<Renderer>();
                Vector3 center = building.footprint ? building.footprint.bounds.center :
                    renderer ? renderer.bounds.center : building.transform.position;
                if (Inside(bounds, center))
                {
                    keep.Add(building.transform);
                    if (building.details) keep.Add(building.details.transform);
                    continue;
                }

                if (building.details && !building.details.transform.IsChildOf(building.transform))
                    Object.DestroyImmediate(building.details.gameObject);
                Object.DestroyImmediate(building.gameObject);
                removedBuildings++;
            }

            foreach (var car in Object.FindObjectsByType<RallyCar>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (car.gameObject.scene == scene && !Inside(bounds, car.transform.position))
                    Object.DestroyImmediate(car.gameObject);
            foreach (var player in Object.FindObjectsByType<Player>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (player.gameObject.scene == scene && !Inside(bounds, player.transform.position))
                    throw new InvalidOperationException("The existing downtown start lies outside the playable area.");

            var meshes = new List<Mesh>();
            var landing = new List<Collider>();
            var exits = new RoadExits(bounds);
            int removedMeshes = 0;
            foreach (var root in worldRoots)
            {
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (!filter || !filter.sharedMesh || HasKeptAncestor(filter.transform, keep)) continue;
                    var renderer = filter.GetComponent<MeshRenderer>();
                    var collider = filter.GetComponent<MeshCollider>();
                    var name = filter.name;
                    if (!filter.gameObject.activeInHierarchy)
                    {
                        // Preserve disabled source placeholders that still sit in the retained city.
                        if (renderer && !Overlaps(bounds, renderer.bounds))
                            Object.DestroyImmediate(filter.gameObject);
                        continue;
                    }

                    if (renderer && !Overlaps(bounds, renderer.bounds))
                    {
                        Object.DestroyImmediate(filter.gameObject);
                        removedMeshes++;
                        continue;
                    }

                    bool road = name == "Roads" || name == "Bridge decks" || name == I380Builder.RootName + " Asphalt";
                    bool crosses = !renderer || !Encloses(bounds, renderer.bounds);
                    if (road || crosses)
                    {
                        Mesh source = filter.sharedMesh;
                        if (!source.isReadable)
                            throw new InvalidOperationException($"Mesh {name} must be CPU-readable to generate the perimeter.");
                        var clip = new PerimeterMeshClip(source, filter.transform, bounds);
                        Mesh clipped = clip.Build(road ? exits.AddTriangle : null);
                        if (!clipped)
                        {
                            Object.DestroyImmediate(filter.gameObject);
                            removedMeshes++;
                            continue;
                        }
                        if (crosses)
                        {
                            filter.sharedMesh = clipped;
                            meshes.Add(clipped);
                            if (collider)
                            {
                                // Rendering and collision use the same clipped surface.
                                collider.sharedMesh = null;
                                collider.sharedMesh = clipped;
                            }
                        }
                        else Object.DestroyImmediate(clipped);
                    }

                    if (collider && LandingNames.Contains(name)) landing.Add(collider);
                }

                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    if (!renderer.GetComponent<MeshFilter>() && !HasKeptAncestor(renderer.transform, keep)
                        && !Inside(bounds, renderer.bounds.center))
                        Object.DestroyImmediate(renderer.gameObject);
            }

            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Generated", "Reduced");
            var edgeRoot = new GameObject("Playable perimeter");
            var area = edgeRoot.AddComponent<PlayableArea>();
            area.LandingSurfaces = landing.ToArray();
            BuildWalls(bounds, edgeRoot.transform);
            int closureCount = exits.Build(edgeRoot.transform, ClosureMaterial());

            if (landing.Count == 0 || closureCount == 0)
                throw new InvalidOperationException("Reduced scene has no landing surfaces or road closures.");

            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.DeleteAsset(MeshPath);
            AssetDatabase.CreateAsset(store, MeshPath);
            foreach (var mesh in meshes) AssetDatabase.AddObjectToAsset(mesh, store);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save the reduced DowntownWalk scene.");
            Debug.Log($"[ReducedScene] Retained {buildings.Length - removedBuildings} buildings, removed {removedBuildings} buildings and {removedMeshes} meshes, clipped {meshes.Count} meshes, added {closureCount} road closures and {landing.Count} landing surfaces.");
        }

        static bool IsWorldRoot(GameObject root) =>
            root.name.StartsWith("downtown_cedar_rapids", StringComparison.Ordinal) ||
            root.name.StartsWith("CityTile_", StringComparison.Ordinal) ||
            root.name == I380Builder.RootName;

        internal static bool Inside(Rect r, Vector3 p) => p.x >= r.xMin && p.x <= r.xMax && p.z >= r.yMin && p.z <= r.yMax;
        static bool Encloses(Rect r, Bounds b) => Inside(r, b.min) && Inside(r, b.max);
        static bool Overlaps(Rect r, Bounds b) =>
            b.max.x >= r.xMin && b.min.x <= r.xMax && b.max.z >= r.yMin && b.min.z <= r.yMax;

        static bool HasKeptAncestor(Transform t, HashSet<Transform> keep)
        {
            for (; t; t = t.parent)
                if (keep.Contains(t)) return true;
            return false;
        }

        static Vector3 EdgePosition(int edge, float plane, float along, float y) =>
            edge < 2 ? new Vector3(plane, y, along) : new Vector3(along, y, plane);

        static void BuildWalls(Rect bounds, Transform parent)
        {
            string[] directions = { "West", "East", "South", "North" };
            for (int edge = 0; edge < directions.Length; edge++)
            {
                const float thickness = 4f;
                float plane = PerimeterMeshClip.Edge(bounds, edge) - PerimeterMeshClip.Sign(edge) * thickness * 0.5f;
                float length = edge < 2 ? bounds.height : bounds.width;
                float along = edge < 2 ? bounds.center.y : bounds.center.x;
                var wall = new GameObject(directions[edge] + " collision boundary");
                wall.transform.SetParent(parent, false);
                wall.transform.position = EdgePosition(edge, plane, along, 125f);
                wall.AddComponent<BoxCollider>().size = EdgePosition(edge, thickness, length + 2f * thickness, 650f);
            }
        }

        static Material ClosureMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(BarrierMaterialPath);
            if (material) return material;
            material = new Material(Shader.Find("Standard"))
            {
                color = new Color(0.95f, 0.29f, 0.045f)
            };
            AssetDatabase.CreateAsset(material, BarrierMaterialPath);
            return material;
        }

        sealed class RoadExits
        {
            readonly Rect bounds;
            readonly List<(int edge, float start, float end, float y)> spans = new();
            public RoadExits(Rect bounds) => this.bounds = bounds;

            public void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
            {
                if (Vector3.Cross(b - a, c - a).normalized.y < .55f) return;
                for (int edge = 0; edge < 4; edge++)
                {
                    float plane = PerimeterMeshClip.Edge(bounds, edge) + PerimeterMeshClip.Sign(edge) * RoadSampleInset;
                    float da = PerimeterMeshClip.Axis(a, edge) - plane;
                    float db = PerimeterMeshClip.Axis(b, edge) - plane;
                    float dc = PerimeterMeshClip.Axis(c, edge) - plane;
                    if (Mathf.Min(da, db, dc) > 0f || Mathf.Max(da, db, dc) < 0f) continue;

                    float min = float.PositiveInfinity, max = float.NegativeInfinity, sumY = 0f;
                    int count = 0;
                    Intersect(a, b, da, db);
                    Intersect(b, c, db, dc);
                    Intersect(c, a, dc, da);
                    min = Mathf.Max(min, edge < 2 ? bounds.yMin : bounds.xMin);
                    max = Mathf.Min(max, edge < 2 ? bounds.yMax : bounds.xMax);
                    if (max > min) spans.Add((edge, min, max, sumY / count));

                    void Intersect(Vector3 from, Vector3 to, float first, float last)
                    {
                        if ((first > 0f && last > 0f) || (first < 0f && last < 0f) || first == last) return;
                        var point = Vector3.LerpUnclamped(from, to, first / (first - last));
                        float along = PerimeterMeshClip.Along(point, edge);
                        min = Mathf.Min(min, along);
                        max = Mathf.Max(max, along);
                        sumY += point.y;
                        count++;
                    }
                }
            }

            public int Build(Transform parent, Material material)
            {
                var merged = new List<(int edge, float start, float end, float y)>();
                foreach (var span in spans.OrderBy(s => s.edge).ThenBy(s => s.start))
                {
                    int match = merged.FindLastIndex(m => m.edge == span.edge && m.end + .6f >= span.start && Mathf.Abs(m.y - span.y) < .7f);
                    if (match < 0) merged.Add(span);
                    else
                    {
                        var m = merged[match];
                        if (span.end > m.end) merged[match] = (m.edge, m.start, span.end, Mathf.Max(m.y, span.y));
                    }
                }

                int count = 0;
                foreach (var span in merged)
                {
                    if (span.end - span.start < 1f) continue;
                    float plane = PerimeterMeshClip.Edge(bounds, span.edge) +
                                  PerimeterMeshClip.Sign(span.edge) * RoadSampleInset;
                    var closure = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    closure.name = $"Road closure {++count}";
                    closure.transform.SetParent(parent, false);
                    closure.transform.position = EdgePosition(span.edge, plane, (span.start + span.end) * .5f, span.y + .35f);
                    closure.transform.localScale = EdgePosition(span.edge, .75f, span.end - span.start, 1.15f);
                    closure.GetComponent<MeshRenderer>().sharedMaterial = material;
                }
                return count;
            }
        }
    }
}
