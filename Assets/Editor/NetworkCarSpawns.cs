using System.Collections.Generic;
using System.Linq;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CedarRally.EditorTools
{
    public static class NetworkCarSpawns
    {
        static string preparedPath;
        static List<Pose> prepared;

        static RallyCar[] Cars(Scene scene) => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RallyCar>(true))
            .OrderBy(car => car.name, System.StringComparer.Ordinal).ToArray();

        // Build callbacks can run with an inactive physics scene. Validate against
        // the loaded source beforehand, retaining only the poses, never scene objects.
        public static void Prepare(string path, string builtAs = null)
        {
            prepared = null;
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                prepared = FindPoses(scene, Cars(scene));
                preparedPath = builtAs ?? path;                   // a build may use a temporary copy of the scene
            }
            finally
            {
                if (opened) EditorSceneManager.CloseScene(scene, true);
            }
        }

        public static bool Ready(Scene scene) => prepared != null && preparedPath == scene.path;

        public static void EnsureEight(Scene scene)
        {
            var cars = Cars(scene);
            if (cars.Length >= 8) return;
            var poses = prepared != null && preparedPath == scene.path
                ? prepared : FindPoses(scene, cars);
            prepared = null;
            if (cars.Length + poses.Count != 8 || cars.Length == 0)
                throw new BuildFailedException("Car roster changed after spawn validation");
            for (int i = 0; i < poses.Count; i++)
            {
                var clone = Object.Instantiate(cars[i % cars.Length].gameObject, poses[i].position, poses[i].rotation);
                SceneManager.MoveGameObjectToScene(clone, scene);
                clone.name = "Rally Car Reserve " + (cars.Length + i + 1);
            }
            Debug.Log($"CRNET validated {poses.Count} reserve car spawns, eight cars total");
        }

        static List<Pose> FindPoses(Scene scene, RallyCar[] cars)
        {
            var result = new List<Pose>();
            if (cars.Length >= 8) return result;
            Physics.SyncTransforms();
            var physics = scene.GetPhysicsScene();
            var hits = new RaycastHit[64];
            var overlaps = new Collider[64];
            var occupied = cars.Select(car => car.transform.position).ToList();

            bool Road(Vector3 probe, out Vector3 ground)
            {
                ground = default;
                int n = physics.Raycast(probe + Vector3.up * 3f, Vector3.down, hits, 6f, ~0, QueryTriggerInteraction.Ignore);
                if (n == hits.Length) return false;
                float nearest = float.PositiveInfinity;
                bool road = false;
                for (int j = 0; j < n; j++)
                {
                    var hit = hits[j];
                    if (hit.collider.gameObject.scene != scene || hit.distance >= nearest) continue;
                    nearest = hit.distance;
                    ground = hit.point;
                    road = hit.collider.name == "Roads" && hit.normal.y > .98f;
                }
                return road;
            }

            bool Clear(Vector3 ground, Quaternion rotation)
            {
                foreach (float x in new[] { -1.1f, 1.1f })
                foreach (float z in new[] { -2.5f, 0f, 2.5f, 6f })
                {
                    if (!Road(ground + rotation * new Vector3(x, 0, z), out var point) ||
                        Mathf.Abs(point.y - ground.y) > .13f) return false;
                }
                int count = physics.OverlapBox(ground + Vector3.up * 1.2f + rotation * Vector3.forward * 1.75f,
                    new Vector3(1.3f, 1f, 4.5f), overlaps, rotation, ~0, QueryTriggerInteraction.Ignore);
                if (count == overlaps.Length) return false;
                for (int j = 0; j < count; j++)
                    if (overlaps[j].gameObject.scene == scene) return false;
                return true;
            }

            // Start on the already drive-tested stretch in front of each parked car.
            for (int distance = 12; distance <= 28; distance += 4)
            foreach (var car in cars)
            {
                var rotation = Quaternion.Euler(0, car.transform.eulerAngles.y, 0);
                var probe = car.transform.position + rotation * Vector3.forward * distance;
                if (!Road(probe, out var ground) ||
                    occupied.Any(p => (p - ground).sqrMagnitude < 100f) || !Clear(ground, rotation)) continue;
                occupied.Add(ground);
                result.Add(new Pose(ground + Vector3.up * (RallyCarSpawner.RideHeight + .15f), rotation));
                if (occupied.Count == 8) return result;
            }
            throw new BuildFailedException($"Found only {occupied.Count} safe car spawns in {scene.path}");
        }
    }
}
