using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    public enum PieceKind { Slab, Column, Facade, Core, Roof }

    public enum PieceStyle { Slab, Column, Fins, FinsTop, Collar, Brick, BrickSlits, Storefront, Core, Penthouse, Mast }

    public class PieceSpec
    {
        public string name;
        public PieceKind kind;
        public PieceStyle style;
        public int floor;
        public Vector3 center, size;   // size is in the piece's own frame: width, height, depth
        public float yaw;              // local +z faces out of the building
        public int[] restsOn = new int[0];
        public int minSupport = 1;
        public bool anchored;          // stands on the ground
    }

    /// <summary>
    /// The tower as a list of pieces, in metres, origin at street level under the middle of the tower slab.
    /// +x runs toward 3rd Ave, -z faces the river. Outer dimensions follow alliant-tower/scripts/build_tower.py
    /// (lidar based). How the 21 floors divide up, and everything inside the walls, is a guess made for the demo.
    /// </summary>
    public class TowerLayout
    {
        public const int Floors = 21;
        public const int PodiumFloors = 4;
        public const int RoofGroup = Floors + 1;
        public const float SlabThickness = .35f;
        public const float TowerSkin = .55f, PodiumSkin = .8f;
        public const float Top = 86.87f;                                          // 285 ft, top of the rear core

        const float TX = 23.2f, TZ = 11.1f;                                       // tower half size, outside of fins
        const float PX0 = -38.35f, PX1 = 37.45f, PZ0 = -11.9f, PZ1 = 31.2f;       // podium outline
        const float EndCoreX1 = 25.7f, EndCoreZ0 = -1.7f, EndCoreZ1 = 5.1f;
        const float RearCoreX0 = -14.35f, RearCoreX1 = -3.35f, RearCoreZ1 = 17.3f;
        static readonly float[] ColX = { -20.5f, -6.83f, 6.83f, 20.5f };
        static readonly float[] ColZ = { -7f, 7f };
        static readonly float[] BackX = { -35.5f, -18f, 0f, 18f, 34.6f };

        public readonly List<PieceSpec> Pieces = new List<PieceSpec>();
        readonly List<int>[] slabs = new List<int>[Floors + 1];                   // slabs[f] = tiles on top of floor f, tower's six first

        /// <summary>Height of the walking surface of a floor; floor 22 is the roof.</summary>
        public static float BaseY(int floor)
        {
            if (floor <= 1) return 0f;
            if (floor <= 5) return 4.6f + (floor - 2) * (14f / 3f);               // podium, up to 18.6
            return 22.6f + (floor - 6) * 3.65f;                                   // tower, roof at 81.0
        }

        public TowerLayout()
        {
            int endCore = -1, rearCore = -1;
            for (int f = 1; f <= Floors; f++)
            {
                slabs[f] = new List<int>();
                BuildFrame(f);
                if (f <= PodiumFloors) PodiumFacade(f);
                else
                {
                    TowerFacade(f);
                    endCore = EndCore(f, BaseY(f + 1), endCore);
                    rearCore = RearCore(f, BaseY(f + 1), rearCore);
                }
            }
            EndCore(RoofGroup, 83f, endCore);
            RearCore(RoofGroup, Top, rearCore);
            Penthouse();
        }

        // ---- columns, then the slab tiles they carry
        void BuildFrame(int f)
        {
            bool podium = f <= PodiumFloors;
            var col = new int[4, 2];
            for (int i = 0; i < 4; i++)
                for (int k = 0; k < 2; k++) col[i, k] = Column(f, ColX[i], ColZ[k]);

            float x = TX - TowerSkin, zFront = podium ? PZ0 + PodiumSkin : -TZ + TowerSkin, zBack = TZ - TowerSkin;
            float[] ex = { -x, ColX[1], ColX[2], x }, ez = { zFront, 0f, zBack };
            for (int i = 0; i < 3; i++)
                for (int k = 0; k < 2; k++)
                    Tile(f, ex[i], ex[i + 1], ez[k], ez[k + 1], col[i, k], col[i + 1, k]);
            if (!podium) return;

            float px0 = PX0 + PodiumSkin, px1 = PX1 - PodiumSkin, pz1 = PZ1 - PodiumSkin;
            for (int k = 0; k < 2; k++)
            {
                Tile(f, px0, -x, ez[k], ez[k + 1], Column(f, BackX[0], ColZ[k]), col[0, k]);
                Tile(f, x, px1, ez[k], ez[k + 1], Column(f, BackX[4], ColZ[k]), col[3, k]);
            }
            var back = new int[5];
            for (int i = 0; i < 5; i++) back[i] = Column(f, BackX[i], 20.5f);
            float[] bx = { px0, BackX[1], BackX[2], BackX[3], px1 };
            for (int i = 0; i < 4; i++) Tile(f, bx[i], bx[i + 1], zBack, pz1, back[i], back[i + 1]);
        }

        int Column(int f, float x, float z)
        {
            float y0 = BaseY(f), y1 = BaseY(f + 1) - SlabThickness;
            return Add(new PieceSpec
            {
                name = "Column", kind = PieceKind.Column, style = PieceStyle.Column, floor = f,
                center = new Vector3(x, (y0 + y1) / 2, z), size = new Vector3(.9f, y1 - y0, .9f),
                anchored = f == 1, restsOn = f == 1 ? new int[0] : TilesUnder(f - 1, x, z)
            });
        }

        // A tile needs the columns at both ends, so losing one column drops the bays on either side of it
        void Tile(int f, float x0, float x1, float z0, float z1, int columnA, int columnB)
        {
            slabs[f].Add(Add(new PieceSpec
            {
                name = "Slab", kind = PieceKind.Slab, style = PieceStyle.Slab, floor = f,
                center = new Vector3((x0 + x1) / 2, BaseY(f + 1) - SlabThickness / 2, (z0 + z1) / 2),
                size = new Vector3(x1 - x0, SlabThickness, z1 - z0), restsOn = new[] { columnA, columnB }, minSupport = 2
            }));
        }

        // ---- facade: full storey panels hung outside the slab edge, carried by the slab at their foot
        void TowerFacade(int f)
        {
            var style = f == 5 ? PieceStyle.Collar : f == Floors ? PieceStyle.FinsTop : PieceStyle.Fins;
            float h = BaseY(f + 1) - BaseY(f) + (f == Floors ? 1.6f : 0f), zIn = TZ - TowerSkin;
            RunX(f, style, -TX, TX, -TZ, -1, 6, h, TowerSkin);                    // river
            RunX(f, style, -TX, RearCoreX0, TZ, 1, 2, h, TowerSkin);              // 2nd St side, either side of the rear core
            RunX(f, style, RearCoreX1, TX, TZ, 1, 4, h, TowerSkin);
            RunZ(f, style, -zIn, zIn, -TX, -1, 3, h, TowerSkin);                  // 2nd Ave end
            RunZ(f, style, -zIn, EndCoreZ0, TX, 1, 2, h, TowerSkin);              // 3rd Ave end, either side of the end core
            RunZ(f, style, EndCoreZ1, zIn, TX, 1, 1, h, TowerSkin);
        }

        void PodiumFacade(int f)
        {
            var style = f == 1 ? PieceStyle.Storefront : PieceStyle.Brick;
            float h = BaseY(f + 1) - BaseY(f) + (f == PodiumFloors ? .9f : 0f), z0 = PZ0 + PodiumSkin, z1 = PZ1 - PodiumSkin;
            RunX(f, f == PodiumFloors ? PieceStyle.BrickSlits : style, PX0, PX1, PZ0, -1, 10, h, PodiumSkin);
            RunX(f, style, PX0, PX1, PZ1, 1, 10, h, PodiumSkin);
            RunZ(f, style, z0, z1, PX0, -1, 6, h, PodiumSkin);
            RunZ(f, style, z0, z1, PX1, 1, 6, h, PodiumSkin);
        }

        void RunX(int f, PieceStyle s, float x0, float x1, float plane, int outward, int n, float h, float depth)
        {
            float w = (x1 - x0) / n;
            for (int i = 0; i < n; i++)
                Panel(f, s, x0 + (i + .5f) * w, plane - outward * depth / 2, outward > 0 ? 0 : 180, w, h, depth);
        }

        void RunZ(int f, PieceStyle s, float z0, float z1, float plane, int outward, int n, float h, float depth)
        {
            float w = (z1 - z0) / n;
            for (int i = 0; i < n; i++)
                Panel(f, s, plane - outward * depth / 2, z0 + (i + .5f) * w, outward > 0 ? 90 : -90, w, h, depth);
        }

        void Panel(int f, PieceStyle s, float x, float z, float yaw, float w, float h, float depth)
        {
            Add(new PieceSpec
            {
                name = "Facade", kind = PieceKind.Facade, style = s, floor = f, yaw = yaw,
                center = new Vector3(x, BaseY(f) + h / 2, z), size = new Vector3(w, h, depth),
                anchored = f == 1, restsOn = f == 1 ? new int[0] : new[] { NearestTile(f - 1, x, z) }
            });
        }

        // ---- cores: each block needs the block below it and the tower floor that braces it
        int EndCore(int f, float top, int below) =>
            Core("End core", f, TX - TowerSkin, EndCoreX1, EndCoreZ0, EndCoreZ1, top, below);

        int RearCore(int f, float top, int below) =>
            Core("Rear core", f, RearCoreX0, RearCoreX1, TZ - TowerSkin, RearCoreZ1, top, below);

        int Core(string name, int f, float x0, float x1, float z0, float z1, float top, int below)
        {
            float x = (x0 + x1) / 2, z = (z0 + z1) / 2, y = BaseY(f);
            int brace = NearestTile(f - 1, x, z, 6);
            if (below < 0) below = NearestTile(f - 1, x, z);                      // lowest block stands on the podium roof
            return Add(new PieceSpec
            {
                name = name, kind = PieceKind.Core, style = PieceStyle.Core, floor = f,
                center = new Vector3(x, (y + top) / 2, z), size = new Vector3(x1 - x0, top - y, z1 - z0),
                restsOn = new[] { below, brace }, minSupport = 2
            });
        }

        void Penthouse()
        {
            float roof = BaseY(RoofGroup);
            float[] ex = { -15.85f, -3.35f, 9.15f }, ez = { -5.2f, 0f, 9.6f };
            int mastBase = -1;
            for (int i = 0; i < 2; i++)
                for (int k = 0; k < 2; k++)
                {
                    float x = (ex[i] + ex[i + 1]) / 2, z = (ez[k] + ez[k + 1]) / 2;
                    int id = Add(new PieceSpec
                    {
                        name = "Penthouse", kind = PieceKind.Roof, style = PieceStyle.Penthouse, floor = RoofGroup,
                        center = new Vector3(x, roof + 1.95f, z), size = new Vector3(ex[i + 1] - ex[i], 3.9f, ez[k + 1] - ez[k]),
                        restsOn = new[] { NearestTile(Floors, x, z) }
                    });
                    if (i == 0 && k == 1) mastBase = id;
                }
            Add(new PieceSpec
            {
                name = "Mast", kind = PieceKind.Roof, style = PieceStyle.Mast, floor = RoofGroup,
                center = new Vector3(-14f, roof + 13.9f, 4.4f), size = new Vector3(.5f, 20f, .5f), restsOn = new[] { mastBase }
            });
        }

        // ---- helpers
        int Add(PieceSpec p) { Pieces.Add(p); return Pieces.Count - 1; }

        float TileDistance(int id, float x, float z)
        {
            var p = Pieces[id];
            float dx = Mathf.Max(0, Mathf.Abs(x - p.center.x) - p.size.x / 2), dz = Mathf.Max(0, Mathf.Abs(z - p.center.z) - p.size.z / 2);
            return dx * dx + dz * dz;
        }

        int[] TilesUnder(int f, float x, float z)
        {
            var found = new List<int>();
            foreach (int id in slabs[f]) if (TileDistance(id, x, z) < .01f) found.Add(id);
            return found.ToArray();
        }

        int NearestTile(int f, float x, float z, int firstN = int.MaxValue)
        {
            int best = -1; float bestDistance = float.MaxValue;
            for (int i = 0; i < slabs[f].Count && i < firstN; i++)
            {
                float d = TileDistance(slabs[f][i], x, z);
                if (d < bestDistance) { bestDistance = d; best = slabs[f][i]; }
            }
            return best;
        }
    }
}
