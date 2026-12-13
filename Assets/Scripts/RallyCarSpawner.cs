using UnityEngine;

namespace CedarRally
{
    /// <summary>Builds a drivable placeholder rally car (box body, 4 WheelColliders, cylinder wheels) around a RallyCar controller.</summary>
    public static class RallyCarSpawner
    {
        // Subaru Impreza GC8 dimensions in metres
        const float Wheelbase = 2.52f, Track = 1.46f, Width = 1.70f, Length = 4.35f;
        const float WheelY = 0.10f;      // WheelCollider mount height above the car's origin
        public const float RideHeight = 0.30f;   // origin height above the ground once settled

        public static GameObject Build(CarPhysicsData data, Material body, Material glass, Material tyre)
        {
            var car = new GameObject("Rally Car");

            // Body (one collider, visual boxes without colliders)
            var col = car.AddComponent<BoxCollider>();
            col.center = new Vector3(0, 0.62f, 0);      // raised belly so ridges and kerbs never lift the wheels off the road
            col.size = new Vector3(Width, 0.6f, Length - 0.4f);
            Box(car.transform, "Body", new Vector3(0, 0.38f, 0), new Vector3(Width, 0.5f, Length), body);
            Box(car.transform, "Cabin", new Vector3(0, 0.88f, -0.2f), new Vector3(Width - 0.14f, 0.5f, 2.1f), glass);

            var rb = car.AddComponent<Rigidbody>();
            rb.mass = data != null && data.body != null ? data.body.massKg : 1400f;
            rb.centerOfMass = new Vector3(0, 0.05f, 0.1f);      // low, a touch forward
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            var wheels = new WheelCollider[4];
            var meshes = new Transform[4];
            string[] names = { "LF", "RF", "LR", "RR" };
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1 : 1) * Track * 0.5f;
                float z = (i < 2 ? 1 : -1) * Wheelbase * 0.5f;
                var w = new GameObject("Wheel " + names[i]);
                w.transform.SetParent(car.transform, false);
                w.transform.localPosition = new Vector3(x, WheelY, z);
                var wc = w.AddComponent<WheelCollider>();
                wc.radius = data != null ? data.WheelRadiusM : 0.315f;
                wc.suspensionDistance = 0.25f;
                wheels[i] = wc;

                var pivot = new GameObject("Wheel Mesh " + names[i]).transform;
                pivot.SetParent(car.transform, false);
                pivot.localPosition = w.transform.localPosition;
                var tyreMesh = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.DestroyImmediate(tyreMesh.GetComponent<Collider>());
                tyreMesh.transform.SetParent(pivot, false);
                tyreMesh.transform.localRotation = Quaternion.Euler(0, 0, 90);
                float d = wc.radius * 2f;
                tyreMesh.transform.localScale = new Vector3(d, 0.1f, d);
                tyreMesh.GetComponent<MeshRenderer>().sharedMaterial = tyre;
                meshes[i] = pivot;
            }

            var rally = car.AddComponent<RallyCar>();
            rally.physics = data;
            rally.wheels = wheels;
            rally.wheelMeshes = meshes;
            return car;
        }

        static void Box(Transform parent, string name, Vector3 pos, Vector3 size, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.name = name;
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = size;
            g.GetComponent<MeshRenderer>().sharedMaterial = m;
        }
    }
}
