using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.HumanBodyBones;

namespace CedarRally
{
    /// <summary>What CamBot's laser leaves of the player: the flesh burns away and a skeleton stands there, hung on the same joints.
    /// Made from code the first time it is needed, in the standing pose, so it fits any body.</summary>
    public sealed class PlayerBones : MonoBehaviour
    {
        const float BurnFor = .9f;                                                // s
        const int Sides = 8;
        static readonly Color32 Bone = new Color32(226, 214, 186, 255), Hollow = new Color32(16, 11, 9, 255);

        sealed class Shape { public readonly List<Vector3> at = new List<Vector3>(); public readonly List<Color32> colour = new List<Color32>(); public readonly List<int> index = new List<int>(); }

        readonly Dictionary<Transform, Shape> shapes = new Dictionary<Transform, Shape>();
        readonly List<MeshRenderer> bones = new List<MeshRenderer>();
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly List<(Renderer look, Material[] was)> flesh = new List<(Renderer, Material[])>();
        Material skin, ash;
        MaterialPropertyBlock block;
        float goneAt;
        bool burning, built;

        /// <summary>Called with the body standing.</summary>
        public void Burn(Renderer[] looks)
        {
            Mend();
            if (!built) Build();
            if (!ash) ash = new Material(Resources.Load<Shader>("Disintegrate"));
            block ??= new MaterialPropertyBlock();
            foreach (var r in looks)
            {
                if (!r) continue;
                r.enabled = true;                                                 // she may have been in a car or behind the big gun
                var was = r.sharedMaterials;
                flesh.Add((r, was));
                var now = new Material[was.Length];
                for (int i = 0; i < now.Length; i++) now[i] = ash;
                r.sharedMaterials = now;
                for (int i = 0; i < was.Length; i++)
                {
                    var m = was[i];
                    var tex = m && m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                    block.Clear();
                    block.SetTexture("_Atlas", tex ? tex : Texture2D.whiteTexture);
                    block.SetColor("_Tint", m && m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white);
                    block.SetFloat("_Born", Time.timeSinceLevelLoad);
                    block.SetFloat("_Span", BurnFor);
                    r.SetPropertyBlock(block, i);
                }
            }
            skin.SetFloat("_Born", Time.timeSinceLevelLoad);
            foreach (var b in bones) b.enabled = true;
            goneAt = Time.time + BurnFor;
            burning = true;
        }

        void Update()
        {
            if (!burning || Time.time < goneAt) return;
            burning = false;
            foreach (var f in flesh) if (f.look) f.look.enabled = false;
        }

        /// <summary>Flesh and clothes as they were. Whether they show is up to the player.</summary>
        public void Mend()
        {
            burning = false;
            foreach (var f in flesh)
            {
                if (!f.look) continue;
                for (int i = 0; i < f.was.Length; i++) f.look.SetPropertyBlock(null, i);
                f.look.sharedMaterials = f.was;
            }
            flesh.Clear();
            foreach (var b in bones) if (b) b.enabled = false;
        }

        void OnDestroy()
        {
            foreach (var m in meshes) Destroy(m);
            if (skin) Destroy(skin);
            if (ash) Destroy(ash);
        }

        // ---- making it ----

