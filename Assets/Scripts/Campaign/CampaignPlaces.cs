using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Where the campaign happens. World metres, x east, z north. Found with downtown-walk/scripts/campaign_places.py and campaign_pairs.py.</summary>
    static class Places
    {
        // The opening course: a flat 16 x 74 m strip beside the Penford plant
        public static readonly Vector3 CourseMiddle = new(336, -2.4f, -1134);
        public const float CourseYaw = 120, WalkHeight = 2.2f, JeepAlong = 29;
        public static Vector3 OnCourse(float right, float along) => CourseMiddle + Quaternion.Euler(0, CourseYaw, 0) * new Vector3(right, 0, along);

        // The yard on the south side of the Quaker Oats plant and the museum's drop-off, from downtown-walk/campaign_places/quaker_mercy.py
        public static readonly Vector3 Pickup = new(-205.21f, .58f, 428.19f), Dropoff = new(598.2f, -1.22f, -1244.6f);
        public const float PickupYaw = 232.1f, Lowest = -11.4f;                   // below that a car is in the river

        // Mission 3 begins in the lot across from the building in the way
        public static readonly Vector3 Site = new(151.7f, 2.57f, 323.3f);
        public const float SiteYaw = 322.6f;

        // Mission 3: the building in the way, the data center beside it, and the way through for the emergency vehicle
        public static readonly Vector3 Blocker = new(183, 3, 332), Centre = new(212, 3, 357);
        public static readonly Vector3[] Lane = { new(163, 0, 357), new(174, 0, 343), new(197, 0, 315), new(204, 0, 314), new(222, 0, 328), new(247, 0, 347), new(264, 0, 360) };

        public static readonly Vector3 HillPin = new(1390, 0, -1380), Clarion = new(-601, 5.1788f, -3925);
        public const float ClarionReach = 450;

        public static readonly Vector3[] Crates =
        {
            new(320, 0, -1115), new(210, 0, -980), new(110, 0, -860), new(160, 0, -730),   // the plant
            new(130, 0, 300), new(163, 0, 300), new(250, 0, 325), new(-214, 0, 414), new(585, 0, -1230),     // the data center, Quaker, the museum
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
