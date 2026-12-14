using UnityEngine;

namespace AlliantTower
{
    /// <summary>One shared particle system for all dust, fed by hand, so hundreds of breaks cost one draw call.</summary>
    public class DustEmitter : MonoBehaviour
    {
        public static DustEmitter Instance { get; private set; }

        public Material material;
        public int maxParticles = 3000;
        public int maxImpactsPerFrame = 6;

        ParticleSystem ps;
        int impacts, impactFrame;

        void Awake()
        {
            Instance = this;
            ps = gameObject.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.gravityModifier = .02f;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0, .35f, 1, 1));
            var drag = ps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.limit = 1f;
            drag.dampen = .08f;
            var color = ps.colorOverLifetime;
            color.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .08f), new GradientAlphaKey(.6f, .5f), new GradientAlphaKey(0, 1) });
            color.color = fade;

            var r = GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = material;
            r.maxParticleSize = 1f;
        }

        public void Burst(Bounds b, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var at = b.center + Vector3.Scale(b.extents, new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f)));
                Emit(at, Random.insideUnitSphere * 3f, Random.Range(3f, 8f), Random.Range(2f, 5f), Dust(.45f));
            }
        }

        public void Impact(Vector3 at, float speed)
        {
            if (Time.frameCount != impactFrame) { impactFrame = Time.frameCount; impacts = 0; }
            if (impacts++ >= maxImpactsPerFrame) return;
            for (int i = 0; i < 3; i++)
            {
                Vector3 v = Random.insideUnitSphere * (speed * .5f);
                v.y = Mathf.Abs(v.y) * .4f;
                Emit(at + Vector3.up, v, Random.Range(6f, 14f), Random.Range(4f, 8f), Dust(.5f));
            }
        }

        public void Explosion(Vector3 at, float radius)
        {
            for (int i = 0; i < 14; i++)
                Emit(at, Random.insideUnitSphere * (radius * 1.5f), Random.Range(.4f, .7f) * radius, Random.Range(.15f, .4f), new Color(1f, .6f, .2f, .9f));
            for (int i = 0; i < 20; i++)
                Emit(at + Random.insideUnitSphere * 2f, Random.insideUnitSphere * (radius * 1.8f), Random.Range(.6f, 1.2f) * radius, Random.Range(2.5f, 6f), Dust(.6f));
        }

        float untilPuff;

        /// <summary>Smoke along the path a rocket just flew, and the flame at the end of it.</summary>
        public void Trail(Vector3 from, Vector3 to)
        {
            float length = Vector3.Distance(from, to);
            for (; untilPuff < length; untilPuff += 1.1f)
            {
                float g = Random.Range(.75f, .9f);
                Emit(Vector3.Lerp(from, to, untilPuff / length), Random.insideUnitSphere * .5f, Random.Range(.8f, 1.5f), Random.Range(1.2f, 2.4f), new Color(g, g, g, .5f));
            }
            untilPuff -= length;
            for (int i = 0; i < 3; i++)
                Emit(Vector3.Lerp(from, to, 1 - i * .12f), Vector3.zero, Random.Range(.7f, 1.1f), .06f, new Color(1f, Random.Range(.6f, .85f), .35f, 1f));
        }

        /// <summary>What comes out of the back of a launcher. Short-lived, since the camera is right behind it.</summary>
        public void Backblast(Vector3 at, Vector3 back)
        {
            for (int i = 0; i < 5; i++) Emit(at, back * Random.Range(4f, 10f), Random.Range(.3f, .6f), Random.Range(.05f, .12f), new Color(1f, .7f, .3f, .9f));
            for (int i = 0; i < 12; i++) Emit(at, back * Random.Range(3f, 14f) + Random.insideUnitSphere * 1.5f, Random.Range(.5f, 1.1f), Random.Range(.35f, .8f), Dust(.3f));
        }

        static Color Dust(float alpha)
        {
            float g = Random.Range(.55f, .75f);
            return new Color(g, g * .97f, g * .91f, alpha);
        }

        void Emit(Vector3 at, Vector3 velocity, float size, float life, Color color)
        {
            ps.Emit(new ParticleSystem.EmitParams
            {
                position = at, velocity = velocity, startSize = size, startLifetime = life, startColor = color, rotation = Random.Range(0f, 360f)
            }, 1);
        }
    }
}
