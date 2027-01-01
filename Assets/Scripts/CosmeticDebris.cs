using UnityEngine;

namespace AlliantTower
{
    public sealed class CosmeticDebris : MonoBehaviour
    {
        const int Limit = 675;
        static CosmeticDebris current;
        static readonly int[] caps = { 400, 200, 75 };
        static readonly float[] lifetime = { 12, 6, 3 };
        readonly int[] counts = new int[3];
        readonly Slot[] slots = new Slot[Limit];
        int allocated, live;
        Material chip;
        MaterialPropertyBlock properties;
        static readonly int Opacity = Shader.PropertyToID("_Opacity");
        static readonly int Tint = Shader.PropertyToID("_Tint");
        static readonly int Atlas = Shader.PropertyToID("_Atlas");

        void Awake()
        {
            chip = new Material(Resources.Load<Shader>("CosmeticChip"));
            properties = new MaterialPropertyBlock();
        }

        void SetOpacity(Slot s, float opacity)
        {
            if (s.solid) { s.t.localScale = s.scale * opacity; return; }
            for (int i = 0; i < s.sources.Length; i++)
            {
                var source = s.sources[i];
                properties.Clear();
                properties.SetFloat(Opacity, opacity);
                properties.SetColor(Tint, source && source.HasProperty("_Color") ? source.GetColor("_Color") :
                    source && source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : Color.white);
                Texture tex = source && source.HasProperty("_MainTex") ? source.GetTexture("_MainTex") :
                    source && source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap") : null;
                properties.SetTexture(Atlas, tex ? tex : Texture2D.whiteTexture);
                s.renderer.SetPropertyBlock(properties, i);
            }
        }

        public static int Live => current ? current.live : 0;
        public static int Pooled => current ? current.allocated - current.live : 0;
        public static void Clear()
        {
            if (!current) return;
            current.gameObject.SetActive(false);
            Destroy(current.gameObject);
            current = null;
        }

        sealed class Slot
        {
            public Transform t;
            public Mesh mesh;
            public MeshRenderer renderer;
            public Material[] sources;
            public readonly System.Collections.Generic.List<Material> shared = new();
            public Vector3 velocity, spin, scale;
            public float age, remaining, score;
            public bool resting, solid;                                           // solid: drawn with its own materials, and it shrinks away instead of fading
            public float thick;
            public int band;
        }

        static int Band(float distance) => distance <= 50 ? 0 : distance <= 150 ? 1 : distance <= 300 ? 2 : -1;

        static float Score(Camera camera, Vector3 at, float distance)
        {
            var v = camera.WorldToViewportPoint(at);
            return distance + (v.z > 0 && v.x >= 0 && v.x <= 1 && v.y >= 0 && v.y <= 1 ? 0 : 400);
        }

        internal static void Emit(Piece p, Vector3 at, Vector3 impulse, int seed)
        {
            var camera = Camera.main;
            if (!camera) return;
            float d = Vector3.Distance(camera.transform.position, at);
            int band = Band(d);
            if (band < 0) return;
            if (!current) current = new GameObject("Cosmetic debris").AddComponent<CosmeticDebris>();
            var s = current.Spawn(at, p.transform.rotation, p.transform.lossyScale, impulse, seed, band, Score(camera, at, d));
            if (s == null) return;
            p.Wall.CopyFragment(p.FragmentIndex - 1, s.mesh);
            s.solid = false;
            s.sources = p.Wall.Materials;
            s.shared.Clear();
            for (int i = 0; i < s.sources.Length; i++) s.shared.Add(current.chip);
            s.renderer.SetSharedMaterials(s.shared);
            current.SetOpacity(s, 1);
            s.renderer.enabled = true;
        }

        /// <summary>A solid bit of a chunk, with a mesh and materials of its own. Only to look at.</summary>
        internal static void Shard(System.Action<Mesh> shape, System.Collections.Generic.List<Material> look, Vector3 at, Quaternion turn, Vector3 scale, Vector3 velocity, float thick)
        {
            var camera = Camera.main;
            if (!camera) return;
            float d = Vector3.Distance(camera.transform.position, at);
            int band = Band(d);
            if (band < 0) return;
            if (!current) current = new GameObject("Cosmetic debris").AddComponent<CosmeticDebris>();
            var s = current.Spawn(at, turn, scale, velocity, Random.Range(0, 1 << 24), band, Score(camera, at, d));
            if (s == null) return;
            shape(s.mesh);
            s.solid = true;
            s.remaining = Life(s, band);
            s.thick = thick;
            s.sources = null;
            s.renderer.SetSharedMaterials(look);
            for (int i = 0; i < look.Count; i++) s.renderer.SetPropertyBlock(null, i);
            s.renderer.enabled = true;
        }

