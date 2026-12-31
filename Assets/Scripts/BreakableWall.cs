using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// A wall that chips away. On the first hit it becomes about 20 fragments that share one mesh
    /// until detached. Only major pieces keep individual renderers.
    /// </summary>
    [RequireComponent(typeof(Piece))]
    public class BreakableWall : MonoBehaviour
    {
        public const float FragmentHealth = 230f;                                 // a charge opens a hole about 4 m across each way
        const float HoldsAbove = .35f;                                            // below this share of fragments the rest lets go

        class Chunk { public int x, y; public Piece piece; public bool loose; }

        // Scene-baked walls only need their surface patches and submesh order for the first hit.
        [SerializeField, HideInInspector] List<CutPolygon> outer, detail;
        [SerializeField, HideInInspector] int[] materials;
        [SerializeField, HideInInspector] Vector3 originalCenter, originalSize;
        [SerializeField, HideInInspector] bool opened;                            // glass was cut out of this wall
        public CutPiece Cut { get; set; }

#if UNITY_EDITOR
        public void BakeSurface(CutPiece c)
        {
            originalCenter = c.center;
            originalSize = c.size;
            outer = c.outer;
            detail = c.detail;
            opened = c.opened;
            materials = c.mesh.tris.Keys.ToArray();
        }
#endif
        public Material[] Materials { get; set; }                                 // same order as the mesh's submeshes
        public bool Shattered => chunks != null;
        public StructureGraph Graph => piece.Graph;
        internal Piece ParentPiece => piece;
        /// <summary>Fragments still in place. A wall that was never hit counts as it will once it is.</summary>
        public int Holding => chunks != null ? chunks.Count(c => !c.loose) : Cut != null ? Cut.shattered.parts.Count : 20;

        Piece piece;
        List<Chunk> chunks;
        GameObject skin;
        Mesh mesh;
        int rows;
        ShatteredWall geometry;
        bool dirty;
        static readonly List<int> indices = new();
        static readonly List<Vector3> positions = new(), normals = new();
        static readonly List<Vector2> uv = new(), uv2 = new();
        static readonly List<Color> colors = new();

        void Awake()
        {
            enabled = false; // Schedule LateUpdate only when indices need refreshing.
            piece = GetComponent<Piece>();
            piece.Wall = this;
            if (materials != null && materials.Length > 0)
            {
                Cut = new CutPiece { center = originalCenter, size = originalSize, outer = outer, detail = detail, opened = opened };
                foreach (int id in materials) Cut.mesh.tris[id] = new List<int>();
            }
        }

        /// <summary>Damage fades from the point out to the radius. Only fragments close enough come out.</summary>
        public void Hit(Vector3 point, float radius, float damage, float pushSpeed, bool blast = false)
        {
            if (CedarRally.SessionManager.IsReplica) return;
            if (piece.IsBroken) return;
            if (!Shattered)
            {
                float near = Vector3.Distance(point, piece.Box.ClosestPoint(point));
                if (damage * (1 - near / radius) < FragmentHealth) return;
                Shatter();
            }
            foreach (var c in chunks)
            {
                if (c.loose) continue;
                float falloff = 1 - Mathf.Clamp01(Vector3.Distance(point, c.piece.Box.ClosestPoint(point)) / radius);
                if (falloff > 0) c.piece.TakeDamage(damage * falloff, blast
                    ? DestructionSettings.Current.Launch(c.piece, point, pushSpeed, falloff)
                    : ((c.piece.Box.bounds.center - point).normalized + Vector3.up * .2f) * (pushSpeed * falloff));
            }
            DropFloating();
        }

        /// <summary>Everything still in place comes loose.</summary>
        public void DropAll(Vector3 velocity)
        {
            if (!Shattered) Shatter();
            foreach (var c in chunks)
                if (!c.loose) c.piece.Break(velocity + Random.insideUnitSphere * .6f);
        }

        internal Piece NetworkFragment(int index)
        {
            if (!Shattered) Shatter();
            return index >= 0 && index < chunks.Count ? chunks[index].piece : null;
        }

        /// <summary>The host cuts a wall by where it stood at that moment, so a client has to use the same spot.</summary>
        internal void NetworkShatter(Vector3 at) { if (!Shattered) Shatter(at); }

        /// <summary>Counts the wall as broken on a client once as many fragments are gone as would drop it on the host.</summary>
        internal void ReplicaFragment(Piece fragment)
        {
            DetachGeometry(fragment);
            if (Graph && chunks.Count(c => !c.loose) < chunks.Count * HoldsAbove) Graph.CountReplica(piece);
        }

        void Shatter() => Shatter(transform.position);

        void Shatter(Vector3 at)
        {
            if (piece.FloorMesh) piece.FloorMesh.Unmerge();
            var broken = Cut != null ? Cut.shattered : new ShatteredWall(GetComponent<MeshFilter>().sharedMesh, at.GetHashCode());
            Materials ??= GetComponent<MeshRenderer>().sharedMaterials;
            var parts = broken.parts;
            rows = broken.rows;
            chunks = new List<Chunk>(parts.Count);
            geometry = broken;
            for (int i = 0; i < parts.Count; i++)
            {
                var f = parts[i];
                var go = new GameObject("Fragment");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = f.center;
                var box = go.AddComponent<BoxCollider>();
                var fit = CutPiece.Reach(new Bounds(Vector3.zero, f.size), f.detail, 2);
                box.center = fit.center;
                box.size = Vector3.Max(fit.size - Vector3.one * .06f, Vector3.one * .05f);
                var c = new Chunk { x = f.x, y = f.y, piece = go.AddComponent<Piece>() };
                c.piece.kind = PieceKind.Facade;
                c.piece.floor = piece.floor;
                c.piece.maxHealth = FragmentHealth;
                c.piece.Wall = this;
                c.piece.IsFragment = true;
                c.piece.FragmentIndex = i + 1;
                chunks.Add(c);
            }
            mesh = broken.mesh.ToMesh("Shattered wall");
            skin = new GameObject("Shattered wall");
            skin.transform.SetParent(transform, false);
            skin.AddComponent<MeshFilter>().sharedMesh = mesh;
            skin.AddComponent<MeshRenderer>().sharedMaterials = Materials;
            GetComponent<MeshRenderer>().enabled = false;
            piece.Box.enabled = false;
            piece.Skin(false);
            CedarRally.PlayerRagdoll.OnColliderReplaced(piece.Box);
            CedarRally.StructuralReplication.Shattered(piece);
        }

        public void FragmentBroke(Piece fragment, bool cosmetic = false)
        {
            fragment.transform.SetParent(transform.parent, true);                 // so it does not move with the wall
            DetachGeometry(fragment, cosmetic);
            if (!piece.IsBroken && chunks.Count(c => !c.loose) < chunks.Count * HoldsAbove) piece.Break(Vector3.zero);
        }

        // A fragment stays up while other fragments link it to the slab at its foot or the one above
        void DropFloating()
        {
            if (piece.IsBroken) return;
            var held = new HashSet<Chunk>(chunks.Where(c => !c.loose && (c.y == 0 || c.y == rows - 1)));
            var open = new Queue<Chunk>(held);
            while (open.Count > 0)
            {
                var a = open.Dequeue();
                foreach (var b in chunks)
                    if (!b.loose && Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y) == 1 && held.Add(b)) open.Enqueue(b);
            }
            foreach (var c in chunks) if (!c.loose && !held.Contains(c)) c.piece.Break(Vector3.zero);
        }

        internal bool Small(Piece p)
        {
            var size = Vector3.Scale(geometry.parts[p.FragmentIndex - 1].size, transform.lossyScale);
            size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
            return Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < 1.5f && size.x * size.y * size.z < .25f;
        }

        internal void ReplicaCosmetic(Piece p, Vector3 at, Vector3 impulse, int seed, bool spawn)
        {
            if (p.IsBroken) return;
            if (spawn && !CedarRally.DirtSite.TryEmitMasonry(p.Box.bounds, impulse, Materials, 1.0f))
                CosmeticDebris.Emit(p, at, impulse, seed);
            p.ApplyReplica(true);
            RetireCosmetic(p);
        }

        internal void RetireCosmetic(Piece p)
        {
            // The chunk index and loose bit are the permanent tombstone.
            chunks[p.FragmentIndex - 1].piece = null;
            p.gameObject.SetActive(false);
            Destroy(p.gameObject);
        }

        void DetachGeometry(Piece p, bool cosmetic = false)
        {
            var c = chunks[p.FragmentIndex - 1];
            if (c.loose) return;
            enabled = c.loose = dirty = true;
            if (piece.FloorMesh) piece.FloorMesh.Unmerge();                       // the rest of the wall may have been merged with its floor again
            if (cosmetic || Small(p)) return;
            var part = new Mesh { name = "Major wall rubble" };
            CopyFragment(p.FragmentIndex - 1, part);
            p.gameObject.AddComponent<MeshFilter>().sharedMesh = part;
            p.ownsMesh = true;
            p.gameObject.AddComponent<MeshRenderer>().sharedMaterials = Materials;
        }

        // Cutter emits contiguous vertex ranges by fragment, even across material boundaries.
        internal void CopyFragment(int index, Mesh target)
        {
            var src = geometry.mesh;
            int first = 0;
            while (first < geometry.bones.Count && geometry.bones[first].boneIndex0 < index) first++;
            positions.Clear(); normals.Clear(); colors.Clear(); uv.Clear(); uv2.Clear();
            for (int i = first; i < geometry.bones.Count && geometry.bones[i].boneIndex0 == index; i++)
            {
                positions.Add(src.verts[i] - geometry.parts[index].center);
                normals.Add(src.normals[i]);
                var a = src.uv0[i];
                var b = src.uv1[i];
                if (src.coloured) colors.Add(new Color(a.x, a.y, b.x, b.y));
                else { colors.Add(Color.white); uv.Add(a); uv2.Add(b); }
            }
            target.Clear(false);
            target.SetVertices(positions);
            target.SetNormals(normals);
            target.SetColors(colors);
            if (!src.coloured) { target.SetUVs(0, uv); target.SetUVs(1, uv2); }
            target.subMeshCount = src.tris.Count;
            int sub = 0;
            foreach (var list in src.tris.Values)
            {
                indices.Clear();
                foreach (int v in list)
                    if (v >= first && v < first + positions.Count) indices.Add(v - first);
                target.SetTriangles(indices, sub++, false);
            }
            target.RecalculateBounds();
        }

        void LateUpdate()
        {
            if (!dirty) return;
            enabled = dirty = false;
            if (Holding == 0)
            {
                Destroy(skin);
                Destroy(mesh);
                geometry = null;
                Cut = null;
                enabled = false;
                return;
            }
            int sub = 0;
            foreach (var list in geometry.mesh.tris.Values)
            {
                indices.Clear();
                foreach (int v in list)
                    if (!chunks[geometry.bones[v].boneIndex0].loose) indices.Add(v);
                mesh.SetTriangles(indices, sub++, false);
            }
        }

        public void FragmentGone(Piece fragment) => Destroy(fragment.gameObject);

        void OnDestroy() { if (mesh) Destroy(mesh); }
    }
}
