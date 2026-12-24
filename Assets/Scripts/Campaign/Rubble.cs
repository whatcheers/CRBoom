using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>What is left of a building that had already fallen when the city was loaded: a floor over the hole in the ground, and some debris.</summary>
    static class Rubble
    {
        public static bool Fallen(BreakableBuilding b, float share = .5f) =>
            !b || b.Collapsed || b.Ready && b.Graph && b.Graph.Standing < b.Graph.pieces.Length * share;

        public static void Flatten(BreakableBuilding b)
        {
            if (!b || b.Started || b.Collapsed) return;
            b.Collapsed = true;
            var skin = b.GetComponent<MeshRenderer>();
            var box = skin.bounds;
            var hull = Hull(b.GetComponent<MeshFilter>().sharedMesh, b.transform);
            skin.enabled = false;
            if (b.details) b.details.enabled = false;
            b.GetComponent<MeshCollider>().enabled = false;
            if (b.interior) b.interior.Swap();
            if (hull.Count < 3) return;

            var lot = Lot(b, hull, .03f, out Vector3 middle);

            var random = new System.Random(b.name.GetHashCode());
            float R(float a, float c) => a + (float)random.NextDouble() * (c - a);
            int lumps = Mathf.Clamp((int)(box.size.x * box.size.z / 60), 3, 24);
            for (int i = 0; i < lumps; i++)
            {
                Vector2 to = hull[random.Next(hull.Count)];
                Vector3 at = Vector3.Lerp(middle, new Vector3(to.x, Ground(b, to, .03f), to.y), Mathf.Sqrt(R(0, .8f)));
                var lump = GameObject.CreatePrimitive(PrimitiveType.Cube);
                lump.name = "Old rubble";
                lump.transform.SetParent(lot.transform, true);
                lump.transform.SetPositionAndRotation(at, Quaternion.Euler(R(-25, 25), R(0, 360), R(-25, 25)));
                lump.transform.localScale = new Vector3(R(1, 3.4f), R(.3f, 1), R(1, 2.6f));
                if (b.innerMaterial) lump.GetComponent<MeshRenderer>().sharedMaterial = b.innerMaterial;
            }
        }

        static float Ground(BreakableBuilding b, Vector2 p, float under)
        {
            float best = float.MaxValue, y = b.streetY;
            if (b.ground != null)
                foreach (var g in b.ground)
                {
                    float d = (new Vector2(g.x, g.z) - p).sqrMagnitude;
                    if (d < best) { best = d; y = g.y; }
                }
            return y - under;
        }

        /// <summary>A floor over the whole hole that the map leaves under a building, this far below the ground round it.</summary>
        internal static GameObject Lot(BreakableBuilding b, List<Vector2> hull, float under, out Vector3 middle)
        {
            var verts = new Vector3[hull.Count + 1];
            var uvs = new Vector2[verts.Length];
            var tris = new int[hull.Count * 3];
            middle = Vector3.zero;
            for (int i = 0; i < hull.Count; i++) { verts[i] = new Vector3(hull[i].x, Ground(b, hull[i], under), hull[i].y); middle += verts[i] / hull.Count; }
            verts[hull.Count] = middle;
            for (int i = 0; i < hull.Count; i++)
            {
                tris[i * 3] = hull.Count; tris[i * 3 + 1] = (i + 1) % hull.Count; tris[i * 3 + 2] = i;   // the hull runs anticlockwise from above
            }
            for (int i = 0; i < verts.Length; i++) uvs[i] = new Vector2(verts[i].x, verts[i].z) * .1f;
            var mesh = new Mesh { name = "Cleared lot", vertices = verts, uv = uvs, triangles = tris };
            mesh.RecalculateNormals();
            var lot = new GameObject("Cleared lot");
            lot.transform.SetParent(b.transform.parent, true);
            lot.AddComponent<MeshFilter>().sharedMesh = mesh;
            lot.AddComponent<MeshRenderer>().sharedMaterial = b.padMaterial;
            lot.AddComponent<MeshCollider>().sharedMesh = mesh;
            return lot;
        }

        const float Cell = 1.5f, Beyond = 9;                                       // m
        static readonly string[] Surfaces = { "Sidewalks", "Roads", "Parking lots", "Plazas", "Grass", "Kerbs", "Scrub", "Railway", "Riverbed", "Bridge decks", "Pad", "Cleared lot" };
        static readonly RaycastHit[] hits = new RaycastHit[64];

        /// <summary>Penford's models do not cover all of the ground that the map leaves open for them: a floor in every hole round this one, joined to the ground at its rim.</summary>
        internal static void Underlay(BreakableBuilding b)
        {
            var box = b.GetComponent<MeshRenderer>().bounds;
            if (!Places.InPenford(box.center)) return;
            int nx = Mathf.CeilToInt((box.size.x + 2 * Beyond) / Cell) + 1, nz = Mathf.CeilToInt((box.size.z + 2 * Beyond) / Cell) + 1;
            Vector2 At(int i, int k) => new(box.min.x - Beyond + i * Cell, box.min.z - Beyond + k * Cell);
            var y = new float[nx, nz];
            var hole = new bool[nx, nz];
            int holes = 0;
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                {
                    var p = At(i, k);
                    float best = float.MinValue;
                    int count = Physics.RaycastNonAlloc(new Vector3(p.x, 60, p.y), Vector3.down, hits, 100, Player.World, QueryTriggerInteraction.Ignore);
                    for (int h = 0; h < count; h++)
                        if (hits[h].point.y > best && System.Array.Exists(Surfaces, hits[h].collider.name.StartsWith)) best = hits[h].point.y;
                    hole[i, k] = best == float.MinValue;
                    if (hole[i, k]) holes++;
                    y[i, k] = hole[i, k] ? Ground(b, p, 0) : best;
                }
            if (holes == 0) return;
            // From the rim inwards, as a sheet pulled over it
            for (int turn = 0; turn < 60; turn++)
                for (int i = 1; i < nx - 1; i++)
                    for (int k = 1; k < nz - 1; k++)
                        if (hole[i, k]) y[i, k] = (y[i - 1, k] + y[i + 1, k] + y[i, k - 1] + y[i, k + 1]) / 4;
            var index = new int[nx, nz];
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            int Corner(int i, int k)
            {
                if (index[i, k] > 0) return index[i, k] - 1;
                var p = At(i, k);
                verts.Add(new Vector3(p.x, y[i, k] - .1f, p.y));
                uvs.Add(p * .1f);
                return (index[i, k] = verts.Count) - 1;
            }
            bool Open(int i, int k) => hole[i, k] || hole[i + 1, k] || hole[i, k + 1] || hole[i + 1, k + 1];
            for (int i = 0; i < nx - 1; i++)
                for (int k = 0; k < nz - 1; k++)
                {
                    if (!Open(i, k)) continue;
                    int a = Corner(i, k), c = Corner(i, k + 1), d = Corner(i + 1, k + 1), e = Corner(i + 1, k);
                    tris.AddRange(new[] { a, c, d, a, d, e });
                }
            var mesh = new Mesh { name = "Lot fill", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var lot = new GameObject("Pad");
            lot.transform.SetParent(b.transform.parent, true);
            lot.AddComponent<MeshFilter>().sharedMesh = mesh;
            lot.AddComponent<MeshRenderer>().sharedMaterial = b.padMaterial;
            lot.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        // Around the outside of the mesh, seen from above
        static List<Vector2> Hull(Mesh mesh, Transform t)
        {
            var points = new List<Vector2>();
            if (mesh.isReadable) foreach (var v in mesh.vertices) { var w = t.TransformPoint(v); points.Add(new Vector2(w.x, w.z)); }
            else
            {
                var b = mesh.bounds;
                for (int i = 0; i < 4; i++) { var w = t.TransformPoint(new Vector3(i % 2 == 0 ? b.min.x : b.max.x, 0, i < 2 ? b.min.z : b.max.z)); points.Add(new Vector2(w.x, w.z)); }
            }
            points.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var hull = new List<Vector2>();
            static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                foreach (var p in points)
                {
                    while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
                points.Reverse();
            }
            return hull;
        }
    }
}
