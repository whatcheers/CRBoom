using UnityEngine;

namespace CedarRally
{
    // Baked into the build copy of the city, leaving authored scenes untouched.
    public sealed class NetworkBootstrap : MonoBehaviour
    {
        public string city, physics;
        public AlliantTower.BreakableBuilding[] buildings;
        public AlliantTower.StructureGraph[] graphs;
        public AlliantTower.Skywalk[] bridges;
    }
}
