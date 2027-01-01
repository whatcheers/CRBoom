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
            I380Builder.RootName + " Asphalt", "Landscape Casino", "Landscape Churches", "Landscape Federal Courthouse"
        };

        [MenuItem("Alliant Tower/Generate Reduced Downtown Scene")]
        public static void GenerateFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Generate();
        }

        internal static void Generate()
        {
            var scene = EditorSceneManager.OpenScene(DowntownSceneBuilder.ScenePath, OpenSceneMode.Single);
            Reduce(scene, new PlayableRegion(PlayableArea.PartsFor(BuiltTiles(scene))), ScenePath, MeshPath);
        }

        // Cuts the open scene down to the region and saves it under the given names
        internal static void Reduce(Scene scene, PlayableRegion region, string scenePath, string meshPath)
        {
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
                // A building that only reaches over the edge stays whole: the ground under it is cut out, and without it there is a hole to fall into
                Bounds size = building.footprint ? building.footprint.bounds :
                    renderer ? renderer.bounds : new Bounds(building.transform.position, Vector3.zero);
                if (region.Overlaps(size))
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
                if (car.gameObject.scene == scene && !region.Covers(car.transform.position))
                    Object.DestroyImmediate(car.gameObject);
            foreach (var player in Object.FindObjectsByType<Player>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (player.gameObject.scene == scene && !region.Covers(player.transform.position))
                    throw new InvalidOperationException("The existing downtown start lies outside the playable area.");

            var meshes = new List<Mesh>();
            var landing = new List<Collider>();
            var exits = new RoadExits(region);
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
                        if (renderer && !region.Overlaps(renderer.bounds))
                            Object.DestroyImmediate(filter.gameObject);
                        continue;
                    }

                    if (renderer && !region.Overlaps(renderer.bounds))
                    {
                        Object.DestroyImmediate(filter.gameObject);
                        removedMeshes++;
                        continue;
                    }

                    bool road = name == "Roads" || name == "Bridge decks" || name == I380Builder.RootName + " Asphalt";
                    bool crosses = !renderer || !region.Encloses(renderer.bounds);
                    if (road || crosses)
                    {
                        Mesh source = filter.sharedMesh;
                        if (!source.isReadable)
                            throw new InvalidOperationException($"Mesh {name} must be CPU-readable to generate the perimeter.");
                        var clip = new PerimeterMeshClip(source, filter.transform, region);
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
                        && !region.Covers(renderer.bounds.center))
                        Object.DestroyImmediate(renderer.gameObject);
            }

            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Generated", "Reduced");
            var edgeRoot = new GameObject("Playable perimeter");
            var area = edgeRoot.AddComponent<PlayableArea>();
            area.Parts = region.Rects;
            area.LandingSurfaces = landing.ToArray();
            BuildWalls(region, edgeRoot.transform);
            int closureCount = exits.Build(edgeRoot.transform, ClosureMaterial());

            if (landing.Count == 0 || closureCount == 0)
                throw new InvalidOperationException("Reduced scene has no landing surfaces or road closures.");

            var store = ScriptableObject.CreateInstance<MeshStore>();
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(store, meshPath);
            foreach (var mesh in meshes) AssetDatabase.AddObjectToAsset(mesh, store);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene, scenePath))
                throw new InvalidOperationException("Could not save the reduced DowntownWalk scene.");
            Debug.Log($"[ReducedScene] Retained {buildings.Length - removedBuildings} buildings, removed {removedBuildings} buildings and {removedMeshes} meshes, clipped {meshes.Count} meshes, added {closureCount} road closures and {landing.Count} landing surfaces. Region: {region.Rects.Length} rectangles, {region.Edges.Length} outside edges, {string.Join(" | ", region.Rects.Select(r => $"x {r.xMin:F0}..{r.xMax:F0} z {r.yMin:F0}..{r.yMax:F0}"))}.");
        }

        static bool IsWorldRoot(GameObject root) =>
            root.name.StartsWith("downtown_cedar_rapids", StringComparison.Ordinal) ||
            root.name.StartsWith("CityTile_", StringComparison.Ordinal) ||
            root.name == I380Builder.RootName;

        // Only tiles that stand in the scene: a tile listed as built but not imported would leave a hole to fall through
        static IEnumerable<Vector2Int> BuiltTiles(Scene scene)
        {
            var roots = new HashSet<string>(scene.GetRootGameObjects().Select(g => g.name));
            foreach (var (fbx, tile) in DowntownSceneBuilder.ManifestTiles())
                if (roots.Contains(DowntownSceneBuilder.TilePrefix + System.IO.Path.GetFileNameWithoutExtension(fbx))) yield return tile;
        }

        static bool HasKeptAncestor(Transform t, HashSet<Transform> keep)
        {
            for (; t; t = t.parent)
                if (keep.Contains(t)) return true;
            return false;
        }

        static Vector3 EdgeSize(int side, float across, float along, float y) =>
            side < 2 ? new Vector3(across, y, along) : new Vector3(along, y, across);

        static void BuildWalls(PlayableRegion region, Transform parent)
        {
            const float thickness = 4f;
            foreach (var edge in region.Edges)
            {
                // Past an outward corner to close it, but not past an inward one: that would stand in the playable part
                float start = edge.Start - (edge.OuterStart ? thickness : 0), end = edge.End + (edge.OuterEnd ? thickness : 0);
                var wall = new GameObject(edge.Name + " collision boundary");
                wall.transform.SetParent(parent, false);
                wall.transform.position = edge.Point((start + end) * .5f, -thickness * .5f, 125f);
                wall.AddComponent<BoxCollider>().size = EdgeSize(edge.Side, thickness, end - start, 650f);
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
            const float LongestClosure = 60f;                                     // m: a road that runs along the edge gets a row of them, each at its own height
            readonly PlayableRegion.Edge[] edges;
            readonly List<(int edge, float start, float end, float y)> spans = new();
            public RoadExits(PlayableRegion region) => edges = region.Edges;

            public void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
            {
                if (Vector3.Cross(b - a, c - a).normalized.y < .55f) return;
                for (int i = 0; i < edges.Length; i++)
                {
                    int edge = edges[i].Side;
                    float plane = edges[i].Plane + edges[i].Inward * RoadSampleInset;
                    float da = PerimeterMeshClip.Axis(a, edge) - plane;
                    float db = PerimeterMeshClip.Axis(b, edge) - plane;
                    float dc = PerimeterMeshClip.Axis(c, edge) - plane;
                    if (Mathf.Min(da, db, dc) > 0f || Mathf.Max(da, db, dc) < 0f) continue;

                    float min = float.PositiveInfinity, max = float.NegativeInfinity, sumY = 0f;
                    int count = 0;
                    Intersect(a, b, da, db);
                    Intersect(b, c, db, dc);
                    Intersect(c, a, dc, da);
                    min = Mathf.Max(min, edges[i].Start);
                    max = Mathf.Min(max, edges[i].End);
                    if (max > min) spans.Add((i, min, max, sumY / count));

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
                    int match = merged.FindLastIndex(m => m.edge == span.edge && m.end + .6f >= span.start && Mathf.Abs(m.y - span.y) < .7f
                        && Mathf.Max(m.end, span.end) - m.start <= LongestClosure);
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
                    var edge = edges[span.edge];
                    var closure = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    closure.name = $"Road closure {++count}";
                    closure.transform.SetParent(parent, false);
                    closure.transform.position = edge.Point((span.start + span.end) * .5f, RoadSampleInset, span.y + .35f);
                    closure.transform.localScale = EdgeSize(edge.Side, .75f, span.end - span.start, 1.15f);
                    closure.GetComponent<MeshRenderer>().sharedMaterial = material;
                }
                return count;
            }
        }
    }
}