        void Build()
        {
            built = true;
            skin = new Material(Resources.Load<Shader>("Bones"));
            var body = GetComponent<Animator>();
            Transform J(HumanBodyBones id) => body.GetBoneTransform(id);
            Vector3 up = transform.up, ahead = transform.forward, right = transform.right;
            Transform hips = J(Hips), head = J(Head), spine = J(Spine) ? J(Spine) : hips, neck = J(Neck) ? J(Neck) : head;
            Transform chest = J(UpperChest) ? J(UpperChest) : J(Chest) ? J(Chest) : spine;
            Transform armL = J(LeftUpperArm), armR = J(RightUpperArm), legL = J(LeftUpperLeg), legR = J(RightUpperLeg);
            Vector3 shoulders = (armL.position + armR.position) / 2, sockets = (legL.position + legR.position) / 2;
            float k = Vector3.Dot(head.position - transform.position, up) / 1.5f;  // against a body 1.7 m tall
            float half = Vector3.Distance(armL.position, armR.position) / 2;

            // Skull
            float hs = head.localScale.y > .01f ? head.localScale.y : 1f;
            float hk = k * hs;
            Vector3 H(float x, float y, float z) => head.position + (right * x + up * y + ahead * z) * hk;
            var skull = On(head);
            Ball(skull, H(0, .125f, 0), right * .073f * hk, up * .083f * hk, ahead * .092f * hk, Bone);
            Ball(skull, H(0, .07f, .045f), right * .052f * hk, up * .058f * hk, ahead * .048f * hk, Bone);        // face
            Tube(skull, new[] { H(-.05f, .055f, -.005f), H(-.046f, .018f, .03f), H(0, .004f, .085f), H(.046f, .018f, .03f), H(.05f, .055f, -.005f) }, new[] { .011f * hk, .013f * hk, .014f * hk, .013f * hk, .011f * hk }, Bone);
            foreach (float side in new[] { -1f, 1f })
            {
                Ball(skull, H(side * .029f, .092f, .083f), right * .021f * hk, up * .019f * hk, ahead * .017f * hk, Hollow);
                Tube(skull, new[] { H(side * .045f, .072f, .072f), H(side * .069f, .072f, .03f), H(side * .066f, .08f, -.01f) }, new[] { .009f * hk, .007f * hk, .006f * hk }, Bone);
            }
            Ball(skull, H(0, .06f, .092f), right * .009f * hk, up * .014f * hk, ahead * .008f * hk, Hollow);
            Ball(skull, H(0, .029f, .083f), right * .031f * hk, up * .006f * hk, ahead * .014f * hk, Hollow);      // between the teeth
            for (int i = -3; i <= 3; i++)
            {
                float z = .096f - .0016f * i * i;
                Ball(skull, H(i * .0088f, .037f, z), right * .0042f * hk, up * .008f * hk, ahead * .004f * hk, Bone);
                Ball(skull, H(i * .0086f, .021f, z - .001f), right * .0041f * hk, up * .007f * hk, ahead * .004f * hk, Bone);
            }

            // Backbone, a lump for each bone in it
            Vector3 low = sockets + up * .05f * k - ahead * .035f * k, high = shoulders - ahead * .045f * k, top = head.position - ahead * .01f * k;
            for (int i = 0; i <= 20; i++)
            {
                float t = i / 20f;
                Vector3 at = t < .72f ? Vector3.Lerp(low, high, t / .72f) + ahead * (.022f * k * Mathf.Sin(t / .72f * Mathf.PI * 2)) : Vector3.Lerp(high, top, (t - .72f) / .28f);
                float r = Mathf.Lerp(.024f, .014f, t) * k;
                Ball(On(t < .3f ? hips : t < .5f ? spine : t < .78f ? chest : neck), at, right * r, up * r * .72f, ahead * r, Bone);
            }

            // Ribs and breastbone
            var cage = On(chest);
            Vector3 crown = shoulders - up * .01f * k, floor = Vector3.Lerp(low, high, .42f);
            float tall = Vector3.Dot(crown - floor, up);
            Vector3 Front(float t) => crown - up * (tall * .1f + t * tall * .62f) + ahead * Mathf.Lerp(.055f, .1f, t) * k;
            Tube(cage, new[] { Front(0), Front(.5f), Front(1) }, new[] { .017f * k, .013f * k, .009f * k }, Bone);
            for (int i = 0; i < 9; i++)
            {
                float t = i / 8f, wide = half * Mathf.Lerp(.5f, .86f, Mathf.Sin(Mathf.Min(1, t * 1.5f) * Mathf.PI / 2));
                Vector3 back = crown - up * (t * tall * .86f) - ahead * .045f * k;
                foreach (float side in new[] { -1f, 1f })
                {
                    var path = new Vector3[8];
                    var size = new float[8];
                    float turn = i < 7 ? Mathf.PI : Mathf.PI * .62f;               // the last two float free
                    for (int n = 0; n < 8; n++)
                    {
                        float a = turn * n / 7;
                        float deep = Mathf.Lerp(.075f, .1f, t) * k;
                        path[n] = back + right * (side * wide * Mathf.Sin(a)) + ahead * (deep * (1 - Mathf.Cos(a)) - .012f * k * Mathf.Sin(a)) - up * (.05f * k * Mathf.Sin(a / 2));
                        size[n] = .0068f * k;
                    }
                    if (i < 7) path[7] = Front(Mathf.Clamp01(t * 1.12f));
                    Tube(cage, path, size, Bone);
                }
            }
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 joint = Vector3.Dot(armL.position - shoulders, right) * side > 0 ? armL.position : armR.position;
                Tube(cage, new[] { Front(0) + up * .012f * k, Vector3.Lerp(Front(0), joint, .5f) + ahead * .012f * k + up * .03f * k, joint + up * .018f * k }, new[] { .01f * k, .0075f * k, .011f * k }, Bone);
                Ball(cage, joint - right * (side * .05f * k) - up * .07f * k - ahead * .055f * k, right * .042f * k, up * .068f * k, ahead * .007f * k, Bone);   // shoulder blade
            }

