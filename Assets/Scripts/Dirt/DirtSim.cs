using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace CedarRally
{
/// <summary>Loose soil as grains on the graphics card. Method from webgpu-solids-physics (MIT, see THIRD-PARTY.md). World units are metres; the solver counts in cells and steps.</summary>
public class DirtSim : IDisposable
{
    [Serializable] public struct Soil
    {
        public float density, friction, cohesion, brittleness, healing, viscosity, grip;      // kg/m3, degrees, Pa, -, 1/s, m2/s, share of the friction left while it moves
        public static readonly Soil Dirt = new() { density = 1350, friction = 40, cohesion = 200, brittleness = 4, healing = 0, viscosity = .002f, grip = .95f };
        // A grain keeps its mass when it crumbles. Strength and viscosity vary by layer.
        public static readonly Soil Clay = new() { density = 1350, friction = 46, cohesion = 4700, brittleness = 6, healing = .08f, viscosity = .024f };
        public static readonly Soil Sod = new() { density = 1350, friction = 41, cohesion = 5900, brittleness = 4, healing = 0, viscosity = .01f };
        public static readonly Soil Firm = new() { density = 1350, friction = 44, cohesion = 3000, brittleness = 8, healing = .05f };   // undisturbed ground: stands as a bank until it is cut
    }
    [StructLayout(LayoutKind.Sequential)] public struct Collider
    {
        public Vector3 centre; public float radius; public Quaternion rotation; public Vector3 velocity; public float friction;
        public Vector3 spin; public uint shape; public Vector3 extent; public float belt;
    }
    internal const float TopsoilDepth = .30f, RootDepth = .075f;
    public const int PerCell = 4, MaxColliders = 16, Box = 1, Track = 2;
    const int Rows = 6;
    readonly ComputeBuffer linkWork;
    /// <summary>One square of the world that has soil: 128 x 128 columns. Heights in cells over the origin, a few frames old.</summary>
    public sealed class Page
    {
        public int index, x, z; public float[] floor; public NativeArray<float> tops; public NativeArray<uint> covers; public bool fresh = true, askedTops, askedCover; public int born;
        /// <summary>A new copy of its heights came in.</summary>
        public bool news; internal long laid; internal bool due; internal uint stamp;
        internal bool saving, saved;
        internal long revision, savedRevision, savedEpoch, savedVolume;
    }
    public const int Side = 128, PageSize = Side * Side, ActiveMost = 64;
    readonly Page[] pageOf; readonly Page[] slots; readonly Stack<int> free = new(); readonly uint[] table, squares; readonly List<Page> open = new(); bool tableNew = true; long laid;
    /// <summary>Every square with soil.</summary>
    public IReadOnlyList<Page> Open => open; public int RoomLeft => free.Count; public int FreeCount => free.Count; public int Pages => slots.Length - 1;
    /// <summary>m3 of soil in the squares that are open, as they were laid.</summary>
    public double Laid => (laid + spawnedRubble) * (double)GrainVolume;
    /// <summary>m: soil lower than this stays ground until the machine gets near it.</summary>
    public float level = float.MinValue; readonly float edge;
    public readonly Vector2Int world; public readonly Vector3Int window; public readonly Vector3 origin; public readonly float cell, step; public readonly int capacity;
    public int substepsDone;
    public Vector3 focus; public float near = 6, far = 7.6f;                             // m: closer than near the ground is made of grains, past far it is not
    /// <summary>There is a machine to make grains for.</summary>
    public bool machine = true;
    public float GrainVolume => cell * cell * cell / PerCell;
    public ComputeBuffer Grains => grains;
    public ComputeBuffer Visible => visible;
    public ComputeBuffer DrawArgs => drawArgs;
    public ComputeBuffer Tops => topBuffer;
    public ComputeBuffer Cover => cover;
    public ComputeBuffer Table => pagesBuffer; public ComputeBuffer Squares => squaresBuffer; public Vector4 GrainBase => new(corner.x * 4, corner.z * 4, window.x * 4, window.z * 4);
    readonly ComputeBuffer stirNow, stir;
    /// <summary>0 to 1 per column of the window: how much the dirt on top is moving.</summary>
    public ComputeBuffer StirMap => stir;
    /// <summary>The inside of a bucket, in metres, moving like a collider. What lies in it is carried: it does not count as ground.</summary>
    public bool holding; public Collider hold; readonly ComputeBuffer stats = Filled(4, 0u); bool askedStats;
    /// <summary>m3 in the bucket a few frames ago.</summary>
    public float Carried { get; private set; }
    (Vector3 at, Quaternion turn) held;
    public (Vector4, Vector4, Vector4) HoldBox => (new Vector4(held.at.x, held.at.y, held.at.z, holding ? 1 : 0), new Vector4(held.turn.x, held.turn.y, held.turn.z, held.turn.w), hold.extent);
    void SetHold(Vector3 from, float seconds)
    {
        var spin = hold.spin * seconds; float angle = spin.magnitude; held = (hold.centre + hold.velocity * seconds, angle > 1e-6f ? Quaternion.AngleAxis(angle * Mathf.Rad2Deg, spin / angle) * hold.rotation : hold.rotation);
        var at = (held.at - from) / cell; var q = held.turn; bool on = holding && machine;
        cmd.SetComputeVectorParam(cs, "_HoldAt", new Vector4(at.x, at.y, at.z, on ? 1 : 0)); cmd.SetComputeVectorParam(cs, "_HoldTurn", new Vector4(q.x, q.y, q.z, q.w)); cmd.SetComputeVectorParam(cs, "_HoldExtent", hold.extent / cell);
    }
    public readonly Collider[] colliders = new Collider[MaxColliders]; public int colliderCount;
    public readonly Soil[] soils;
    readonly ComputeShader cs; readonly CommandBuffer cmd = new() { name = "Dirt" };
    ComputeBuffer grains, spare; readonly ComputeBuffer runs, timers, states, blockList, groupList, args, sums, grid, floorBuffer, colliderBuffer, reactions, live, bed, counts, weights, topBuffer, cover, change, visible, drawArgs, liveArgs, pagesBuffer, squaresBuffer, activeBuffer, nearBuffer, asked, wants, touched, landed, stamps, landedArgs;
    readonly int[] reactionCopy = new int[MaxColliders * 6]; bool askedReactions, askedWants, askedStamps, disposed, weighed; uint[] stampsKnown; int reactionSteps = 1; uint wantsRead;
    int reactionEpoch, reactionCount;
    internal int ReactionEpoch => reactionEpoch;
    double reactionTime;
    Vector3 reactionOrigin;
    Collider[] reactionPose;
    public void ForgetReactions() { reactionEpoch++; reactionCount = 0; }
    readonly List<ComputeBuffer> levels = new(); readonly Dictionary<string, int> kernels = new();
    readonly float stiffness; float owed; int frame;
    public int sortEvery = 12;
    float sinceSurvey;
    /// <summary>Squares that dirt is about to reach, x + z * world.x. The game opens them.</summary>
    public readonly Queue<int> Wanted = new();
    /// <summary>Squares that are worked out this frame.</summary>
    public readonly List<Page> Active = new(); readonly uint[] activeIds = new uint[ActiveMost]; readonly Dictionary<Page, float> stirred = new(); int turnTops, next;
    // ---- thrown and sliding dirt ----
    public const int FlyRoom = 400000, CrumbMost = 96; ComputeBuffer flying = new(FlyRoom, 36), landing = new(FlyRoom, 36); readonly ComputeBuffer events = new(FlyRoom, 40), aloft = Filled(7, 0u), flyArgs = new(8, 4, ComputeBufferType.Raw | ComputeBufferType.IndirectArguments);
    readonly ComputeBuffer crumbs = new(CrumbMost * PageSize * 3 / 2, 4), crumbArgs = new(4, 4, ComputeBufferType.Raw | ComputeBufferType.IndirectArguments);
    /// <summary>Lumps that dress settled loose dirt: column, and which of its lumps in the top 6 bits.</summary>
    public ComputeBuffer Crumbs => crumbs; public ComputeBuffer CrumbArgs => crumbArgs;
    struct Charge { public Vector3 at; public float size; } readonly Queue<Charge> charges = new(); float restless; int blasts, turn;
    [StructLayout(LayoutKind.Sequential)] struct RubbleBurst { public Vector3 center; public float spread; public Vector3 extent; public uint count; public Vector3 velocity; public uint kind; }
    // Only promise debris slots confirmed free by the existing page-request readback.
    int flightFree = FlyRoom, flightEpoch;
    long requested, queued;
    public (long requested, long accepted, long rejected, long air, long deposited, long escaped) Masonry()
    {
        var d = new uint[7]; aloft.GetData(d);
        return (requested, d[3], requested - d[3], (long)d[3] - d[4] - d[5], d[4], d[5]);
    }
    const int BurstMax = 64; readonly ComputeBuffer burstBuffer = new(BurstMax, 48); readonly List<RubbleBurst> bursts = new(); int burstSeed; long spawnedRubble;
    public ComputeBuffer Flying => flying; public ComputeBuffer FlyArgs => flyArgs; public const int FlyDrawAt = 16;
    /// <summary>Some squares are still being worked out.</summary>
    public bool Busy => Restless || stirred.Count > 0;
    /// <summary>Dirt is in the air or still sliding.</summary>
    public bool Restless => restless > 0 || charges.Count > 0 || bursts.Count > 0;
    /// <summary>Throws dirt out of a bowl. Size 1 is one C4: 2 m across the bowl's half in firm ground, over 3 m in loose dirt.</summary>
    public void Blast(Vector3 world, float size) { charges.Enqueue(new Charge { at = (world - origin) / cell, size = size }); restless = Mathf.Max(restless, 12); }
    /// <summary>Packs masonry RGB444 + rubble flag into the unused bits of _Cover / Flying.kind.</summary>
    public static uint PackRubbleKind(Color c)
    {
        uint r4 = (uint)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(c.r, 0.12f, 0.92f) * 15f), 0, 15);
        uint g4 = (uint)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(c.g, 0.12f, 0.92f) * 15f), 0, 15);
        uint b4 = (uint)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(c.b, 0.12f, 0.92f) * 15f), 0, 15);
        return 32u | (r4 << 16) | (g4 << 20) | (b4 << 26);
    }
    /// <summary>Spawns a burst of building masonry rubble grains directly on the GPU.</summary>
    public int SpawnRubble(Vector3 worldCenter, Vector3 halfExtents, Vector3 worldVelocity, float spread, Color color, int count)
    {
        if (count <= 0) return 0;
        count = Mathf.Clamp(count, 16, 480);
        requested += count;
        if (!Has(worldCenter) || bursts.Count >= BurstMax || count > flightFree) return 0;
        flightFree -= count; queued += count;
        bursts.Add(new RubbleBurst { center = (worldCenter - origin) / cell, spread = spread / cell, extent = Vector3.Max(halfExtents / cell, Vector3.one * 0.5f), count = (uint)count, velocity = worldVelocity / cell, kind = PackRubbleKind(color) });
        restless = Mathf.Max(restless, 12);
        return count;
    }
    /// <summary>Lets settled dirt slide for this many seconds.</summary>
    public void Loosen(float seconds) => restless = Mathf.Max(restless, seconds);
    void ThrowAndSlide(float seconds)
    {
        if (bursts.Count > 0)
        {
            int bc = bursts.Count;
            cmd.SetBufferData(burstBuffer, bursts, 0, 0, bc);
            cmd.SetComputeIntParam(cs, "_BurstCount", bc);
            cmd.SetComputeIntParam(cs, "_BurstSeed", ++burstSeed);
            int sk = Bind("SpawnRubble", new[] { ("_Bursts", burstBuffer), ("_Flying", flying), ("_Aloft", aloft) });
            cmd.DispatchCompute(cs, sk, bc, 1, 1);
            bursts.Clear();
        }
        for (int k = 0; k < 4 && charges.Count > 0; k++)
        {
            flightEpoch++; flightFree = 0;
            var c = charges.Dequeue(); float r = c.size / cell; var bowl = new Vector4(3.4f * r, 2.1f * r, 2.1f * r, 1.15f * r); int reach = Mathf.CeilToInt(bowl.x * 1.15f) + 1;
            int x0 = (int)c.at.x - reach, z0 = (int)c.at.z - reach, x1 = (int)c.at.x + reach, z1 = (int)c.at.z + reach;
            cmd.SetComputeIntParams(cs, "_Span", x0, z0, x1 - x0, z1 - z0); cmd.SetComputeVectorParam(cs, "_Blast", c.at); cmd.SetComputeVectorParam(cs, "_Bowl", bowl); cmd.SetComputeFloatParam(cs, "_BlastSpeed", 20 * Mathf.Sqrt(c.size) / cell); cmd.SetComputeIntParam(cs, "_BlastSeed", ++blasts);
            Run("BlastColumns", (x1 - x0) * (z1 - z0), ("_Flying", flying), ("_Aloft", aloft), ("_Counts", counts), ("_Floor", floorBuffer), ("_Cover", cover), ("_Bed", bed), ("_Tops", topBuffer));
            RunLive("BlastGrains", ("_Live", live), ("_Grains", grains), ("_Flying", flying), ("_Aloft", aloft), ("_Timers", timers));
        }
        cmd.SetComputeFloatParam(cs, "_Seconds", seconds); Run("FlyArgs", 1, ("_Aloft", aloft), ("_FlyArgs", flyArgs));
        cmd.DispatchCompute(cs, Bind("IntegrateFlight", new[] { ("_FlyingIn", flying), ("_Events", events), ("_FlightCount", aloft), ("_Asked", asked), ("_Wants", wants) }), flyArgs, 0);
        cmd.DispatchCompute(cs, Bind("ClassifyLanding", new[] { ("_Events", events), ("_FlightCount", aloft), ("_Surface", topBuffer), ("_TerrainState", change) }), flyArgs, 0);
        cmd.DispatchCompute(cs, Bind("DepositLanding", new[] { ("_EventsIn", events), ("_FlyingOut", landing), ("_Aloft", aloft), ("_Counts", counts), ("_Grains", grains), ("_Live", live), ("_Timers", timers), ("_Touched", touched), ("_Cover", cover) }), flyArgs, 0);
        Run("CountFlying", 1, ("_Wants", wants), ("_Aloft", aloft), ("_FlyArgs", flyArgs)); (flying, landing) = (landing, flying); Run("LiveGroups", 1, ("_Live", live), ("_LiveArgs", liveArgs));
        Run("RefreshFloors", spanned, ("_Change", change), ("_Counts", counts), ("_Floor", floorBuffer), ("_Bed", bed));
        // Fast at first, then it only has to come to rest
        for (int k = 0; k < (restless > 8 ? 4 : 2); k++)
        {
            cmd.SetComputeIntParam(cs, "_Turn", turn = (turn + 3) & 7);
            Run("Slump", spanned, ("_Touched", touched), ("_Change", change), ("_Counts", counts), ("_Floor", floorBuffer), ("_Cover", cover), ("_Bed", bed)); Run("RefreshFloors", spanned, ("_Change", change), ("_Counts", counts), ("_Floor", floorBuffer), ("_Bed", bed));
        }
        restless -= seconds;
        // Squares that dirt came down on, wherever they are
        Run("ClearLanded", 1, ("_LandedArgs", landedArgs)); Run("ListLanded", slots.Length, ("_Touched", touched), ("_Landed", landed), ("_Stamps", stamps), ("_LandedArgs", landedArgs));
        int r2 = Bind("RefreshFloors", new[] { ("_Change", change), ("_Counts", counts), ("_Floor", floorBuffer), ("_Bed", bed) }); cmd.SetComputeBufferParam(cs, r2, "_Active", landed); cmd.DispatchCompute(cs, r2, landedArgs, 0);
    }
    /// <summary>m3 in the air, and m3 that came down outside the site. Waits for the graphics card.</summary>
    public (double air, double gone) Thrown() { var d = new uint[4]; aloft.GetData(d); spawnedRubble = d[3]; return (d[0] * GrainVolume, d[2] * GrainVolume); }

    /// <summary>The world in squares, the window of the grains in blocks of 4 cells, and how many squares can be open at once.</summary>
    public DirtSim(Vector3 origin, Vector2Int world, Vector3Int window, int pages, float cell, int capacity, float pileHeight, float firmness, Soil[] soils)
    {
        this.window = window; edge = window.x * 2 * cell - 1.6f; this.world = world;
        this.origin = origin; this.cell = cell; this.soils = soils; this.capacity = (capacity + 63) / 64 * 64;
        pageOf = new Page[world.x * world.y]; table = new uint[pageOf.Length]; slots = new Page[pages + 1]; squares = new uint[pages + 1]; for (int i = pages; i > 0; i--) free.Push(i);
        const float margin = .5f;
        step = margin * cell / (2.5f * Mathf.Sqrt(9.81f * pileHeight * firmness)); stiffness = margin * margin;
        cs = UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("Dirt/DirtSim"));
        foreach (var k in new[] { "CountCells", "SumRuns", "SpreadRuns", "PlaceGrains", "LinkGrains", "PullLinks", "CalmBlocks", "WakeBlocks", "StateBlocks", "ClearLists", "ListBlocks", "ListGroups", "GrainsToGrid", "UpdateGrid", "GridToGrains", "MoveColliders", "ClearReactions", "SetLive", "LiveGroups", "ListVisible", "ClearVisible", "ListCrumbs", "ClearRuns", "ClearWeights", "WeighGrains", "TopColumns", "SurveyColumns", "TakeGrains", "TurnColumns", "BlastColumns", "BlastGrains", "SpawnRubble", "FlyArgs", "IntegrateFlight", "ClassifyLanding", "DepositLanding", "CountFlying", "Slump", "RefreshFloors", "ShiftGrains", "ListLanded", "ClearLanded", "StirGrains", "SettleStir" }) kernels[k] = cs.FindKernel(k);
        int nb = window.x * window.y * window.z, nodes = nb * 64;
        if (this.capacity > 1 << 21) throw new ArgumentOutOfRangeException(nameof(capacity), "Clod links use 21-bit grain indices.");
        linkWork = new ComputeBuffer(this.capacity * 5, 4);
        grains = new ComputeBuffer(this.capacity * Rows, 16); spare = new ComputeBuffer(this.capacity * Rows, 16);
        for (int n = nodes; ; n = (n + 63) / 64) { levels.Add(new ComputeBuffer(Mathf.Max(n, 4), 4)); if (n == 1) break; }
        runs = levels[0];
        timers = Filled(nb, 30u); states = Filled(nb, 0u); blockList = new ComputeBuffer(nb, 4); groupList = new ComputeBuffer(this.capacity / 64, 4);
        args = new ComputeBuffer(6, 4, ComputeBufferType.Raw | ComputeBufferType.IndirectArguments);
        sums = Filled(nodes * 4, 0u); grid = new ComputeBuffer(nodes, 16);
        colliderBuffer = new ComputeBuffer(MaxColliders, Marshal.SizeOf<Collider>()); reactions = Filled(MaxColliders * 6, 0u); live = Filled(1, 0u); liveArgs = new ComputeBuffer(3, 4, ComputeBufferType.Raw | ComputeBufferType.IndirectArguments); liveArgs.SetData(new uint[] { 0, 1, 1 }); visible = new ComputeBuffer(this.capacity, 4); drawArgs = new ComputeBuffer(4, 4, ComputeBufferType.Raw | ComputeBufferType.IndirectArguments);
        int columns = slots.Length * PageSize; bed = new ComputeBuffer(columns, 4); counts = new ComputeBuffer(columns, 4); floorBuffer = new ComputeBuffer(columns, 4); topBuffer = new ComputeBuffer(columns, 4); cover = new ComputeBuffer(columns, 4); change = Filled(slots.Length * 1024, 0u); weights = Filled(window.x * window.z * 64, 0u); stirNow = Filled(window.x * window.z * 16, 0u); stir = Filled(window.x * window.z * 16, 0u);
        pagesBuffer = new ComputeBuffer(table.Length, 4); squaresBuffer = new ComputeBuffer(squares.Length, 4); activeBuffer = Filled(ActiveMost, 0u); nearBuffer = Filled(CrumbMost, 0u); asked = Filled(table.Length, 0u); wants = Filled(1025, 0u);
        touched = Filled(slots.Length, 0u); stamps = Filled(slots.Length, 0u); stampsKnown = new uint[slots.Length]; landed = Filled(256, 0u); landedArgs = new ComputeBuffer(3, 4, ComputeBufferType.Raw | ComputeBufferType.IndirectArguments); cs.SetInt("_PageCount", slots.Length);
        // Page 0 is where there is no soil: a wall for grains, a bottomless pit for what flies
        var none = new float[PageSize]; Array.Fill(none, 1e6f); floorBuffer.SetData(none); bed.SetData(none); Array.Fill(none, -1e6f); topBuffer.SetData(none); counts.SetData(new uint[PageSize]); cover.SetData(new uint[PageSize]);
        crumbArgs.SetData(new uint[4]); drawArgs.SetData(new uint[4]); flyArgs.SetData(new uint[8]);

        cs.SetInts("_World", world.x, world.y); cs.SetFloat("_Bottom", -20 / cell); cs.SetInts("_Window", window.x, window.y, window.z); cs.SetInt("_Capacity", this.capacity); cs.SetFloat("_Step", step); cs.SetFloat("_CellSize", cell); cs.SetInt("_FlyRoom", FlyRoom); cs.SetVector("_Lie", new Vector4(.72f, 2.4f));
        cs.SetVector("_Gravity", new Vector3(0, -9.81f * step * step / cell, 0)); cs.SetFloat("_Stiffness", stiffness);
        cs.SetFloat("_Settling", 1 - Mathf.Exp(-step / .15f)); cs.SetFloat("_SleepSpeed", .02f * step / cell); cs.SetInt("_SleepDelay", 20);
        Vector4[] a = new Vector4[4], b = new Vector4[4];
        for (int i = 0; i < soils.Length; i++)
        {
            var s = soils[i]; float sine = Mathf.Sin(s.friction * Mathf.Deg2Rad), bulk = 5f / 9 * stiffness, tan = Mathf.Max(Mathf.Tan(s.friction * Mathf.Deg2Rad), .1f);
            a[i] = new Vector4(s.density / 1000, Mathf.Sqrt(2) * sine * 5 / 6, Mathf.Min(s.cohesion / s.density * step * step / cell / cell / tan / bulk, .4f), s.brittleness);
            b[i] = new Vector4(1 - Mathf.Exp(-s.healing * step), Mathf.Min(s.viscosity * step / cell / cell, .1f), .55f, s.grip);
        }
        cs.SetInt("_BelowRoots", BelowRoots(cell));
        cs.SetVectorArray("_SoilA", a); cs.SetVectorArray("_SoilB", b);
    }
    static ComputeBuffer Filled(int n, uint v) { var b = new ComputeBuffer(n, 4); var d = new uint[n]; if (v != 0) Array.Fill(d, v); b.SetData(d); return b; }

    internal static int BelowRoots(float cell) => Mathf.RoundToInt((TopsoilDepth - RootDepth) * PerCell / cell);
    public Page At(int x, int z) => x < 0 || z < 0 || x >= world.x || z >= world.y ? null : pageOf[x + z * world.x];
    public Vector2Int SquareOf(Vector3 p) => new(Mathf.FloorToInt((p.x - origin.x) / cell / Side), Mathf.FloorToInt((p.z - origin.z) / cell / Side));
    readonly float[] topsUp = new float[PageSize], bedUp = new float[PageSize]; readonly uint[] countsUp = new uint[PageSize], coverUp = new uint[PageSize]; static readonly uint[] still = new uint[1024];
    /// <summary>Lays soil in a square. For each column: height of the ground in metres over the origin; 0 hard, 1 to 3 which lawn, 128 more if it cannot be dug; and metres of loose dirt on top.</summary>
    public Page Lay(int x, int z, float[] ground, byte[] kind, int[] thickness, float[] loose = null, int[] cut = null)
    {
        if (At(x, z) != null || free.Count == 0) return null;
        int at = free.Pop(); var p = new Page { index = at, x = x, z = z, floor = new float[PageSize], born = Time.frameCount, tops = new NativeArray<float>(PageSize, Allocator.Persistent, NativeArrayOptions.UninitializedMemory), covers = new NativeArray<uint>(PageSize, Allocator.Persistent, NativeArrayOptions.UninitializedMemory) };
        int topsoil = Mathf.RoundToInt(TopsoilDepth / cell * PerCell);
        int roots = BelowRoots(cell);
        for (int i = 0; i < PageSize; i++)
        {
            bool dug = kind[i] is > 0 and < 128;
            int total = dug ? thickness[i] : 0, removed = dug && cut != null ? cut[i] : 0;
            int soil = total - removed, sod = Math.Max(0, Math.Min(topsoil,total) - removed);
            float low = ground[i] / cell - total / (float)PerCell;
            int over = loose != null && removed == 0 ? Mathf.RoundToInt(loose[i] / cell * PerCell) : 0;
            int k = kind[i] & 127;
            bedUp[i] = low;
            p.floor[i] = low * cell;
            countsUp[i] = (uint)over | (uint)(soil-sod) << 12 | (uint)sod << 25;
            topsUp[i] = low + (soil+over) / (float)PerCell;
            p.laid += over + soil;
            uint surface = over > 0 ? 4u | (uint)Mathf.Min(over,255) << 8 :
                k > 0 && (!dug || (removed == 0 && sod > roots)) ? 2u : 0;
            coverUp[i] = surface | (dug ? sod > 0 ? 16u : soil == 0 ? 0x40000000u : 0u : 64u)
                | (kind[i] > 128 ? 128u : 0) | (k > 0 ? (uint)(k-1) << 24 : 0) | (!dug && over == 0 ? 8u : 0);
        }
        touched.SetData(zero, 0, at, 1);
        int first = at * PageSize; bed.SetData(bedUp, 0, first, PageSize); floorBuffer.SetData(topsUp, 0, first, PageSize); topBuffer.SetData(topsUp, 0, first, PageSize); counts.SetData(countsUp, 0, first, PageSize); cover.SetData(coverUp, 0, first, PageSize); change.SetData(still, 0, at * 1024, 1024);
        p.tops.CopyFrom(topsUp); p.covers.CopyFrom(coverUp); laid += p.laid;
        slots[at] = p; pageOf[x + z * world.x] = p; table[x + z * world.x] = (uint)at; squares[at] = (uint)(x | z << 16); open.Add(p); tableNews.Add(x + z * world.x); p.stamp = stampsKnown[at]; return p;
    }
    // Flight and slumping can write outside Active. Invalidate every outstanding copy
    // for such a pass, but only the affected squares for ordinary machine work.
    long archiveEpoch;
    bool settle;
    public bool CanArchive(Page p)
    {
        if (disposed || p == null || At(p.x, p.z) != p || p.saving || p.askedTops || p.askedCover ||
            p.due || p.stamp != stampsKnown[p.index] || Stirred(p) || Restless || flightFree != FlyRoom) return false;
        // A parked machine keeps its grain window even when machine is false.
        return !placed || (p.x + 1) * Side <= corner.x * 4 || p.x * Side >= (corner.x + window.x) * 4 ||
                          (p.z + 1) * Side <= corner.z * 4 || p.z * Side >= (corner.z + window.z) * 4;
    }
    bool Current(Page p) => p.saved && p.savedRevision == p.revision && p.savedEpoch == archiveEpoch;
    public bool SnapshotValid(Page p) => CanArchive(p) && Current(p);

    static int Amount(uint v) => (int)((v & 4095) + ((v >> 12) & 8191) + (v >> 25));

    /// <summary>False means no callback. Recheck SnapshotValid after writing, before eviction.</summary>
    public bool TrySnapshot(Page p, Action<uint[], uint[]> done)
    {
        if (done == null || !CanArchive(p)) return false;
        p.saving = true;
        p.saved = false;
        long revision = p.revision, epoch = archiveEpoch;
        int remaining = 2, offset = p.index * PageSize * 4;
        uint[] packed = null, surface = null;
        void Finish()
        {
            if (--remaining != 0) return;
            p.saving = false;
            if (packed == null || surface == null || !CanArchive(p) || revision != p.revision || epoch != archiveEpoch)
            {
                done(null, null);
                return;
            }
            p.savedVolume = 0;
            foreach (uint v in packed) p.savedVolume += Amount(v);
            p.savedRevision = revision;
            p.savedEpoch = epoch;
            p.saved = true;
            done(packed, surface);
        }
        AsyncGPUReadback.Request(counts, PageSize * 4, offset, q =>
        {
            if (!q.hasError) packed = q.GetData<uint>().ToArray();
            Finish();
        });
        AsyncGPUReadback.Request(cover, PageSize * 4, offset, q =>
        {
            if (!q.hasError) surface = q.GetData<uint>().ToArray();
            Finish();
        });
        return true;
    }

    /// <summary>Apply immediately after Lay on the same terrain, before any solver work.</summary>
    public void Restore(Page p, uint[] counts, uint[] covers)
    {
        if (disposed || p == null || At(p.x, p.z) != p || counts?.Length != PageSize || covers?.Length != PageSize)
            throw new ArgumentException("Invalid soil page or snapshot");
        p.revision++;
        long total = 0;
        for (int i = 0; i < PageSize; ++i)
        {
            int n = Amount(counts[i]);
            total += n;
            topsUp[i] = p.floor[i] / cell + n / (float)PerCell;
        }
        int first = p.index * PageSize;
        this.counts.SetData(counts, 0, first, PageSize);
        cover.SetData(covers, 0, first, PageSize);
        floorBuffer.SetData(topsUp, 0, first, PageSize);
        topBuffer.SetData(topsUp, 0, first, PageSize);
        p.tops.CopyFrom(topsUp);
        p.covers.CopyFrom(covers);
        laid += total - p.laid;
        p.laid = total;
    }

    /// <summary>For shutdown after flight has ended. Use the teleport conversion without opening another window.</summary>
    public void SettleWindow()
    {
        machine = false;
        if (!placed) return;
        settle = machine = true;
        try { Advance(step); }
        finally { settle = machine = false; }
    }

    static readonly uint[] zero = new uint[1];
    /// <summary>Gives a square's memory back. Only for unchanged squares or a validated archive.</summary>
    public void Free(Page p)
    {
        int at = p.x + p.z * world.x; if (pageOf[at] != p) return; pageOf[at] = null; table[at] = 0; asked.SetData(zero, 0, at, 1); slots[p.index] = null; free.Push(p.index); open.Remove(p); stirred.Remove(p); Active.Remove(p); laid -= Current(p) ? p.savedVolume : p.laid; tableNews.Add(at); Drop(p);
    }
    static void Drop(Page p) { p.tops.Dispose(); p.covers.Dispose(); }
    /// <summary>No soil anywhere, nothing in the air.</summary>
    public void Clear()
    {
        archiveEpoch++; AsyncGPUReadback.WaitAllRequests(); foreach (var p in open) { p.tops.Dispose(); p.covers.Dispose(); slots[p.index] = null; free.Push(p.index); }
        open.Clear(); stirred.Clear(); Active.Clear(); Array.Clear(pageOf, 0, pageOf.Length); Array.Clear(table, 0, table.Length); laid = 0; tableNew = true; Wanted.Clear(); wantsRead = 0;
        weighed = stillListed = false; touched.SetData(new uint[touched.count]); asked.SetData(new uint[asked.count]); wants.SetData(new uint[1025]); live.SetData(new uint[1]); weights.SetData(new uint[weights.count]); stirNow.SetData(new uint[stirNow.count]); stir.SetData(new uint[stir.count]); timers.SetData(new uint[timers.count]); sums.SetData(new uint[sums.count]); aloft.SetData(new uint[7]); flyArgs.SetData(new uint[8]); crumbArgs.SetData(new uint[4]); drawArgs.SetData(new uint[4]);
        ForgetReactions();
        frame = 0; owed = 0; placed = false; charges.Clear(); bursts.Clear(); spawnedRubble = requested = queued = 0; flightEpoch++; flightFree = FlyRoom; restless = 0; Array.Clear(reactionCopy, 0, reactionCopy.Length);
    }
    /// <summary>Keeps a square in the works for this many seconds.</summary>
    public void Stir(Page p, float seconds) { stirred[p] = Mathf.Max(stirred.TryGetValue(p, out float s) ? s : 0, seconds); }
    public bool Stirred(Page p) => stirred.ContainsKey(p);
    readonly List<Page> calm = new();
    void PickActive(float seconds)
    {
        Active.Clear(); if (machine) for (int z = corner.z * 4 / Side; z <= (corner.z * 4 + window.z * 4 - 1) / Side; z++) for (int x = corner.x * 4 / Side; x <= (corner.x * 4 + window.x * 4 - 1) / Side; x++) if (At(x, z) is { } p) Active.Add(p);
        for (int i = open.Count - 1; i >= 0 && Active.Count < ActiveMost; i--) if (stirred.ContainsKey(open[i]) && !Active.Contains(open[i])) Active.Add(open[i]);       // the newest first
        calm.Clear(); foreach (var p in Active) if (stirred.TryGetValue(p, out float left)) { if (left <= seconds) calm.Add(p); else stirred[p] = left - seconds; } foreach (var p in calm) stirred.Remove(p);
        for (int i = 0; i < Active.Count; i++) activeIds[i] = (uint)Active[i].index; cmd.SetBufferData(activeBuffer, activeIds, 0, 0, Mathf.Max(Active.Count, 1)); spanned = Active.Count * PageSize;
    }
    public void SendTableNow() => SendTable();
    readonly List<int> tableNews = new();         // the table covers the whole map: send only what is new
    void SendTable()
    {
        if (!tableNew && tableNews.Count == 0) return; if (tableNew || tableNews.Count > 64) pagesBuffer.SetData(table); else foreach (int i in tableNews) pagesBuffer.SetData(table, i, i, 1);
        tableNew = false; tableNews.Clear(); squaresBuffer.SetData(squares);
    }

    void Run(string kernel, int items, params (string, ComputeBuffer)[] with) { if (items <= 0) return; int k = Bind(kernel, with); cmd.DispatchCompute(cs, k, (items + 63) / 64, 1, 1); }
    void RunLive(string kernel, params (string, ComputeBuffer)[] with) { int k = Bind(kernel, with); cmd.DispatchCompute(cs, k, liveArgs, 0); }
    /// <summary>Low corner of the grains' window, in blocks.</summary>
    Vector3Int corner; int spanned; bool placed;
    int Bind(string kernel, (string, ComputeBuffer)[] with) { int k = kernels[kernel]; cmd.SetComputeBufferParam(cs, k, "_Pages", pagesBuffer); cmd.SetComputeBufferParam(cs, k, "_Squares", squaresBuffer); cmd.SetComputeBufferParam(cs, k, "_Active", activeBuffer); foreach (var (n, b) in with) cmd.SetComputeBufferParam(cs, k, n, b); return k; }

    readonly bool auditBalances = Array.Exists(Environment.GetCommandLineArgs(), a => a == "-dirtAudit");
    bool auditedShift, auditedConversion, auditedLeave;
    void SnapshotBalance(string phase)
    {
        Graphics.ExecuteCommandBuffer(cmd); cmd.Clear();
        var totals = new uint[7]; aloft.GetData(totals);
        long stored = 0; var packed = new uint[PageSize];
        foreach (var page in open)
        {
            counts.GetData(packed, 0, page.index * PageSize, PageSize);
            foreach (uint v in packed) stored += Amount(v);
        }
        int active = Positions().Length;
        long delta = stored + active + totals[0] + totals[2] - laid - totals[3];
        Debug.Log($"[dirtAudit] {phase} frame={frame} corner={corner} laid={laid} stored={stored} active={active} air={totals[0]} escaped={totals[2]} spawned={totals[3]} rubbleDeposited={totals[4]} rubbleEscaped={totals[5]} deposited={totals[6]} deltaGrains={delta} deltaM3={delta * (double)GrainVolume:F6}");
    }

    void Sort()
    {
        int n = runs.count;
        for (int i = 0; i < levels.Count; i++) { cmd.SetComputeIntParam(cs, "_RunLength", levels[i].count); int k = Bind("ClearRuns", new[] { ("_Runs", levels[i]) }); cmd.DispatchCompute(cs, k, (levels[i].count + 255) / 256, 1, 1); }
        Run("LiveGroups", 1, ("_Live", live), ("_LiveArgs", liveArgs)); RunLive("CountCells", ("_Live", live), ("_GrainsIn", grains), ("_Runs", runs));
        for (int i = 0; i + 1 < levels.Count; i++, n = (n + 63) / 64) { cmd.SetComputeIntParam(cs, "_RunLength", n); Run("SumRuns", (n + 63) / 64, ("_Runs", levels[i]), ("_RunSums", levels[i + 1])); }
        for (int i = levels.Count - 3; i >= 0; i--)
        {
            n = runs.count; for (int j = 0; j < i; j++) n = (n + 63) / 64;
            cmd.SetComputeIntParam(cs, "_RunLength", n); Run("SpreadRuns", (n + 63) / 64, ("_Runs", levels[i]), ("_RunSums", levels[i + 1]));
        }
        RunLive("PlaceGrains", ("_Live", live), ("_GrainsIn", grains), ("_GrainsOut", spare), ("_Runs", runs), ("_LinkWork", linkWork));
        (grains, spare) = (spare, grains);
        Run("SetLive", 1, ("_Live", live), ("_RunSums", levels[^1])); Run("LiveGroups", 1, ("_Live", live), ("_LiveArgs", liveArgs));
        RunLive("LinkGrains", ("_Live", live), ("_Grains", grains), ("_Runs", runs), ("_LinkWork", linkWork));
    }

    /// <summary>Colliders are in metres and seconds from the origin's corner, world axes.</summary>
    public int Advance(float seconds, int most = 12)
    {
        owed += seconds; int n = Mathf.Min((int)(owed / step), most); owed = Mathf.Min(owed - n * step, step);
        if (n == 0) return 0;
        cmd.Clear(); SendTable();
        // The window follows the machine. If it was set down somewhere else, all grains become ground first
        // Survey often enough that driving at top speed never looks like a teleport.
        sinceSurvey += seconds;
        bool survey = machine && (settle || frame % sortEvery == 0 || sinceSurvey >= .16f || !placed);
        frame++;
        bool leave = false; var goal = corner;
        if (survey)
        {
            sinceSurvey = 0;
            int Low(float at, int size, int all) => Mathf.Clamp(Mathf.RoundToInt(at / cell / 4 - size / 2f), 0, all - size);
            goal = new Vector3Int(Low(focus.x - origin.x, window.x, world.x * Side / 4), Mathf.Max(Mathf.RoundToInt((focus.y - origin.y) / cell / 4 - window.y * .45f), 0), Low(focus.z - origin.z, window.z, world.y * Side / 4));
            if (!placed || goal != corner) ForgetReactions();
            if (!placed) { corner = goal; placed = true; }
            int far_ = holding ? 14 : 3;                                                  // a bucket swings at 10 m/s
            leave = settle || Mathf.Abs(goal.x - corner.x) > far_ || Mathf.Abs(goal.z - corner.z) > far_ || Mathf.Abs(goal.y - corner.y) > 6;
            if (!leave && corner != goal)
            {
                bool capture = auditBalances && !auditedShift;
                if (capture) SnapshotBalance("before shift");
                cmd.SetComputeIntParams(cs, "_Shift", (corner.x - goal.x) * 4, (corner.z - goal.z) * 4);
                cmd.SetComputeIntParams(cs, "_Base", corner.x, corner.y, corner.z);
                RunLive("ShiftGrains", ("_Live", live), ("_Grains", grains), ("_Counts", counts), ("_Touched", touched), ("_Change", change)); corner = goal;
                if (capture) { SnapshotBalance("after shift"); auditedShift = true; }
            }
        }
        cmd.SetComputeIntParams(cs, "_Base", corner.x, corner.y, corner.z); PickActive(n * step);
        var c = new Collider[MaxColliders]; var from = origin + new Vector3(corner.x, 0, corner.z) * (4 * cell); int count = machine && !leave ? colliderCount : 0;
        for (int i = 0; i < count; i++)
        {
            c[i] = colliders[i]; c[i].centre = (c[i].centre - from) / cell; c[i].extent /= cell; c[i].radius = c[i].extent.magnitude; c[i].velocity *= step / cell; c[i].spin *= step; c[i].belt *= step / cell;
        }
        cmd.SetBufferData(colliderBuffer, c); SetHold(from, 0);
        cmd.SetComputeIntParam(cs, "_ColliderCount", count);
        if (survey)
        {
            bool capture = auditBalances && frame > 1 && !(leave ? auditedLeave : auditedConversion) && LiveNow() > 0;
            string phase = leave ? "leave" : "survey";
            void Capture(string label)
            {
                SnapshotBalance(phase + " " + label);
                cmd.SetComputeIntParams(cs, "_Base", corner.x, corner.y, corner.z);
                cmd.SetComputeIntParam(cs, "_ColliderCount", count);
            }
            if (capture) Capture("before conversion");
            cmd.SetComputeFloatParam(cs, "_Edge", leave ? -1 : edge / cell); cmd.SetComputeFloatParam(cs, "_Level", Mathf.Max((level - origin.y) / cell, -1e6f));
            cmd.SetComputeVectorParam(cs, "_Focus", new Vector4((focus.x - from.x) / cell, (focus.z - from.z) / cell, leave ? -1 : near / cell, leave ? -1 : far / cell));
            Weigh();
            Run("SurveyColumns", window.x * window.z, ("_Timers", timers), ("_Change", change), ("_Weights", weights), ("_Floor", floorBuffer), ("_Counts", counts), ("_Bed", bed));
            RunLive("TakeGrains", ("_Tops", topBuffer), ("_Counts", counts), ("_Weights", weights), ("_Live", live), ("_Grains", grains), ("_Change", change));
            Run("TurnColumns", window.x * window.z * 16, ("_Live", live), ("_Grains", grains), ("_Change", change), ("_Counts", counts), ("_Weights", weights), ("_Floor", floorBuffer), ("_Bed", bed), ("_Cover", cover));
            if (capture) Capture("after conversion / before compaction");
            Sort();
            if (capture)
            {
                Capture("after compaction");
                if (leave) auditedLeave = true; else auditedConversion = true;
            }
            if (leave) { frame = 0; if (!settle) foreach (var p in Active) Stir(p, 1); placed = false; }
        }
        int nb = machine ? states.count : 0;
        Run("CalmBlocks", nb, ("_Timers", timers)); Run("WakeBlocks", nb, ("_Timers", timers), ("_Colliders", colliderBuffer));
        Run("StateBlocks", nb, ("_Timers", timers), ("_States", states)); Run("ClearLists", 1, ("_Args", args));
        Run("ListBlocks", nb, ("_States", states), ("_BlockList", blockList), ("_Args", args));
        if (machine) RunLive("ListGroups", ("_States", states), ("_Grains", grains), ("_Live", live), ("_GroupList", groupList), ("_Args", args));
        Run("ClearReactions", MaxColliders * 6, ("_Reactions", reactions));
        SetHold(from, n * step * .5f);
        if (machine) for (int s = 0; s < n; s++)
        {
            cmd.DispatchCompute(cs, Bind("PullLinks", new[] { ("_LinkWork", linkWork), ("_Live", live), ("_Grains", grains), ("_GroupList", groupList), ("_States", states) }), args, 12);
            cmd.DispatchCompute(cs, Bind("GrainsToGrid", new[] { ("_LinkWork", linkWork), ("_Live", live), ("_Grains", grains), ("_GroupList", groupList), ("_States", states), ("_Sums", sums) }), args, 12);
            cmd.DispatchCompute(cs, Bind("UpdateGrid", new[] { ("_BlockList", blockList), ("_Sums", sums), ("_Grid", grid), ("_Floor", floorBuffer), ("_Colliders", colliderBuffer), ("_Reactions", reactions) }), args, 0);
            if (count > 0) Run("MoveColliders", 1, ("_Colliders", colliderBuffer));
            cmd.DispatchCompute(cs, Bind("GridToGrains", new[] { ("_Live", live), ("_Grains", grains), ("_GroupList", groupList), ("_States", states), ("_Timers", timers), ("_Grid", grid), ("_Floor", floorBuffer), ("_Colliders", colliderBuffer) }), args, 12);
        }
        SetHold(from, n * step);
        bool thrown = Restless; if (thrown) { archiveEpoch++; ThrowAndSlide(seconds); }
        // Without a machine the grains lie still, and what they weigh stays as it was
        if (machine || thrown || !weighed) Weigh(); weighed = !machine && !thrown;
        if (thrown) { int k = Bind("TopColumns", new[] { ("_Change", change), ("_Floor", floorBuffer), ("_Bed", bed), ("_Weights", weights), ("_Counts", counts), ("_Tops", topBuffer), ("_Cover", cover), ("_Asked", asked), ("_Wants", wants) }); cmd.SetComputeBufferParam(cs, k, "_Active", landed); cmd.DispatchCompute(cs, k, landedArgs, 0); }
        Run("TopColumns", spanned, ("_Change", change), ("_Floor", floorBuffer), ("_Bed", bed), ("_Weights", weights), ("_Counts", counts), ("_Tops", topBuffer), ("_Cover", cover), ("_Asked", asked), ("_Wants", wants));
        if (machine)
        {
            cmd.SetComputeFloatParam(cs, "_StirSeconds", n * step);
            RunLive("StirGrains", ("_Live", live), ("_Grains", grains), ("_Tops", topBuffer), ("_StirNow", stirNow)); Run("SettleStir", stir.count, ("_StirNow", stirNow), ("_Stir", stir));
        }
        if (machine || !stillListed) Run("ClearVisible", 1, ("_DrawArgs", drawArgs)); if (machine || !stillListed) RunLive("ListVisible", ("_Live", live), ("_Grains", grains), ("_Tops", topBuffer), ("_Visible", visible), ("_DrawArgs", drawArgs));
        Graphics.ExecuteCommandBuffer(cmd); substepsDone = n; stillListed = !machine; foreach (var p in Active) { p.revision++; p.due = true; }
        if (holding && !askedStats) { askedStats = true; AsyncGPUReadback.Request(stats, q => { askedStats = false; if (!disposed && !q.hasError) Carried = q.GetData<uint>()[0] * GrainVolume; }); }
        if (count == 0) ForgetReactions();
        else if (!askedReactions)
        {
            askedReactions = true; int epoch = reactionEpoch; double time = Time.timeAsDouble;
            AsyncGPUReadback.Request(reactions, q =>
            {
                askedReactions = false;
                if (disposed || q.hasError || epoch != reactionEpoch) return;
                q.GetData<int>().CopyTo(reactionCopy); reactionSteps = n; reactionTime = time;
                reactionPose = c; reactionOrigin = from; reactionCount = count;
            });
        }
        return n;
    }
    bool stillListed;
    /// <summary>Something on the card is newer than what the game knows.</summary>
    public bool Behind { get; private set; }
    /// <summary>Call every frame. Heights come back square by square: those under the machine all the time, the others in turn.</summary>
    public void ReadBack()
    {
        int sent = 0; Behind = false; if (open.Count == 0) return;
        for (int i = 0; i < open.Count; i++)
        {
            int at = (turnTops + i) % open.Count; var p = open[at]; if (!p.due && p.stamp == stampsKnown[p.index]) continue; if (p.askedTops) { Behind = true; continue; }
            bool under = Under(p); if (!under && sent >= 5) { Behind = true; continue; }
            p.due = false; p.stamp = stampsKnown[p.index]; Ask(p, !under || frame % 3 == 0); if (!under) { sent++; if (sent == 5) next = at + 1; }
        }
        turnTops = sent == 5 ? next : turnTops;
        if (!askedStamps) { askedStamps = true; AsyncGPUReadback.Request(stamps, q => { askedStamps = false; if (!disposed && !q.hasError) q.GetData<uint>().CopyTo(stampsKnown); }); }
        if (!askedWants)
        {
            askedWants = true;
            int epoch = flightEpoch;
            long submitted = queued;
            foreach (var burst in bursts) submitted -= burst.count;
            AsyncGPUReadback.Request(wants, q =>
            {
                askedWants = false;
                if (disposed || q.hasError) return;
                var d = q.GetData<uint>();
                if (epoch == flightEpoch)
                    flightFree = Mathf.Max(0, FlyRoom - (int)d[1024] - (int)(queued - submitted));
                uint all = d[0];
                if (all < wantsRead) return;
                for (; wantsRead < all; wantsRead++) Wanted.Enqueue((int)d[(int)(1 + wantsRead % 1023)]);
            });
        }
    }
    bool Under(Page p) { if (!machine) return false; float w = Side * cell, x = focus.x - origin.x - p.x * w, z = focus.z - origin.z - p.z * w; return x > -3.5f && z > -3.5f && x < w + 3.5f && z < w + 3.5f; }
    void Ask(Page p, bool covers)
    {
        p.askedTops = true; int first = p.index * PageSize * 4; AsyncGPUReadback.Request(topBuffer, PageSize * 4, first, q => { p.askedTops = false; if (!disposed && !q.hasError && slots[p.index] == p) { q.GetData<float>().CopyTo(p.tops); p.news = true; } });
        if (covers && !p.askedCover) { p.askedCover = true; AsyncGPUReadback.Request(cover, PageSize * 4, first, q => { p.askedCover = false; if (!disposed && !q.hasError && slots[p.index] == p) q.GetData<uint>().CopyTo(p.covers); }); }
    }
    readonly uint[] nearIds = new uint[CrumbMost]; readonly CommandBuffer dress = new() { name = "Dirt clods" };
    /// <summary>Lays out the clods on settled dirt in these squares.</summary>
    public void Dress(List<Page> near)
    {
        SendTable(); int n = Mathf.Min(near.Count, CrumbMost); for (int i = 0; i < n; i++) nearIds[i] = (uint)near[i].index; nearBuffer.SetData(nearIds); dress.Clear();
        int k = kernels["ClearVisible"]; dress.SetComputeBufferParam(cs, k, "_DrawArgs", crumbArgs); dress.DispatchCompute(cs, k, 1, 1, 1);
        if (n > 0) { k = kernels["ListCrumbs"]; foreach (var (name, b) in new[] { ("_Pages", pagesBuffer), ("_Squares", squaresBuffer), ("_Active", nearBuffer), ("_Cover", cover), ("_Crumbs", crumbs), ("_DrawArgs", crumbArgs) }) dress.SetComputeBufferParam(cs, k, name, b); dress.DispatchCompute(cs, k, n * PageSize / 64, 1, 1); }
        Graphics.ExecuteCommandBuffer(dress);
    }
    void Weigh() { Run("ClearWeights", window.x * window.z * 16, ("_Stats", stats), ("_Weights", weights)); RunLive("WeighGrains", ("_Stats", stats), ("_Tops", topBuffer), ("_Live", live), ("_Grains", grains), ("_Weights", weights)); }
    /// <summary>What the soil did to collider i a few frames ago, without waiting. Newtons and newton metres.</summary>
    public bool HasReactions(int count) => reactionCount >= count && Time.timeAsDouble - reactionTime <= .15;
    public (Vector3 force, Vector3 torque, Vector3 centre) Force(int i)
    {
        if (!HasReactions(i + 1)) return default;
        var pose = reactionPose[i];
        // UpdateGrid samples before each MoveColliders. Use the midpoint of those centres.
        var centre = reactionOrigin + (pose.centre + pose.velocity * (.5f * (reactionSteps - 1))) * cell;
        var (f, t) = ForceFrom(reactionCopy, i, reactionSteps, pose.radius * cell);
        return (f, t, centre);
    }
    (Page, int) Column(int x, int z) { var p = x < 0 || z < 0 ? null : At(x / Side, z / Side); return (p, x % Side + z % Side * Side); }
    public bool Has(Vector3 p) { var s = SquareOf(p); return At(s.x, s.y) != null; }
    /// <summary>World height of the soil, between columns. Only where there is soil.</summary>
    public float TopAt(Vector3 world)
    {
        float x = (world.x - origin.x) / cell - .5f, z = (world.z - origin.z) / cell - .5f; int i = Mathf.FloorToInt(x), k = Mathf.FloorToInt(z); float fx = x - i, fz = z - k, sum = 0, weight = 0;
        for (int j = 0; j < 4; j++) { var (p, at) = Column(i + (j & 1), k + (j >> 1)); if (p == null) continue; float w = ((j & 1) == 0 ? 1 - fx : fx) * (j < 2 ? 1 - fz : fz) + 1e-6f; sum += w * p.tops[at]; weight += w; }
        return weight > 0 ? origin.y + cell * sum / weight : float.MinValue;
    }
    (Page, int) Column(Vector3 p) => Column(Mathf.FloorToInt((p.x - origin.x) / cell), Mathf.FloorToInt((p.z - origin.z) / cell));
    public bool LooseAt(Vector3 world) { var (p, i) = Column(world); return p != null && (p.covers[i] & 4) != 0; }
    public uint CoverAt(Vector3 world) { var (p, i) = Column(world); return p != null ? p.covers[i] : 0; }
    public float BedAt(Vector3 world) { var (p, i) = Column(world); return p != null ? origin.y + p.floor[i] : float.MinValue; }
    /// <summary>Soil in cubic metres, grains and counted ground together, where the column passes the test: world x and z. Waits for the graphics card.</summary>
    [StructLayout(LayoutKind.Sequential)] struct Flight { public Vector4 position, velocity; public uint source; }
    public double Volume(Func<float, float, bool> where)
    {
        var c = new uint[PageSize]; double n = 0;
        foreach (var p in open)
        {
            counts.GetData(c, 0, p.index * PageSize, PageSize); float x0 = origin.x + p.x * Side * cell, z0 = origin.z + p.z * Side * cell;
            for (int i = 0; i < PageSize; i++) if (where(x0 + (i % Side + .5f) * cell, z0 + (i / Side + .5f) * cell)) n += Amount(c[i]);
        }
        foreach (var p in Positions()) if (where(p.x, p.z)) n++;
        int up = (int)(Thrown().air / GrainVolume + .5); if (up > 0) { var f = new Flight[up]; flying.GetData(f, 0, 0, up); for (int i = 0; i < up; i++) if (where(origin.x + f[i].position.x * cell, origin.z + f[i].position.z * cell)) n++; }
        return n * GrainVolume;
    }
    // Regression only. The negative seed travels with a masonry grain through sorting.
    internal Dictionary<float, Vector3> MasonryPositions()
    {
        var result = new Dictionary<float, Vector3>();
        int count = LiveNow();
        if (count == 0) return result;
        var pos = new Vector4[count]; var seeds = new Vector4[count];
        grains.GetData(pos, 0, 0, count);
        grains.GetData(seeds, 0, capacity * 3, count);
        var o = origin + new Vector3(corner.x, 0, corner.z) * (4 * cell);
        for (int i = 0; i < count; ++i)
            if (seeds[i].w < 0 && (BitConverter.SingleToInt32Bits(pos[i].w) & 0xffff) != 3)
                result[seeds[i].w] = o + (Vector3)pos[i] * cell;
        return result;
    }

    internal void TestFlightLimit(int limit)
    {
        cs.SetInt("_FlyRoom", limit);
        flightFree = limit;
    }

    // Test only. Both endpoints must still be intact and inside the requested region.
    internal int BondCount(bool bucketOnly = false)
    {
        int n = LiveNow(); if (n == 0 || bucketOnly && !holding) return 0;
        var points = new Vector4[n]; var links = new Vector4[n]; var eligible = new bool[n];
        grains.GetData(points, 0, 0, n); grains.GetData(links, 0, capacity * 5, n);
        var (at, turn, half) = HoldBox; var back = Quaternion.Inverse(new Quaternion(turn.x, turn.y, turn.z, turn.w));
        var offset = origin + new Vector3(corner.x, 0, corner.z) * (4 * cell) - (Vector3)at;
        for (int i = 0; i < n; i++)
        {
            int kind = BitConverter.SingleToInt32Bits(points[i].w) & 65535;
            if (kind != 1 && kind != 2) continue;
            var q = back * (offset + (Vector3)points[i] * cell);
            eligible[i] = !bucketOnly || Mathf.Abs(q.x) < half.x && Mathf.Abs(q.y) < half.y && Mathf.Abs(q.z) < half.z;
        }
        int count = 0;
        for (int i = 0; i < n; i++) if (eligible[i]) for (int k = 0; k < 4; k++)
        {
            int edge = BitConverter.SingleToInt32Bits(links[i][k]), j = edge & 0x1fffff;
            if (edge != 0 && edge != -1 && j < n && eligible[j]) count++;
        }
        return count;
    }

    public int LiveNow() { var d = new uint[1]; live.GetData(d); return (int)Math.Min(d[0], (uint)capacity); }
    /// <summary>Waits for the graphics card. Newtons and newton metres that the soil put on collider i over the last advance.</summary>
    public (Vector3 force, Vector3 torque) ForceNow(int i) { var d = new int[MaxColliders * 6]; reactions.GetData(d); return ForceFrom(d, i, substepsDone); }
    (Vector3, Vector3) ForceFrom(int[] d, int i, int steps, float radius = -1)
    {
        // Momentum of the solver: water density * cell^3 / grains per cell * cells per step
        float k = 1000 * cell * cell * cell / PerCell * cell / step / step / 16384f / Mathf.Max(steps, 1), r = radius < 0 ? colliders[i].extent.magnitude : radius;
        return (new Vector3(d[i * 6], d[i * 6 + 1], d[i * 6 + 2]) * k, new Vector3(d[i * 6 + 3], d[i * 6 + 4], d[i * 6 + 5]) * (k * r));
    }
    public void WaitForCard() { aloft.GetData(new uint[4]); }
    internal int MatCount()
    {
        int n = LiveNow(), count = 0;
        if (n == 0) return 0;
        var row = new Vector4[n];
        grains.GetData(row, 0, capacity * 3, n);
        foreach (var g in row) if (g.w >= 2 && g.w < 18) count++;
        return count;
    }
    public Vector3[] Positions() { int count = LiveNow(); if (count == 0) return new Vector3[0]; var v = new Vector4[count]; grains.GetData(v, 0, 0, count); var o = origin + new Vector3(corner.x, 0, corner.z) * (4 * cell); var seen = new List<Vector3>(count); foreach (var p in v) if ((BitConverter.SingleToInt32Bits(p.w) & 0xffff) != 3) seen.Add((Vector3)p * cell + o); return seen.ToArray(); }
    public void Dispose() { disposed = true; AsyncGPUReadback.WaitAllRequests(); foreach (var p in open) { p.tops.Dispose(); p.covers.Dispose(); } dress.Dispose(); foreach (var b in new[] { stirNow, stir, stats, burstBuffer, crumbs, crumbArgs, flying, landing, events, aloft, flyArgs, live, liveArgs, visible, drawArgs, bed, counts, weights, topBuffer, cover, change, grains, spare, linkWork, timers, states, blockList, groupList, args, sums, grid, floorBuffer, colliderBuffer, reactions, pagesBuffer, squaresBuffer, activeBuffer, nearBuffer, asked, wants, touched, landed, stamps, landedArgs }) b.Dispose(); foreach (var l in levels) l.Dispose(); cmd.Dispose(); UnityEngine.Object.Destroy(cs); }
}
}
