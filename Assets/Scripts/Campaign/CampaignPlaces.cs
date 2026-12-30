using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Where the campaign happens. World metres, x east, z north. Found with downtown-walk/scripts/campaign_places.py and campaign_pairs.py.</summary>
    static class Places
    {
        // City Hall, 101 First Street SE. Measured in downtown-walk/fixes_staging/cambot_draft1/cityhall
        public static readonly Vector3 CityHallFront = new(-128.8f, .46f, 55.9f), CityDoor = new(-129.72f, 1.56f, 55.20f), MayorAtDoor = new(-128.82f, 1.56f, 55.89f), MayorFront = new(-126.17f, .23f, 60.69f),
            C5Mark = new(-124.24f, .19f, 60.15f), CityJeep = new(-132.67f, -.04f, 79.38f), CrashWall = new(-125.64f, .96f, 51.77f);
        public const float AlongYaw = 322.6f, OutYaw = 52.6f, CityJeepYaw = 142.6f;
        public static readonly (Vector3 at, float yaw, Vector3 stand)[] Cameras =
        {
            (new(-125.69f, 2.11f, 51.87f), OutYaw, new(-124.89f, .38f, 52.48f)), (new(-133.86f, 4.76f, 62.54f), OutYaw, new(-133.26f, 3.26f, 63.00f)),
            (new(-131.85f, 9.9f, 59.92f), OutYaw, new(-131.25f, 8.4f, 60.38f)), (new(-132.15f, 16.34f, 59.7f), OutYaw, new(-133.06f, 14.84f, 59)),
            (new(-150.25f, 16.34f, 39.36f), 232.6f, new(-149.26f, 14.84f, 40.12f))
        };
        // Where the story begins: on the front walk, 20 m from the door she holds
        public static readonly Vector3 CityStart = new(-114.54f, .35f, 40.38f);
        // Beside the scaffold sheeting, where he is told how to climb it
        public static readonly Vector3 ScaffoldFoot = new(-130.1f, 1.8f, 59.3f);
        public const float JeepAlong = 29;

        // Where mission 1 begins when it is loaded or started again: beside the Penford plant
        public static readonly Vector3 PenfordStart = new(336, -2.4f, -1134);
        public const float StartYaw = 120;
        public static Vector3 OnStart(float right, float along) => PenfordStart + Quaternion.Euler(0, StartYaw, 0) * new Vector3(right, 0, along);

        // The yard on the south side of the Quaker Oats plant and the museum's drop-off, from downtown-walk/campaign_places/quaker_mercy.py
        public static readonly Vector3 Pickup = new(-205.21f, .58f, 428.19f), Dropoff = new(598.2f, -1.22f, -1244.6f);
        public const float PickupYaw = 232.1f, Lowest = -11.4f;                   // below that a car is in the river

        // Where the museum makes room for its new wing: the turning circle, well clear of the museum
        public static readonly Vector3 NewWing = new(575, -2.2f, -1212);

        // Mission 3, Greene Square. Measured in downtown-walk/fixes_staging/cambot_draft1/greenesquare
        public const float AmbulanceYaw = 142.6f;
        public static readonly Vector3 AmbulanceSpot = new(379.91f, 2.13f, 183.91f), AmbulanceJeep = new(387.43f, 2.18f, 185.92f), AmbulanceBomb = new(377.2f, 2.31f, 199.3f),
            Church = new(415, 2.55f, 204.8f), OttoDigs = new(398.39f, 2.2f, 181.51f), MuseumSign = new(401.95f, 2.34f, 179.82f), SafeSpot = new(377.5f, 2.54f, 157), OttoLands = new(380.5f, 2.55f, 159), SignLands = new(383, 2.55f, 160);
        public static readonly (Vector3 at, float yaw)[] ChurchC4 = { (new(405.86f, 3.69f, 178.41f), 52.6f), (new(399.78f, 3.81f, 186.35f), 52.6f), (new(393.09f, 3.75f, 195.09f), 52.6f), (new(384.6f, 3.97f, 208), 128), (new(397.5f, 4.09f, 219.6f), 142) };
        // The neighbour on the street side of Building 019: it tips over its foot, across all of 5th Street
        public static readonly Vector3 Tipper = new(432.41f, 12.07f, 157.82f), TipperSize = new(16, 21, 43.6f), TipperRest = new(453.81f, 5.57f, 173.44f), TipperRestSize = new(37, 8, 43.6f), HingeA = new(413.1f, 2.24f, 170.7f), HingeB = new(438.8f, 1.87f, 135.5f);
        public const float TipperYaw = 143.9f, TipsToward = 233.9f;
        public static readonly Vector3 FenceA = new(395.2f, 2.06f, 156.6f), FenceB = new(419.5f, 1.8f, 124.5f);
        // The three blockades on the way round, each in the middle of its road
        public static readonly Vector3[] Debris = { Beside(new(494.45f, 3.83f, 311.21f), 52.4f, -3.75f), Beside(new(693.29f, 7.79f, 464.78f), 52.1f, -4.75f), Beside(new(921.25f, 6.74f, 433.19f), 142.7f, -2.75f) };
        public static readonly Vector3 MercyDoor = new(1108.32f, 5.1f, 167.71f), MercyStop = new(1118, 5.06f, 175);
        public const float MercyDoorYaw = 52.6f;

        // The data center stands on the open ground behind the casino (the far side from its entrances), its door to the west
        public static readonly Vector3 DataCentre = new(-657, -.05f, 376), DataDoor = new(-679.6f, 0, 384.4f), RallySpot = new(-680.8f, 0, 377.5f), DataJeep = new(-676, 0, 353);
        public const float DataYaw = 0;                                           // the cars by the door face north

        public static readonly Vector3 HillPin = new(1390, 0, -1380), Clarion = new(-601, 5.1788f, -3925);
        public const float ClarionReach = 450;

        public static readonly Vector3[] Crates =
        {
            new(320, 0, -1115), new(210, 0, -980), new(110, 0, -860), new(160, 0, -730),   // the plant
            new(-214, 0, 414), new(585, 0, -1230), new(-672, 0, 360),                      // Quaker, the Czech museum, the data center
            new(672, 0, -882), new(1003, 0, -619), new(1412, 0, -258), new(1289, 0, -34), // the ambulance and the three blockages
        };

        public static readonly Vector2[] Penford =
        {
            new(-75,-781),new(-67,-777),new(-52,-770),new(-36,-763),new(14,-741),new(24,-737),new(32,-733),new(91,-711),new(159,-681),new(167,-688),
            new(181,-703),new(205,-751),new(220,-789),new(237,-820),new(259,-844),new(303,-901),new(333,-936),new(359,-960),new(402,-997),new(432,-1019),
            new(396,-1051),new(383,-1057),new(201,-1144),new(188,-1152),new(177,-1163),new(170,-1171),new(164,-1179),new(112,-1143),new(88,-1126),
            new(75,-1099),new(68,-1085),new(64,-1076),new(56,-1059),new(53,-1052),new(34,-1011),new(24,-992),new(20,-982),new(17,-976),new(-11,-918),
            new(-23,-891),new(-27,-884),new(-28,-881),new(-29,-878),new(-38,-861),new(-49,-837),new(-72,-788)
        };

        public static bool InPenford(Vector3 at)
        {
            bool inside = false;
            for (int i = 0, j = Penford.Length - 1; i < Penford.Length; j = i++)
            {
                Vector2 a = Penford[i], b = Penford[j];
                if (a.y > at.z != b.y > at.z && at.x < (b.x - a.x) * (at.z - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        public static Vector3 Beside(Vector3 at, float yaw, float right) => at + Quaternion.Euler(0, yaw, 0) * Vector3.right * right;

        /// <summary>How far this is from a way, on the flat.</summary>
        public static float Along(System.Collections.Generic.IReadOnlyList<Vector3> way, Vector3 at)
        {
            float best = float.MaxValue;
            for (int i = 1; i < way.Count; i++)
            {
                Vector2 a = new(way[i - 1].x, way[i - 1].z), b = new Vector2(way[i].x, way[i].z) - a, p = new Vector2(at.x, at.z) - a;
                best = Mathf.Min(best, (p - b * Mathf.Clamp01(Vector2.Dot(p, b) / Mathf.Max(.01f, b.sqrMagnitude))).sqrMagnitude);
            }
            return Mathf.Sqrt(best);
        }

        /// <summary>The lowest surface under a point that is not loose: the street, whatever stands or lies on it. Higher than `above` over it is not looked for.</summary>
        public static Vector3 Floor(Vector3 at, float above = 0)
        {
            float low = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(new Vector3(at.x, 300, at.z), Vector3.down, 450, Player.World, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.GetComponent<Piece>() || hit.rigidbody || hit.collider.name == "Debris floor") continue;
                low = Mathf.Min(low, hit.point.y);
            }
            at.y = (low < float.MaxValue ? low : at.y) + above;
            return at;
        }
    }
}
