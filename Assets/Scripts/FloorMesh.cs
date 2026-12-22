using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower
{
    /// <summary>
    /// Draws a whole untouched floor as one mesh, one draw call per material. The first break on the floor
    /// switches back to the separate piece renderers. Purely visual: the collapse works the same without it.
    /// </summary>
    public class FloorMesh : MonoBehaviour
    {
        [HideInInspector] public bool mergeOnStart = true;                        // off when the pieces are made during play
        public BuildingInterior interior;                                         // rooms hung on this floor's slabs, shown loose on the first break

        MeshRenderer[] parts;
        GameObject merged;
        Mesh mesh;

        void Start()
        {
            if (!mergeOnStart) return;
            var pieces = GetComponentsInChildren<Piece>();
            if (pieces.Length == 0 || pieces.Any(p => p.IsBroken || p.IsFragment || (p.Wall && p.Wall.Shattered))) { if (interior) interior.Swap(); return; }        // hit before the first frame: leave it split
            Build(pieces);
            Show();
        }

        /// <summary>Makes the merged mesh but does not show it yet.</summary>
        public void Build(Piece[] pieces, bool assignFloor = true)
        {
            parts = pieces.Select(p => p.GetComponent<MeshRenderer>()).ToArray();
            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            var toFloor = transform.worldToLocalMatrix;
            foreach (var r in parts)
            {
                var m = r.GetComponent<MeshFilter>().sharedMesh;
                var materials = r.sharedMaterials;
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    if (!byMaterial.TryGetValue(materials[s], out var list)) byMaterial[materials[s]] = list = new List<CombineInstance>();
                    list.Add(new CombineInstance { mesh = m, subMeshIndex = s, transform = toFloor * r.transform.localToWorldMatrix });
                }
            }
            var perMaterial = byMaterial.Values.Select(list =>
            {
                var m = new Mesh { indexFormat = IndexFormat.UInt32 };
                m.CombineMeshes(list.ToArray(), true, true);
                return m;
            }).ToArray();
            mesh = new Mesh { name = name + " merged", indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(perMaterial.Select(m => new CombineInstance { mesh = m }).ToArray(), false, false);
            foreach (var m in perMaterial) Destroy(m);
            mesh.RecalculateUVDistributionMetric(0);                              // for texture streaming

            merged = new GameObject("Merged");
            merged.SetActive(false);
            merged.transform.SetParent(transform, false);
            merged.AddComponent<MeshFilter>().sharedMesh = mesh;
            merged.AddComponent<MeshRenderer>().sharedMaterials = byMaterial.Keys.ToArray();
            if (assignFloor) foreach (var p in pieces) p.FloorMesh = this;
        }

        public void Show()
        {
            foreach (var r in parts) r.enabled = false;
            merged.SetActive(true);
        }

        public void Unmerge()
        {
            if (interior) { interior.Swap(); interior = null; }
            if (!merged) return;
            foreach (var r in parts) if (r) r.enabled = true;
            merged.SetActive(false);                                              // Destroy only takes effect at the end of the frame
            Destroy(merged);
            Destroy(mesh);
            merged = null;
        }

        void OnDestroy() { if (mesh) Destroy(mesh); }
    }
}
