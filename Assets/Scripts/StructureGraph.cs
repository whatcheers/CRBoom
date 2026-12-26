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
        const int Many = 8;                                                       // pieces coming down at once that count as somebody's doing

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
        [Tooltip("Tips over about its foot, towards the side that was blasted. Off, it only leans.")]
        public bool topples;

        struct Fall { public float time; public Piece piece; public Vector3 lean, spin; public float drop, tips; }
        struct Face { public Vector3 at, side; public float half, tall; }          // a wall as it stood
        struct Strike { public Vector3 side; public float height, weight, time; } // which side a blast came at

        const int MostStrikes = 40;
        const float StrikeFades = 30f;                                            // s until a blast counts for half
        const float Near = 5f, Far = 12f;                                         // m up or down from the storey that gives way: a blast counts in full, or not at all
        const float FacesIt = .3f;
        const float FootSpeed = 4f;                                               // m/s outwards for the storey it stood on
        const float Low = .2f;                                                    // parts below this share of its height go no slower than those at it, so the back clears its own foot
        const float MostLift = 3f;                                                // m/s the far side rises at most as it goes over

        /// <summary>How far past the wall the top of a building this high comes down, with nothing in the way.</summary>
        public static float Throw(float height) => .62f * DestructionSettings.Current.leanMultiplier * height;

        class Storey { public Vector3 middle, lostAt; public float reach, foot = float.MaxValue; public int columns, walls, columnsLost, wallsLost; public bool failed; }

        public static int TotalBrokenPieces { get; private set; }
        public static int DamagedBuildings { get; private set; }
        public static StructureGraph LastDamaged { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { TotalBrokenPieces = 0; DamagedBuildings = 0; LastDamaged = null; Spared = null; }

        static StructureGraph()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (_, __) => { TotalBrokenPieces = 0; DamagedBuildings = 0; LastDamaged = null; };
        }

        SupportSolver solver;
        readonly List<int> unsupported = new List<int>();
        readonly List<Fall> falling = new List<Fall>();
        readonly SortedDictionary<int, Storey> storeys = new SortedDictionary<int, Storey>();
        readonly List<Face> faces = new List<Face>();
        readonly List<Strike> strikes = new List<Strike>();
        bool dirty, everDamaged;

        /// <summary>Set while a rocket fired from inside this building is being applied: the walls it takes do not weaken a storey.</summary>
        internal static StructureGraph Spared;

        /// <summary>What it was split from. Null for the tower, which was never whole.</summary>
        public BreakableBuilding Building { get; internal set; }
        /// <summary>How close this storey is to giving way, from 0 to 1.</summary>
        public float Weakness(int floor) => storeyFails < 1 && storeys.TryGetValue(floor, out var s) && s.columns > 0 ? Mathf.Clamp01(Lost(s) / storeyFails) : 0;
        static float Lost(Storey s) => s.columnsLost / (float)s.columns + (s.walls > 0 ? WallShare * s.wallsLost / s.walls : 0);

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
                if (topples && p.kind == PieceKind.Facade)
                {
                    var size = p.GetComponent<BoxCollider>().size;
                    faces.Add(new Face { at = p.transform.position, side = p.transform.forward, half = size.x / 2, tall = size.y / 2 });
                }
                if (p.kind == PieceKind.Column) { s.columns++; s.middle += p.transform.position; s.foot = Mathf.Min(s.foot, p.transform.position.y - p.GetComponent<BoxCollider>().size.y / 2); } else if (p.kind == PieceKind.Facade) s.walls++;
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
            else if (p.kind == PieceKind.Facade && Spared != this) storeys[p.floor].wallsLost++;
        }

        /// <summary>A blast went off at it: remembers which wall it came at, the nearest of those it could have hit from there.</summary>
        internal void Struck(Vector3 at, float radius, Vector3 way)
        {
            way.y = 0;
            way.Normalize();
            float least = float.MaxValue;
            Vector3 side = Vector3.zero;
            foreach (var f in faces)
            {
                if (way != Vector3.zero && Vector3.Dot(f.side, way) > -FacesIt) continue;
                Vector3 off = at - f.at, along = new Vector3(f.side.z, 0, -f.side.x);
                float x = Mathf.Max(0, Mathf.Abs(Vector3.Dot(off, along)) - f.half), y = Mathf.Max(0, Mathf.Abs(off.y) - f.tall), z = Vector3.Dot(off, f.side);
                float far = x * x + y * y + z * z;
                if (far >= least) continue;
                least = far;
                side = f.side;
            }
            if (side == Vector3.zero) return;
            if (strikes.Count >= MostStrikes) strikes.RemoveAt(0);
            strikes.Add(new Strike { side = side, height = at.y, time = Time.time, weight = Mathf.Max(.3f, 1 - Mathf.Sqrt(least) / radius) * Mathf.Min(1, radius / 7) });
        }

        // The lowest storey that lost too much takes the rest of its columns with it, and so everything above
        Storey CheckStoreys()
        {
            if (storeyFails >= 1) return null;
            foreach (var entry in storeys)
            {
                var s = entry.Value;
                if (s.failed || s.columns == 0) continue;
                if (Lost(s) < storeyFails) continue;
                s.failed = true;
                Vector3 side = topples ? Lean(entry.Key) : Vector3.zero;
                foreach (var p in pieces)
                {
                    if (!p || p.floor != entry.Key) continue;
                    // Its walls down there are crushed too: left standing, those in front would hold it up and those behind be knocked out backwards
                    if ((p.kind == PieceKind.Facade && side != Vector3.zero || p.kind == PieceKind.Column) && solver.Remove(p.Index))
                        falling.Add(new Fall { time = Time.time, piece = p, drop = DestructionSettings.Current.downwardSpeed, tips = side.magnitude, lean = side * FootSpeed });
                }
                return s;
            }
            return null;
        }

        void LateUpdate()
        {
            if (dirty)                                                            // one flood per frame, however many pieces broke
            {
                dirty = false;
                var failed = CheckStoreys();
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
                float foot = float.MaxValue, top = float.MinValue, edge = float.MinValue;
                Vector3 middle = Vector3.zero;
                foreach (int i in unsupported)
                {
                    foot = Mathf.Min(foot, pieces[i].transform.position.y);
                    top = Mathf.Max(top, pieces[i].transform.position.y);
                    edge = Mathf.Max(edge, Vector3.Dot(pieces[i].transform.position, lean));
                    middle += pieces[i].transform.position / unsupported.Count;
                }
                if (GameAudio.Instance) GameAudio.Instance.Collapse(this, middle, unsupported.Count);
                if (unsupported.Count >= Many) CedarRally.Match.Toppled(middle, storeys[lowest].reach);
                // Turning about its foot on the blasted side, fast enough for the top to get as far as Throw says while it falls
                float tips = topples && unsupported.Count >= Many ? lean.magnitude : 0;
                if (failed != null) foot = Mathf.Min(foot, failed.foot);
                float tall = Mathf.Max(3, top - foot);
                Vector3 over = tips > 0 ? lean / tips : Vector3.zero;
                float fast = tips * Throw(tall) / Mathf.Sqrt(2 * tall / -Physics.gravity.y), turn = fast / tall, drop = settings.downwardSpeed * (1 - tips);
                foreach (int i in unsupported)
                {
                    solver.Remove(i);
                    float delay = (pieces[i].floor - lowest) * interval;
                    float height = pieces[i].transform.position.y - foot;
                    if (tips > 0)
                    {
                        float behind = edge / tips - Vector3.Dot(pieces[i].transform.position, over);
                        falling.Add(new Fall {
                            time = Time.time + delay, piece = pieces[i], drop = drop, tips = tips,
                            lean = over * (fast * Mathf.Sqrt(Mathf.Max(Low, height / tall))) + Vector3.up * Mathf.Min(MostLift, turn * behind),
                            spin = Vector3.Cross(Vector3.up, over) * turn
                        });
                        continue;
                    }
                    falling.Add(new Fall {
                        time = Time.time + delay, piece = pieces[i], drop = settings.downwardSpeed,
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
            if (topples && Attacked(floor, out var side)) return side;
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

        // The same from the blasts at that height, which say it more clearly than what they took away: a blast reaches right through
        // a narrow building. 1 long when they all came at one side, 0 when they came evenly from all round.
        bool Attacked(int floor, out Vector3 side)
        {
            side = Vector3.zero;
            if (!storeys.TryGetValue(floor, out var s) || s.columns == 0 && !storeys.TryGetValue(floor - 1, out s) || s.columns == 0) return false;
            float sum = 0;
            foreach (var b in strikes)
            {
                float weight = b.weight * Mathf.InverseLerp(Far, Near, Mathf.Abs(b.height - s.middle.y)) * Mathf.Pow(.5f, (Time.time - b.time) / StrikeFades);
                side += b.side * weight;
                sum += weight;
            }
            if (sum < .05f) { side = Vector3.zero; return false; }
            side *= 1.3f / sum;
            if (s.columnsLost > 0 && s.reach > .1f) side += (s.lostAt / s.columnsLost - s.middle) * (.3f / s.reach);
            side.y = 0;
            side = side.normalized * Mathf.InverseLerp(.2f, .8f, side.magnitude);
            return true;
        }

        bool LetGo(Fall f)
        {
            if (Time.time < f.time || !CedarRally.PlantBlast.MayFall()) return false;
            if (f.piece && !f.piece.IsBroken && !CedarRally.PlantBlast.Lay(f.piece))
            {
                Vector3 outward = f.piece.transform.position - transform.position;
                outward.y = 0;
                f.piece.Break(outward.normalized * (dropPush * (1 - f.tips) * Random.Range(.4f, 1f)) + f.lean
                    + Vector3.down * f.drop);
                if (f.piece.Body && !f.piece.Body.isKinematic)
                    f.piece.Body.angularVelocity = f.piece.Body.angularVelocity * (.25f * (1 - .8f * f.tips)) + f.spin;
            }
            return true;
        }
    }
}
