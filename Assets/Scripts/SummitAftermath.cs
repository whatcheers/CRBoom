using UnityEngine;
using System.Collections.Generic;

namespace AlliantTower
{
    // One set of world-space particle buffers per scene, even with overlapping waves.
    public sealed class SummitAftermath : MonoBehaviour
    {
        enum Kind { Hydrant, Pipe, Shower, Arc, Fire, Gas, Explosion }
        struct Site
        {
            public Kind kind;
            public Vector3 p, direction, localPoint;
            public Transform anchor;
            public bool attached;
            public float start, end, next, scale;
        }

        static SummitAftermath active;
        readonly Site[] sites = new Site[384];
        readonly List<ParticleCollisionEvent> impacts = new List<ParticleCollisionEvent>(128);
        static readonly Color Water = new Color(.68f, .88f, 1, .83f);
        static readonly Color Steam = new Color(.89f, .94f, 1, .48f);
        static readonly Color Soot = new Color(.16f, .14f, .13f, .48f);
        static readonly Color Hot = new Color(1, .33f, .035f);
        ParticleSystem water, smoke, flame, sparks;
        Material soft;
        Camera eye;
        Vector3 focus, impact;
        int cursor, splashBudget, trailBudget;
        float expiry;

        public static void Begin(Vector3 origin, bool hydrants = true)
        {
            if (!active)
            {
                active = new GameObject("Summit utilities").AddComponent<SummitAftermath>();
                active.Setup();
            }
            active.impact = origin;
            active.focus = Camera.main ? Camera.main.transform.position : origin;
            active.expiry = Time.time + 200;
            if (hydrants && CityLifeManager.Instance)
                active.StartCoroutine(CityLifeManager.Instance.SummitHydrants(origin));
        }

        void Setup()
        {
            soft = RiverPhysics.CreateSoftParticleMat();
            water = Pool(gameObject, 3200, 1, .5f, 1.4f);
            var collision = water.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.mode = ParticleSystemCollisionMode.Collision3D;
            collision.quality = ParticleSystemCollisionQuality.Medium;
            collision.enableDynamicColliders = false;
            collision.lifetimeLoss = 1;
            collision.sendCollisionMessages = true;
            collision.radiusScale = .25f;
            smoke = Pool(new GameObject("Smoke and steam"), 1800, 0, .28f, 1.8f);
            flame = Pool(new GameObject("Fire"), 1400, 0, 1, .1f);
            sparks = Pool(new GameObject("Sparks and splash"), 900, 1, 1, .3f);
        }

