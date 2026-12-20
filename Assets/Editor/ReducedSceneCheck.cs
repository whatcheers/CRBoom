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
        public static void VerifyAndCapture()
        {
            EditorSceneManager.OpenScene(ReducedSceneBuilder.ScenePath);
            var area = Object.FindAnyObjectByType<PlayableArea>();
            if (!area) throw new InvalidOperationException("Reduced scene has no playable perimeter.");
            var bounds = PlayableArea.ReducedBounds;
            var vertices = new List<Vector3>();
            var touched = new int[4];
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
                    for (int edge = 0; edge < 4; edge++)
                    {
                        float distance = (PerimeterMeshClip.Axis(p, edge) - PerimeterMeshClip.Edge(bounds, edge)) *
                                         PerimeterMeshClip.Sign(edge);
                        if (distance < -.005f)
                            throw new InvalidOperationException($"Clipped mesh {filter.name} crosses edge {edge} at {p}.");
                        if (collider && distance < .005f) touched[edge]++;
                    }
                }
            }
            if (touched.Any(n => n == 0)) throw new InvalidOperationException("A cut edge has no matching clipped collision surface.");
            var walls = area.GetComponentsInChildren<BoxCollider>().Where(c => c.name.EndsWith(" collision boundary", StringComparison.Ordinal)).ToArray();
            if (walls.Length != 4) throw new InvalidOperationException($"Expected four perimeter walls, found {walls.Length}.");
            Physics.SyncTransforms();
            foreach (var collider in area.LandingSurfaces)
                if (!collider || !collider.enabled) throw new InvalidOperationException("A landing surface is missing or disabled.");

            Debug.Log($"[ReducedCheck] Matched visual and collision edges on {checkedMeshes} clipped meshes; edge contact vertices W/E/S/N: {string.Join("/", touched)}. Four perimeter walls, {area.LandingSurfaces.Length} landing surfaces.");
            CheckCrossing(area, "1st Avenue", new Vector2(-202.6f, 82.3f), new Vector2(-385.2f, -26f));
            CheckCrossing(area, "8th Avenue", new Vector2(306.1f, -562.9f), new Vector2(213.8f, -624.5f), new Vector2(119.9f, -681.9f));
            CheckCrossing(area, "12th Avenue", new Vector2(623.3f, -909.1f), new Vector2(477.7f, -1104.8f));
            Capture(bounds);
        }

        static void CheckCrossing(PlayableArea area, string name, params Vector2[] path)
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

        static void Capture(Rect bounds)
        {
            const float border = 45f;
            const int width = 2400;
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
                var path = Path.GetFullPath("../../screenshots/reduced-map/overhead-reduced.jpg");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, image.EncodeToJPG(94));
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
