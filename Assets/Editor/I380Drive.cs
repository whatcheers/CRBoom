using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CedarRally;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    public static partial class I380Builder
    {
        // Batchmode only. Drive the saved colliders, including the metres left to the street
        // at each trimmed end and a short continuation on the host at each merge.
        public static void DriveRamps()
        {
            var chains = AuditChains();
            var template = GameObject.Find("Rally Car Blue");
            if (!template) throw new System.Exception("I380Drive missing Rally Car Blue");
            var cars = Object.FindObjectsByType<RallyCar>(FindObjectsSortMode.None);
            var mode = Physics.simulationMode;
            int complete = 0, partialCount = 0, skipped = 0, failed = 0;
            float metres = 0;
            try
            {
                foreach (var car in cars) car.gameObject.SetActive(false);
                Physics.simulationMode = SimulationMode.Script;
                Physics.SyncTransforms();
                foreach (var c in chains.Where(c => !c.mainline))
                {
                    var spans = Runs(c, k => true);
                    if (spans.Count == 0)
                    {
                        Debug.Log($"I380Drive SKIP {c.name} no built segments, from {c.P[0]} to {c.P[c.n - 1]}");
                        skipped++;
                    }
                    foreach (var (a, b) in spans)
                    {
                        int first = Mathf.RoundToInt(a / c.step), last = Mathf.RoundToInt(b / c.step);
                        // StreetEnd deliberately trims the mesh, not the route.
                        int trim = Mathf.Min(Mathf.CeilToInt(StreetTrim / c.step), c.n / 4);
                        if (first <= trim && c.street[first]) first = 0;
                        if (last >= c.n - 1 - trim && c.street[last]) last = c.n - 1;
                        bool full = first == 0 && last == c.n - 1;
                        if (!full) partialCount++;
                        var path = new List<Vector3>();
                        void HostExtension(int k, int dir)
                        {
                            if (!c.tied[k] || !Host(c, k, out var host, out _)) return;
                            var road = host.c;
                            int sign = Vector3.Dot(road.F[host.k], c.F[k]) < 0 ? -1 : 1;
                            for (int i = 1; i <= 7; i++)
                            {
                                int j = host.k + dir * sign * i;
                                if (j < 0 || j >= road.n || !road.valid[j]) break;
                                if (dir < 0) path.Insert(0, road.P[j]);
                                else path.Add(road.P[j]);
                            }
                        }
                        if (first == 0) HostExtension(first, -1);
                        for (int i = first; i <= last; i++) path.Add(c.P[i]);
                        if (last == c.n - 1) HostExtension(last, 1);
                        string label = $"{c.name} samples={first}..{last}/{c.n - 1} {(full ? "full" : "partial")}";
                        if (!DriveSpan(template, path, label, out float travelled)) failed++;
                        else if (full) complete++;
                        metres += travelled;
                    }
                }
            }
            finally
            {
                Physics.simulationMode = mode;
                foreach (var car in cars) car.gameObject.SetActive(true);
                Physics.SyncTransforms();
            }
            Debug.Log($"I380Drive summary fullPass={complete} failedSpans={failed} partialSpans={partialCount} skipped={skipped} driven={metres:F0}m");
            if (failed > 0 || complete == 0) throw new System.Exception($"I380Drive failed spans={failed}, full passes={complete}");
        }

        static bool DriveSpan(GameObject template, List<Vector3> path, string label, out float travelled)
        {
            travelled = 0;
            var start = path[0];
            var hit = Physics.RaycastAll(start + Vector3.up * 2, Vector3.down, 4)
                .Where(h => h.normal.y > .8f && (IsRoadish(h.collider.name) || h.collider.name == RootName + " Asphalt"))
                .OrderBy(h => h.distance).FirstOrDefault();
            if (!hit.collider)
            {
                Debug.Log($"I380Drive FAIL {label} at={start} missing starting road");
                return false;
            }
            var forward = Vector3.ProjectOnPlane(path[1] - start, hit.normal).normalized;
            var go = Object.Instantiate(template, hit.point + Vector3.up * RallyCarSpawner.RideHeight,
                Quaternion.LookRotation(forward, hit.normal));
            try
            {
                go.SetActive(true);
                var car = go.GetComponent<RallyCar>();
                car.playerControl = false;
                car.occupied = true;
                car.controls = null; // automatic
                car.handbrake = 0;
                var rb = go.GetComponent<Rigidbody>();
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                typeof(RallyCar).GetMethod("Start", flags).Invoke(car, null);
                var step = typeof(RallyCar).GetMethod("FixedUpdate", flags);
                Physics.SyncTransforms();
                rb.linearVelocity = forward * 10;
                float dt = Time.fixedDeltaTime, checkpoint = 0, stalled = 0, air = 0, peakError = 0;
                var arc = new float[path.Count];
                for (int i = 1; i < path.Count; i++) arc[i] = arc[i - 1] + Vector3.Distance(path[i], path[i - 1]);
                float length = arc[path.Count - 1];
                int seg = 0;
                string failure = null;
                while (true)
                {
                    // Advance locally, never jump to a later crossing of the same route.
                    var p = rb.position;
                    while (seg + 2 < path.Count && Vector3.Dot(p - path[seg + 1], path[seg + 1] - path[seg]) >= 0) seg++;
                    var edge = path[seg + 1] - path[seg];
                    float t = Vector3.Dot(p - path[seg], edge) / Mathf.Max(.0001f, edge.sqrMagnitude);
                    var road = path[seg] + edge * t;
                    travelled = Mathf.Clamp(arc[seg] + t * edge.magnitude, 0, length);
                    var delta = p - road;
                    float lateral = new Vector2(delta.x, delta.z).magnitude;
                    peakError = Mathf.Max(peakError, lateral);
                    if (travelled > checkpoint + 1) { checkpoint = travelled; stalled = 0; }
                    if (lateral > 2.4f) failure = "off course";
                    else if (Mathf.Abs(delta.y - RallyCarSpawner.RideHeight - .1f) > 1.25f) failure = "wrong elevation";
                    else if (air > .25f) failure = "airborne";
                    else if (stalled > 2f) failure = "stalled";
                    if (failure != null || (seg == path.Count - 2 && t >= 1)) break;

                    // Pure pursuit. After launch only control inputs move the car.
                    float speed = rb.linearVelocity.magnitude;
                    float aim = travelled + Mathf.Clamp(speed * .65f, 5f, 12f);
                    int j = seg;
                    while (j + 2 < path.Count && arc[j + 1] < aim) j++;
                    var target = path[j] + (path[j + 1] - path[j]).normalized * (aim - arc[j]);
                    var local = Quaternion.Inverse(rb.rotation) * (target - p);
                    float curvature = 2 * local.x / Mathf.Max(1, local.x * local.x + local.z * local.z);
                    float angle = Mathf.Atan(2.52f * curvature) * Mathf.Rad2Deg;
                    car.steer = Mathf.Clamp(angle / car.physics.MaxSteeringDeg, -1, 1);
                    float desired = Mathf.Clamp(Mathf.Sqrt(4f / Mathf.Max(.001f, Mathf.Abs(curvature))), 6f, 16f);
                    // Brake before a tight bend. Waiting until the steering target reaches
                    // the bend leaves too little distance to slow for a loop ramp.
                    for (int i = seg + 2; i + 2 < path.Count && arc[i] < travelled + 40; i++)
                    {
                        float bend = Vector3.Angle(path[i] - path[i-2], path[i+2] - path[i]) * Mathf.Deg2Rad;
                        float radius = .5f * (arc[i+2] - arc[i-2]) / Mathf.Max(.001f, bend);
                        float braking = Mathf.Max(0, arc[i] - travelled - 7f);
                        desired = Mathf.Min(desired, Mathf.Sqrt(Mathf.Max(25, 3f * radius) + 6f * braking));
                    }
                    car.throttle = Mathf.Clamp(.13f + .22f * (desired - speed), 0, .7f);
                    car.brake = Mathf.Clamp(.15f * (speed - desired - .7f), 0, .6f);
                    step.Invoke(car, null);
                    Physics.Simulate(dt);
                    stalled += dt;
                    air = car.GroundedWheelCount == 0 ? air + dt : 0;
                }
                Debug.Log($"I380Drive {(failure == null ? "FINISH" : "FAIL")} {label} travel={travelled:F1}/{length:F1}m at={rb.position:F2} speed={rb.linearVelocity.magnitude:F1}m/s peakLateral={peakError:F2}m {failure}");
                return failure == null;
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
