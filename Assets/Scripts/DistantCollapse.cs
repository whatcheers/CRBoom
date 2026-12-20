using UnityEngine;

namespace AlliantTower
{
    // Summit-only shell damage and detached bridge spans.
    public static class DistantCollapse
    {
        public static bool Hit(BreakableBuilding building, Vector3 origin, float severity)
        {
            if (!building || building.Started || building.Collapsed) return false;
            var shell = building.GetComponent<MeshCollider>();
            var skin = building.GetComponent<MeshRenderer>();
            if (!shell.enabled || !skin.enabled) return false;

            var bounds = skin.bounds;
            // Terrain was cut out under the original footprint.
            var floor = new GameObject("District debris floor");
            floor.transform.position = new Vector3(bounds.center.x, building.streetY - 1.3f, bounds.center.z);
            floor.transform.SetParent(building.transform, true);
            floor.AddComponent<BoxCollider>().size = new Vector3(bounds.size.x + 1, 2, bounds.size.z + 1);
            building.Collapsed = true;
            CedarRally.StructuralReplication.Collapsed(building, origin, severity);
            shell.enabled = false;
            SummitDust.Emit(bounds.center, bounds.size.magnitude);
            var saved = Random.state;
            Random.InitState(building.transform.position.GetHashCode());
            try { SummitFracture.Burst(building, skin, origin, Mathf.Clamp01(severity)); }
            finally { Random.state = saved; }
            if (building.core && building.interior) building.interior.Swap();     // a landmark's rooms go with its skin
            return true;
        }
    }
}
