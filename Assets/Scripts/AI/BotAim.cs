using UnityEngine;

namespace CedarRally
{
    /// <summary>Where to point a rocket so that it meets somebody. No scene needed, so it can be checked on its own.</summary>
    public static class BotAim
    {
        public static float Flown(float t) => Rocket.Speed * t;
        public static float TimeTo(float metres) => Mathf.Max(0, metres) / Rocket.Speed;

        /// <summary>Aim above the intercept unless the target shares the rocket's gravity.</summary>
        public static Vector3 Lead(Vector3 from, Vector3 at, Vector3 speed, bool falling, out float seconds)
        {
            seconds = TimeTo(Vector3.Distance(from, at));
            Vector3 meet = at;
            for (int i = 0; i < 6; i++)
            {
                meet = at + speed * seconds - (falling ? Vector3.zero : Rocket.Drop(seconds));
                seconds = TimeTo(Vector3.Distance(from, meet));
            }
            return meet;
        }
    }
}