        ParticleSystem Pool(GameObject go, int cap, float gravity, float from, float to)
        {
            if (go != gameObject) go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.maxParticles = cap;
            main.gravityModifier = gravity;
            var em = ps.emission;
            em.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, from, 1, to));
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(.8f, .55f), new GradientAlphaKey(0, 1) });
            fade.color = gradient;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = soft;
            ps.Play();
            return ps;
        }

        void OnDestroy()
        {
            if (soft) { Destroy(soft.mainTexture); Destroy(soft); }
            if (active == this) active = null;
        }

        float PriorityDistance(Vector3 p) => Mathf.Min((p - impact).sqrMagnitude, (p - focus).sqrMagnitude);

        void Add(Kind kind, Vector3 p, Vector3 direction, float delay, float duration, float scale = 1, SummitFracture rubble = null)
        {
            int index = -1;
            float farthest = PriorityDistance(p);
            for (int i = 0; i < sites.Length; i++)
            {
                if (sites[i].end <= Time.time) { index = i; break; }
                float d = PriorityDistance(sites[i].p);
                if (d > farthest) { index = i; farthest = d; }
            }
            if (index < 0) return;
            float start = Time.time + delay;
            sites[index] = new Site { kind = kind, p = p, direction = direction, start = start,
                next = start, end = start + duration, scale = scale };
            if (rubble)
            {
                ref var site = ref sites[index];
                site.anchor = rubble.Anchor(p, out site.localPoint);
                site.attached = site.anchor != null;
            }
        }

        public static void Geyser(Vector3 p)
        {
            if (active) active.Add(Kind.Hydrant, p + Vector3.up * .18f, Vector3.up * 16, 0, Random.Range(88f, 145f));
        }

        public static void Damage(Bounds bounds, float streetY, float severity, SummitFracture rubble = null)
        {
            if (!active) return;
            Vector3 dir = Quaternion.Euler(0, Random.Range(0, 4) * 90, 0) * Vector3.forward;
            Vector3 edge = bounds.center + Vector3.Scale(bounds.extents, dir) * .82f;
            edge.y = streetY + .45f;
            float scale = Mathf.Clamp(bounds.size.y / 18, .7f, 1.8f);
            float chance = Mathf.Clamp01(.32f + .45f * severity + .12f * scale);
            if (Random.value < chance * .62f)
                active.Add(Kind.Pipe, edge, dir * 11 + Vector3.up * 4, Random.Range(.5f, 4f), 98);
            Vector3 room = Vector3.Lerp(edge, new Vector3(bounds.center.x, edge.y, bounds.center.z), .44f);
            if (bounds.size.y > 5 && Random.value < chance * .43f)
                active.Add(Kind.Shower, room + Vector3.up * 2.7f, Vector3.down * 3, Random.Range(1f, 5f), 72, 1, rubble);
            if (Random.value < chance * .42f)
                active.Add(Kind.Arc, edge + Vector3.up, dir, Random.Range(1f, 5f), Random.Range(.6f, 2.6f));
            if (Random.value < chance)
                active.Add(Kind.Fire, room, Vector3.up, .25f, Random.Range(52f, 178f), scale, rubble);
            if (Random.value < chance * .28f)
                active.Add(Kind.Gas, edge, dir, Random.Range(.1f, 2f), Random.Range(8f, 23f), scale);
            if (Random.value < chance * .16f)
                active.Add(Kind.Explosion, room, dir, Random.Range(5f, 15f), 2, scale, rubble);
        }

        static void Emit(ParticleSystem ps, Vector3 p, Vector3 v, float size, float life, Color color)
        {
            ps.Emit(new ParticleSystem.EmitParams { position = p, velocity = v, startSize = size,
                startLifetime = life, startColor = color }, 1);
        }

        public static void Trail(Vector3 position)
        {
            if (!active || active.trailBudget-- <= 0) return;
            Emit(active.smoke, position, Vector3.up, 1.3f, 1.1f, Soot);
            Emit(active.sparks, position, Random.insideUnitSphere * 3, .18f, .48f, Hot);
        }

        void Update()
        {
            if (Time.time > expiry) { Destroy(gameObject); return; }
            if (!eye) eye = Camera.main;
            if (eye) focus = eye.transform.position;
            splashBudget = 12;
            trailBudget = 15;
            int budget = 40;
            for (int i = 0; i < sites.Length && budget > 0; ++i)
            {
                ref var site = ref sites[cursor];
                cursor = (cursor + 1) % sites.Length;
                if (site.end <= Time.time || site.next > Time.time) continue;
                if (site.attached)
                {
                    if (!site.anchor || !site.anchor.gameObject.activeInHierarchy)
                    {
                        site.end = Time.time;
                        continue;
                    }
                    site.p = site.anchor.TransformPoint(site.localPoint);
                }
                float d = (site.p - focus).sqrMagnitude;
                bool near = d < 140 * 140;
                site.next = Time.time + (near ? .032f : .16f);
                if (d > 3200 * 3200) continue;
                if (d > 850 * 850 && site.kind != Kind.Fire && site.kind != Kind.Gas && site.kind != Kind.Explosion) continue;
                --budget;
                Tick(ref site, near);
            }
        }

        void Tick(ref Site site, bool near)
        {
            Vector3 p = site.p;
            float size = site.scale;
            if (site.kind == Kind.Pipe || site.kind == Kind.Hydrant || site.kind == Kind.Shower)
            {
                float pressure = Mathf.Sqrt((site.end - Time.time) / (site.end - site.start));
                bool shower = site.kind == Kind.Shower;
                for (int i = 0; i < (near ? 3 : 1); i++)
                {
                    var v = (site.direction + Random.insideUnitSphere * (shower ? 4 : 1.45f)) * pressure;
                    Emit(water, p, v, (shower ? .16f : near ? .46f : .84f) * pressure, 3.65f, Water);
                }
                if (near && Random.value < .15f)
                    Emit(smoke, p + site.direction * pressure * .22f, Random.insideUnitSphere, .95f, 1, Steam);
                return;
            }

            bool arc = site.kind == Kind.Arc;
            if (arc || site.kind == Kind.Explosion)
            {
                Emit(flame, p, Vector3.up, arc ? 3 : 14 * size, arc ? .16f : .6f, arc ? new Color(.54f,.8f,1) : Color.yellow);
                for (int i = 0; i < (near ? 20 : 6); i++)
                {
                    Vector3 v = Random.onUnitSphere * Random.Range(4f, 14f);
                    Emit(sparks, p, v, .19f, 1, arc && i % 2 == 0 ? Color.white : Hot);
                    if (!arc) Emit(flame, p, v, 5 * size, .86f, Hot);
                }
                if (arc) site.next += Random.Range(.06f, .39f);
                else
                {
                    if (GameAudio.Instance) GameAudio.Instance.Play(GameAudio.Clip("explosion"), p, .68f, .98f, 320);
                    site.kind = Kind.Fire;
                    site.end = Time.time + 45;
                }
                return;
            }

            Vector3 jet = site.kind == Kind.Gas ? site.direction * 10 : Vector3.zero;
            size *= Random.Range(.75f, 1.25f);
            Emit(flame, p, jet + Vector3.up * 3 + Random.insideUnitSphere, 4f * size, 1.12f, Hot);
            if (near) Emit(flame, p, jet + Vector3.up * 2, 2.6f * size, .64f, new Color(1,.79f,.17f));
            if (!near || Random.value < .18f)
                Emit(smoke, p + jet * .42f + Vector3.up * size, new Vector3(1.6f, 3, .35f) + Random.insideUnitSphere, 6 * size, 9, Soot);
        }

        void OnParticleCollision(GameObject other)
        {
            if (splashBudget <= 0) return;
            int count = water.GetCollisionEvents(other, impacts);
            for (int i = 0; i < count && splashBudget > 0; ++i, --splashBudget)
            {
                var hit = impacts[i];
                Emit(sparks, hit.intersection, hit.normal * 3 + Random.insideUnitSphere * 2, .3f, .56f, Water);
                if (i > 0) continue;
                for (int j = 0; j < sites.Length; ++j)
                {
                    ref var fire = ref sites[j];
                    if (fire.kind != Kind.Fire || fire.scale > 1.3f || fire.start > Time.time || fire.end <= Time.time ||
                        (fire.p - hit.intersection).sqrMagnitude > 8) continue;
                    fire.end = Mathf.Min(fire.end, Time.time + 2);
                    fire.scale *= .78f;
                    Emit(smoke, fire.p, Vector3.up * 2, 3, 2.4f, Steam);
                    if (fire.scale < .2f) fire.end = Time.time;
                }
            }
        }
    }
}