            // Pelvis: a wing each side, the ring below, the tail
            var basin = On(hips);
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 S(float x, float y, float z) => sockets + (right * (side * x) + up * y + ahead * z) * k;
                Tube(basin, new[] { S(.03f, .05f, -.05f), S(.085f, .105f, -.035f), S(.125f, .095f, .01f), S(.115f, .055f, .05f) }, new[] { .02f * k, .014f * k, .013f * k, .012f * k }, Bone);
                Ball(basin, S(.082f, .05f, -.005f), right * .02f * k + ahead * .025f * k, up * .05f * k, ahead * .038f * k, Bone);
                Tube(basin, new[] { S(.1f, .02f, .02f), S(.045f, -.005f, .055f), S(0, -.008f, .062f) }, new[] { .02f * k, .013f * k, .013f * k }, Bone);
                Tube(basin, new[] { S(.09f, .01f, 0), S(.055f, -.06f, -.01f), S(.025f, -.015f, .055f) }, new[] { .016f * k, .012f * k, .01f * k }, Bone);
            }
            Tube(basin, new[] { low, sockets + up * .01f * k - ahead * .06f * k, sockets - up * .035f * k - ahead * .045f * k }, new[] { .034f * k, .024f * k, .007f * k }, Bone);

            // Limbs
            void Limb(HumanBodyBones a, HumanBodyBones b, HumanBodyBones c, float r, bool leg)
            {
                Transform one = J(a), two = J(b), three = J(c);
                Long(On(one), one.position, two.position, r * k);
                Vector3 way = (three.position - two.position).normalized, across = Vector3.Cross(way, leg ? ahead : up).normalized;
                if (across.sqrMagnitude < .1f) across = right;
                float gap = r * .95f * k;
                Long(On(two), two.position + across * gap * .5f, three.position + across * gap * .4f, r * .72f * k);
                Long(On(two), two.position - across * gap * .8f, three.position - across * gap * .7f, r * .45f * k);
                if (leg) Ball(On(two), two.position + ahead * .035f * k, right * .02f * k, up * .023f * k, ahead * .011f * k, Bone);   // kneecap
            }
            Limb(LeftUpperArm, LeftLowerArm, LeftHand, .0125f, false);
            Limb(RightUpperArm, RightLowerArm, RightHand, .0125f, false);
            Limb(LeftUpperLeg, LeftLowerLeg, LeftFoot, .0175f, true);
            Limb(RightUpperLeg, RightLowerLeg, RightFoot, .0175f, true);

            foreach (bool left in new[] { true, false })
            {
                Transform hand = J(left ? LeftHand : RightHand), fore = J(left ? LeftLowerArm : RightLowerArm), foot = J(left ? LeftFoot : RightFoot);
                Vector3 way = (hand.position - fore.position).normalized, flat = Vector3.ProjectOnPlane(ahead, way).normalized;   // knuckles in a row, front to back
                var palm = On(hand);
                Ball(palm, hand.position + way * .012f * k, way * .016f * k, flat * .022f * k, Vector3.Cross(way, flat) * .011f * k, Bone);
                for (int i = 0; i < 4; i++)
                {
                    float off = i - 1.5f, longer = i == 0 || i == 3 ? .88f : 1;
                    Vector3 F(float along, float spread) => hand.position + (way * along * longer + flat * (off * -spread)) * k;
                    Long(palm, F(.022f, .009f), F(.082f, .018f), .0046f * k);
                    Long(palm, F(.087f, .0185f), F(.122f, .021f), .0042f * k);
                    Long(palm, F(.126f, .0215f), F(.165f, .023f), .0036f * k);
                }
                Long(palm, hand.position + (way * .02f + flat * .02f) * k, hand.position + (way * .058f + flat * .05f) * k, .0052f * k);
                Long(palm, hand.position + (way * .062f + flat * .053f) * k, hand.position + (way * .1f + flat * .062f) * k, .0044f * k);

                var sole = On(foot);
                float drop = Mathf.Max(.02f * k, Vector3.Dot(foot.position - transform.position, up) - .014f * k);
                Vector3 G(float x, float y, float z) => foot.position - up * drop * (1 - y) + (right * x + ahead * z) * k;
                Ball(sole, G(0, .3f, -.035f), right * .022f * k, up * .026f * k, ahead * .034f * k, Bone);      // heel
                Ball(sole, G(0, .62f, .03f), right * .026f * k, up * .022f * k, ahead * .034f * k, Bone);
                for (int i = 0; i < 5; i++)
                {
                    float off = (i - 2) * (left ? -1 : 1), big = i == 0 ? 1.45f : 1;
                    float x = off * -.011f, end = .165f - i * .009f;
                    Long(sole, G(x, .45f, .05f), G(x * 1.55f, .02f, .125f - i * .005f), .0052f * big * k);
                    Long(sole, G(x * 1.6f, .01f, .131f - i * .005f), G(x * 1.75f, 0, end), .0046f * big * k);
                }
            }