        Slot Spawn(Vector3 at, Quaternion turn, Vector3 scale, Vector3 impulse, int seed, int band, float score)
        {
            if (counts[band] >= caps[band])
            {
                int worst = Worst(band);
                if (slots[worst].score + 20 < score) return null;
                Retire(worst);
            }
            if (live == allocated)
            {
                var go = new GameObject("Local chip");
                go.transform.SetParent(transform, false);
                var mesh = new Mesh { name = "Recycled chip" };
                mesh.MarkDynamic();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                slots[allocated++] = new Slot { t = go.transform, mesh = mesh, renderer = go.AddComponent<MeshRenderer>() };
            }
            var s = slots[live++];
            counts[band]++;
            s.band = band;
            s.age = 0;
            s.remaining = lifetime[band];
            s.resting = false;
            s.score = score;
            s.velocity = impulse;
            s.spin = new Vector3((seed & 255) - 128, ((seed >> 8) & 255) - 128, ((seed >> 16) & 255) - 128) * 3;
            s.t.SetPositionAndRotation(at, turn);
            s.t.localScale = s.scale = scale;
            return s;
        }

        static float Life(Slot s, int band) => lifetime[band] * (s.solid ? 2.5f : 1);   // what a chunk leaves lies there for a while

        int Worst(int band)
        {
            int result = -1;
            for (int i = 0; i < live; i++)
                if (slots[i].band == band && (result < 0 || slots[i].score > slots[result].score)) result = i;
            return result;
        }

        void Retire(int i)
        {
            var s = slots[i];
            counts[s.band]--;
            s.renderer.enabled = false;
            s.sources = null;
            slots[i] = slots[--live];
            slots[live] = s;
        }

        void LateUpdate()
        {
            var camera = Camera.main;
            float dt = Time.deltaTime;
            for (int i = live - 1; i >= 0; i--)
            {
                var s = slots[i];
                var at = s.t.position;
                if (!s.resting)
                {
                    var step = (s.velocity + Physics.gravity * (.5f * dt)) * dt;
                    s.velocity += Physics.gravity * dt;
                    if (step.y < 0 && Physics.Raycast(at, step, out var hit, step.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                        && hit.normal.y > .55f && !hit.rigidbody)
                    {
                        at = hit.point + hit.normal * (s.solid ? Mathf.Max(.05f, s.thick * .4f) : .08f);
                        if (s.solid && s.velocity.y < -3.5f)                      // it bounces, slower each time
                        {
                            s.velocity = Vector3.Reflect(s.velocity, hit.normal) * .34f;
                            s.spin *= .6f;
                        }
                        else s.resting = true;
                    }
                    else at += step;
                    s.t.SetPositionAndRotation(at, s.t.rotation * Quaternion.Euler(s.spin * dt));
                }
                float d = camera ? Vector3.Distance(camera.transform.position, at) : float.PositiveInfinity;
                int band = Band(d);
                s.age += dt;
                if (band < 0 || s.age >= Life(s, band)) { Retire(i); continue; }
                counts[s.band]--;
                counts[band]++;
                s.band = band;
                s.score = Score(camera, at, d) + s.age * 15 + (s.resting ? 200 : 0);
                s.remaining = Mathf.Min(s.remaining - dt, Life(s, band) - s.age);
                if (s.remaining <= 0) { Retire(i); continue; }
                if (s.remaining < 1) SetOpacity(s, Mathf.SmoothStep(0, 1, s.remaining));
            }
            for (int b = 0; b < caps.Length; b++)
                while (counts[b] > caps[b]) Retire(Worst(b));
        }

        void OnDestroy()
        {
            for (int i = 0; i < allocated; i++) Destroy(slots[i].mesh);
            if (chip) Destroy(chip);
            if (current == this) current = null;
        }
    }
}
