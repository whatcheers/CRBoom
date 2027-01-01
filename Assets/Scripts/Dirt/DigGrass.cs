using UnityEngine;
using UnityEngine.Rendering;

namespace CedarRally
{
    internal sealed class DigGrass : System.IDisposable
    {
        readonly Material material;
        readonly Vector3 origin;
        readonly float cell;
        const int Side = 280;

        public DigGrass(DirtSim soil, Vector3 origin, Vector2Int squares, float cell, Material sheet)
        {
            this.origin = origin;
            this.cell = cell;
            var shader = Resources.Load<Shader>("Dirt/DigGrass");
            if (!SystemInfo.supportsGeometryShaders || !shader || !shader.isSupported) return;
            material = new Material(shader);
            material.SetBuffer("_Pages", soil.Table);
            material.SetBuffer("_Tops", soil.Tops);
            material.SetBuffer("_Cover", soil.Cover);
            material.SetVector("_World", new Vector4(squares.x, squares.y));
            material.SetFloat("_Cell", cell);
            material.SetInt("_Side", Side);
            foreach (var map in new[] { "_LawnDry", "_LawnLush", "_LawnWorn" })
                material.SetTexture(map, sheet.GetTexture(map));
        }

        public void Draw(Vector3 focus)
        {
            if (!material) return;
            int x = Mathf.FloorToInt((focus.x - origin.x) / cell) - Side / 2;
            int z = Mathf.FloorToInt((focus.z - origin.z) / cell) - Side / 2;
            // Match DirtSite's plot transforms, keeping blade offsets in local metres.
            material.SetVector("_First", new Vector4(x, z));
            material.SetVector("_Origin", origin);
            material.SetVector("_Focus", focus);
            var forward = Bulldozer.Active.transform.forward;
            material.SetVector("_Heading", new Vector4(forward.x,forward.z));
            var bounds = new Bounds(focus, new Vector3(Side * cell + 1, 80, Side * cell + 1));
            Graphics.DrawProcedural(material, bounds, MeshTopology.Points, Side * Side, 1,
                null, null, ShadowCastingMode.Off, true);
        }

        public void Dispose()
        {
            if (material) Object.Destroy(material);
        }
    }
}