            foreach (var pair in shapes)
            {
                var mesh = new Mesh { name = "Bones " + pair.Key.name };
                mesh.SetVertices(pair.Value.at);
                mesh.SetColors(pair.Value.colour);
                mesh.SetTriangles(pair.Value.index, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                meshes.Add(mesh);
                var go = new GameObject(mesh.name) { layer = gameObject.layer };
                go.transform.SetParent(pair.Key, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = skin;
                r.enabled = false;
                bones.Add(r);
            }
            shapes.Clear();
        }

        Shape On(Transform t)
        {
            if (!shapes.TryGetValue(t, out var s)) shapes.Add(t, s = new Shape());
            owner[s] = t;
            return s;
        }
        readonly Dictionary<Shape, Transform> owner = new Dictionary<Shape, Transform>();

        void Put(Shape s, Vector3 at, Color32 colour)
        {
            s.at.Add(owner[s].InverseTransformPoint(at));
            s.colour.Add(colour);
        }

        // A long bone: a shaft with a knuckle at each end
        void Long(Shape s, Vector3 a, Vector3 b, float r)
        {
            var path = new Vector3[8];
            var at = new[] { 0, .035f, .1f, .28f, .72f, .9f, .965f, 1 };
            for (int i = 0; i < 8; i++) path[i] = Vector3.Lerp(a, b, at[i]);
            Tube(s, path, new[] { r * 1.1f, r * 1.75f, r * 1.35f, r * .85f, r * .85f, r * 1.3f, r * 1.7f, r * 1.05f }, Bone);
        }

        void Tube(Shape s, Vector3[] path, float[] size, Color32 colour)
        {
            int first = s.at.Count;
            Vector3 along = (path[1] - path[0]).normalized;
            Vector3 u = Vector3.Cross(along, Mathf.Abs(Vector3.Dot(along, Vector3.up)) > .9f ? Vector3.right : Vector3.up).normalized;
            for (int i = 0; i < path.Length; i++)
            {
                along = (path[Mathf.Min(i + 1, path.Length - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
                u = Vector3.ProjectOnPlane(u, along).normalized;
                Vector3 v = Vector3.Cross(along, u);
                for (int n = 0; n < Sides; n++)
                {
                    float a = n * Mathf.PI * 2 / Sides;
                    Put(s, path[i] + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * size[i], colour);
                }
                if (i > 0) Ring(s, first + (i - 1) * Sides, first + i * Sides);
            }
            int last = first + (path.Length - 1) * Sides;
            for (int n = 1; n < Sides - 1; n++)
            {
                s.index.Add(first); s.index.Add(first + n + 1); s.index.Add(first + n);
                s.index.Add(last); s.index.Add(last + n); s.index.Add(last + n + 1);
            }
        }

        static void Ring(Shape s, int a, int b)
        {
            for (int n = 0; n < Sides; n++)
            {
                int m = (n + 1) % Sides;
                s.index.Add(a + n); s.index.Add(a + m); s.index.Add(b + n);
                s.index.Add(a + m); s.index.Add(b + m); s.index.Add(b + n);
            }
        }

        // An egg with these three half axes
        void Ball(Shape s, Vector3 at, Vector3 x, Vector3 y, Vector3 z, Color32 colour)
        {
            const int Rows = 6;
            if (Vector3.Dot(Vector3.Cross(x, y), z) < 0) z = -z;
            int first = s.at.Count;
            for (int i = 0; i <= Rows; i++)
            {
                float a = Mathf.PI * i / Rows;
                for (int n = 0; n < Sides; n++)
                {
                    float b = n * Mathf.PI * 2 / Sides;
                    Put(s, at - y * Mathf.Cos(a) + (x * Mathf.Cos(b) - z * Mathf.Sin(b)) * Mathf.Sin(a), colour);
                }
                if (i > 0) Ring(s, first + (i - 1) * Sides, first + i * Sides);
            }
        }
    }
}
