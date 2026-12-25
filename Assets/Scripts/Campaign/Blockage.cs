using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>Pieces of building that the museum threw across the road: slabs, lumps of brick wall, beams and roof tiles. Laid by number, so always the same.
    /// They have no bodies and stay put; only a blast in the lane takes them away.</summary>
    sealed class Blockage : MonoBehaviour
    {
        public const float Half = 12;                                             // m of road each way that is looked at
        const float LaneStep = 2.5f, Span = 9;                                    // m; m to each side of the middle
        static Material[] inks;
        enum Ink { Concrete, Brick, Plaster, Tile, Steel }

        public readonly List<Vector3> lane = new();                              // the middle of the road, every LaneStep
        public readonly List<Vector3> open = new();                              // the way through, once there is one
        public Vector3 At { get; private set; }
        public bool Cleared { get; set; }
        public bool passed;                                                       // the ambulance's way has been laid through it

        public static Vector3 Side(IReadOnlyList<Vector3> lane, int i)
        {
            Vector3 way = lane[Mathf.Min(i + 1, lane.Count - 1)] - lane[Mathf.Max(i - 1, 0)];
            way.y = 0;
            return Vector3.Cross(Vector3.up, way).normalized;
        }

        public static Blockage Make(IReadOnlyList<Vector3> route, Vector3 at, int number)
        {
            var x = new GameObject("Debris on the road " + (number + 1)).AddComponent<Blockage>();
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
            for (float s = middle - Half; s <= middle + Half; s += LaneStep) x.lane.Add(On(route, along, s));
            x.Heap(On(route, along, middle + 1) - On(route, along, middle - 1), number);
            return x;
        }

        static Vector3 On(IReadOnlyList<Vector3> route, List<float> along, float s)
        {
            int i = 1;
            while (i < route.Count - 1 && along[i] < s) i++;
            return Vector3.LerpUnclamped(route[i - 1], route[i], (s - along[i - 1]) / Mathf.Max(.01f, along[i] - along[i - 1]));
        }

        void Heap(Vector3 ahead, int number)
        {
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
                Lay(u + R(-.2f, .2f), R(-.7f, .7f), 0, new Vector3(R(2.7f, 3.2f), R(1.5f, 2.3f), R(1.8f, 2.8f)), new Vector3(R(-7, 7), R(-18, 18), R(-7, 7)), Any());
            // What lies against it and on it
            for (int i = 0; i < 34; i++)
                Lay(R(-Span, Span), R(-4.5f, 4.5f), 0, new Vector3(R(.6f, 2.4f), R(.3f, 1), R(.6f, 2)), new Vector3(R(-25, 25), R(0, 360), R(-25, 25)), Any());
            for (int i = 0; i < 9; i++)                                          // floors and roofs, leaning
                Lay(R(-Span + 1, Span - 1), R(-1.6f, 1.6f), R(1, 1.7f), new Vector3(R(2.4f, 4.2f), R(.25f, .45f), R(1.6f, 3)), new Vector3(R(-32, 32), R(0, 360), R(-32, 32)), Any());
            for (int i = 0; i < 6; i++)                                          // beams
                Lay(R(-Span + 1, Span - 1), R(-2.5f, 2.5f), R(.4f, 1.8f), new Vector3(R(.3f, .5f), R(.3f, .5f), R(3, 5)), new Vector3(R(-30, 15), R(0, 360), 0), random.Next(2) == 0 ? Ink.Steel : Ink.Concrete);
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
