using System;

namespace CedarRally
{
    public static class InterestManager
    {
        public const int CellSize = 256;

        public static (int x, int z) Cell(float x, float z) =>
            (checked((int)Math.Floor(x / CellSize)), checked((int)Math.Floor(z / CellSize)));

        // Rates for moving objects only. Persistent changes always reach every client.
        public static int SnapshotHz(float dx, float dz, bool threat = false, bool player = false)
        {
            float distanceSquared = dx * dx + dz * dz;
            if (threat || distanceSquared <= 512 * 512) return 20;
            return player || distanceSquared <= 1500 * 1500 ? 5 : 0;
        }
    }
}
