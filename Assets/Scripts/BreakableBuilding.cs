using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// A solid building model that turns into walls, slabs and columns the first time something threatens it.
    /// The split runs on a background thread and the pieces are made a few at a time, so there is no pause.
    /// </summary>
    [RequireComponent(typeof(MeshRenderer), typeof(MeshCollider))]
    public class BreakableBuilding : MonoBehaviour
    {
        struct Blast { public Vector3 center, way; public float radius, damage, push; public Vector3? from; }

        public const float FloorMargin = 25f;
        const float FrameMilliseconds = 3f, HitMilliseconds = 10f;               // a frame's share of the work; more once a blast is waiting for it
        const int MaxSplitting = 2, MaxHit = 4, MaxWaiting = 16;                  // buildings being split at once, and with those that were hit; blows remembered meanwhile

        [Tooltip("Windows and trim of this building, broken along with its walls.")]
        public MeshRenderer details;
        [Tooltip("What it is built like. The settings of each type are in Resources/BuildingTypes.")]
        public BuildingType type;
        BuildingTypes.Settings Settings => BuildingTypes.Of(type);
        public Material innerMaterial => Settings.broken;
        public Material padMaterial => Settings.pad;
        public int maxPieces => Settings.maxPieces;
        public float storeyFails => Settings.storeyFails;
        [Tooltip("Real rooms behind the windows, if it has them.")]
        public BuildingInterior interior;
        /// <summary>Rooms you can walk through, which stay while the frame around them stands.</summary>
        [System.NonSerialized] public FederalCourthouse rooms;
        [Tooltip("Detailed landmarks only: the plain solid inside, which is what gets cut, and the hole in the ground under it.")]
        public Mesh core, footprint;
        public float coreBottom;
        /// <summary>Points on the ground around the walls, to the centimetre. Assign the whole array: changes to one point are not kept.</summary>
        public Vector3[] ground
        {
            get => points ??= GroundPoints.Unpack(groundPacked);
            set { points = value; groundPacked = GroundPoints.Pack(value); }
        }
        [SerializeField, HideInInspector] byte[] groundPacked;                    // as numbers in the scene file they were a fifth of it
        [System.NonSerialized] Vector3[] points;
        [Tooltip("Height of the lowest ground nearby.")]
        public float streetY;

        public bool Ready { get; private set; }
        public StructureGraph Graph { get; private set; }

        readonly List<Blast> waiting = new List<Blast>();
        [SerializeField, HideInInspector] StructureGraph baked;
        bool started;
        public bool Started => started;
        internal CityBlockBatch.Block block;
        bool collapsed;
        public bool Collapsed
        {
            get => collapsed;
            set { if (value) block?.Release(); collapsed = value; }
        }
        /// <summary>The story still needs it: nothing breaks it.</summary>
        [System.NonSerialized] public bool sturdy;
        /// <summary>It is not even cut into pieces, which a car or a blast could then break one by one.</summary>
        [System.NonSerialized] public bool whole;
        static int splitting;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { splitting = 0; }

        public void Prepare()
        {
            if (started || Collapsed || whole) return;
            block?.Release();
            started = true;
            if (baked)
            {
                Graph = baked;
                Graph.Building = this;
                baked.gameObject.SetActive(true);
                Swap();
            }
            else StartCoroutine(Split());
        }

        /// <summary>Sets off a blast now, or as soon as the split is done.</summary>
        public void Hit(Vector3 center, float radius, float damage, float push, Vector3 way = default, Vector3? from = null)
        {
            if (sturdy) return;
            if (CedarRally.SessionManager.IsReplica) return;
            // A baked landmark becomes queryable immediately. Queue direct hits for Update
            // so collision callbacks never fracture objects in the middle of a physics step.
            if (Collapsed) return;
            Prepare();
            waiting.Add(new Blast { center = center, way = way, radius = radius, damage = damage, push = push, from = from });
        }

        /// <summary>Heavy debris landed on it. Light bumps leave it whole.</summary>
        public void Struck(Vector3 at, float force)
        {
            if (Ready || force < BreakableWall.FragmentHealth || waiting.Count >= MaxWaiting) return;
            Hit(at, 2f, force, 2f);
        }

        bool holdsTurn;

        void OnDisable() { block?.Release(); EndTurn(); }                         // the scene may reload half way

        void EndTurn()
        {
            if (holdsTurn) splitting--;
            holdsTurn = false;
        }

        // Those that were hit share one budget, so that a blast between several does not stall the game
        float Share => waiting.Count > 0 ? Mathf.Max(FrameMilliseconds, HitMilliseconds / Mathf.Max(1, splitting)) : FrameMilliseconds;

        Task<BuildingCutter> cutting;

        /// <summary>Works out the pieces ahead of time without showing any, so that a first hit is answered sooner.</summary>
        internal void Precut()
        {
            if (!started && !Collapsed && !baked) cutting ??= Cut();
        }

        Task<BuildingCutter> Cut()
        {
            var model = new CutSource(GetComponent<MeshFilter>().sharedMesh, transform.localToWorldMatrix, core);
            var trim = details ? new CutSource(details.GetComponent<MeshFilter>().sharedMesh, details.transform.localToWorldMatrix) : null;
            var around = ground;
            var solid = core ? new CutSource(core, Matrix4x4.identity) : null;
            var hole = core ? new CutSource(footprint, Matrix4x4.identity) : null;
            float bottom = coreBottom;
            int most = maxPieces;
            int clear = GlassIndex();
            return Task.Run(() => solid != null ? new BuildingCutter(solid, model, around, bottom, hole, most, clear) : new BuildingCutter(model, trim, around, most));
        }

        IEnumerator Split()
        {
            while (splitting >= (waiting.Count > 0 ? MaxHit : MaxSplitting)) yield return null;
            splitting++;
            holdsTurn = true;
            var job = cutting ?? Cut();
            cutting = null;
            while (!job.IsCompleted) yield return null;
            if (job.IsFaulted) { Debug.LogException(job.Exception.InnerException, this); EndTurn(); yield break; }
            var cut = job.Result;

            var own = GetComponent<MeshRenderer>().sharedMaterials;
            if (details) own = own.Concat(details.sharedMaterials).ToArray();
            if (core) own = new[] { innerMaterial }.Concat(own).ToArray();
            var root = new GameObject(name + " (pieces)");
            root.transform.position = new Vector3(GetComponent<Renderer>().bounds.center.x, 0, GetComponent<Renderer>().bounds.center.z);
            var floors = new FloorMesh[cut.Levels.Length];
            var pieces = new Piece[cut.Pieces.Count];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < pieces.Length; i++)
            {
                var c = cut.Pieces[i];
                if (!floors[c.floor])
                {
                    var f = new GameObject($"Floor {c.floor:00}");
                    f.transform.SetParent(root.transform, false);
                    floors[c.floor] = f.AddComponent<FloorMesh>();
                    floors[c.floor].mergeOnStart = false;
                }
                pieces[i] = Make(c, own, floors[c.floor].transform);
                if (clock.Elapsed.TotalMilliseconds > Share) { yield return null; clock.Restart(); }
            }
            for (int i = 0; i < pieces.Length; i++) pieces[i].restsOn = cut.Pieces[i].restsOn.Select(j => pieces[j]).ToArray();
            if (rooms) rooms.Hide(pieces, innerMaterial);
            foreach (var group in pieces.GroupBy(p => p.floor))
            {
                floors[group.Key].Build(group.ToArray());
                if (clock.Elapsed.TotalMilliseconds > Share) { yield return null; clock.Restart(); }
            }
            if (interior)
                foreach (int _ in interior.Split(pieces))
                    if (clock.Elapsed.TotalMilliseconds > Share) { yield return null; clock.Restart(); }
            MakePad(cut, root.transform);
            Graph = root.AddComponent<StructureGraph>();
            Graph.Building = this;
            Graph.storeyFails = storeyFails;
            Graph.crushing = true;
            Graph.crushResistance = Settings.crushResistance;
            Graph.leanPerMetre = .2f;
            Graph.topples = !core;                                                // landmarks still come down where they stand
            Graph.Init(pieces);

            // Swap: everything from here to the end happens in one frame
            foreach (var f in floors) if (f) f.Show();
            Swap();
            EndTurn();
        }

        /// <summary>Landmarks with real rooms: the material number of the skin's clear glass in the cutter, which opens the walls behind it. Otherwise -1.</summary>
        public int GlassIndex()
        {
            if (!core || !interior) return -1;
            var mats = GetComponent<MeshRenderer>().sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] && mats[i].shader && mats[i].shader.name == "CRBoom/Room Glass") return core.subMeshCount + i;
            return -1;
        }

        void Swap()
        {
            GetComponent<MeshRenderer>().enabled = false;
            if (details) details.enabled = false;
            if (interior) interior.Swap();
            GetComponent<MeshCollider>().enabled = false;
            foreach (var charge in GetComponentsInChildren<Explosive>()) Restick(charge.transform);
            Ready = true;
            CedarRally.PlayerRagdoll.OnColliderReplaced(GetComponent<MeshCollider>());
            CedarRally.StructuralReplication.Prepared(this);
            StartCoroutine(GrowSkins());
        }

        // A few at a time: Unity has to work through each shape first
        IEnumerator GrowSkins()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var p in Graph.pieces)
            {
                if (!p || !p.ragged || p.IsBroken || p.Wall && p.Wall.Shattered) continue;
                p.Skin(true);
                if (clock.Elapsed.TotalMilliseconds > FrameMilliseconds / 2) { yield return null; clock.Restart(); }
            }
        }

        void Update()
        {
            if (!Ready || waiting.Count == 0) return;
            foreach (var b in waiting) Explosive.Damage(b.center, b.radius, b.damage, b.push, Graph, b.way, b.from);
            waiting.Clear();
        }

