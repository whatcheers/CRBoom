using UnityEngine;

namespace AlliantTower
{
    /// <summary>Sits on the camera itself, under the fly rig, and only ever touches its local transform.</summary>
    public class CameraShake : MonoBehaviour
    {
        public static CameraShake Instance { get; private set; }

        public float maxDegrees = .9f, maxOffset = .15f, fadePerSecond = 1.1f;
        public float halfDistance = 120f;

        float strength;

        void Awake() { Instance = this; }

        /// <summary>Adds to the shake, but never lifts it above the ceiling, so many small knocks cannot pile up into a big one.</summary>
        public void Shake(float amount, Vector3 source, float ceiling = 1f)
        {
            float near = 1f / (1f + Vector3.Distance(source, transform.position) / halfDistance);
            strength = Mathf.Max(strength, Mathf.Min(ceiling, strength + amount * near));
        }

        void LateUpdate()
        {
            float s = strength * strength, t = Time.time * 22f;
            transform.localRotation = Quaternion.Euler(Noise(0, t) * maxDegrees * s, Noise(10, t) * maxDegrees * s, Noise(20, t) * maxDegrees * s);
            transform.localPosition = new Vector3(Noise(30, t), Noise(40, t), 0) * (maxOffset * s);
            strength = Mathf.Max(0, strength - fadePerSecond * Time.deltaTime);
        }

        static float Noise(float seed, float t) => Mathf.PerlinNoise(seed + .5f, t) * 2f - 1f;
    }
}
