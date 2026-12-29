using UnityEngine;

namespace AlliantTower
{
    /// <summary>Snapshot the standing walls at detonation. All queries run on the Unity thread.</summary>
    public static class BlastPaths
    {
        public struct Echo
        {
            public Vector3 point;
            public float distance, gain, cutoff;
        }

        const int World = CedarRally.Player.World;
        const QueryTriggerInteraction Ignore = QueryTriggerInteraction.Ignore;
        const int Directions = 32;
        const float Reach = 240;
        static readonly Vector3[] probes = DirectionsAroundStreet();

        static Vector3[] DirectionsAroundStreet()
        {
            var rays = new Vector3[Directions + 1];
            for (int i = 0; i < Directions; i++)
            {
                float angle = i * (Mathf.PI * 2 / Directions);
                rays[i] = new Vector3(Mathf.Cos(angle), i % 2 == 0 ? .04f : .45f, Mathf.Sin(angle)).normalized;
            }
            rays[Directions] = Vector3.up;
            return rays;
        }

        static bool StandingBuilding(Collider collider)
        {
            if (collider.TryGetComponent<BreakableBuilding>(out var shell)) return !shell.Collapsed;
            // Tower and downtown pieces belong to floors. Props and sculptures also use Piece.
            if (collider.TryGetComponent<Piece>(out var piece))
                return !piece.IsBroken && collider.GetComponentInParent<FloorMesh>();
            // City Hall uses mesh colliders for its structure and boxes for furniture.
            return collider is MeshCollider && collider.GetComponentInParent<CityHallBuilding>();
        }

        public static float Trace(Vector3 origin, Vector3 listener, Echo[] results, out int count, out float obstruction,
            bool buildingsOnly = false)
        {
            count = 0;
            obstruction = 0;
            float direct = Vector3.Distance(origin, listener);
            if (direct > .1f && Physics.Linecast(origin, listener, out var barrier, World, Ignore))
            {
                obstruction = .95f;
                bool canEcho = !buildingsOnly || StandingBuilding(barrier.collider);
                // Probe both edges and the roof. A short clear detour lets more treble through.
                Vector3 side = Vector3.Cross(Vector3.up, listener - origin).normalized;
                float best = float.PositiveInfinity;
                for (float span = 2; span <= 32; span *= 4)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        var edge = barrier.point + (i == 2 ? Vector3.up : i == 0 ? side : -side) * span;
                        if (Physics.Linecast(origin, edge, World, Ignore) || Physics.Linecast(listener, edge, World, Ignore)) continue;
                        float length = Vector3.Distance(origin, edge) + Vector3.Distance(listener, edge);
                        if (length >= best) continue;
                        best = length;
                        obstruction = Mathf.Lerp(.45f, .9f, (length - direct) / 25);
                        if (canEcho && results.Length > 0)
                        {
                            results[0] = new Echo { point = edge, distance = length, gain = .46f * (1 - obstruction), cutoff = 2300 };
                            count = 1;
                        }
                    }
                    if (best < float.PositiveInfinity) break;
                }
            }

            float enclosure = 0;
            foreach (var ray in probes)
            {
                if (!Physics.Raycast(origin, ray, out var hit, Reach, World, Ignore)) continue;
                if (hit.distance < .4f || hit.collider.bounds.size.sqrMagnitude < 4) continue;
                if (buildingsOnly && !StandingBuilding(hit.collider)) continue;
                enclosure += 1 / (1 + hit.distance / 95);

                // Mirror the source in this plane. The specular point must actually land
                // on a face, with a clear path from the source and back to the listener.
                Vector3 normal = hit.normal;
                float a = Vector3.Dot(origin - hit.point, normal), b = Vector3.Dot(listener - hit.point, normal);
                if (a <= .1f || b <= .1f) continue;
                Vector3 point = Vector3.Lerp(origin - 2 * a * normal, listener, a / (a + b));
                float first = Vector3.Distance(origin, point);
                float total = first + Vector3.Distance(listener, point);
                if (total < direct + 3 || total > direct + 2 * Reach) continue;
                if (!Physics.Raycast(origin, point - origin, out var face, first + .12f, World, Ignore)
                    || Mathf.Abs(face.distance - first) > .12f || Vector3.Dot(face.normal, normal) < .98f) continue;
                if (buildingsOnly && face.collider != hit.collider && !StandingBuilding(face.collider)) continue;
                point = face.point + face.normal * .05f;
                if (Physics.Linecast(listener, point, World, Ignore)) continue;

                // A broad wall may be found by several probes. Keep distinct arrivals.
                bool duplicate = false;
                for (int i = 0; i < count; i++)
                    if ((results[i].point - point).sqrMagnitude < 9) { duplicate = true; break; }
                if (duplicate || results.Length == 0) continue;
                Surface(face.collider, out float strength, out float cutoff);
                float gain = strength * (direct + 30) / (total + 30);
                int index = count;
                if (index == results.Length && results[index - 1].gain >= gain) continue;
                if (index < results.Length) count++;
                else index--;
                while (index > 0 && results[index - 1].gain < gain)
                {
                    results[index] = results[index - 1];
                    index--;
                }
                results[index] = new Echo { point = point, distance = total, gain = gain, cutoff = cutoff };
            }
            return Mathf.Clamp01(1.6f * enclosure / probes.Length);
        }

        static void Surface(Collider collider, out float gain, out float cutoff)
        {
            var material = collider.TryGetComponent<Renderer>(out var renderer) ? renderer.sharedMaterial : null;
            string name = material ? material.name : collider.sharedMaterial ? collider.sharedMaterial.name : collider.name;
            bool Is(string word) => name.IndexOf(word, System.StringComparison.OrdinalIgnoreCase) >= 0;
            if (Is("glass") || Is("window")) { gain = .32f; cutoff = 10500; }
            else if (Is("steel") || Is("metal")) { gain = .43f; cutoff = 13500; }
            else if (Is("brick")) { gain = .3f; cutoff = 4900; }
            else if (Is("wood") || Is("tree")) { gain = .17f; cutoff = 2800; }
            else { gain = .38f; cutoff = 7400; }
        }
    }
}
