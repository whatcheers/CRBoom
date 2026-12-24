using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// His skin, cut into plates that can be shot off, over a dark steel frame. Each part stays one mesh: a lost plate is only left
    /// out of its triangles, so a whole giant costs no more to draw than before. Under it is a teal joint in each knee, which shows
    /// once every plate is off.
    /// </summary>
    public sealed class CamBotArmour : MonoBehaviour
    {
        const float PlateSize = 5f;                                               // m, along each axis
        const float FrameThin = .8f, FrameLong = .97f;                            // the frame against the skin, across a part and along it
        const float PlateThick = .4f, PlateMass = 1500f;                          // m, kg
        const int MostLoose = 40, SmallestPlate = 3, MostSlabs = 6;               // plates lying about; triangles; plates thrown off by one hit, the rest just go
        const int SlabLayer = 3;                                                  // of the plates that came off
        /// <summary>What a rocket can hit: not the plates he has shed, which would stop the next one short of him.</summary>
        public const int Shootable = Player.World & ~(1 << SlabLayer);
        const float LooseFor = 25f, PopSpeed = 9f;                                // s, m/s
        static readonly Color Steel = new Color(.34f, .36f, .4f);                // bare, so it shows against the black casing
        const float SteelMetal = .55f, SteelShine = .4f;
        // Not constants, so a test can try other values
        public static float GrowFor = 3.5f;                                       // s for all of it to grow back
        static readonly Color Teal = new Color(.05f, .85f, .75f);
        const float JointHigh = 2.2f, JointRound = 4.9f;                          // m: a band round the knee, this high and this wide; the frame's knee ball is about 4.3
        const float JointGlow = .45f, FlashGlow = 4f, FlashFor = .3f;            // s

        public sealed class Plate
        {
            public string part;
            public Bounds bounds;                                                 // in the part's own frame
            public int[] triangles;
            public bool on = true;
        }

        sealed class Part
        {
            public string name;
            public Transform at;
            public Mesh skin;
            public Corner[] corners;                                              // of the skin, kept so losing a plate copies nothing
            public GameObject frame;
            public readonly List<Plate> plates = new List<Plate>();
            public bool dirty;
        }

        readonly Dictionary<string, Part> parts = new Dictionary<string, Part>();
        readonly List<Plate> plates = new List<Plate>();
        readonly Queue<GameObject> loose = new Queue<GameObject>();
        readonly List<Mesh> made = new List<Mesh>();
        CamBotRig rig;
        Material steel;
        Texture2D finish;
        bool torn;                                                                // a part of him lies about by itself
        readonly GameObject[] joints = new GameObject[2];
        readonly Material[] glows = new Material[2];
        readonly float[] flashAt = { -99, -99 };
        List<Plate> regrow;                                                       // what is growing back, lowest first; null when nothing is
        int grown;
        float grownFor;

        public int Total => plates.Count;
        public int Left { get; private set; }

        void Awake()
        {
            rig = GetComponent<CamBotRig>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var limb in rig.Limbs)
            {
                var at = rig.Part(limb.name);
                if (at) Cut(limb.name, at);
            }
            Left = plates.Count;
            for (int i = 0; i < 2; i++) Kneecap(i);
            Debug.Log($"CAMBOT armour: {Left} plates, cut in {clock.Elapsed.TotalMilliseconds:0} ms");
        }

        void OnDestroy()
        {
            // What was torn off him lies on after he is gone and still wears these. The next city load clears them.
            if (!torn)
            {
                foreach (var m in made) if (m) Destroy(m);
                if (steel) Destroy(steel);
                if (finish) Destroy(finish);
            }
            foreach (var g in loose) if (g) Destroy(g);
            foreach (var m in glows) if (m) Destroy(m);
        }

        // The joint in this knee
        void Kneecap(int knee)
        {
            string s = knee == 0 ? "_L" : "_R";
            Vector3 at = rig.Bone(knee);
            if (!parts.TryGetValue("shin" + s, out var shin)) return;

            var glow = glows[knee] = new Material(steel) { name = "CamBot knee joint", color = Teal };
            glow.SetTexture("_BumpMap", null);
            glow.SetTexture("_DetailNormalMap", null);
            glow.SetTexture("_OcclusionMap", Texture2D.whiteTexture);
            glow.SetTexture("_EmissionMap", Texture2D.whiteTexture);
            glow.SetColor("_EmissionColor", Teal * JointGlow);

            var joint = joints[knee] = new GameObject("CamBot knee joint " + s);
            joint.transform.SetPositionAndRotation(at, transform.rotation);
            joint.transform.SetParent(shin.at, true);
            joint.AddComponent<MeshFilter>().sharedMesh = Band(JointHigh / 2, JointRound / 2, Mathf.Abs(joint.transform.lossyScale.x));
            joint.AddComponent<MeshRenderer>().sharedMaterial = glow;
            joint.SetActive(false);
        }

        // A ring standing round the leg, its edges rounded in to the frame, in the frame of a part scaled this much
        Mesh Band(float half, float round, float scale)
        {
            const int Around = 32;
            float[] along = { -1, -.9f, -.6f, 0, .6f, .9f, 1 };
            float[] wide = { .8f, .91f, .98f, 1, .98f, .91f, .8f };
            var corners = new List<Corner>();
            Corner At(int ring, int step)
            {
                float a = step * Mathf.PI * 2 / Around;
                var side = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var p = side * (wide[ring] * round) + Vector3.up * (along[ring] * half);
                int low = Mathf.Max(0, ring - 1), high = Mathf.Min(along.Length - 1, ring + 1);
                float slope = (wide[high] - wide[low]) * round / ((along[high] - along[low]) * half);
                var n = (side - Vector3.up * slope).normalized;
                return new Corner { p = p / scale, n = n, t = new Vector4(-side.z, 0, side.x, 1), uv = new Vector2((float)step / Around, along[ring]) };
            }
            for (int ring = 0; ring + 1 < along.Length; ring++)
                for (int step = 0; step < Around; step++)
                {
                    Corner a = At(ring, step), b = At(ring + 1, step), c = At(ring + 1, step + 1), d = At(ring, step + 1);
                    corners.Add(a); corners.Add(b); corners.Add(c);
                    corners.Add(a); corners.Add(c); corners.Add(d);
                }
            var mesh = Build("CamBot knee joint", corners);
            var order = new int[corners.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            mesh.triangles = order;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Every plate is off and none is growing back: the joints are open.</summary>
        public bool Bare => Left == 0 && regrow == null;
        public bool Growing => regrow != null;

        /// <summary>One hit, wherever it lands: this share of all his plates comes off, nearest first.</summary>
        public void Wear(Vector3 at, float share) => Strip(at, Mathf.CeilToInt(plates.Count * share));

        /// <summary>New armour, from his feet up. Hits do nothing to it until it is all there.</summary>
        public void Grow()
        {
            if (Growing) return;
            regrow = plates.FindAll(p => !p.on && parts[p.part].at);
            var high = new Dictionary<Plate, float>();
            foreach (var plate in regrow) high[plate] = Middle(plate).y;
            regrow.Sort((a, b) => high[a].CompareTo(high[b]));
            grown = 0;
            grownFor = 0;
        }

        void Update()
        {
            if (regrow == null) return;
            grownFor += Time.deltaTime;
            for (int due = Mathf.CeilToInt(regrow.Count * Mathf.Clamp01(grownFor / GrowFor)); grown < due; grown++)
            {
                var plate = regrow[grown];
                if (!plate.on && parts.ContainsKey(plate.part)) PutBack(plate);   // the arm it was on can have come off meanwhile
            }
            if (grownFor >= GrowFor) regrow = null;
        }

        public void FlashJoint(int knee) => flashAt[knee] = Time.time;

        public void HideJoints()
        {
            foreach (var joint in joints) if (joint) joint.SetActive(false);
        }

        struct Corner { public Vector3 p, n; public Vector4 t; public Vector2 uv, uv2; }

        static Corner Mix(in Corner a, in Corner b, float k) => new Corner
        {
            p = Vector3.Lerp(a.p, b.p, k), n = Vector3.Lerp(a.n, b.n, k).normalized, uv = Vector2.Lerp(a.uv, b.uv, k), uv2 = Vector2.Lerp(a.uv2, b.uv2, k),
            t = new Vector4(Mathf.Lerp(a.t.x, b.t.x, k), Mathf.Lerp(a.t.y, b.t.y, k), Mathf.Lerp(a.t.z, b.t.z, k), a.t.w)
        };

        void Cut(string name, Transform at)
        {
            var filter = at.GetComponent<MeshFilter>();
            var renderer = at.GetComponent<MeshRenderer>();
            var source = filter.sharedMesh;
            var part = new Part { name = name, at = at };
            var box = source.bounds;
            Vector3 scale = at.lossyScale, size = Vector3.Scale(box.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            var cells = new Vector3Int(Cells(size.x), Cells(size.y), Cells(size.z));

            Vector3[] p = source.vertices, n = source.normals;
            Vector4[] t = source.tangents;
            Vector2[] uv = source.uv, uv2 = source.uv2;
            Corner At(int i) => new Corner { p = p[i], n = n[i], t = t.Length > 0 ? t[i] : new Vector4(1, 0, 0, 1), uv = uv.Length > 0 ? uv[i] : default, uv2 = uv2.Length > 0 ? uv2[i] : default };

            // Every triangle is cut where the plates meet, then each bit goes to the plate it lies in
            var bins = new Dictionary<int, List<Corner>>();
            List<Corner> poly = new List<Corner>(), low = new List<Corner>(), high = new List<Corner>();
            var bits = new List<List<Corner>>();
            var next = new List<List<Corner>>();
            var all = source.triangles;
            for (int i = 0; i < all.Length; i += 3)
            {
                bits.Clear();
                bits.Add(new List<Corner> { At(all[i]), At(all[i + 1]), At(all[i + 2]) });
                for (int axis = 0; axis < 3; axis++)
                    for (int c = 1; c < cells[axis]; c++)
                    {
                        float plane = box.min[axis] + box.size[axis] * c / cells[axis];
                        next.Clear();
                        foreach (var bit in bits)
                        {
                            low = new List<Corner>(); high = new List<Corner>();
                            Split(bit, axis, plane, low, high);
                            if (low.Count > 2) next.Add(low);
                            if (high.Count > 2) next.Add(high);
                        }
                        (bits, next) = (next, bits);
                    }
                foreach (var bit in bits)
                {
                    Vector3 middle = Vector3.zero;
                    foreach (var c in bit) middle += c.p / bit.Count;
                    int key = 0;
                    for (int axis = 2; axis >= 0; axis--)
                    {
                        float k = box.size[axis] > 1e-6f ? (middle[axis] - box.min[axis]) / box.size[axis] : 0;
                        key = key * cells[axis] + Mathf.Clamp((int)(k * cells[axis]), 0, cells[axis] - 1);
                    }
                    if (!bins.TryGetValue(key, out var bin)) bins[key] = bin = new List<Corner>();
                    for (int k = 2; k < bit.Count; k++) { bin.Add(bit[0]); bin.Add(bit[k - 1]); bin.Add(bit[k]); }
                }
            }

            var corners = new List<Corner>();
            foreach (var bin in bins.Values)
            {
                if (bin.Count < SmallestPlate) continue;
                var plate = new Plate { part = name, triangles = new int[bin.Count], bounds = new Bounds(bin[0].p, Vector3.zero) };
                for (int i = 0; i < bin.Count; i++)
                {
                    plate.triangles[i] = corners.Count;
                    plate.bounds.Encapsulate(bin[i].p);
                    corners.Add(bin[i]);
                }
                part.plates.Add(plate);
                plates.Add(plate);
            }
            part.corners = corners.ToArray();
            part.skin = Build(name + " plates", corners);
            Show(part);

            if (!steel)
            {
                // The skin's own shader set, so nothing new has to be in the build
                steel = new Material(renderer.sharedMaterial) { name = "CamBot frame", color = Steel };
                steel.SetColor("_EmissionColor", Color.black);
                // Without his paint: the casing's textures would turn it as black as the casing
                finish = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = "CamBot frame finish" };
                finish.SetPixel(0, 0, new Color(SteelMetal, SteelMetal, SteelMetal, SteelShine));
                finish.Apply();
                steel.mainTexture = Texture2D.whiteTexture;
                steel.SetTexture("_MetallicGlossMap", finish);
                steel.SetFloat("_GlossMapScale", 1);
                steel.SetTexture("_DetailAlbedoMap", Texture2D.linearGrayTexture);
            }
            part.frame = new GameObject("CamBot frame " + name);
            part.frame.transform.SetParent(at, false);
            Vector3 thin = Vector3.one * FrameThin;
            int longest = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            thin[longest] = FrameLong;
            part.frame.transform.localScale = thin;
            part.frame.transform.localPosition = box.center - Vector3.Scale(box.center, thin);
            part.frame.AddComponent<MeshFilter>().sharedMesh = source;
            var under = part.frame.AddComponent<MeshRenderer>();
            var steels = new Material[source.subMeshCount];
            for (int i = 0; i < steels.Length; i++) steels[i] = steel;
            under.sharedMaterials = steels;
            part.frame.SetActive(false);                                          // until there is a hole to see it through

            filter.sharedMesh = part.skin;
            renderer.sharedMaterials = new[] { renderer.sharedMaterial };
            parts[name] = part;
        }

        static int Cells(float metres) => Mathf.Clamp(Mathf.RoundToInt(metres / PlateSize), 1, 6);

        static void Split(List<Corner> bit, int axis, float plane, List<Corner> low, List<Corner> high)
        {
            for (int i = 0; i < bit.Count; i++)
            {
                Corner a = bit[i], b = bit[(i + 1) % bit.Count];
                float da = a.p[axis] - plane, db = b.p[axis] - plane;
                if (da <= 0) low.Add(a);
                if (da >= 0) high.Add(a);
                if (da < 0 && db > 0 || da > 0 && db < 0)
                {
                    var c = Mix(a, b, da / (da - db));
                    low.Add(c);
                    high.Add(c);
                }
            }
        }

        Mesh Build(string name, List<Corner> corners)
        {
            var mesh = new Mesh { name = name, indexFormat = corners.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            var p = new Vector3[corners.Count];
            var n = new Vector3[corners.Count];
            var t = new Vector4[corners.Count];
            var uv = new Vector2[corners.Count];
            var uv2 = new Vector2[corners.Count];
            for (int i = 0; i < corners.Count; i++) { var c = corners[i]; p[i] = c.p; n[i] = c.n; t[i] = c.t; uv[i] = c.uv; uv2[i] = c.uv2; }
            mesh.vertices = p; mesh.normals = n; mesh.tangents = t; mesh.uv = uv; mesh.uv2 = uv2;
            made.Add(mesh);
            return mesh;
        }

        static readonly List<int> showing = new List<int>();

        static void Show(Part part)
        {
            showing.Clear();
            foreach (var plate in part.plates) if (plate.on) showing.AddRange(plate.triangles);
            part.skin.SetTriangles(showing, 0, false);
            if (part.skin.bounds.size == Vector3.zero) part.skin.RecalculateBounds();
            part.dirty = false;
        }

        void LateUpdate()
        {
            Flush();
            for (int i = 0; i < 2; i++)
            {
                if (!joints[i]) continue;
                if (joints[i].activeSelf != Bare) joints[i].SetActive(Bare);
                if (!Bare) continue;
                float flash = 1 - Mathf.Clamp01((Time.time - flashAt[i]) / FlashFor);
                glows[i].SetColor("_EmissionColor", Teal * Mathf.Lerp(JointGlow * (.85f + .15f * Mathf.Sin(Time.time * 5)), FlashGlow, flash));
            }
        }

        /// <summary>Draws the losses of this frame.</summary>
        public void Flush()
        {
            foreach (var part in parts.Values) if (part.dirty && part.at) Show(part);
        }

        Vector3 Middle(Plate plate) => parts[plate.part].at.TransformPoint(plate.bounds.center);

        /// <summary>Tears off up to this many plates nearest to a point, whatever part they are on.</summary>
        public void Strip(Vector3 at, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var best = Nearest(at);
                if (best == null) return;
                Shed(best, at, i < MostSlabs);
            }
        }

        // The nearest plate still on
        Plate Nearest(Vector3 at)
        {
            Plate best = null;
            float near = float.MaxValue;
            foreach (var plate in plates)
            {
                if (!plate.on || !parts[plate.part].at) continue;
                float d = (Middle(plate) - at).sqrMagnitude;
                if (d < near) { near = d; best = plate; }
            }
            return best;
        }

        /// <summary>How much of the skin within reach of a point is still on, 0 to 1.</summary>
        public float Cover(Vector3 at, float reach)
        {
            int on = 0, all = 0;
            foreach (var plate in plates)
            {
                if (!parts[plate.part].at || (Middle(plate) - at).sqrMagnitude > reach * reach) continue;
                all++;
                if (plate.on) on++;
            }
            return all == 0 ? 0 : (float)on / all;
        }

        void PutBack(Plate plate)
        {
            plate.on = true;
            parts[plate.part].dirty = true;
            Left++;
        }

        /// <summary>The part is gone from him, plates and all.</summary>
        public void Forget(string name)
        {
            if (!parts.TryGetValue(name, out var part)) return;
            torn = true;
            foreach (var plate in part.plates) { if (plate.on) Left--; plate.on = false; }
            plates.RemoveAll(p => p.part == name);
            parts.Remove(name);
        }

        void Shed(Plate plate, Vector3 from, bool slab)
        {
            var part = parts[plate.part];
            plate.on = false;
            Left--;
            part.dirty = true;
            if (!part.frame.activeSelf) part.frame.SetActive(true);
            if (!slab) return;

            // A slab of its own: the skin, and the same again behind it facing the other way
            var skin = part.skin;
            float inward = PlateThick / Mathf.Abs(part.at.lossyScale.x);
            var corners = new List<Corner>(plate.triangles.Length * 2);
            Corner Pick(int i) { var c = part.corners[i]; c.p -= plate.bounds.center; return c; }
            foreach (int i in plate.triangles) corners.Add(Pick(i));
            for (int i = plate.triangles.Length - 1; i >= 0; i--)
            {
                var c = Pick(plate.triangles[i]);
                c.p -= c.n * inward;
                c.n = -c.n;
                corners.Add(c);
            }
            var mesh = Build("CamBot plate", corners);
            var order = new int[corners.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            mesh.triangles = order;
            mesh.RecalculateBounds();

            var go = new GameObject("CamBot plate") { layer = SlabLayer };
            go.transform.SetPositionAndRotation(Middle(plate), part.at.rotation);
            go.transform.localScale = part.at.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = part.at.GetComponent<MeshRenderer>().sharedMaterial;
            var box = go.AddComponent<BoxCollider>();
            box.center = mesh.bounds.center;
            box.size = mesh.bounds.size;
            foreach (var limb in rig.Limbs) if (limb.box) Physics.IgnoreCollision(box, limb.box);
            var body = go.AddComponent<Rigidbody>();
            body.mass = PlateMass;
            Vector3 out_ = go.transform.position - part.at.TransformPoint(skin.bounds.center);
            Vector3 away = (go.transform.position - from).normalized * .3f + out_.normalized;
            body.linearVelocity = away.normalized * (PopSpeed * Random.Range(.6f, 1.2f)) + Vector3.up * 3;
            body.angularVelocity = Random.insideUnitSphere * 2.5f;
            Destroy(go, LooseFor);
            Destroy(mesh, LooseFor + 1);
            loose.Enqueue(go);
            while (loose.Count > MostLoose) { var old = loose.Dequeue(); if (old) Destroy(old); }
            if (DustEmitter.Instance) DustEmitter.Instance.Impact(go.transform.position, 12f);
        }
    }
}
