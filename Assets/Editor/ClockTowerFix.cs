using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AlliantTower.EditorTools
{
    /// <summary>
    /// The Czech Village clock tower came with the picture of the whole tower on every face: clocks on the plinth, the ledge and the corner
    /// turrets too. While the model imports, all but the four tall faces of the shaft get a plain patch of its stone. The FBX stays as it is:
    /// a new export of the whole tile lost its ground (Dec 24 2026).
    /// </summary>
    public sealed class ClockTowerFix : AssetPostprocessor
    {
        const string Tile = "Assets/DowntownWalk/Tiles/South/tile_south.fbx", Tower = "Czech Village Clock Tower";
        const float Shaft = 5;                                                    // m: only the shaft's faces are taller
        static readonly Rect Stone = Rect.MinMaxRect(.14f, .41f, .29f, .65f);     // between the corner stones, the door, the window and the clock

        public override uint GetVersion() => 1;

        void OnPostprocessModel(GameObject root)
        {
            if (assetPath != Tile) return;
            var filter = Array.Find(root.GetComponentsInChildren<MeshFilter>(true), f => f.name == Tower);
            if (!filter || !filter.sharedMesh) { Debug.LogError($"CLOCKFIX no '{Tower}' in {assetPath}"); return; }
            var mesh = filter.sharedMesh;
            var materials = filter.GetComponent<MeshRenderer>().sharedMaterials;
            var at = mesh.vertices;
            var uv = mesh.uv;
            var toRoot = root.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var shaft = new HashSet<int>();
            var plain = new HashSet<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (!materials[s] || !materials[s].name.Contains("ClockTower")) continue;
                var t = mesh.GetTriangles(s);
                for (int i = 0; i < t.Length; i += 3)
                {
                    float a = toRoot.MultiplyPoint3x4(at[t[i]]).y, b = toRoot.MultiplyPoint3x4(at[t[i + 1]]).y, c = toRoot.MultiplyPoint3x4(at[t[i + 2]]).y;
                    var to = Mathf.Max(a, b, c) - Mathf.Min(a, b, c) > Shaft ? shaft : plain;
                    for (int k = 0; k < 3; k++) to.Add(t[i + k]);
                }
            }
            int shared = 0;
            foreach (int i in plain)
            {
                if (shaft.Contains(i)) { shared++; continue; }
                uv[i] = new Vector2(Mathf.Lerp(Stone.xMin, Stone.xMax, uv[i].x), Mathf.Lerp(Stone.yMin, Stone.yMax, uv[i].y));
            }
            mesh.uv = uv;
            Debug.Log($"CLOCKFIX {plain.Count} corners plain, {shaft.Count} of the shaft kept, {shared} shared");
        }
    }
}
