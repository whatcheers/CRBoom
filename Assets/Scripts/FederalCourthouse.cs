using System;
using System.Collections.Generic;
using CedarRally;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// The inside of the Federal Courthouse (GitHub #32): shown when someone is near, with doors that swing and two lifts.
    /// It stays solid while the walls around it break, and goes once much of the building is down.
    /// Set up by DowntownSceneBuilder.CourthouseInSavedScene.
    /// </summary>
    public sealed class FederalCourthouse : MonoBehaviour
    {
        [Serializable] public struct Leaf { public Vector3 hinge, edge; public float height; public bool glass, office; }

        public BreakableBuilding building;
        public Leaf[] leaves = new Leaf[0];
        [Tooltip("In front of the lift that goes up and the one that goes down, at any height.")]
        public Vector3 up, down;
        [Tooltip("Where people step out of each.")]
        public Vector3 upOut, downOut;
        public float[] floors = new float[0];
        public Material wood, metal, glass, farGlass;

        const float Near = 160, Far = 180;                                        // the clear windows turn dark past this, so nobody sees an empty shell
        const float DoorNear = 40, DoorReach = 2.1f, LiftReach = .75f, LiftWait = .9f;
        const float Standing = .75f;                                              // share of the pieces that must stand for the rooms to stay

        const float Storey = 3.2f;                                                // office doors are shown to those on their own floor only

        class Door { public Transform pivot; public Vector3 mid; public Quaternion shut; public float t, side; }
        readonly List<Door> doors = new List<Door>();
        readonly Dictionary<Player, float> waiting = new Dictionary<Player, float>();
        MeshRenderer rooms;
        MeshCollider solid;
        GameObject leavesRoot;
        readonly Dictionary<float, GameObject> offices = new Dictionary<float, GameObject>();   // by floor
        Material[] nearLook, farLook;
        bool shown = true;
        readonly List<Piece> hidden = new List<Piece>();                          // bare slabs and columns that would stand in the rooms

        public bool Shown => shown;
        public int DoorCount => doors.Count;

        void Start()
        {
            rooms = GetComponent<MeshRenderer>();
            solid = GetComponent<MeshCollider>();
            if (building) building.rooms = this;
            leavesRoot = new GameObject("Doors");
            leavesRoot.transform.SetParent(transform, true);
            foreach (var l in leaves) doors.Add(Hang(l));
            if (building && building.details)
            {
                nearLook = building.details.sharedMaterials;
                farLook = (Material[])nearLook.Clone();
                for (int i = 0; i < farLook.Length; i++) if (farLook[i] == glass) farLook[i] = farGlass;
            }
        }

        Door Hang(Leaf l)
        {
            Vector3 way = l.edge - l.hinge;
            float width = way.magnitude;
            var pivot = new GameObject("Door").transform;
            var parent = leavesRoot;
            if (l.office)
            {
                float floor = Mathf.Round(l.hinge.y * 10) / 10;
                if (!offices.TryGetValue(floor, out parent))
                {
                    offices[floor] = parent = new GameObject("Office doors");
                    parent.transform.SetParent(leavesRoot.transform, true);
                }
            }
            pivot.SetParent(parent.transform, true);
            pivot.SetPositionAndRotation(l.hinge, Quaternion.LookRotation(way));
            void Bar(float z0, float z1, float y0, float y1, float thick, Material m, float x = 0)
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(bar.GetComponent<Collider>());
                bar.transform.SetParent(pivot, false);
                bar.transform.localPosition = new Vector3(x, (y0 + y1) / 2, (z0 + z1) / 2);
                bar.transform.localScale = new Vector3(thick, y1 - y0, z1 - z0);
                bar.GetComponent<MeshRenderer>().sharedMaterial = m;
            }
            if (l.glass)
            {
                Bar(0, .08f, 0, l.height, .05f, metal); Bar(width - .08f, width, 0, l.height, .05f, metal);
                Bar(.08f, width - .08f, 0, .2f, .05f, metal); Bar(.08f, width - .08f, l.height - .1f, l.height, .05f, metal);
                Bar(.08f, width - .08f, .2f, l.height - .1f, .012f, glass);
            }
            else Bar(0, width, .01f, l.height, .05f, wood);
            foreach (float x in new[] { -.06f, .06f }) Bar(width - .16f, width - .12f, .85f, 1.35f, .03f, metal, x);
            return new Door { pivot = pivot, mid = (l.hinge + l.edge) / 2, shut = pivot.rotation };
        }

        void Update()
        {
            if (!building || Rubble.Fallen(building, Standing)) { Gone(); return; }
            for (int i = hidden.Count - 1; i >= 0; i--)
                if (!hidden[i] || hidden[i].IsBroken) { Restore(hidden[i]); hidden.RemoveAt(i); }
            bool near = Someone(shown ? Far : Near);
            if (near != shown) Show(near);
            if (!shown) return;
            bool close = Someone(DoorNear);
            if (leavesRoot.activeSelf != close) leavesRoot.SetActive(close);
            if (!close) return;
            foreach (var f in offices)
            {
                bool here = OnFloor(f.Key);
                if (f.Value.activeSelf != here) f.Value.SetActive(here);
            }
            foreach (var d in doors) if (d.pivot.gameObject.activeInHierarchy) Swing(d);
            if (!SessionManager.IsReplica) Lifts();
        }

        bool Someone(float within)
        {
            var box = rooms.bounds;
            float d = within * within;
            if (Camera.main && box.SqrDistance(Camera.main.transform.position) < d) return true;
            foreach (var p in PlayerRegistry.ConnectedPlayers) if (p && box.SqrDistance(p.Position) < d) return true;
            return false;
        }

        static bool OnFloor(float y)
        {
            if (Camera.main && Mathf.Abs(Camera.main.transform.position.y - 1.5f - y) < Storey) return true;
            foreach (var p in PlayerRegistry.ConnectedPlayers) if (p && Mathf.Abs(p.Position.y - y) < Storey) return true;
            return false;
        }

        void Show(bool on)
        {
            shown = on;
            rooms.enabled = on;
            solid.enabled = on;
            leavesRoot.SetActive(on);
            if (on) building.Precut();
            if (nearLook != null && building.details) building.details.sharedMaterials = on ? nearLook : farLook;
        }

        void Swing(Door d)
        {
            float want = 0;
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p) continue;
                Vector3 v = p.Position - d.mid;
                if (v.y < -1 || v.y > 2 || v.x * v.x + v.z * v.z > DoorReach * DoorReach) continue;
                want = 1;
                // Away from whoever comes, and the same way until it is shut again
                if (d.t < .02f) d.side = Vector3.Dot(v, d.shut * Vector3.right) > 0 ? -1 : 1;
                break;
            }
            float t = Mathf.MoveTowards(d.t, want, Time.deltaTime * 2.6f);
            if (Mathf.Approximately(t, d.t)) return;
            d.t = t;
            d.pivot.rotation = Quaternion.Euler(0, 88 * d.side * Mathf.SmoothStep(0, 1, t), 0) * d.shut;
        }

        // Stand in front of the left lift to go up a floor, the right one to go down. Step away before it takes you again.
        void Lifts()
        {
            foreach (var p in PlayerRegistry.ConnectedPlayers)
            {
                if (!p) continue;
                int way = At(p.Position, up) ? 1 : At(p.Position, down) ? -1 : 0;
                int floor = way == 0 ? -1 : Floor(p.Position.y);
                int to = floor + way;
                if (floor < 0 || to < 0 || to >= floors.Length) { waiting.Remove(p); continue; }
                waiting.TryGetValue(p, out float t);
                waiting[p] = t += Time.deltaTime;
                if (t < LiftWait || !p.TryGetComponent(out PlayerWalk walk) || !walk.Grounded) continue;
                var at = way > 0 ? upOut : downOut;
                at.y = floors[to] + .05f;
                walk.Place(at, Vector3.zero);
                waiting.Remove(p);
            }
        }

        static bool At(Vector3 p, Vector3 lift) => new Vector2(p.x - lift.x, p.z - lift.z).sqrMagnitude < LiftReach * LiftReach;

        int Floor(float y)
        {
            for (int i = 0; i < floors.Length; i++) if (Mathf.Abs(y - floors[i]) < 1) return i;
            return -1;
        }

        /// <summary>The building has just been cut up: its bare slabs and columns stay out of sight and out of people's way until they break.</summary>
        internal void Hide(Piece[] pieces, Material bare)
        {
            if (!enabled) return;
            solid.enabled = true;                                                 // it is asked below what lies over each slab
            foreach (var p in pieces)
            {
                if (p.kind == PieceKind.Facade)
                {
                    p.twoSided = true;                                            // the panes that face the rooms hang on the slabs, which let people through
                    if (Array.Exists(leaves, l => l.glass && Around(p, (l.hinge + l.edge) / 2))) p.ragged = true;   // the entrance: the boxes there and above it would fill the doorway
                    continue;
                }
                if (p.kind == PieceKind.Slab && Array.Exists(p.GetComponent<MeshRenderer>().sharedMaterials, m => m != bare) && !Under(p)) continue;   // a roof
                Bare(p, true);
                KeepOutside(p, bare);
                hidden.Add(p);
            }
            solid.enabled = shown;
        }

        // Panes and trim of the outer walls that hang on a hidden floor stay in sight, and people still cannot walk through them
        readonly Dictionary<Piece, GameObject> outsides = new Dictionary<Piece, GameObject>();

        void KeepOutside(Piece p, Material bare)
        {
            var from = p.GetComponent<MeshFilter>().sharedMesh;
            var looks = p.GetComponent<MeshRenderer>().sharedMaterials;
            var at = from.vertices;
            var kept = new List<Material>();
            var parts = new List<int[]>();
            var upright = new List<int>();
            for (int s = 0; s < from.subMeshCount && s < looks.Length; s++)
            {
                if (looks[s] == bare) continue;
                var tris = from.GetTriangles(s);
                if (tris.Length == 0) continue;
                kept.Add(looks[s]);
                parts.Add(tris);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    var n = Vector3.Cross(at[tris[i + 1]] - at[tris[i]], at[tris[i + 2]] - at[tris[i]]).normalized;
                    if (Mathf.Abs(n.y) < .5f) for (int k = 0; k < 3; k++) upright.Add(tris[i + k]);
                }
            }
            if (kept.Count == 0) return;
            var mesh = Instantiate(from);
            mesh.subMeshCount = kept.Count;
            for (int s = 0; s < kept.Count; s++) mesh.SetTriangles(parts[s], s);
            var look = new GameObject("Outside", typeof(MeshFilter), typeof(MeshRenderer));
            look.layer = p.gameObject.layer;
            look.transform.SetParent(p.transform, false);
            look.GetComponent<MeshFilter>().sharedMesh = mesh;
            look.GetComponent<MeshRenderer>().sharedMaterials = kept.ToArray();
            outsides[p] = look;
            if (upright.Count > 0) p.Pass(true, Piece.BothSides(from, upright.ToArray()));
        }

        void Restore(Piece p)
        {
            if (outsides.TryGetValue(p, out var look))
            {
                outsides.Remove(p);
                if (look) { Destroy(look.GetComponent<MeshFilter>().sharedMesh); Destroy(look); }
            }
            Bare(p, false);
        }

        // Inside, if a ceiling of the rooms is over most of it
        bool Under(Piece p)
        {
            var box = p.Box;
            int over = 0;
            foreach (float x in new[] { -.35f, 0, .35f })
                foreach (float z in new[] { -.35f, 0, .35f })
                {
                    var at = p.transform.TransformPoint(box.center + Vector3.Scale(box.size, new Vector3(x, 0, z)));
                    if (solid.Raycast(new Ray(at, Vector3.up), out _, 60)) over++;
                }
            return over >= 4;
        }

        static bool Around(Piece p, Vector3 door)
        {
            for (float y = .5f; y < 4; y += .5f) if (Within(p, door + Vector3.up * y)) return true;
            return false;
        }

        static bool Within(Piece p, Vector3 at)
        {
            var d = p.transform.InverseTransformPoint(at) - p.Box.center;
            return Mathf.Abs(d.x) < p.Box.size.x / 2 && Mathf.Abs(d.y) < p.Box.size.y / 2 && Mathf.Abs(d.z) < 1;
        }

        static void Bare(Piece p, bool hide)
        {
            if (!p) return;
            p.GetComponent<MeshRenderer>().forceRenderingOff = hide;
            p.Pass(hide);
        }

        void Gone()
        {
            var floorsShown = new HashSet<FloorMesh>();
            foreach (var p in hidden)
            {
                Restore(p);
                if (p && p.FloorMesh && floorsShown.Add(p.FloorMesh)) p.FloorMesh.Unmerge();   // the merged floor was made without them
            }
            hidden.Clear();
            rooms.enabled = solid.enabled = enabled = false;
            leavesRoot.SetActive(false);
        }
    }
}
