using UnityEngine;

namespace AlliantTower
{
    // One curved strip, with a bright pressure ridge and a broad turbulent wake.
    public sealed class SummitFront : MonoBehaviour
    {
        const int Steps = 192, Rows = 5;
        readonly Vector3[] vertices = new Vector3[(Steps + 1) * Rows];
        readonly Color32[] colors = new Color32[(Steps + 1) * Rows];
        readonly float[] offsets = { -2, -.85f, -.24f, 0, .22f };
        readonly float[] heights = { 0, .5f, .72f, .42f, 0 };
        readonly Color[] tint = {
            new Color(.5f,.36f,.22f,0), new Color(.64f,.49f,.34f,.62f),
            new Color(.91f,.79f,.62f,.67f), new Color(1,.99f,.94f,.95f), new Color(1,1,1,0)
        };
        Mesh mesh;
        float age;

        public void Init(Material material)
        {
            var strip = new GameObject("Pressure front");
            strip.transform.SetParent(transform, false);
            mesh = new Mesh { name = "Pressure front" };
            mesh.MarkDynamic();
            var uv = new Vector2[vertices.Length];
            var triangles = new int[Steps * (Rows - 1) * 6];
            int index = 0;
            for (int i = 0; i <= Steps; i++)
            for (int j = 0; j < Rows; j++)
            {
                int k = i * Rows + j;
                uv[k] = new Vector2(2 + i * .25f, j * .25f);
                if (i == Steps || j == Rows - 1) continue;
                triangles[index++] = k;
                triangles[index++] = k + Rows;
                triangles[index++] = k + 1;
                triangles[index++] = k + 1;
                triangles[index++] = k + Rows;
                triangles[index++] = k + Rows + 1;
            }
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            strip.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = strip.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.sharedMaterial = material;
        }

        void Update()
        {
            age += Time.deltaTime;
            if (age >= 5.5f) { Destroy(this); return; }
            float radius = Mathf.Min(1000, age * 200);
            float width = 18 + radius * .055f;
            for (int i = 0; i <= Steps; i++)
            {
                float a = i * (2 * Mathf.PI / Steps);
                Vector3 radial = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                float noise = .7f + .6f * Mathf.PerlinNoise(10 + radial.x * 13, 15 + radial.z * 13 + age);
                for (int j = 0; j < Rows; j++)
                {
                    int k = i * Rows + j;
                    vertices[k] = radial * Mathf.Max(0, radius + offsets[j] * width * noise)
                        + Vector3.up * (heights[j] * width * noise);
                    Color c = tint[j];
                    c.a *= Mathf.Clamp01(11 - age * 2);
                    colors[k] = c;
                }
            }
            mesh.vertices = vertices;
            mesh.colors32 = colors;
            mesh.RecalculateBounds();
        }

        void OnDestroy() { if (mesh) Destroy(mesh); }
    }
}
