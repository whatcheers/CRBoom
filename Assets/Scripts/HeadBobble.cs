using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Shared comically large head scale and underdamped spring-damper bobblehead wobble
    /// used by the player avatar, rival, practice bot, remote players, and all StoryPerson NPCs.
    /// </summary>
    public struct HeadBobble
    {
        public const float HeadScale = 1.45f;

        /// <summary>Current wobble angles in degrees: x = pitch (+forward/down, -back), y = roll.</summary>
        public Vector2 Angle;
        /// <summary>Current angular velocity in degrees/second.</summary>
        public Vector2 Velocity;

        public void Reset()
        {
            Angle = Vector2.zero;
            Velocity = Vector2.zero;
        }

        public void Step(
            Vector2 targetDeg,
            float dt,
            float stiffness = 120f,
            float damping = 4.8f,
            float maxPitchBack = 42f,
            float maxPitchFwd = 35f,
            float maxRoll = 28f)
        {
            if (dt <= 0f) return;
            dt = Mathf.Min(dt, 0.1f);
            int steps = Mathf.CeilToInt(dt * 120f);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                Velocity += ((targetDeg - Angle) * stiffness - Velocity * damping) * h;
                Angle += Velocity * h;
                Angle.x = Mathf.Clamp(Angle.x, -maxPitchBack, maxPitchFwd);
                Angle.y = Mathf.Clamp(Angle.y, -maxRoll, maxRoll);
            }
        }

        /// <summary>Scales a head bone once, recording its unscaled local scale.</summary>
        public static void ApplyScale(Transform head, ref Vector3 baseScale, ref bool scaled)
        {
            if (!head || scaled) return;
            baseScale = head.localScale;
            head.localScale = baseScale * HeadScale;
            scaled = true;
        }
    }
}
