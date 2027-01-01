using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower
{
    /// <summary>
    /// Draws a whole untouched floor as one mesh, one draw call per material. The first break on the floor
    /// switches back to the separate piece renderers. When nothing has broken there for a few seconds, what still stands is merged again.
    /// Purely visual: the collapse works the same without it.
    /// </summary>
    public class FloorMesh : MonoBehaviour
    {
        [HideInInspector] public bool mergeOnStart = true;                        // off when the pieces are made during play
        public BuildingInterior interior;                                         // rooms hung on this floor's slabs, shown loose on the first break

        MeshRenderer[] parts;
        GameObject merged;
        Mesh mesh;
        List<(int part, int sub, int start, int count)> spans;                    // where each part's triangles are in the merged mesh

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
            spans = new List<(int, int, int, int)>();
            var filled = new Dictionary<Material, (int sub, int indices)>();
            int part = 0;
            parts = pieces.Select(p => p.GetComponent<MeshRenderer>()).ToArray();
            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            var toFloor = transform.worldToLocalMatrix;
            foreach (var r in parts)
            {
                if (r.forceRenderingOff) { part++; continue; }                    // hidden behind real rooms, see FederalCourthouse
                var m = r.GetComponent<MeshFilter>().sharedMesh;
                var materials = r.sharedMaterials;
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    int count = (int)m.GetIndexCount(s);
                    if (count == 0) continue;                                     // the merged mesh would leave it out, and every material after it be one off
                    if (!byMaterial.TryGetValue(materials[s], out var list)) byMaterial[materials[s]] = list = new List<CombineInstance>();
                    list.Add(new CombineInstance { mesh = m, subMeshIndex = s, transform = toFloor * r.transform.localToWorldMatrix });
                    if (!filled.TryGetValue(materials[s], out var at)) at = (filled.Count, 0);
                    spans.Add((part, at.sub, at.indices, count));
                    filled[materials[s]] = (at.sub, at.indices + count);
                }
                part++;
            }
            var perMaterial = byMaterial.Values.Select(Join).ToArray();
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
            building = assignFloor;
        }

        static readonly List<Vector3> facing = new(), some = new();

        /// <summary>One mesh of parts with the same material. Unity's CombineMeshes ruins small normals (the rooms have 8 bit ones, see RoomMesh) and they drew black, so those are turned here.</summary>
        static Mesh Join(List<CombineInstance> list)
        {
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.CombineMeshes(list.ToArray(), true, true);
            if (!list.Exists(c => c.mesh.HasVertexAttribute(VertexAttribute.Normal) && c.mesh.GetVertexAttributeFormat(VertexAttribute.Normal) != VertexAttributeFormat.Float32)) return m;
            facing.Clear();
            foreach (var c in list)
            {
                c.mesh.GetNormals(some);
                var turn = c.transform.inverse.transpose;
                foreach (var n in some) facing.Add(turn.MultiplyVector(n).normalized);
            }
            if (facing.Count == m.vertexCount) m.SetNormals(facing);
            else Debug.LogWarning($"Merged floor: {facing.Count} normals for {m.vertexCount} corners");
            return m;
        }

        public void Show()
        {
            foreach (var r in parts) r.enabled = false;
            merged.SetActive(true);
        }

        /// <summary>Takes one part out of the merged mesh and draws it by itself again. The others stay merged.</summary>
        internal void Leave(int part)
        {
            if (!merged || part < 0) return;
            if (parts[part]) parts[part].enabled = true;
            foreach (var s in spans)
            {
                if (s.part != part || s.count == 0) continue;
                using var none = new Unity.Collections.NativeArray<uint>(s.count, Unity.Collections.Allocator.Temp);   // triangles without a surface
                mesh.SetIndexBufferData(none, 0, mesh.GetSubMesh(s.sub).indexStart + s.start, s.count,
                    MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontResetBoneBounds);
            }
        }

        public void Unmerge()
        {
            if (interior) { interior.Swap(); interior = null; }
            if (building) { Split(); Merger.Later(this); }
            if (!merged) return;
            foreach (var r in parts) if (r) r.enabled = true;
            merged.SetActive(false);                                              // Destroy only takes effect at the end of the frame
            Destroy(merged);
            Destroy(mesh);
            merged = null;
        }

        // ---- merging again what is left of a broken floor ----
        const float Quiet = 3;                                                    // s without a break before it is merged again
        const int Worthwhile = 6;                                                 // fewer separate parts than this may stay as they are
        internal static bool Again = true;                                        // off only for a test
        bool building;
        float due;
        readonly List<MeshRenderer> kept = new();
        readonly List<GameObject> joined = new();

        internal void Split()
        {
            if (joined.Count == 0) return;
            foreach (var r in kept) if (r) r.enabled = true;
            kept.Clear();
            foreach (var go in joined) if (go) { go.SetActive(false); Destroy(go.GetComponent<MeshFilter>().sharedMesh); Destroy(go); }
            joined.Clear();
        }

        void MergeAgain()
        {
            if (merged || joined.Count > 0) return;
            foreach (var p in GetComponentsInChildren<Piece>())
            {
                if (p.IsBroken || p.IsFragment || p.Body || !p.TryGetComponent(out MeshRenderer own) || own.forceRenderingOff) continue;
                if (Fits(own)) kept.Add(own);
                foreach (Transform t in p.transform)                              // what is left of a chipped wall, and the rooms on a slab
                    if (t.gameObject.activeSelf && t.TryGetComponent(out MeshRenderer r) && Fits(r) &&
                        (t.name == "Shattered wall" || r.shadowCastingMode == ShadowCastingMode.Off && t.childCount == 0 && !t.TryGetComponent<Collider>(out _) && !t.TryGetComponent<Explosive>(out _))) kept.Add(r);
            }
            if (kept.Count < Worthwhile) { kept.Clear(); return; }
            var toFloor = transform.worldToLocalMatrix;
            foreach (var look in kept.GroupBy(r => r.shadowCastingMode))
            {
                var byMaterial = new Dictionary<Material, List<CombineInstance>>();
                foreach (var r in look)
                {
                    var m = r.GetComponent<MeshFilter>().sharedMesh;
                    var materials = r.sharedMaterials;
                    for (int s = 0; s < m.subMeshCount; s++)
                    {
                        if (m.GetIndexCount(s) == 0) continue;
                        if (!byMaterial.TryGetValue(materials[s], out var list)) byMaterial[materials[s]] = list = new List<CombineInstance>();
                        list.Add(new CombineInstance { mesh = m, subMeshIndex = s, transform = toFloor * r.transform.localToWorldMatrix });
                    }
                }
                if (byMaterial.Count == 0) continue;
                var perMaterial = byMaterial.Values.Select(Join).ToArray();
                var all = new Mesh { name = name + " merged again", indexFormat = IndexFormat.UInt32 };
                all.CombineMeshes(perMaterial.Select(m => new CombineInstance { mesh = m }).ToArray(), false, false);
                foreach (var m in perMaterial) Destroy(m);
                all.RecalculateUVDistributionMetric(0);
                all.UploadMeshData(true);
                var go = new GameObject("Merged again");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = all;
                var shown = go.AddComponent<MeshRenderer>();
                shown.sharedMaterials = byMaterial.Keys.ToArray();
                shown.shadowCastingMode = look.Key;
                joined.Add(go);
            }
            foreach (var r in kept) r.enabled = false;
        }

        static bool Fits(MeshRenderer r) => r.enabled && !r.forceRenderingOff && !r.HasPropertyBlock() && r.TryGetComponent(out MeshFilter f) && f.sharedMesh && f.sharedMesh.isReadable
            && f.sharedMesh.subMeshCount <= r.sharedMaterials.Length && !System.Array.Exists(r.sharedMaterials, m => !m);

        /// <summary>The longest it held up one frame, ms.</summary>
        internal static double Worst;
        /// <summary>All of it so far, ms, and how many floors.</summary>
        internal static double Spent;
        internal static int Merges;
        /// <summary>Does a floor or two a frame.</summary>
        sealed class Merger : MonoBehaviour
        {
            static Merger only;
            readonly HashSet<FloorMesh> waiting = new();
            internal static void Later(FloorMesh floor)
            {
                if (!Again) return;
                if (!only) only = new GameObject("Floor merger").AddComponent<Merger>();
                floor.due = Time.time + Quiet;
                only.waiting.Add(floor);
            }

            void Update()
            {
                if (waiting.Count == 0 || DebrisManager.HeavyCollapse) return;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.Elapsed.TotalMilliseconds < 1.5)
                {
                    FloorMesh next = null;
                    foreach (var f in waiting) if (!f || f.due <= Time.time) { next = f; break; }
                    if (next is null) return;
                    waiting.Remove(next);
                    double from = clock.Elapsed.TotalMilliseconds;
                    if (next) { next.MergeAgain(); Merges++; }
                    Spent += clock.Elapsed.TotalMilliseconds - from;
                    Worst = System.Math.Max(Worst, clock.Elapsed.TotalMilliseconds);
                }
            }
        }

        void OnDestroy()
        {
            if (mesh) Destroy(mesh);
            foreach (var go in joined) if (go) Destroy(go.GetComponent<MeshFilter>().sharedMesh);
        }
    }
}