#if UNITY_EDITOR
        /// <summary>For a building whose pieces are made by hand (the 3rd Avenue Ramp): an empty, sleeping root to put them under. Only while the game is built.</summary>
        public (Transform root, Vector3 middle) StartPieces()
        {
            var root = new GameObject(name + " (pieces)");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
            root.SetActive(false);
            var middle = GetComponent<MeshRenderer>().bounds.center;
            root.transform.position = new Vector3(middle.x, 0, middle.z);
            return (root.transform, middle);
        }

        public void FinishPieces(Transform root, Piece[] pieces)
        {
            baked = root.gameObject.AddComponent<StructureGraph>();
            baked.storeyFails = storeyFails;
            baked.crushing = true;
            baked.crushResistance = Settings.crushResistance;
            baked.leanPerMetre = .2f;
            baked.pieces = pieces;
        }

        // Called only on the build pipeline's temporary copy of the scene.
        public void BakeLandmark()
        {
            var skin = new CutSource(GetComponent<MeshFilter>().sharedMesh, transform.localToWorldMatrix, core);
            var cut = new BuildingCutter(new CutSource(core, Matrix4x4.identity), skin, ground, coreBottom,
                new CutSource(footprint, Matrix4x4.identity), maxPieces, GlassIndex());
            var root = new GameObject(name + " (pieces)");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
            root.SetActive(false);
            var middle = GetComponent<MeshRenderer>().bounds.center;
            root.transform.position = new Vector3(middle.x, 0, middle.z);
            var own = new[] { innerMaterial }.Concat(GetComponent<MeshRenderer>().sharedMaterials).ToArray();
            var floors = new Transform[cut.Levels.Length];
            var pieces = new Piece[cut.Pieces.Count];
            for (int i = 0; i < pieces.Length; i++)
            {
                var c = cut.Pieces[i];
                if (!floors[c.floor])
                {
                    var floor = new GameObject($"Floor {c.floor:00}");
                    floor.transform.SetParent(root.transform, false);
                    floor.AddComponent<FloorMesh>();
                    floors[c.floor] = floor.transform;
                }
                var piece = pieces[i] = Make(c, own, floors[c.floor]);
                piece.ownsMesh = false;
                piece.GetComponent<MeshRenderer>().enabled = true;
                if (piece.TryGetComponent(out BreakableWall wall)) wall.BakeSurface(c);
            }
            for (int i = 0; i < pieces.Length; i++) pieces[i].restsOn = cut.Pieces[i].restsOn.Select(j => pieces[j]).ToArray();
            if (interior) interior.Bake(pieces);
            MakePad(cut, root.transform);
            baked = root.AddComponent<StructureGraph>();
            baked.storeyFails = storeyFails;
            baked.crushing = true;
            baked.crushResistance = Settings.crushResistance;
            baked.leanPerMetre = .2f;
            baked.pieces = pieces;
        }
