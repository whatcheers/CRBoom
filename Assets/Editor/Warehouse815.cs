using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// 815 3rd Street SE, a white painted block warehouse: a gabled hall along the street whose south-east end is lower, and a hall with a
    /// barrel roof behind it. Roof heights from the 2019 lidar, doors and colours read off the county photos of Nov 20 2026 (photos-local/third815).
    /// Metres: x along 3rd Street from the north-west corner, z away from the street, y up.
    /// </summary>
    static class Warehouse815
    {
        public const string Target = "815 3rd Street Southeast";
        public const string Colours = "W815_Wall ece9df W815_Roof d3d2c9 W815_RoofRear c9c6bd W815_Cap f0ede4 W815_Door e3e1d8 W815_Seam b5b3ab W815_Grey 8f928f W815_Glass 26323a W815_Panel f6f7f8 W815_Unit 9a9d9c";
        static readonly Vector3 Corner = new(490, 0, -503.9f);
        const float Yaw = 52.73f, Long = 43.1f, Deep = 28, Step = 27, Foot = -1.4f, Rear0 = 30, Rear1 = 55.6f;

        static readonly Dictionary<string, (List<Vector3> v, List<Vector3> n)> parts = new();

        static void Face(string paint, params Vector3[] p)
        {
            if (!parts.TryGetValue(paint, out var to)) parts[paint] = to = (new(), new());
            var normal = Vector3.Cross(p[1] - p[0], p[2] - p[0]).normalized;
            for (int i = 1; i < p.Length - 1; i++) foreach (var q in new[] { p[0], p[i], p[i + 1] }) { to.v.Add(q); to.n.Add(normal); }
        }

        static void Box(string paint, float x0, float x1, float y0, float y1, float z0, float z1, string top = null)
        {
            Vector3 P(int x, int y, int z) => new(x == 0 ? x0 : x1, y == 0 ? y0 : y1, z == 0 ? z0 : z1);
            Face(paint, P(0, 0, 0), P(0, 1, 0), P(1, 1, 0), P(1, 0, 0));
            Face(paint, P(1, 0, 1), P(1, 1, 1), P(0, 1, 1), P(0, 0, 1));
            Face(paint, P(0, 0, 1), P(0, 1, 1), P(0, 1, 0), P(0, 0, 0));
            Face(paint, P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), P(1, 0, 1));
            Face(top ?? paint, P(0, 1, 0), P(0, 1, 1), P(1, 1, 1), P(1, 1, 0));
            Face(paint, P(0, 0, 1), P(0, 0, 0), P(1, 0, 0), P(1, 0, 1));
        }

        // A hall from x0 to x1 under this line of roof (z, y), street side first
        static void Hall(float x0, float x1, string roof, params Vector2[] line)
        {
            Vector3 P(float x, Vector2 q) => new(x, q.y, q.x);
            for (int i = 0; i < line.Length - 1; i++) Face(roof, P(x0, line[i]), P(x0, line[i + 1]), P(x1, line[i + 1]), P(x1, line[i]));
            Vector2 a = new(line[0].x, Foot), b = new(line[^1].x, Foot);
            Face("W815_Wall", P(x0, a), P(x0, line[0]), P(x1, line[0]), P(x1, a));
            Face("W815_Wall", P(x1, b), P(x1, line[^1]), P(x0, line[^1]), P(x0, b));
            Face("W815_Wall", P(x0, b), P(x1, b), P(x1, a), P(x0, a));
            var end = new[] { a }.Concat(line).Append(b).ToArray();
            Face("W815_Wall", end.Reverse().Select(q => P(x0, q)).ToArray());
            Face("W815_Wall", end.Select(q => P(x1, q)).ToArray());
        }

        // A low coping that follows the roof at one end of a hall
        static void Coping(float x0, float x1, float up, params Vector2[] line)
        {
            for (int i = 0; i < line.Length - 1; i++)
            {
                Vector3 P(float x, Vector2 q, float y) => new(x, q.y + y, q.x);
                Vector2 a = line[i], b = line[i + 1];
                Face("W815_Cap", P(x0, a, up), P(x0, b, up), P(x1, b, up), P(x1, a, up));
                Face("W815_Cap", P(x1, a, -.1f), P(x1, a, up), P(x1, b, up), P(x1, b, -.1f));
                Face("W815_Cap", P(x0, b, -.1f), P(x0, b, up), P(x0, a, up), P(x0, a, -.1f));
            }
        }

        internal static GameObject Make(Scene scene)
        {
            parts.Clear();
            var high = new Vector2[] { new(0, 5.75f), new(14, 7.05f), new(Deep, 5.65f) };
            var low = new Vector2[] { new(.02f, 4.95f), new(14, 6.8f), new(Deep - .02f, 4.9f) };
            Hall(0, Step, "W815_Roof", high);
            Hall(Step + .02f, Long, "W815_Roof", low);
            const int Arc = 14;
            var barrel = Enumerable.Range(0, Arc + 1).Select(i =>
            {
                float t = i / (float)Arc * 2 - 1;                                  // eaves 3.7, crown 6.2
                return new Vector2(Mathf.Lerp(Rear0, Rear1, (t + 1) / 2), 3.65f + 2.55f * (1 - Mathf.Pow(Mathf.Abs(t), 2.1f)));
            }).ToArray();
            Hall(0, Long + .3f, "W815_RoofRear", barrel);
            Box("W815_Wall", 13.4f, 21, Foot, 3.3f, Deep - .3f, Rear0 + .3f, "W815_Roof");

            Coping(-.12f, .22f, .22f, high);
            Coping(Step - .3f, Step + .12f, .16f, high);
            Coping(Long - .2f, Long + .1f, .12f, low);
            Coping(-.08f, .14f, .1f, barrel);
            Coping(Long + .16f, Long + .38f, .1f, barrel);
            Box("W815_Cap", 0, Step, 5.6f, 5.82f, -.12f, .06f);
            Box("W815_Cap", Step + .02f, Long, 4.8f, 5.02f, -.1f, .08f);

            // On 3rd Street: the overhead door between two posts, the grey door, a lamp, the meter
            const float G = -.42f;
            Box("W815_Door", 20.7f, 25, G, 3.55f, -.05f, .1f);
            for (int i = 1; i < 6; i++) Box("W815_Seam", 20.7f, 25, G + i * .66f - .015f, G + i * .66f + .015f, -.065f, .05f);
            for (int i = 0; i < 5; i++) Box("W815_Glass", 21.0f + i * .8f, 21.6f + i * .8f, 1.12f, 1.46f, -.075f, .05f);
            Box("W815_Cap", 20.4f, 20.7f, G, 3.85f, -.14f, .1f);
            Box("W815_Cap", 25, 25.3f, G, 3.85f, -.14f, .1f);
            Box("W815_Cap", 20.4f, 25.3f, 3.55f, 3.85f, -.14f, .1f);
            Box("W815_Grey", 31.4f, 32.4f, G, 1.75f, -.05f, .1f);
            Box("W815_Cap", 31.28f, 32.52f, 1.75f, 1.87f, -.08f, .1f);
            Box("W815_Unit", 27.6f, 27.95f, .5f, .9f, -.18f, .1f);
            Box("W815_Unit", 37, 37.3f, 2.9f, 3.35f, -.3f, .1f);
            // The railway end: the fresh white panel, a grey door
            Box("W815_Panel", Long - .1f, Long + .05f, .9f, 3.6f, 1, 4.4f);
            Box("W815_Grey", Long - .1f, Long + .05f, G - .1f, 1.7f, 16.4f, 17.4f);
            // On the roofs: vents, and the units at the back
            foreach (var (x, z, y) in new[] { (7f, 5f, 6.2f), (12f, 5.5f, 6.25f), (16f, 20f, 6.4f), (34f, 6f, 5.7f), (30f, 21f, 5.8f), (15f, 38f, 5.6f) })
                Box("W815_Unit", x, x + .16f, y, y + .75f, z, z + .16f);
            Box("W815_Unit", 34, 35.2f, 5.6f, 7, 43.5f, 44.7f);
            Box("W815_Unit", 36, 37.4f, 5.6f, 7.2f, 43.2f, 44.8f);

            var mesh = new Mesh { name = Target, indexFormat = IndexFormat.UInt32 };
            var names = parts.Keys.ToArray();
            mesh.SetVertices(names.SelectMany(k => parts[k].v).ToList());
            mesh.SetNormals(names.SelectMany(k => parts[k].n).ToList());
            mesh.subMeshCount = names.Length;
            int at = 0;
            for (int i = 0; i < names.Length; i++) { mesh.SetTriangles(Enumerable.Range(at, parts[names[i]].v.Count).ToArray(), i); at += parts[names[i]].v.Count; }
            mesh.RecalculateBounds();
            var go = new GameObject(Target + " model");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetPositionAndRotation(Corner, Quaternion.Euler(0, Yaw, 0));
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var paints = names.Select(Dec25Models.Paint).ToArray();
            for (int i = 0; i < names.Length; i++) if (names[i] == "W815_Wall") { paints[i].mainTexture = Blocks(); paints[i].mainTextureScale = Vector2.one / 1.6f; }
            go.AddComponent<MeshRenderer>().sharedMaterials = paints;
            return go;
        }

        // Painted concrete block, 40 x 20 cm: the joints show only faintly through the paint
        static Texture2D Blocks()
        {
            const int N = 512, Row = 64, Block = 128;
            const string path = "Assets/Landmarks/Dec25/W815_Blocks.asset";
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            bool made = !t;
            if (made) t = new Texture2D(N, N, TextureFormat.RGB24, true) { name = "W815_Blocks", wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
            var px = new Color32[N * N];
            var dice = new System.Random(815);
            var tone = Enumerable.Range(0, 64).Select(_ => (float)dice.NextDouble()).ToArray();
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int row = y / Row, along = (x + row % 2 * Block / 2) % N, col = along / Block;
                    int edge = Mathf.Min(Mathf.Min(y % Row, Row - 1 - y % Row), Mathf.Min(along % Block, Block - 1 - along % Block));
                    float shade = .965f + .02f * tone[(row * 4 + col) % 64] + .015f * (float)dice.NextDouble() - (edge < 2 ? .085f : edge < 3 ? .04f : 0);
                    byte g = (byte)(255 * Mathf.Clamp01(shade));
                    px[y * N + x] = new Color32(g, g, g, 255);
                }
            t.SetPixels32(px);
            t.Apply(true);
            if (made) AssetDatabase.CreateAsset(t, path); else EditorUtility.SetDirty(t);
            return t;
        }
    }
}
