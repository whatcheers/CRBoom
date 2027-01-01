using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace AlliantTower
{
    // Only visual copies of intact neighbourhood shells. The original meshes,
    // renderers and colliders remain available to the cutter and blast queries.
    internal sealed class CityBlockBatch : MonoBehaviour
    {
        readonly List<Block> blocks = new();

        // The copies are alone on this layer, so that the camera can leave out far neighbourhoods. Seen from the street a house
        // further off than Near is a dozen pixels high at 4K. From higher up, where the whole city lies open, everything is drawn.
        const int Layer = 8;
        const float Near = 1400, All = 9000, Street = 35, High = 70;       // m; the last two are heights on the map, the hills reach 35
        internal static bool Limited = true;
        readonly float[] reach = new float[32];

        void LateUpdate()
        {
            var cam = Camera.main;
            if (!cam) return;
            reach[Layer] = Limited ? Mathf.Lerp(Near, All, Mathf.InverseLerp(Street, High, cam.transform.position.y)) : 0;
            cam.layerCullDistances = reach;
        }

        internal sealed class Block
        {
            internal readonly List<BreakableBuilding> buildings = new();
            readonly List<MeshRenderer> originals = new();
            readonly List<MeshRenderer> copies = new();
            bool live;

            internal bool Build(Transform root)
            {
                var byMaterial = new Dictionary<Material, List<CombineInstance>>();
                foreach (var b in buildings)
                {
                    if (!b || !b.isActiveAndEnabled || b.Started || b.Collapsed || b.core || b.interior) continue;
                    var r = b.GetComponent<MeshRenderer>();
                    if (!r.enabled || r.forceRenderingOff || r.isPartOfStaticBatch || r.HasPropertyBlock() ||
                        r.gameObject.layer != 0 || r.lightmapIndex >= 0 || r.shadowCastingMode != ShadowCastingMode.On ||
                        !r.receiveShadows || r.GetComponentInParent<LODGroup>() || !r.TryGetComponent(out MeshFilter filter)) continue;
                    var mesh = filter.sharedMesh;
                    if (!mesh || !mesh.isReadable || mesh.vertexCount > 4096) continue;
                    var materials = r.sharedMaterials;
                    if (materials.Length != mesh.subMeshCount || System.Array.Exists(materials,
                        m => !m || m.shader.name != "Standard" || m.renderQueue > 2000)) continue;
                    var matrix = root.worldToLocalMatrix * r.localToWorldMatrix;
                    if (matrix.determinant <= 0) continue;
                    originals.Add(r);
                    for (int i = 0; i < materials.Length; ++i)
                    {
                        if (mesh.GetIndexCount(i) == 0) continue;
                        if (!byMaterial.TryGetValue(materials[i], out var list))
                            byMaterial.Add(materials[i], list = new List<CombineInstance>());
                        list.Add(new CombineInstance { mesh = mesh, subMeshIndex = i, transform = matrix });
                    }
                }
                if (originals.Count < 3 || byMaterial.Count == 0) return false;
                foreach (var pair in byMaterial)
                {
                    var mesh = new Mesh { name = "City block", indexFormat = IndexFormat.UInt32 };
                    mesh.CombineMeshes(pair.Value.ToArray(), true, true);
                    mesh.RecalculateUVDistributionMetric(0);
                    mesh.UploadMeshData(true);
                    var go = new GameObject("City block") { layer = Layer };
                    go.transform.SetParent(root, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = pair.Key;
                    copies.Add(renderer);
                }
                foreach (var r in originals) r.GetComponent<BreakableBuilding>().block = this;
                live = true;
                Show(true);
                return true;
            }

            internal bool Show(bool combined)
            {
                if (!live) return false;
                foreach (var r in originals) if (r) r.forceRenderingOff = combined;
                foreach (var r in copies) if (r) r.enabled = combined;
                return true;
            }

            internal void Release()
            {
                if (!live) return;
                Show(false);
                live = false;
                foreach (var b in buildings) if (b && b.block == this) b.block = null;
                foreach (var r in copies)
                    if (r)
                    {
                        Destroy(r.GetComponent<MeshFilter>().sharedMesh);
                        Destroy(r.gameObject);
                    }
                copies.Clear();
                originals.Clear();
                buildings.Clear();
            }
        }

        IEnumerator Start()
        {
            var cells = new Dictionary<(Transform, int, int), Block>();
            foreach (var b in FindObjectsByType<BreakableBuilding>())
            {
                var root = b.transform.root;
                if (!root.name.StartsWith("CityTile_tile_", System.StringComparison.Ordinal)) continue;
                var p = b.GetComponent<MeshRenderer>().bounds.center;
                var key = (root, Mathf.FloorToInt(p.x / 96), Mathf.FloorToInt(p.z / 96));
                if (!cells.TryGetValue(key, out var block)) cells.Add(key, block = new Block());
                block.buildings.Add(b);
            }
            var timer = System.Diagnostics.Stopwatch.StartNew();
            foreach (var cell in cells)
            {
                if (cell.Key.Item1 && cell.Value.buildings.Count >= 3 && cell.Value.Build(cell.Key.Item1))
                    blocks.Add(cell.Value);
                if (timer.Elapsed.TotalMilliseconds < 3) continue;
                yield return null;
                timer.Restart();
            }
#if DEVELOPMENT_BUILD
            Debug.Log($"CITY blocks built={blocks.Count} cells={cells.Count}");
#endif
        }

        void OnDestroy()
        {
            foreach (var block in blocks) block.Release();
        }

#if DEVELOPMENT_BUILD
        internal static int SetCombined(bool combined)
        {
            int count = 0;
            foreach (var owner in FindObjectsByType<CityBlockBatch>())
                foreach (var block in owner.blocks) if (block.Show(combined)) count++;
            return count;
        }
#endif
    }
}
