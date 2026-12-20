using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// Knows what rests on what. After any break it re-floods support from the ground and drops
    /// everything that lost it, one floor after another so the collapse runs up the building.
    /// </summary>
    public class StructureGraph : MonoBehaviour
    {
        const float WallShare = .15f;                                             // losing every wall of a storey counts this much

        public Piece[] pieces = new Piece[0];
        [Tooltip("Seconds between one floor letting go and the next one up.")]
        public float secondsPerFloor = .025f;
        public float dropPush = 1.2f;
        [Tooltip("A storey gives way once this share of its columns is gone (walls count a little). 1 turns this off.")]
        [Range(.05f, 1)] public float storeyFails = 1;
        [Tooltip("Falling debris damages what it lands on.")]
        public bool crushing;
        [Tooltip("How well the frame stands up to that. Higher for buildings with heavier floors.")]
        public float crushResistance = 1;
        [Tooltip("Sideways speed gained per metre of height when one side gives way first. 0 drops everything straight down.")]
        public float leanPerMetre;
        public float maxLean = 9f;

        struct Fall { public float time; public Piece piece; public Vector3 lean, spin; }
        class Storey { public Vector3 middle, lostAt; public float reach; public int columns, walls, columnsLost, wallsLost; public bool failed; }

        public static int TotalBrokenPieces { get; private set; }
        public static int DamagedBuildings { get; private set; }
        public static StructureGraph LastDamaged { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { TotalBrokenPieces = 0; DamagedBuildings = 0; LastDamaged = null; }

        static StructureGraph()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (_, __) => { TotalBrokenPieces = 0; DamagedBuildings = 0; LastDamaged = null; };
        }

        SupportSolver solver;
        readonly List<int> unsupported = new List<int>();
        readonly List<Fall> falling = new List<Fall>();
        readonly SortedDictionary<int, Storey> storeys = new SortedDictionary<int, Storey>();
        bool dirty, everDamaged;

        public int Standing => solver != null ? solver.IntactCount : pieces.Length;

        void Awake() { if (pieces.Length > 0) Init(pieces); }

        public void Init(Piece[] all)
        {
            pieces = all;
            var index = new Dictionary<Piece, int>();
            for (int i = 0; i < pieces.Length; i++)
            {
                var p = pieces[i];
                index[p] = i;
                p.Index = i;
                p.Graph = this;
                if (!storeys.TryGetValue(p.floor, out var s)) storeys[p.floor] = s = new Storey();
                if (p.kind == PieceKind.Column) { s.columns++; s.middle += p.transform.position; } else if (p.kind == PieceKind.Facade) s.walls++;
            }
            foreach (var s in storeys.Values) if (s.columns > 0) s.middle /= s.columns;
            foreach (var p in pieces)
                if (p.kind == PieceKind.Column) storeys[p.floor].reach = Mathf.Max(storeys[p.floor].reach, Vector3.Distance(p.transform.position, storeys[p.floor].middle));
            solver = new SupportSolver(
                pieces.Select(p => System.Array.ConvertAll(p.restsOn, below => index[below])).ToArray(),
                pieces.Select(p => p.minSupport).ToArray(),
                pieces.Select(p => p.anchored).ToArray());
        }

        bool Count(Piece p)
        {
            if (solver == null || !solver.Remove(p.Index)) return false;
            TotalBrokenPieces++;
            if (!everDamaged) { everDamaged = true; DamagedBuildings++; }
            LastDamaged = this;
            return true;
        }

        /// <summary>Keeps the HUD's numbers right on a client. The host decides what falls.</summary>
        internal void CountReplica(Piece p) => Count(p);

        public void OnPieceBroken(Piece p)
        {
            if (!Count(p)) return;                                                // it was already on its way down
            dirty = true;
            if (p.kind == PieceKind.Column)
            {
                storeys[p.floor].columnsLost++;
                storeys[p.floor].lostAt += p.transform.position;
            }
            else if (p.kind == PieceKind.Facade) storeys[p.floor].wallsLost++;
        }

        // The lowest storey that lost too much takes the rest of its columns with it, and so everything above
        void CheckStoreys()
        {
            if (storeyFails >= 1) return;
            foreach (var entry in storeys)
            {
                var s = entry.Value;
                if (s.failed || s.columns == 0) continue;
                float lost = s.columnsLost / (float)s.columns + (s.walls > 0 ? WallShare * s.wallsLost / s.walls : 0);
                if (lost < storeyFails) continue;
                s.failed = true;
                foreach (var p in pieces)
                    if (p && p.floor == entry.Key && p.kind == PieceKind.Column && solver.Remove(p.Index))
                        falling.Add(new Fall { time = Time.time, piece = p });
                return;
            }
        }

        void LateUpdate()
        {
            if (dirty)                                                            // one flood per frame, however many pieces broke
            {
                dirty = false;
                CheckStoreys();
                solver.FindUnsupported(unsupported);
                int lowest = int.MaxValue, highest = int.MinValue;
                foreach (int i in unsupported)
                {
                    lowest = Mathf.Min(lowest, pieces[i].floor);
                    highest = Mathf.Max(highest, pieces[i].floor);
                }
                var settings = DestructionSettings.Current;
                float interval = unsupported.Count == 0 ? 0 : Mathf.Min(secondsPerFloor, settings.propagationLimit / Mathf.Max(1, highest - lowest));
                Vector3 lean = leanPerMetre > 0 && unsupported.Count > 0 ? Lean(lowest) : Vector3.zero;
                float foot = float.MaxValue;
                Vector3 middle = Vector3.zero;
                foreach (int i in unsupported)
                {
                    foot = Mathf.Min(foot, pieces[i].transform.position.y);
                    middle += pieces[i].transform.position / unsupported.Count;
                }
                if (GameAudio.Instance) GameAudio.Instance.Collapse(this, middle, unsupported.Count);
                foreach (int i in unsupported)
                {
                    solver.Remove(i);
                    float delay = (pieces[i].floor - lowest) * interval;
                    float height = pieces[i].transform.position.y - foot;
                    falling.Add(new Fall {
                        time = Time.time + delay, piece = pieces[i],
                        lean = lean * Mathf.Min(maxLean, height * leanPerMetre) * settings.leanMultiplier,
                        spin = Vector3.Cross(Vector3.up, lean) * (.65f * settings.leanMultiplier)
                    });
                }
            }
            if (falling.Count > 0) falling.RemoveAll(LetGo);
        }

        // Toward the side of the storey that lost its columns; nothing when they went evenly all round
        Vector3 Lean(int floor)
        {
            Vector3 best = Vector3.zero;
            for (int f = floor - 1; f <= floor; f++)
            {
                if (!storeys.TryGetValue(f, out var s) || s.columnsLost == 0 || s.reach < .1f) continue;
                Vector3 v = (s.lostAt / s.columnsLost - s.middle) / s.reach;
                v.y = 0;
                if (v.sqrMagnitude > best.sqrMagnitude) best = v;
            }
            return Vector3.ClampMagnitude(best * 1.5f, 1);
        }

        bool LetGo(Fall f)
        {
            if (Time.time < f.time) return false;
            if (f.piece && !f.piece.IsBroken)
            {
                Vector3 outward = f.piece.transform.position - transform.position;
                outward.y = 0;
                f.piece.Break(outward.normalized * (dropPush * Random.Range(.4f, 1f)) + f.lean
                    + Vector3.down * DestructionSettings.Current.downwardSpeed);
                if (f.piece.Body && !f.piece.Body.isKinematic)
                    f.piece.Body.angularVelocity = f.piece.Body.angularVelocity * .25f + f.spin;
            }
            return true;
        }
    }
}
