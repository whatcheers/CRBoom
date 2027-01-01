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

        ParticleSystem ps, chips;
        Material chipMaterial;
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

        // One shared mesh particle system keeps small chips out of the rigidbody budget.
        void Chips()
        {
            if (!chips)
            {
                var go = new GameObject("Impact chips");
                go.transform.SetParent(transform, false);
                chips = go.AddComponent<ParticleSystem>();
                var main = chips.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 480;
                main.startSize3D = true;
                main.startRotation3D = true;
                main.gravityModifier = 1f;
                var emission = chips.emission;
                emission.enabled = false;
                var shape = chips.shape;
                shape.enabled = false;
                var renderer = go.GetComponent<ParticleSystemRenderer>();
                renderer.renderMode = ParticleSystemRenderMode.Mesh;
                renderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                chipMaterial = new Material(Shader.Find("Alliant/VertexColor"));
                renderer.sharedMaterial = chipMaterial;
            }
        }

        void Spray(Vector3 at, float momentum)
        {
            Chips();
            float scale = Mathf.Clamp01(momentum / 90000f);
            int count = 8 + Mathf.RoundToInt(16f * scale);
            for (int i = 0; i < count; i++)
            {
                Vector2 radial = Random.insideUnitCircle.normalized;
                Vector3 v = new Vector3(radial.x, 0f, radial.y) * Random.Range(3f, 9f + scale * 6f);
                v.y = Random.Range(2f, 5f + scale * 3f);
                chips.Emit(new ParticleSystem.EmitParams
                {
                    position = at + Vector3.up * .12f,
                    velocity = v,
                    startSize3D = new Vector3(1f, .44f, .7f) * Random.Range(.08f, .34f),
                    startLifetime = 2f * v.y / Mathf.Max(1f, -Physics.gravity.y),
                    rotation3D = Random.insideUnitSphere * 180f,
                    angularVelocity3D = Random.onUnitSphere * 620f,
                    startColor = Dust(.1f) * Random.Range(.4f, .95f)
                }, 1);
            }
        }

        /// <summary>Concrete giving way: bits thrown along `way` and a short hard puff, small enough to see the chunks through it.</summary>
        public void Masonry(Vector3 at, Vector3 way, float strength, Color of)
        {
            Chips();
            int count = Mathf.RoundToInt(34 * strength);
            for (int i = 0; i < count; i++)
            {
                Vector3 v = (way + Random.insideUnitSphere * .9f).normalized * (Random.Range(4f, 15f) * Mathf.Lerp(.6f, 1, strength));
                v.y = Mathf.Abs(v.y) * .8f + Random.Range(1f, 4f);
                chips.Emit(new ParticleSystem.EmitParams
                {
                    position = at + Random.insideUnitSphere * .5f,
                    velocity = v,
                    startSize3D = new Vector3(1f, .5f, .7f) * Random.Range(.05f, .22f),
                    startLifetime = 2f * v.y / Mathf.Max(1f, -Physics.gravity.y) + .15f,
                    rotation3D = Random.insideUnitSphere * 180f,
                    angularVelocity3D = Random.onUnitSphere * 700f,
                    startColor = Bit(of)
                }, 1);
            }
            int puffs = Mathf.CeilToInt(7 * strength);
            for (int i = 0; i < puffs; i++)
                Emit(at + Random.insideUnitSphere * .4f, (way + Random.insideUnitSphere * .8f) * Random.Range(3f, 9f), Random.Range(.8f, 2.2f), Random.Range(.5f, 1.3f), Dust(.5f));
        }

        // Lighter and darker bits of the same stuff, on the pale side: broken faces are, and in the air they are mostly seen from below
        static Color Bit(Color of)
        {
            float g = Random.Range(.8f, 1.3f);
            var c = Color.Lerp(of, new Color(.8f, .77f, .72f), .35f);
            return new Color(Mathf.Clamp01(c.r * g), Mathf.Clamp01(c.g * g), Mathf.Clamp01(c.b * g), .1f);
        }

        void OnDestroy()
        {
            if (chipMaterial) Destroy(chipMaterial);
        }

        public void Impact(Vector3 at, float speed, float groundMomentum = 0f)
        {
            if (Time.frameCount != impactFrame) { impactFrame = Time.frameCount; impacts = 0; }
            if (impacts++ >= maxImpactsPerFrame) return;
            if (groundMomentum > 0f)
            {
                Spray(at, groundMomentum);
                float radius = Mathf.Clamp(speed * .35f, 3f, 13f);
                for (int i = 0; i < 8; i++)
                {
                    Vector3 dir = Quaternion.AngleAxis(i * 45f, Vector3.up) * Vector3.forward;
                    Emit(at + dir * .6f + Vector3.up * .3f, dir * radius + Vector3.up,
                        radius * .8f, Random.Range(1.3f, 2.8f), Dust(.38f));
                }
            }
            for (int i = 0; i < 3; i++)
            {
                Vector3 v = Random.insideUnitSphere * (speed * .5f);
                v.y = Mathf.Abs(v.y) * .4f;
                Emit(at + Vector3.up, v, Random.Range(6f, 14f), Random.Range(4f, 8f), Dust(.5f));
            }
        }

        public void Splat(Vector3 at, Vector3 normal)
        {
            Vector3 n = normal.sqrMagnitude > 0.01f ? normal.normalized : Vector3.up;
            Vector3 t1 = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 t2 = Vector3.Cross(n, t1).normalized;
            const int puffs = 12;
            for (int i = 0; i < puffs; i++)
            {
                float a = (Mathf.PI * 2f * i) / puffs;
                Vector3 dir = t1 * Mathf.Cos(a) + t2 * Mathf.Sin(a);
                Emit(at + dir * 0.45f + n * 0.12f,
                    dir * Random.Range(2.4f, 4.8f) + n * Random.Range(0.4f, 1.2f),
                    Random.Range(1.4f, 2.6f), Random.Range(0.8f, 1.5f), Dust(0.55f));
            }
        }

        public void Explosion(Vector3 at, float radius)
        {
            for (int i = 0; i < 14; i++)
                Emit(at, Random.insideUnitSphere * (radius * 1.5f), Random.Range(.4f, .7f) * radius, Random.Range(.15f, .4f), new Color(1f, .6f, .2f, .9f));
            for (int i = 0; i < 20; i++)
                Emit(at + Random.insideUnitSphere * 2f, Random.insideUnitSphere * (radius * 1.8f), Random.Range(.6f, 1.2f) * radius, Random.Range(2.5f, 6f), Dust(.6f));
        }

        ParticleSystem earth;

        /// <summary>One puff of brown dust off dry dirt. It has a system of its own, because the shared one stops everything within a metre or two.</summary>
        public void Earth(Vector3 at, Vector3 velocity, float size, float life, float alpha)
        {
            if (!earth)
            {
                var go = new GameObject("Earth dust");
                go.transform.SetParent(transform, false);
                earth = go.AddComponent<ParticleSystem>();
                var main = earth.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 600;
                main.gravityModifier = .03f;
                var emission = earth.emission;
                emission.enabled = false;
                var shape = earth.shape;
                shape.enabled = false;
                var grow = earth.sizeOverLifetime;
                grow.enabled = true;
                grow.size = new ParticleSystem.MinMaxCurve(1.4f, AnimationCurve.EaseInOut(0, .3f, 1, 1));
                var drag = earth.limitVelocityOverLifetime;
                drag.enabled = true;
                drag.limit = 100f;
                drag.dampen = 0f;
                drag.drag = 1.5f;
                drag.multiplyDragByParticleSize = false;
                drag.multiplyDragByParticleVelocity = false;
                var color = earth.colorOverLifetime;
                color.enabled = true;
                var fade = new Gradient();
                fade.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                    new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .07f), new GradientAlphaKey(.55f, .45f), new GradientAlphaKey(0, 1) });
                color.color = fade;
                var r = go.GetComponent<ParticleSystemRenderer>();
                r.sharedMaterial = material;
                r.maxParticleSize = 1f;
            }
            float g = Random.Range(.88f, 1.08f);
            earth.Emit(new ParticleSystem.EmitParams
            {
                position = at, velocity = velocity, startSize = size, startLifetime = life, startColor = new Color(.66f * g, .54f * g, .41f * g, alpha), rotation = Random.Range(0f, 360f)
            }, 1);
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

        public void TyreSmoke(Vector3 at)
        {
            float g = Random.Range(.8f, .92f);
            Emit(at + Vector3.up * .25f, Random.insideUnitSphere * .7f + Vector3.up * .8f, Random.Range(.9f, 1.9f), Random.Range(.7f, 1.6f), new Color(g, g, g, .28f));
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
