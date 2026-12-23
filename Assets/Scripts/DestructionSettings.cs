using UnityEngine;

namespace AlliantTower
{
    [System.Serializable]
    public class DestructionSettings
    {
        static readonly DestructionSettings defaults = new DestructionSettings();
        public static DestructionSettings Current => DebrisManager.Instance ? DebrisManager.Instance.tuning : defaults;

        const float Chip = .15f, FastestPart = 26f;                               // m3, m/s: anything bigger than a chip goes no faster than this, and slower the bigger it is

        [Range(0, 2)] public float intensity = 1;
        [Range(1, 2.5f)] public float launchMultiplier = 2.5f;
        [Range(0, 1)] public float lift = .55f;
        [Range(0, 20)] public float spin = 11;
        [Range(0, .6f)] public float propagationLimit = .6f;
        [Range(0, 12)] public float downwardSpeed = 5;
        [Range(0, 3)] public float leanMultiplier = 1.6f;

        public Vector3 Launch(Piece p, Vector3 center, float speed, float falloff)
        {
            bool light = p.IsFragment || p.kind == PieceKind.Facade;
            Vector3 radial = (p.Box.bounds.center - center).normalized;
            Vector3 direction = (radial + Random.insideUnitSphere * (light ? .35f : .1f)).normalized;
            float boost = light ? Mathf.Lerp(1, launchMultiplier, falloff) : .8f;
            Vector3 launch = (direction + Vector3.up * (light ? lift : lift * .4f)) * (speed * falloff * intensity * boost);
            if (p.Wall && !p.IsBroken)
            {
                // Hit from outside, a wall drops at its foot on that side. It is not thrown right in, or over the building
                Vector3 inward = -p.transform.forward;
                float into = Vector3.Dot(launch, inward);
                if (into > 0 && Vector3.Dot(p.Box.bounds.center - center, inward) > 0) launch -= inward * (into * 1.3f);
            }
            var size = p.Box.size;
            float volume = size.x * size.y * size.z;
            return volume < Chip ? launch : Vector3.ClampMagnitude(launch, FastestPart * Mathf.Pow(Chip / volume, .2f));
        }

        public Vector3 Spin(Piece p, float speed)
        {
            float limit = spin * (p.IsFragment ? 1 : p.kind == PieceKind.Facade ? .6f : .14f);
            return Random.onUnitSphere * (Mathf.Min(limit, speed * .5f) * Random.Range(.45f, 1f));
        }
    }
}
