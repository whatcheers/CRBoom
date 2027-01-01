using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>The rooms of one building: one mesh for the rooms and one for the furniture. When it breaks, each room goes with the floor under it.</summary>
    public class BuildingInterior : MonoBehaviour
    {
        public MeshRenderer rooms, furniture;
        public GameObject[] baked;                                                // parts already hung on the slabs in the editor, inactive until Swap
        [HideInInspector] public Vector3[] at;                                    // middle of each room's floor, world space
        [HideInInspector] public int[] roomStart, furnitureStart;                 // first index of each room, and the end
        readonly List<GameObject> split = new List<GameObject>();

        class Owned : MonoBehaviour
        {
            public Mesh mesh;
            void OnDestroy() { if (mesh) Destroy(mesh); }
        }

        /// <summary>Gives a part a mesh of its own, freed with it, in place of the one it had.</summary>
        internal static void Own(GameObject go, Mesh mesh)
        {
            if (go.TryGetComponent(out Owned o)) { if (o.mesh) Destroy(o.mesh); }
            else o = go.AddComponent<Owned>();
            o.mesh = mesh;
        }

        /// <summary>Whether this hangs on a slab as its rooms or their furniture.</summary>
        internal static bool IsPart(Transform t) => t.name is "Rooms" or "Furniture";
        internal static bool IsFurniture(Transform t) => t.name == "Furniture";

        /// <summary>Hangs the rooms on the floor pieces, hidden until Swap. Yields after each piece.</summary>
        public IEnumerable<int> Split(IList<Piece> pieces)
        {
            var bySlab = Assign(pieces, false);
            if (bySlab == null) yield break;
            yield return 0;
            var sources = new[] { new Source(rooms, roomStart), new Source(furniture, furnitureStart) };
            foreach (var pair in bySlab)
            {
                foreach (var s in sources)
                {
                    var go = s.Part(pair.Value, pair.Key.transform, true);
                    if (go) split.Add(go);
                }
                yield return 0;
            }
        }

        /// <summary>
        /// The same as Split, done in the editor for a baked building: the parts are saved in the scene, inactive until Swap.
        /// Their meshes belong to the scene, so nothing destroys them. Without slabs the rooms go on the nearest piece.
        /// </summary>
        public int Bake(IList<Piece> pieces)
        {
            var bySlab = Assign(pieces, true);
            if (bySlab == null) return 0;
            var sources = new[] { new Source(rooms, roomStart), new Source(furniture, furnitureStart) };
            var made = new List<GameObject>(baked ?? new GameObject[0]);
            foreach (var pair in bySlab)
                foreach (var s in sources)
                {
                    var go = s.Part(pair.Value, pair.Key.transform, false);
                    if (go) made.Add(go);
                }
            baked = made.ToArray();
            return bySlab.Count;
        }

        // The piece each room hangs on: the slab nearest to it, or any piece if there is no slab and `any` is set
        Dictionary<Piece, List<int>> Assign(IList<Piece> pieces, bool any)
        {
            var slabs = new List<Piece>();
            foreach (var p in pieces) if (p && p.kind == PieceKind.Slab) slabs.Add(p);
            if (slabs.Count == 0 && any) foreach (var p in pieces) if (p) slabs.Add(p);
            if (slabs.Count == 0) return null;
            var bySlab = new Dictionary<Piece, List<int>>();
            for (int i = 0; i < at.Length; i++)
            {
                Piece best = null;
                float near = float.MaxValue;
                foreach (var s in slabs)
                {
                    Vector3 d = s.transform.position - at[i];
                    float up = d.y > 1 ? d.y * 6 : -d.y * 3;                       // the floor below it, not the ceiling
                    float f = new Vector2(d.x, d.z).magnitude + Mathf.Abs(up);
                    if (f < near) { near = f; best = s; }
                }
                if (!bySlab.TryGetValue(best, out var list)) bySlab[best] = list = new List<int>();
                list.Add(i);
            }
            return bySlab;
        }

        public void Swap()
        {
            rooms.enabled = furniture.enabled = false;
            enabled = false;
            foreach (var go in split) if (go) go.SetActive(true);
            split.Clear();
            if (baked == null) return;
            foreach (var go in baked) if (go) go.SetActive(true);
        }

        class Source
        {
            readonly MeshRenderer from;
            readonly int[] start, tris;
            readonly Vector3[] verts, normals;
            readonly Color32[] colors;
            readonly List<Vector4> uv = new List<Vector4>();

            public Source(MeshRenderer r, int[] start)
            {
                from = r; this.start = start;
                var m = r.GetComponent<MeshFilter>().sharedMesh;
                tris = m.triangles; verts = m.vertices; normals = m.normals; colors = m.colors32;
                m.GetUVs(0, uv);
            }

            public GameObject Part(List<int> rooms, Transform parent, bool owned)
            {
                var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color32>(); var u = new List<Vector4>(); var t = new List<int>();
                var moved = new Dictionary<int, int>();
                foreach (int room in rooms)
                    for (int i = start[room]; i < start[room + 1]; i++)
                    {
                        if (!moved.TryGetValue(tris[i], out int k))
                        {
                            moved[tris[i]] = k = v.Count;
                            v.Add(parent.InverseTransformPoint(from.transform.TransformPoint(verts[tris[i]])));
                            n.Add(parent.InverseTransformDirection(from.transform.TransformDirection(normals[tris[i]])));
                            c.Add(colors[tris[i]]); u.Add(uv[tris[i]]);
                        }
                        t.Add(k);
                    }
                if (t.Count == 0) return null;
                var mesh = RoomMesh.Build(from.name, v, n, c, u, t);
                var go = new GameObject(from.name);
                go.SetActive(false);
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = from.sharedMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (owned) go.AddComponent<Owned>().mesh = mesh;
                return go;
            }
        }
    }
}
