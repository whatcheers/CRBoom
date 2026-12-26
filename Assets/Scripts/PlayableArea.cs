using System;
using System.Collections.Generic;
using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The boundary and valid travel surfaces of the reduced DowntownWalk scene.</summary>
    public sealed class PlayableArea : MonoBehaviour
    {
        public static Rect ReducedBounds { get; } = Rect.MinMaxRect(-975f, -1960f, 2414.016f, 804.672f);
        public static PlayableArea Active { get; private set; }
        public Collider[] LandingSurfaces = Array.Empty<Collider>();

        HashSet<Collider> landing;

        // The summit platform is created in Player.Start, after scene generation.
        internal void RegisterLanding(Collider surface) => landing.Add(surface);

        void Awake()
        {
            landing = new HashSet<Collider>(LandingSurfaces);
            Active = this;
        }

        void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        public static bool Contains(Vector3 position) => Contains(position.x, position.z);

        public static bool Contains(float x, float z) =>
            !Active || ReducedBounds.Contains(new Vector2(x, z));

        public static Vector3 Clamp(Vector3 position, float clearance)
        {
            Rect rect = ReducedBounds;
            position.x = Mathf.Clamp(position.x, rect.xMin + clearance, rect.xMax - clearance);
            position.z = Mathf.Clamp(position.z, rect.yMin + clearance, rect.yMax - clearance);
            return position;
        }

        public bool TryLanding(Vector3 target, Quaternion heading, RallyCar car, out Vector3 ground)
        {
            Physics.SyncTransforms();
            return FindLanding(target, heading, car, out ground);
        }

        public bool TryLandingNear(Vector3 landmark, Quaternion heading, RallyCar car, out Vector3 ground)
        {
            ground = default;
            if (!Contains(landmark)) return false;
            Physics.SyncTransforms();
            // Landmark pins can sit on roofs or over the river. Look for open space around the pin.
            for (float radius = 3; radius <= 48; radius *= 2)
            for (int yaw = 0; yaw < 360; yaw += 30)
            {
                Vector3 offset = Quaternion.Euler(0, yaw, 0) * Vector3.forward * radius;
                if (FindLanding(landmark + offset, heading, car, out ground)) return true;
            }
            return false;
        }

        bool FindLanding(Vector3 target, Quaternion heading, RallyCar car, out Vector3 ground)
        {
            ground = default;
            float clearance = car ? 2.6f : PlayerWalk.Radius + .1f;
            if (!float.IsFinite(target.x) || !float.IsFinite(target.z) || !Contains(target) ||
                Clamp(target, clearance) != target) return false;

            var probe = new Vector3(target.x, 300f, target.z);
            if (!GroundBelow(probe, 450f, car, out ground)) return false;
            if (!car) return Player.Clear(ground + Vector3.up * .15f);

            // Check the entire vehicle footprint for support and room to drop onto it.
            foreach (var wheel in car.wheels)
            {
                if (!wheel) continue;
                Vector3 offset = car.transform.InverseTransformPoint(wheel.transform.position);
                offset.y = 0;
                Vector3 wheelProbe = ground + heading * offset + Vector3.up * .75f;
                if (!GroundBelow(wheelProbe, 1.5f, car, out _)) return false;
            }
            var vb = car.vehicleBounds;
            var extents = new Vector3(Mathf.Max(1.05f, vb.x * 0.5f + 0.15f), Mathf.Max(1f, vb.y * 0.5f + 0.30f), Mathf.Max(2.35f, vb.z * 0.5f + 0.18f));
            var centre = ground + Vector3.up * (extents.y + 0.35f);
            foreach (var col in Physics.OverlapBox(centre, extents, heading, Player.World, QueryTriggerInteraction.Ignore))
                if (col.transform.root != car.transform.root) return false;
            return true;
        }

        bool GroundBelow(Vector3 probe, float depth, RallyCar car, out Vector3 ground)
        {
            ground = default;
            if (!Physics.Raycast(probe, Vector3.down, out var hit, depth, Player.World, QueryTriggerInteraction.Ignore))
                return false;
            if (car && hit.collider.transform.root == car.transform.root)
            {
                // A car can request travel to its current spot.
                float nearest = float.PositiveInfinity;
                foreach (var candidate in Physics.RaycastAll(probe, Vector3.down, depth, Player.World, QueryTriggerInteraction.Ignore))
                {
                    if (candidate.collider.transform.root == car.transform.root || candidate.distance >= nearest) continue;
                    hit = candidate;
                    nearest = candidate.distance;
                }
                if (float.IsPositiveInfinity(nearest)) return false;
            }
            if (!landing.Contains(hit.collider) || hit.normal.y < .7f) return false;
            ground = hit.point;
            var river = RiverPhysics.Instance;
            return !river || !river.SampleWaterY(ground, out float waterY) || ground.y > waterY + .1f;
        }
    }
}