#endif

        Piece Make(CutPiece c, Material[] own, Transform parent)
        {
            var go = new GameObject(c.kind == PieceKind.Facade ? "Wall" : c.kind.ToString());
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(c.center, Quaternion.Euler(0, c.yaw, 0));
            go.AddComponent<MeshFilter>().sharedMesh = c.mesh.ToMesh(go.name);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = c.mesh.tris.Keys.Select(m => m == CutMesh.Inner ? innerMaterial : own[m]).ToArray();
            r.enabled = false;                                                    // until the swap
            var box = go.AddComponent<BoxCollider>();
            var fit = c.Box(out bool ragged);
            box.center = fit.center;                                              // Unity puts a new box in the middle of the whole mesh, roof units and all
            box.size = Vector3.Max(fit.size - Vector3.one * .06f, Vector3.one * .05f);
            var p = go.AddComponent<Piece>();
            p.ragged = ragged;
            p.kind = c.kind;
            p.floor = c.floor;
            p.minSupport = c.minSupport;
            p.anchored = c.anchored;
            p.maxHealth = c.kind == PieceKind.Facade ? BreakableWall.FragmentHealth : c.kind == PieceKind.Column ? Settings.column : Settings.slab;
            p.ownsMesh = true;
            if (c.kind == PieceKind.Facade)
            {
                var w = go.AddComponent<BreakableWall>();
                w.Cut = c;
                w.Materials = r.sharedMaterials;
            }
            return p;
        }

        // The city's ground has a hole under every building
        void MakePad(BuildingCutter cut, Transform root)
        {
            CedarRally.Rubble.Underlay(this);
            var mesh = cut.Pad.ToMesh("Pad");
            if (mesh.vertexCount > 0)
            {
                // World-space planar UVs so concrete/sidewalk pad texture tiles cleanly instead of solid flat color
                var verts = mesh.vertices;
                var uvs = new Vector2[verts.Length];
                for (int i = 0; i < verts.Length; i++) uvs[i] = new Vector2(verts[i].x * 0.1f, verts[i].z * 0.1f);
                mesh.uv = uvs;

                var pad = new GameObject("Pad");
                pad.transform.SetParent(root, true);
                pad.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                pad.AddComponent<MeshFilter>().sharedMesh = mesh;
                pad.AddComponent<MeshCollider>().sharedMesh = mesh;
                pad.AddComponent<MeshRenderer>().sharedMaterials = new[] { padMaterial, padMaterial };
            }
            else
            {
                // Fallback visible concrete pad if footprint triangulation was empty so there is never a missing floor
                var fallback = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fallback.name = "Pad";
                fallback.transform.SetParent(root, true);
                var fturn = Quaternion.Euler(0, cut.Yaw, 0);
                float fy = ground != null && ground.Length > 0 ? ground.Average(p => p.y) : streetY;
                fallback.transform.SetPositionAndRotation(fturn * new Vector3(cut.Extent.center.x, 0, cut.Extent.center.y) + Vector3.up * (fy - 0.5f), fturn);
                fallback.transform.localScale = new Vector3(Mathf.Max(2f, cut.Extent.width), 1f, Mathf.Max(2f, cut.Extent.height));
                fallback.GetComponent<MeshRenderer>().sharedMaterial = padMaterial;
            }

            // Streets and pad are thin surfaces that fast debris could pass through; this thick block backs them up
            const float margin = FloorMargin;
            float top = streetY - .3f;
            var block = new GameObject("Debris floor");
            block.transform.SetParent(root, true);
            var turn = Quaternion.Euler(0, cut.Yaw, 0);
            block.transform.SetPositionAndRotation(turn * new Vector3(cut.Extent.center.x, 0, cut.Extent.center.y) + Vector3.up * (top - 10), turn);
            block.AddComponent<BoxCollider>().size = new Vector3(cut.Extent.width + 2 * margin, 20, cut.Extent.height + 2 * margin);
        }

        static void Restick(Transform charge)
        {
            Transform best = null; float nearest = 2f;
            foreach (var hit in Physics.OverlapSphere(charge.position, 1.5f))
            {
                if (hit is MeshCollider || !hit.TryGetComponent(out Piece _)) continue;   // by its box: ClosestPoint cannot measure the exact shape
                float d = Vector3.Distance(charge.position, hit.ClosestPoint(charge.position));
                if (d < nearest) { nearest = d; best = hit.transform; }
            }
            if (best) charge.SetParent(best, true);
        }
    }
}
