using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    public sealed class FloodWorld : MonoBehaviour
    {
        // DowntownWalk's starting sidewalk is at -0.145 m. End at 33.44 m.
        public float Level(float elapsed)
        {
            float t = Mathf.Clamp(elapsed - 30, 0, 360);
            return -4 + t * (.074f + t / 12000);
        }

        struct Site
        {
            public BreakableBuilding building;
            public Vector3 roof;
        }

        readonly RaycastHit[] hits = new RaycastHit[32];
        readonly List<Site> sites = new();
        StructureGraph tower;
        int pending = -1;
        const int Tower = -2;
        float next = 120, deadline, nextCrack;
        Transform shaking;
        Vector3 rest;
        AudioClip crack;
        public Vector3 Warning { get; private set; }

        void Awake()
        {
            var landmark = GameObject.Find("Alliant Tower (breakable)");
            if (landmark) tower = landmark.GetComponent<StructureGraph>();
            crack = GameAudio.Clip("rubble-2");
            // Freeze a downtown shortlist before combat. Sample the actual surface
            // because the centre of an L-shaped mesh can be an open courtyard.
            foreach (var b in FindObjectsByType<BreakableBuilding>(FindObjectsInactive.Exclude))
            {
                var bounds = b.GetComponent<MeshRenderer>().bounds;
                if (bounds.max.y < 18 || bounds.center.x * bounds.center.x +
                    bounds.center.z * bounds.center.z > 450 * 450) continue;
                var shell = b.GetComponent<MeshCollider>();
                Vector3 best = Vector3.down * 100;
                for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    Vector3 top = bounds.center + new Vector3(i * bounds.size.x * .22f,
                        bounds.extents.y + 1, j * bounds.size.z * .22f);
                    if (shell.Raycast(new Ray(top, Vector3.down), out var hit, bounds.size.y + 1)
                        && hit.normal.y > .94f && hit.point.y > best.y) best = hit.point;
                }
                if (best.y >= 18) sites.Add(new Site { building = b, roof = best });
            }
            sites.Sort((a,b) => a.roof.sqrMagnitude.CompareTo(b.roof.sqrMagnitude));
        }

        public bool Viable(int index)
        {
            if (index < 0 || index >= sites.Count) return false;
            var site = sites[index];
            var b = site.building;
            if (!b || !b.isActiveAndEnabled || b.Collapsed || site.roof.y < Level(390) + 2) return false;
            if (!b.Ready) return b.GetComponent<MeshCollider>().enabled;
            if (!b.Graph || b.Graph.Standing < b.Graph.pieces.Length / 2) return false;
            // A breach through the landing pad also disqualifies the building.
            int n = Physics.RaycastNonAlloc(site.roof + Vector3.up * 2, Vector3.down, hits, 4,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                var piece = hits[k].collider.GetComponentInParent<Piece>();
                if (piece && !piece.IsBroken && piece.Structure == b.Graph) return true;
            }
            return false;
        }

        public Vector3 SelectRoof(int previous, out int chosen)
        {
            chosen = -1;
            int count = 0;
            for (int i = 0; i < sites.Count; i++)
            {
                if (i == previous || !Viable(i)) continue;
                var at = sites[i].roof;
                if (Physics.CheckCapsule(at + Vector3.up * 4, at + Vector3.up * 22, 2,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (Random.Range(0, ++count) == 0) chosen = i;
                if (count == 12) break;
            }
            if (chosen < 0 && Viable(previous)) chosen = previous;
            return chosen < 0 ? Vector3.zero : sites[chosen].roof;
        }

        internal bool CollapseForExercise(int index)
        {
            var site = sites[index];
            return DistantCollapse.Hit(site.building, site.roof, 1);
        }

        public void Tick(float elapsed, int targetIndex)
        {
            if (elapsed < next || elapsed >= 390) return;
            if (pending == -1)
            {
                // Occasionally undermine the landmark itself. Keep reserve
                // extraction sites intact until there is a viable alternative.
                if (tower && elapsed > 180 && Random.value < .32f) pending = Tower;
                else
                {
                    int count = 0, reserves = 0;
                    for (int i = 0; i < sites.Count; i++)
                        if (i != targetIndex && Viable(i)) reserves++;
                    if (reserves > 0 && elapsed > 335 && elapsed < 355 && Viable(targetIndex))
                        pending = targetIndex;
                    else for (int i = 0; i < sites.Count; i++)
                    {
                        var b = sites[i].building;
                        if (!b || b.Started || b.Collapsed || i == targetIndex || (reserves <= 3 && Viable(i))) continue;
                        if (Random.Range(0, ++count) == 0) pending = i;
                    }
                }
                if (pending == -1) { next = elapsed + 10; return; }
                deadline = elapsed + 7;
                ShowWarning(pending == Tower ? tower.transform.position : sites[pending].roof);
            }
            if (elapsed < deadline) return;
            ShowWarning(Vector3.zero);
            if (pending == Tower)
            {
                Fail(tower);
                tower = null;
            }
            else
            {
                var b = sites[pending].building;
                if (b && !b.Collapsed)
                {
                    if (b.Started && !b.Ready) return;
                    if (b.Ready) Fail(b.Graph);
                    else DistantCollapse.Hit(b, sites[pending].roof, 1);
                }
            }
            pending = -1;
            next = elapsed + (elapsed < 285 ? 37 : 18);
        }

        static void Fail(StructureGraph graph)
        {
            if (!graph) return;
            int floor = int.MaxValue;
            foreach (var p in graph.pieces)
                if (p && !p.IsBroken && p.kind == PieceKind.Column) floor = Mathf.Min(floor, p.floor);
            foreach (var p in graph.pieces)
                if (p && p.floor == floor && p.kind == PieceKind.Column) p.Break(Vector3.down);
        }

        public void ShowWarning(Vector3 point)
        {
            if (Warning == point) return;
            if (shaking) shaking.position = rest;
            shaking = null;
            Warning = point;
            if (point == Vector3.zero) return;
            foreach (var s in sites)
                if (s.building && (point - s.roof).sqrMagnitude < .1f)
                {
                    shaking = s.building.Ready ? s.building.Graph.transform : s.building.transform;
                    break;
                }
            if (!shaking && tower && (tower.transform.position - point).sqrMagnitude < 1) shaking = tower.transform;
            if (shaking) rest = shaking.position;
            nextCrack = 0;
        }

        void Update()
        {
            if (Warning == Vector3.zero) return;
            if (shaking) shaking.position = rest + Vector3.right * (.12f * Mathf.Sin(Time.time * 24));
            if (Time.time < nextCrack) return;
            nextCrack = Time.time + 1.3f;
            if (crack && GameAudio.Instance) GameAudio.Instance.Play(crack, Warning, 1, .78f, 100);
        }

        void OnDisable() => ShowWarning(Vector3.zero);
    }
}
