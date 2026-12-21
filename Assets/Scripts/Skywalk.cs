using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>A bridge between buildings. It falls in sections when the wall and floor holding either end are gone, or when it is hit hard.</summary>
    [RequireComponent(typeof(MeshRenderer), typeof(MeshCollider))]
    public class Skywalk : MonoBehaviour
    {
        const float SectionLength = 4f, SectionWidth = 8f, Shell = .15f, Reach = 1.5f, EndFails = .5f;

        public BreakableBuilding[] ends = new BreakableBuilding[0];
        public StructureGraph[] towers = new StructureGraph[0];                   // ends that are split from the start
        public Skywalk carriedBy;                                                 // another bridge that one end sits on
        public Material innerMaterial;
        public float health = 600f;

        readonly HashSet<StructureGraph> known = new HashSet<StructureGraph>();
        readonly List<Piece[]> supports = new List<Piece[]>();
        Vector3[] verts;
        float nextCheck;
        bool fallen, distant;

        void Update()
        {
            if (CedarRally.SessionManager.IsReplica) return;
            if (fallen || Time.time < nextCheck) return;
            nextCheck = Time.time + Random.Range(.15f, .25f);
            if (carriedBy && carriedBy.distant) { FallDistant(); return; }
            foreach (var b in ends)
                if (b && b.Collapsed) { FallDistant(); return; }
            if (carriedBy && carriedBy.fallen) { Fall(Vector3.zero); return; }
            foreach (var b in ends) if (b.Ready) Learn(b.Graph);
            foreach (var g in towers) Learn(g);
            if (supports.Any(s => s.Count(p => !p || p.IsBroken) > s.Length * EndFails)) Fall(Vector3.zero);
        }

        void Learn(StructureGraph g)
        {
            if (!known.Add(g)) return;
            verts ??= GetComponent<MeshFilter>().sharedMesh.vertices.Select(transform.TransformPoint).ToArray();
            var reach = GetComponent<Renderer>().bounds;
            reach.Expand(Reach * 2);
            var held = g.pieces.Where(p => p && p.kind != PieceKind.Column && reach.Intersects(p.Box.bounds)
                && verts.Any(v => (p.transform.TransformPoint(Closest(p.Box, p.transform.InverseTransformPoint(v))) - v).sqrMagnitude < Reach * Reach)).ToArray();
            if (held.Length > 0) supports.Add(held);
        }

        // Works on a switched-off collider too, as on a wall that is already in fragments
        static Vector3 Closest(BoxCollider b, Vector3 local) => Vector3.Max(b.center - b.size / 2, Vector3.Min(b.center + b.size / 2, local));

        public void TakeDamage(float amount, Vector3 push)
        {
            if (CedarRally.SessionManager.IsReplica) return;
            health -= amount;
            if (health <= 0) Fall(push);
        }

        public void FallDistant()
        {
            if (fallen) return;
            fallen = distant = true;
            CedarRally.StructuralReplication.Bridge(this, true);
            GetComponent<MeshCollider>().enabled = false;
            SummitFracture.DropSpan(GetComponent<MeshRenderer>());
            enabled = false;
        }

        public void Fall(Vector3 push)
        {
            if (fallen) return;
            fallen = true;
            CedarRally.StructuralReplication.Bridge(this, false);
            var source = new CutSource(GetComponent<MeshFilter>().sharedMesh, transform.localToWorldMatrix);
            var polys = new List<CutPolygon>();
            float c4 = 0, s4 = 0;
            for (int m = 0; m < source.submeshes.Length; m++)
                for (int i = 0; i < source.submeshes[m].Length; i += 3)
                {
                    var t = source.Triangle(m, i);
                    if (t.normal.magnitude < 1e-6f) continue;
                    t.normal.Normalize();
                    polys.Add(t);
                    if (Mathf.Abs(t.normal.y) > .5f) continue;
                    float a = Mathf.Atan2(t.normal.x, t.normal.z) * 4;
                    c4 += Mathf.Cos(a) * t.Area(); s4 += Mathf.Sin(a) * t.Area();
                }
            var turn = Quaternion.Euler(0, Mathf.Atan2(s4, c4) / 4 * Mathf.Rad2Deg, 0);
            Vector3 ax = turn * Vector3.right, az = turn * Vector3.forward;
            if (GameAudio.Instance) GameAudio.Instance.Collapse(null, GetComponent<Renderer>().bounds.center, 20);
            var corners = polys.SelectMany(p => p.v).Select(v => v.p).ToList();
            float x0 = corners.Min(p => Vector3.Dot(p, ax)), x1 = corners.Max(p => Vector3.Dot(p, ax)), z0 = corners.Min(p => Vector3.Dot(p, az)), z1 = corners.Max(p => Vector3.Dot(p, az));
            bool longX = x1 - x0 > z1 - z0;
            int nx = Mathf.Max(1, Mathf.RoundToInt((x1 - x0) / (longX ? SectionLength : SectionWidth))), nz = Mathf.Max(1, Mathf.RoundToInt((z1 - z0) / (longX ? SectionWidth : SectionLength)));
            float dx = (x1 - x0) / nx, dz = (z1 - z0) / nz;
            GetComponent<MeshRenderer>().enabled = false;
            GetComponent<MeshCollider>().enabled = false;
            for (int i = 0; i < nx; i++)
            {
                var strip = polys.Select(p => p.Clip(ax, x0 + i * dx, false)?.Clip(ax, x0 + (i + 1) * dx, true)).Where(p => p != null).ToList();
                for (int k = 0; k < nz; k++)
                {
                    var part = strip.Select(p => p.Clip(az, z0 + k * dz, false)?.Clip(az, z0 + (k + 1) * dz, true)).Where(p => p != null).ToList();
                    if (part.Count > 0) Section(part, turn, push);
                }
            }
            CedarRally.PlayerRagdoll.OnColliderReplaced(GetComponent<MeshCollider>());
            enabled = false;
        }

        void Section(List<CutPolygon> part, Quaternion turn, Vector3 push)
        {
            var back = Quaternion.Inverse(turn);
            foreach (var p in part)
            {
                p.normal = back * p.normal;
                for (int i = 0; i < p.v.Count; i++) { var v = p.v[i]; v.p = back * v.p; p.v[i] = v; }
            }
            Vector3 lo = part[0].v[0].p, hi = lo;
            foreach (var v in part.SelectMany(p => p.v)) { lo = Vector3.Min(lo, v.p); hi = Vector3.Max(hi, v.p); }
            Vector3 mid = (lo + hi) / 2;
            var mesh = new CutMesh();
            foreach (var p in part)
            {
                for (int i = 0; i < p.v.Count; i++) { var v = p.v[i]; v.p -= mid; p.v[i] = v; }
                mesh.Prism(p, -p.normal * Shell);
            }
            var own = GetComponent<MeshRenderer>().sharedMaterials;
            var go = new GameObject("Skywalk section");
            go.transform.SetPositionAndRotation(turn * mid, turn);
            go.AddComponent<MeshFilter>().sharedMesh = mesh.ToMesh(go.name);
            go.AddComponent<MeshRenderer>().sharedMaterials = mesh.tris.Keys.Select(m => m == CutMesh.Inner ? innerMaterial : own[m]).ToArray();
            go.AddComponent<BoxCollider>().size = Vector3.Max(hi - lo - Vector3.one * .1f, Vector3.one * .1f);
            var piece = go.AddComponent<Piece>();
            piece.kind = PieceKind.Slab;
            piece.ownsMesh = true;
            CedarRally.StructuralReplication.Section(this, piece);
            piece.Break(push + Random.insideUnitSphere * .5f);
        }
    }
}
