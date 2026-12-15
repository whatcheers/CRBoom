using UnityEngine;

namespace CedarRally
{
    /// <summary>Builds a drivable rally car around a RallyCar controller: from a car model if there is one, otherwise a placeholder (box body, cylinder wheels).</summary>
    public static class RallyCarSpawner
    {
        // Subaru Impreza GC8 dimensions in metres
        const float Wheelbase = 2.52f, Track = 1.46f, Width = 1.70f, Length = 4.35f;
        const float WheelY = 0.10f;      // WheelCollider mount height above the car's origin
        public const float RideHeight = 0.30f;   // origin height above the ground once settled

        const float SettledWheelY = -0.026f;     // wheel centre above the car's origin once settled on its springs

        /// <summary>
        /// model: a loose instance (not a prefab asset) with its origin on the ground, +Z forward, and children Body, Wheel_FL/FR/RL/RR and
        /// COL_Cabin/COL_Wing collision shapes. It becomes part of the car.
        /// </summary>
        public static GameObject BuildFromModel(CarPhysicsData data, GameObject model)
        {
            var car = new GameObject("Rally Car");
            string[] names = { "LF", "RF", "LR", "RR" }, parts = { "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR" };
            var meshes = new Transform[4];
            for (int i = 0; i < 4; i++) meshes[i] = model.transform.Find(parts[i]);
            float radius = meshes[0].GetComponent<MeshFilter>().sharedMesh.bounds.extents.y;

            // Line the model up so its wheel arches sit around the wheels at normal ride height
            model.name = "Model";
            model.transform.SetParent(car.transform, false);
            model.transform.localPosition = new Vector3(0, SettledWheelY - radius, 0);

            // Main collider keeps the raised belly (see Build); cabin and wing use the model's own shapes. The low COL_Body would catch on kerbs.
            var col = car.AddComponent<BoxCollider>();
            col.center = new Vector3(0, 0.45f, 0);
            col.size = new Vector3(1.76f, 0.26f, 4.3f);
            foreach (Transform t in model.transform)
            {
                if (!t.name.StartsWith("COL_")) continue;
                if (t.name == "COL_Body") { t.gameObject.SetActive(false); continue; }
                Object.DestroyImmediate(t.GetComponent<MeshRenderer>());
                var mc = t.gameObject.AddComponent<MeshCollider>();
                mc.convex = true;
                mc.sharedMesh = t.GetComponent<MeshFilter>().sharedMesh;
            }

            AddRigidbody(car, data);
            var wheels = new WheelCollider[4];
            for (int i = 0; i < 4; i++)
            {
                var p = meshes[i].localPosition;
                meshes[i].SetParent(car.transform, true);
                wheels[i] = AddWheel(car.transform, names[i], new Vector3(p.x, WheelY, p.z), radius);
            }

            var rally = car.AddComponent<RallyCar>();
            rally.physics = data;
            rally.wheels = wheels;
            rally.wheelMeshes = meshes;
            rally.modelWheelRadius = radius;
            return car;
        }

        static void AddRigidbody(GameObject car, CarPhysicsData data)
        {
            var rb = car.AddComponent<Rigidbody>();
            rb.mass = data != null && data.body != null ? data.body.massKg : 1431f;
            rb.centerOfMass = new Vector3(0, 0.04f, 0.126f);    // RBR low CoG with ~55% front weight bias
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }

        static WheelCollider AddWheel(Transform car, string name, Vector3 pos, float radius)
        {
            var w = new GameObject("Wheel " + name);
            w.transform.SetParent(car, false);
            w.transform.localPosition = pos;
            var wc = w.AddComponent<WheelCollider>();
            wc.radius = radius;
            wc.suspensionDistance = 0.25f;
            return wc;
        }

        public static GameObject Build(CarPhysicsData data, Material body, Material glass, Material tyre)
        {
            var car = new GameObject("Rally Car");

            // Body (one collider, visual boxes without colliders)
            var col = car.AddComponent<BoxCollider>();
            col.center = new Vector3(0, 0.62f, 0);      // raised belly so ridges and kerbs never lift the wheels off the road
            col.size = new Vector3(Width, 0.6f, Length - 0.4f);
            Box(car.transform, "Body", new Vector3(0, 0.38f, 0), new Vector3(Width, 0.5f, Length), body);
            Box(car.transform, "Cabin", new Vector3(0, 0.88f, -0.2f), new Vector3(Width - 0.14f, 0.5f, 2.1f), glass);

            AddRigidbody(car, data);

            var wheels = new WheelCollider[4];
            var meshes = new Transform[4];
            string[] names = { "LF", "RF", "LR", "RR" };
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1 : 1) * Track * 0.5f;
                float z = (i < 2 ? 1 : -1) * Wheelbase * 0.5f;
                var wc = AddWheel(car.transform, names[i], new Vector3(x, WheelY, z), data != null ? data.WheelRadiusM : 0.315f);
                wheels[i] = wc;

                var pivot = new GameObject("Wheel Mesh " + names[i]).transform;
                pivot.SetParent(car.transform, false);
                pivot.localPosition = wc.transform.localPosition;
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
