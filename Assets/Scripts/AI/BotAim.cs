using UnityEngine;

namespace CedarRally
{
    /// <summary>Where to point a rocket so that it meets somebody. No scene needed, so it can be checked on its own.</summary>
    public static class BotAim
    {
        const float Slow = 40f, Fast = 120f, Spool = .5f;                         // as in Rocket: m/s, m/s, s

        /// <summary>How far a rocket has flown after this long.</summary>
        public static float Flown(float t) => t < Spool ? Slow * t + (Fast - Slow) / Spool * .5f * t * t
            : (Slow + Fast) * .5f * Spool + Fast * (t - Spool);

        /// <summary>How long a rocket takes to get this far.</summary>
        public static float TimeTo(float metres)
        {
            float full = Flown(Spool);
            if (metres >= full) return Spool + (metres - full) / Fast;
            float a = (Fast - Slow) / Spool * .5f;
            return (-Slow + Mathf.Sqrt(Slow * Slow + 4 * a * Mathf.Max(0, metres))) / (2 * a);
        }

        /// <summary>Where he will be when the rocket gets there.</summary>
        public static Vector3 Lead(Vector3 from, Vector3 at, Vector3 speed, bool falling, out float seconds)
        {
            seconds = TimeTo(Vector3.Distance(from, at));
            Vector3 meet = at;
            for (int i = 0; i < 6; i++)
            {
                meet = at + speed * seconds + (falling ? Physics.gravity * (.5f * seconds * seconds) : Vector3.zero);
                seconds = TimeTo(Vector3.Distance(from, meet));
            }
            return meet;
        }
    }
}
