using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// A wall that chips away. On the first hit it becomes about 20 fragments that share one skinned mesh,
    /// one bone each, so a broken wall costs no more draw calls than a whole one.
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
        int rows, alive;

        void Awake()
        {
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
            foreach (var c in chunks) if (c.piece == fragment) c.loose = true;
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
            var bones = new Transform[parts.Count];
            var bind = new Matrix4x4[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                var f = parts[i];
                var go = new GameObject("Fragment");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = f.center;
                go.AddComponent<BoxCollider>().size = Vector3.Max(f.size - Vector3.one * .06f, Vector3.one * .05f);
                var c = new Chunk { x = f.x, y = f.y, piece = go.AddComponent<Piece>() };
                c.piece.kind = PieceKind.Facade;
                c.piece.floor = piece.floor;
                c.piece.maxHealth = FragmentHealth;
                c.piece.Wall = this;
                c.piece.IsFragment = true;
                c.piece.FragmentIndex = i + 1;
                chunks.Add(c);
                bones[i] = go.transform;
                bind[i] = Matrix4x4.Translate(-f.center);
            }
            alive = chunks.Count;
            mesh = broken.mesh.ToMesh("Shattered wall");
            mesh.boneWeights = broken.bones.ToArray();
            mesh.bindposes = bind;

            skin = new GameObject("Shattered wall");
            skin.transform.SetParent(transform.parent, false);
            var r = skin.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh = mesh;
            r.bones = bones;
            r.sharedMaterials = Materials;
            r.quality = SkinQuality.Bone1;
            r.updateWhenOffscreen = true;                                         // fragments fly far from where the wall was
            GetComponent<MeshRenderer>().enabled = false;
            piece.Box.enabled = false;
            CedarRally.StructuralReplication.Shattered(piece);
        }

        public void FragmentBroke(Piece fragment)
        {
            fragment.transform.SetParent(transform.parent, true);                 // so it does not move with the wall
            foreach (var c in chunks) if (c.piece == fragment) c.loose = true;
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

        /// <summary>Called when the debris cap takes a fragment. The bone has to stay, so it is shrunk to nothing.</summary>
        public void FragmentGone(Piece fragment)
        {
            fragment.transform.localScale = Vector3.zero;
            if (--alive > 0) return;
            foreach (var c in chunks) if (c.piece) Destroy(c.piece.gameObject);
            Destroy(skin);
            Destroy(gameObject);
        }

        void OnDestroy() { if (mesh) Destroy(mesh); }
    }
}
