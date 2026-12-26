using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Pieces of building that the museum threw across the road: slabs, lumps of brick wall, beams and roof tiles. Laid by number, so always the same.
    /// They have no bodies and stay put; only a blast in the lane takes them away. Out to the building fronts on both sides stand barriers
    /// and more of the wall, a person's width apart, so that nothing on wheels goes round; they go when the lane does.</summary>
    sealed class Blockage : MonoBehaviour
    {
        public enum Size { Small, Medium, Large }
        public float half = 12;                                                   // m of road each way that is looked at
        const float LaneStep = 2.5f;                                              // m
        static Material[] inks;
        enum Ink { Concrete, Brick, Plaster, Tile, Steel }

        public readonly List<Vector3> lane = new();                              // the middle of the road, every LaneStep
        public readonly List<Vector3> open = new();                              // the way through, once there is one
        public Vector3 At { get; private set; }
        public bool Cleared { get; set; }
        public float touched = -99;                                               // when a blast last moved something here
        public bool passed;                                                       // the ambulance's way has been laid through it
        public Vector3 Across { get; private set; }                              // from one side of the road to the other
        readonly List<Transform> wings = new();

        public static Vector3 Side(IReadOnlyList<Vector3> lane, int i)
        {
            Vector3 way = lane[Mathf.Min(i + 1, lane.Count - 1)] - lane[Mathf.Max(i - 1, 0)];
            way.y = 0;
            return Vector3.Cross(Vector3.up, way).normalized;
        }

        /// <summary>Only the stretch of road that something else has fallen on.</summary>
        public static Blockage Stretch(IReadOnlyList<Vector3> route, Vector3 at, float half, string name)
        {
            var x = new GameObject(name).AddComponent<Blockage>();
            x.half = half;
            x.Lane(route, at);
            return x;
        }

        public static Blockage Make(IReadOnlyList<Vector3> route, Vector3 at, int number, Size size = Size.Large)
        {
            var x = new GameObject("Debris on the road " + (number + 1)).AddComponent<Blockage>();
            x.half = size == Size.Large ? 12 : size == Size.Medium ? 8 : 6;
            Vector3 ahead = x.Lane(route, at);
            x.Heap(ahead, number, size);
            if (size == Size.Large) x.Wings(ahead, number);
            return x;
        }

        Vector3 Lane(IReadOnlyList<Vector3> route, Vector3 at)
        {
            var x = this;
            x.At = Places.Floor(at);
            // The stretch of the route round that point
            var along = new List<float> { 0 };
            for (int i = 1; i < route.Count; i++) along.Add(along[i - 1] + Vector3.Distance(route[i - 1], route[i]));
            float middle = 0, best = float.MaxValue;
            for (float s = 0; s < along[^1]; s += .5f)
            {
                Vector3 d = On(route, along, s) - at;
                d.y = 0;
                if (d.sqrMagnitude < best) { best = d.sqrMagnitude; middle = s; }
            }
            for (float s = middle - half; s <= middle + half; s += LaneStep) x.lane.Add(On(route, along, s));
            Vector3 ahead = On(route, along, middle + 1) - On(route, along, middle - 1);
            ahead.y = 0;
            Across = Vector3.Cross(Vector3.up, ahead.normalized);
            return ahead;
        }

        static Vector3 On(IReadOnlyList<Vector3> route, List<float> along, float s)
        {
            int i = 1;
            while (i < route.Count - 1 && along[i] < s) i++;
            return Vector3.LerpUnclamped(route[i - 1], route[i], (s - along[i - 1]) / Mathf.Max(.01f, along[i] - along[i - 1]));
        }

        void Heap(Vector3 ahead, int number, Size size)
        {
            float Span = size == Size.Large ? 10 : size == Size.Medium ? 7.5f : 5.5f, tall = size == Size.Small ? .62f : size == Size.Medium ? .8f : 1;   // m to each side of the middle
            int against = size == Size.Large ? 34 : size == Size.Medium ? 14 : 6, leaning = size == Size.Large ? 9 : size == Size.Medium ? 4 : 1, beams = size == Size.Large ? 6 : size == Size.Medium ? 3 : 1;
            var random = new System.Random(7919 * (number + 1));
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            ahead.y = 0;
            var turn = Quaternion.LookRotation(ahead);
            Ink Any() => (Ink)(random.Next(10) switch { < 4 => 0, < 7 => 1, < 9 => 2, _ => 3 });
            void Lay(float right, float along, float lift, Vector3 size, Vector3 tilt, Ink ink)
            {
                Vector3 p = Places.Floor(At + turn * new Vector3(right, 0, along));
                p.y += lift + size.y * .42f;
                Chunk(transform, p, turn * Quaternion.Euler(tilt), size, ink, random);
            }
            // The wall of it, shoulder to shoulder right across
            for (float u = -Span; u <= Span; u += 2)
                Lay(u + R(-.2f, .2f), R(-.7f, .7f), 0, new Vector3(R(2.7f, 3.2f), R(1.5f, 2.3f) * tall, R(1.8f, 2.8f) * tall), new Vector3(R(-7, 7), R(-18, 18), R(-7, 7)), Any());
            // What lies against it and on it
            for (int i = 0; i < against; i++)
                Lay(R(-Span, Span), R(-4.5f, 4.5f), 0, new Vector3(R(.6f, 2.4f), R(.3f, 1), R(.6f, 2)), new Vector3(R(-25, 25), R(0, 360), R(-25, 25)), Any());
            for (int i = 0; i < leaning; i++)                                    // floors and roofs, leaning
                Lay(R(-Span + 1, Span - 1), R(-1.6f, 1.6f), R(1, 1.7f), new Vector3(R(2.4f, 4.2f), R(.25f, .45f), R(1.6f, 3)), new Vector3(R(-32, 32), R(0, 360), R(-32, 32)), Any());
            for (int i = 0; i < beams; i++)                                      // beams
                Lay(R(-Span + 1, Span - 1), R(-2.5f, 2.5f), R(.4f, 1.8f), new Vector3(R(.3f, .5f), R(.3f, .5f), R(3, 5)), new Vector3(R(-30, 15), R(0, 360), 0), random.Next(2) == 0 ? Ink.Steel : Ink.Concrete);
        }

        const float Inner = 10.6f, Farthest = 36, Block = 3, Short = .7f, Gap = 1.05f;   // m from the middle; a barrier's length, its least; left for a person

        // How far out on one side the road, its verge or a lot is open: up to a wall, or so far that nobody goes round
        float Reach(Vector3 side, Vector3 ahead)
        {
            float reach = Farthest;
            foreach (float back in new[] { -.8f, 0, .8f })
                foreach (var hit in Physics.RaycastAll(At + ahead * back + Vector3.up * 1.3f, side, Farthest, Player.World, QueryTriggerInteraction.Ignore))
                {
                    var c = hit.collider;
                    if (c.transform.IsChildOf(transform) || c.TryGetComponent(out Piece loose) && loose.IsBroken) continue;
                    var b = c.bounds;
                    if (c.GetComponentInParent<BreakableBuilding>() || Mathf.Abs(hit.normal.y) < .5f && b.size.y > 2.5f && Mathf.Max(b.size.x, b.size.z) > 3)
                        reach = Mathf.Min(reach, hit.distance);
                }
            return reach;
        }

        void Wings(Vector3 ahead, int number)
        {
            var random = new System.Random(104729 * (number + 1));
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            ahead.y = 0;
            ahead.Normalize();
            Across = Vector3.Cross(Vector3.up, ahead);
            foreach (int hand in new[] { -1, 1 })
            {
                Vector3 side = Across * hand;
                float outer = Reach(side, ahead) - .15f, room = outer - Inner;
                if (room < 1.2f) continue;                                        // a wall right beside the heap
                // End to end from the heap to the wall, a person's width between each and the next
                int count = room < 2 * Short + Gap ? 1 : Mathf.Max(2, Mathf.CeilToInt((room + Gap) / (Block + Gap) - .01f));
                float length = Mathf.Min(Block, (room - (count - 1) * Gap) / count);
                for (int i = 0; i < count; i++)
                {
                    float out_ = count == 1 ? outer - length / 2 : Mathf.Lerp(Inner + length / 2, outer - length / 2, i / (count - 1f));
                    Vector3 p = Places.Floor(At + side * out_);
                    var item = new GameObject("Road barrier").transform;
                    item.SetParent(transform, true);
                    item.SetPositionAndRotation(p, Quaternion.LookRotation(ahead));
                    var solid = item.gameObject.AddComponent<BoxCollider>();          // taller than a bumper, whatever it looks like
                    solid.center = new Vector3(0, .65f, 0);
                    solid.size = new Vector3(length, 1.5f, .8f);
                    if (i % 3 == 1) Wreckage(item, length, random, R);
                    else Barrier(item, length, random, R);
                    wings.Add(item);
                }
            }
        }

        // A concrete road barrier: a wide foot, a narrower top and a red stripe
        static void Barrier(Transform item, float length, System.Random random, System.Func<float, float, float> R)
        {
            void Part(float y, float high, float thick, Ink ink, float longer)
            {
                var go = Chunk(null, item.position, item.rotation, new Vector3(length * longer, high, thick), ink, random, false);
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(item, true);
                go.transform.localPosition = new Vector3(0, y, 0);
            }
            float lean = R(-.04f, .04f);
            Part(.2f, .4f, .75f, Ink.Concrete, 1.05f);
            Part(.68f, .62f, .36f, Ink.Concrete, 1.02f);
            Part(.8f + lean, .16f, .42f, Ink.Tile, .98f);
        }

        // More of the museum's wall, thrown further than the rest
        static void Wreckage(Transform item, float length, System.Random random, System.Func<float, float, float> R)
        {
            void Part(Vector3 at, Vector3 size, Vector3 tilt, Ink ink)
            {
                var go = Chunk(null, item.position, item.rotation, size, ink, random, false);
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(item, true);
                go.transform.SetLocalPositionAndRotation(at, Quaternion.Euler(tilt));
            }
            Part(new Vector3(0, .55f, 0), new Vector3(length, 1.3f, 1.3f), new Vector3(R(-6, 6), R(-6, 6), R(-6, 6)), (Ink)random.Next(3));
            for (int i = 0; i < 5; i++)
                Part(new Vector3(R(-length, length) * .4f, R(.2f, 1.2f), R(-.9f, .9f)), new Vector3(R(.5f, 1.6f), R(.25f, .7f), R(.4f, 1.2f)), new Vector3(R(-30, 30), R(0, 360), R(-30, 30)), (Ink)random.Next(4));
        }

        const float Lies = 5, OffRoad = 4.6f;                                     // s in the air and rolling; m from the middle of the lane it may stay

        /// <summary>How far this is from the way through, on the flat.</summary>
        public float Off(Vector3 at)
        {
            float best = float.MaxValue;
            foreach (var p in lane) best = Mathf.Min(best, new Vector2(p.x - at.x, p.z - at.z).sqrMagnitude);
            return Mathf.Sqrt(best);
        }

        /// <summary>A blast throws a piece of the heap off the road, like the debris of any building.</summary>
        public void Fling(Piece p, Vector3 blast)
        {
            touched = Time.time;
            var go = p.gameObject;
            if (go.TryGetComponent(out Rigidbody _)) return;                      // already on its way, from another blast in this frame
            Vector3 out_ = p.Box.bounds.center - blast, size = p.Box.size;
            out_.y = 0;
            float side = Vector3.Dot(p.Box.bounds.center - At, Across);
            Vector3 aside = Across * (Mathf.Abs(side) < .5f ? (Random.value < .5f ? -1 : 1) : Mathf.Sign(side));
            p.ownsMesh = false;                                                   // it is still seen; the mesh goes with the object below
            Destroy(p);
            var body = go.AddComponent<Rigidbody>();
            body.mass = Mathf.Clamp(size.x * size.y * size.z * 500, 60, 1500);
            body.linearVelocity = aside * Random.Range(7f, 13) + out_.normalized * Random.Range(1f, 5) + Vector3.up * Random.Range(5f, 10);
            body.angularVelocity = Random.insideUnitSphere * 5;
            StartCoroutine(Land(go, body));
        }

        System.Collections.IEnumerator Land(GameObject go, Rigidbody body)
        {
            yield return new WaitForSeconds(Lies + Random.value);
            if (!go) yield break;
            if (Off(go.transform.position) > OffRoad) { if (body) Destroy(body); yield break; }   // it lies beside the road from now on
            if (DustEmitter.Instance) DustEmitter.Instance.Burst(go.GetComponent<Collider>().bounds, 2);
            Destroy(go);
        }

        /// <summary>The blast that opened the lane throws the rest aside.</summary>
        public void OpenWings()
        {
            foreach (var item in wings)
            {
                if (!item) continue;
                if (item.TryGetComponent(out Collider c)) Destroy(c);
                var body = item.gameObject.AddComponent<Rigidbody>();
                Vector3 away = item.position - At;
                away.y = 0;
                body.linearVelocity = away.normalized * Random.Range(2f, 6) + Vector3.up * Random.Range(5f, 10);
                body.angularVelocity = Random.insideUnitSphere * 4;
                Destroy(item.gameObject, 1.6f);
            }
            wings.Clear();
        }

        static Material Paint(Ink ink)
        {
            if (inks == null || !inks[0])
            {
                var rough = Resources.Load<Texture2D>("Campaign/concrete");
                Material M(float r, float g, float b, float shine = .08f)
                {
                    var m = new Material(Shader.Find("Standard")) { color = new Color(r, g, b), mainTexture = rough };
                    m.SetFloat("_Glossiness", shine);
                    return m;
                }
                inks = new[] { M(.72f, .7f, .66f), M(.62f, .3f, .22f), M(.9f, .84f, .7f), M(.7f, .24f, .17f, .2f), M(.3f, .3f, .32f, .35f) };
            }
            return inks[(int)ink];
        }

        // A box with every corner knocked about
        static GameObject Chunk(Transform into, Vector3 at, Quaternion turn, Vector3 size, Ink ink, System.Random random, bool rubble = true)
        {
            var corner = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                float J() => .5f - (float)random.NextDouble() * .2f;
                corner[i] = new Vector3((i & 1) == 0 ? -J() * size.x : J() * size.x, (i & 2) == 0 ? -J() * size.y : J() * size.y, (i & 4) == 0 ? -J() * size.z : J() * size.z);
            }
            int[] faces = { 0, 2, 3, 1, 4, 5, 7, 6, 0, 4, 6, 2, 1, 3, 7, 5, 2, 6, 7, 3, 0, 1, 5, 4 };
            var verts = new Vector3[24];
            var uvs = new Vector2[24];
            var tris = new int[36];
            for (int f = 0; f < 6; f++)
            {
                for (int k = 0; k < 4; k++)
                {
                    Vector3 v = corner[faces[f * 4 + k]];
                    verts[f * 4 + k] = v;
                    uvs[f * 4 + k] = (f < 2 ? new Vector2(v.x, v.y) : f < 4 ? new Vector2(v.z, v.y) : new Vector2(v.x, v.z)) * .5f;
                }
                int at4 = f * 4, t = f * 6;
                tris[t] = at4; tris[t + 1] = at4 + 1; tris[t + 2] = at4 + 2; tris[t + 3] = at4; tris[t + 4] = at4 + 2; tris[t + 5] = at4 + 3;
            }
            var mesh = new Mesh { name = "Debris", vertices = verts, uv = uvs, triangles = tris };
            mesh.RecalculateNormals();
            var go = new GameObject("Debris");
            go.transform.SetParent(into, true);
            go.transform.SetPositionAndRotation(at, turn);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Paint(ink);
            var box = go.AddComponent<BoxCollider>();
            box.center = mesh.bounds.center;
            box.size = mesh.bounds.size;
            if (!rubble) return go;                                               // only a picture: nothing counts it
            var piece = go.AddComponent<Piece>();
            piece.kind = PieceKind.Facade;
            piece.ownsMesh = true;
            piece.Dumped();
            return go;
        }

        /// <summary>A few pieces in the air from a blast, gone again after a while.</summary>
        public static void Throw(Vector3 at, int number)
        {
            var random = new System.Random(number);
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            for (int i = 0; i < 9; i++)
            {
                var go = Chunk(null, at + new Vector3(R(-4, 4), R(1, 5), R(-4, 4)), Random.rotation, new Vector3(R(.5f, 2), R(.3f, .8f), R(.5f, 1.6f)), (Ink)random.Next(4), random, false);
                var body = go.AddComponent<Rigidbody>();
                body.linearVelocity = new Vector3(R(-9, 12), R(14, 28), R(10, 24));   // off towards the river, north
                body.angularVelocity = Random.insideUnitSphere * 5;
                Destroy(go, 9);
            }
        }
    }
}
