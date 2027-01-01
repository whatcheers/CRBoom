using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AlliantTower.EditorTools
{
    public static class ReducedSceneCheck
    {
        public static void VerifyAndCapture() => Verify(ReducedSceneBuilder.ScenePath, "../../screenshots/reduced-map/overhead-reduced.jpg");

        internal static void Verify(string scenePath, string picture)
        {
            EditorSceneManager.OpenScene(scenePath);
            var area = Object.FindAnyObjectByType<PlayableArea>();
            if (!area) throw new InvalidOperationException("Reduced scene has no playable perimeter.");
            var region = area.Shape;
            var vertices = new List<Vector3>();
            var touched = new int[region.Edges.Length];
            int checkedMeshes = 0;
            foreach (var filter in Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                var mesh = filter.sharedMesh;
                if (!mesh || !mesh.name.EndsWith(" (perimeter)", StringComparison.Ordinal)) continue;
                checkedMeshes++;
                var collider = filter.GetComponent<MeshCollider>();
                if (collider && collider.sharedMesh != mesh)
                    throw new InvalidOperationException($"Collision mesh differs from the rendered perimeter on {filter.name}.");

                mesh.GetVertices(vertices);
                foreach (var v in vertices)
                {
                    var p = filter.transform.TransformPoint(v);
                    if (region.Outside(p) > .005f)
                        throw new InvalidOperationException($"Clipped mesh {filter.name} leaves the playable region at {p}.");
                    if (!collider) continue;
                    for (int i = 0; i < touched.Length; i++)
                    {
                        var edge = region.Edges[i];
                        float along = PerimeterMeshClip.Along(p, edge.Side);
                        if (Mathf.Abs(PerimeterMeshClip.Axis(p, edge.Side) - edge.Plane) < .005f && along >= edge.Start && along <= edge.End) touched[i]++;
                    }
                }
            }
            if (touched.Any(n => n == 0)) throw new InvalidOperationException("A cut edge has no matching clipped collision surface.");
            var walls = area.GetComponentsInChildren<BoxCollider>().Where(c => c.name.EndsWith(" collision boundary", StringComparison.Ordinal)).ToArray();
            if (walls.Length != region.Edges.Length) throw new InvalidOperationException($"Expected {region.Edges.Length} perimeter walls, found {walls.Length}.");
            Physics.SyncTransforms();
            CheckWalls(region, walls);
            foreach (var collider in area.LandingSurfaces)
                if (!collider || !collider.enabled) throw new InvalidOperationException("A landing surface is missing or disabled.");

            Debug.Log($"[ReducedCheck] Matched visual and collision edges on {checkedMeshes} clipped meshes; edge contact vertices {string.Join(", ", region.Edges.Select((e, i) => $"{e.Name} at {e.Plane:F0}: {touched[i]}"))}. {walls.Length} perimeter walls, {area.LandingSurfaces.Length} landing surfaces.");
            // The picture first: it is what shows why a crossing failed
            Capture(region.Bounds, picture);
            var faults = new List<string>();
            void CheckCrossing(PlayableArea on, string name, params Vector2[] path)
            {
                if (path.Any(p => !region.Contains(p.x, p.y))) { Debug.Log($"[ReducedCheck] {name} crossing skipped: its tile is not built."); return; }
                try { Crossing(on, name, path); }
                catch (InvalidOperationException e) { faults.Add(e.Message); Debug.LogError("[ReducedCheck] " + e.Message); }
            }
            CheckCrossing(area, "1st Avenue", new Vector2(-202.6f, 82.3f), new Vector2(-385.2f, -26f));
            CheckCrossing(area, "1st Avenue West", new Vector2(-948f, -296.2f), new Vector2(-1002f, -322.2f));
            CheckCrossing(area, "8th Avenue SW", new Vector2(-948f, -954.6f), new Vector2(-1002f, -953.7f));
            CheckCrossing(area, "Rockford Road SW", new Vector2(-1302.7f, -786.7f), new Vector2(-1310.9f, -822.6f));
            CheckCrossing(area, "15th Street SE", new Vector2(1445.9f, 777.7f), new Vector2(1445.2f, 831.7f));
            CheckCrossing(area, "8th Avenue", new Vector2(306.1f, -562.9f), new Vector2(213.8f, -624.5f), new Vector2(119.9f, -681.9f));
            CheckCrossing(area, "12th Avenue", new Vector2(623.3f, -909.1f), new Vector2(477.7f, -1104.8f));
            CheckCrossing(area, "C Street SW over Prairie Creek", new Vector2(2334, -3005), new Vector2(2358, -3060));
            CheckCrossing(area, "C Street SW over US 30", new Vector2(2531, -5555), new Vector2(2532.6f, -5628));
            CheckCrossing(area, "Otis Road SE", new Vector2(7136, -1081), new Vector2(7174, -1073), new Vector2(7205, -1066));
            CheckCrossing(area, "US 30 westbound bridge", new Vector2(2993, -5599), new Vector2(2896, -5597));
            if (faults.Count > 0) throw new InvalidOperationException($"{faults.Count} crossing(s) failed: {string.Join(" ", faults)}");
        }

        // A wall must stand outside everywhere, and every edge must be closed along its whole length, corners included
        static void CheckWalls(PlayableRegion region, BoxCollider[] walls)
        {
            foreach (var wall in walls)
            {
                var b = wall.bounds;
                foreach (var r in region.Rects)
                    if (b.max.x > r.xMin + .01f && b.min.x < r.xMax - .01f && b.max.z > r.yMin + .01f && b.min.z < r.yMax - .01f)
                        throw new InvalidOperationException($"{wall.name} at {b.center} stands inside the playable region.");
            }
            foreach (var edge in region.Edges)
                for (int i = 0, n = Mathf.CeilToInt(edge.Length / 10); i <= n; i++)
                {
                    float along = Mathf.Lerp(edge.Start + .1f, edge.End - .1f, i / (float)n);
                    var outside = edge.Point(along, -1, 125);
                    if (!region.Contains(outside.x, outside.z) && !walls.Any(w => w.bounds.Contains(outside)))
                        throw new InvalidOperationException($"The {edge.Name} edge at {edge.Plane:F0} is open at {along:F0}.");
                }
        }

        static void Crossing(PlayableArea area, string name, params Vector2[] path)
        {
            const float spacing = 2f;
            var surfaces = new HashSet<Collider>(area.LandingSurfaces);
            float? previousY = null;
            for (int segment = 1; segment < path.Length; segment++)
            {
                var start = path[segment - 1];
                var end = path[segment];
                int intervals = Mathf.CeilToInt(Vector2.Distance(start, end) / spacing);
                for (int i = 0; i <= intervals; i++)
                {
                    var p = Vector2.Lerp(start, end, (float)i / intervals);
                    var origin = new Vector3(p.x, 120f, p.y);
                    if (!Physics.Raycast(origin, Vector3.down, out var hit, 200f, ~0, QueryTriggerInteraction.Ignore) ||
                        !surfaces.Contains(hit.collider) || hit.normal.y < .7f ||
                        (previousY.HasValue && Mathf.Abs(hit.point.y - previousY.Value) > .8f))
                        throw new InvalidOperationException($"{name} crossing lacks continuous road support near {p}.");
                    previousY = hit.point.y;
                }
            }
            Debug.Log($"[ReducedCheck] {name} crossing has continuous driveable collision support.");
        }

        static void Capture(Rect bounds, string picture)
        {
            const float border = 45f;
            int width = Mathf.Clamp(Mathf.RoundToInt(bounds.width * .45f), 2400, 4800);
            float aspect = (bounds.width + 2f * border) / (bounds.height + 2f * border);
            int height = Mathf.RoundToInt(width / aspect);
            var cameraObject = new GameObject("Overhead verification camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.transform.SetPositionAndRotation(new Vector3(bounds.center.x, 700f, bounds.center.y), Quaternion.Euler(90f, 0, 0));
            camera.orthographic = true;
            camera.orthographicSize = bounds.height * .5f + border;
            camera.aspect = aspect;
            camera.farClipPlane = 1100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.17f, .21f, .23f);
            RenderSettings.fog = false;

            var render = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = render;
                camera.Render();
                RenderTexture.active = render;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                var path = Path.GetFullPath(picture);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, image.EncodeToJPG(94));
                // for make_tile_qa_sheet.py, which cuts the picture into tiles
                File.WriteAllText(Path.ChangeExtension(path, ".json"), FormattableString.Invariant(
                    $"{{\"bounds\": [{bounds.xMin}, {bounds.yMin}, {bounds.xMax}, {bounds.yMax}], \"border\": {border}}}\n"));
                Debug.Log("[ReducedCheck] Overhead capture written to " + path);
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(render);
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(cameraObject);
            }
        }
    }
}
