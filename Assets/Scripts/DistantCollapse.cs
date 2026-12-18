using UnityEngine;

namespace AlliantTower
{
    // Keep the existing textured shell and trim together without creating a piece graph.
    public sealed class DistantCollapse : MonoBehaviour
    {
        Transform pivot;
        Vector3 basePoint, drift, rubbleSize;
        float elapsed, duration, height;
        Vector3 axis;
        float tilt, drop, twist;
        bool rigid;

        public static bool Hit(BreakableBuilding building, Vector3 origin, float severity)
        {
            if (!building || building.Started || building.Collapsed) return false;
            var shell = building.GetComponent<MeshCollider>();
            var skin = building.GetComponent<MeshRenderer>();
            if (!shell.enabled || !skin.enabled) return false;

            var bounds = skin.bounds;
            // Terrain is cut out under the original footprint. Keep a solid floor
            // there even while the shell moves and after rubble drifts sideways.
            var floor = new GameObject("District debris floor");
            floor.transform.position = new Vector3(bounds.center.x, building.streetY - 1.3f, bounds.center.z);
            floor.AddComponent<BoxCollider>().size = new Vector3(bounds.size.x + 1, 2, bounds.size.z + 1);
            building.Collapsed = true;
            shell.enabled = false;
            var fall = building.gameObject.AddComponent<DistantCollapse>();
            fall.Begin(bounds, origin, Mathf.Clamp01(severity), building.core != null);
            return true;
        }

        void Begin(Bounds bounds, Vector3 origin, float severity, bool landmark)
        {
            // Imported meshes can have city-wide offsets and rotated axes. Scale in
            // world space around the bottom of this shell, preserving its footprint.
            basePoint = landmark ? bounds.center : bounds.center - Vector3.up * bounds.extents.y;
            pivot = new GameObject("Collapsed shell").transform;
            pivot.position = basePoint;
            transform.SetParent(pivot, true);
            rubbleSize = Vector3.Scale(bounds.size, new Vector3(.85f, 1, .85f));
            float span = Mathf.Min(bounds.size.x, bounds.size.z);
            drift = Vector3.ProjectOnPlane(basePoint - origin, Vector3.up).normalized
                * Mathf.Min(span * .12f, 4f) * severity;
            height = Mathf.Lerp(.31f, .055f, severity);
            duration = Mathf.Clamp(.45f + Mathf.Sqrt(bounds.size.y) * .13f, .6f, 2.4f);
            if (landmark)
            {
                // Each tiled industrial section is already a separate textured mesh.
                // Rotate about its centre and bury the broken base instead of scaling it.
                rigid = true;
                float variation = Mathf.Repeat(basePoint.x * .137f + basePoint.z * .241f, 1);
                var away = Quaternion.AngleAxis(variation * 76 - 38, Vector3.up) * (drift.sqrMagnitude > .001f ? drift.normalized : Vector3.forward);
                axis = Vector3.Cross(Vector3.up, away);
                twist = 18 * (variation - .5f);
                float aspect = Mathf.Clamp01(bounds.size.y / Mathf.Max(1, span));
                tilt = Mathf.Lerp(9, 83, severity * (.35f + .65f * variation)) * aspect;
                drop = bounds.extents.y * severity * (.45f + .55f * variation);
                drift = away * (Mathf.Sin(tilt * Mathf.Deg2Rad) * bounds.extents.y * .85f);
                elapsed = -.55f * variation;
                duration += .8f;
            }
            SummitDust.Emit(bounds.center, bounds.size.magnitude);
        }

        // Keep the conveyor mesh and swing it loose as a single span.
        public static void DropSpan(Skywalk span, float ground)
        {
            var bounds = span.GetComponent<MeshRenderer>().bounds;
            var fall = span.gameObject.AddComponent<DistantCollapse>();
            fall.rigid = true;
            fall.basePoint = bounds.center;
            fall.pivot = new GameObject("Detached span").transform;
            fall.pivot.position = bounds.center;
            span.transform.SetParent(fall.pivot, true);
            fall.drop = Mathf.Max(0, bounds.min.y - ground);
            fall.duration = Mathf.Max(.6f, Mathf.Sqrt(2 * fall.drop / 9.81f));
            fall.rubbleSize = bounds.size;
            fall.axis = bounds.size.x > bounds.size.z ? Vector3.forward : Vector3.right;
            fall.tilt = 3;
            fall.twist = 7;
        }

        void Update()
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float f = t * t;
            if (rigid)
            {
                float buckle = Mathf.Sin(t * Mathf.PI) * Mathf.Min(14, duration * 5);
                pivot.position = basePoint + drift * f - Vector3.up * (drop * f);
                pivot.rotation = Quaternion.AngleAxis(twist * f, Vector3.up) *
                    Quaternion.AngleAxis(tilt * f + buckle, axis);
            }
            else
            {
                pivot.position = basePoint + drift * t;
                pivot.localScale = new Vector3(1, Mathf.Lerp(1, height, f), 1);
            }
            if (t < 1) return;
            var rubble = pivot.gameObject.AddComponent<BoxCollider>();
            rubble.size = rubbleSize;
            if (!rigid) rubble.center = Vector3.up * (rubble.size.y * .5f);
            else SummitDust.Emit(pivot.position, rubbleSize.magnitude * .5f);
            enabled = false;
        }
    }
}
