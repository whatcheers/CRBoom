using System.Collections.Generic;
using UnityEngine;

namespace AlliantTower
{
    /// <summary>
    /// What a blast does to rubble. A great lump splits into solid chunks: the spot that was hit bursts, and the break runs outwards from there.
    /// A chunk that is hit again goes to shards and grains. The same seed cuts the same way everywhere, so a client only needs to be told that.
    /// </summary>
    public sealed class PieceFracture : MonoBehaviour
    {
        struct Corner { public Vector3 p, n; public Color c; public Vector4 a; public Vector2 b; }

        /// <summary>Loose triangles, three corners each. Skin: what belongs to the solid part. The rest is the rooms that hang on it.</summary>
        sealed class Bag
        {
            public readonly List<Corner> v = new List<Corner>();
            public readonly List<(int material, bool skin)> t = new List<(int, bool)>();
            public bool open;                                                     // only rooms: nothing in it is solid

            public void Add(in Corner a, in Corner b, in Corner c, (int, bool) kind) { v.Add(a); v.Add(b); v.Add(c); t.Add(kind); }

            public bool Bounds(out Bounds box)
            {
                box = default;
                bool any = false;
                for (int i = 0; i < v.Count; i++)
                {
                    if (!open && !t[i / 3].skin) continue;
                    if (!any) { box = new Bounds(v[i].p, Vector3.zero); any = true; }
                    else box.Encapsulate(v[i].p);
                }
                return any;
            }
        }

        struct Part { public int n; public Bag bag; public Bounds box; }

        // ---- cutting ----

        const int Cap = 0;                                                        // the broken faces come first in every chunk, so a second break finds their material there
        static readonly Color Bare = new Color(.5f, .48f, .45f, .1f);             // broken faces where the colour is in the corners

        static Bag Read(Piece p, List<Material> materials, out Color bare)
        {
            bare = Color.white;
            if (!p.TryGetComponent(out MeshFilter f) || !f.sharedMesh || !f.sharedMesh.isReadable || !p.TryGetComponent(out MeshRenderer r)) return null;
            var own = r.sharedMaterials;
            if (own.Length == 0) return null;
            var building = p.Structure ? p.Structure.Building : null;
            var inner = building && building.innerMaterial ? building.innerMaterial : own[0];
            if (!inner) return null;
            materials.Add(inner);
            if (inner.shader.name == "Alliant/VertexColor") bare = Bare;
            var bag = new Bag();
            Take(f.sharedMesh, own, Matrix4x4.identity, true, bag, materials);
            var toPiece = p.transform.worldToLocalMatrix;
            foreach (var child in p.GetComponentsInChildren<MeshRenderer>())
                if (child != r && child.enabled && !child.GetComponentInParent<Explosive>() && child.TryGetComponent(out MeshFilter cf) && cf.sharedMesh && cf.sharedMesh.isReadable)
                    Take(cf.sharedMesh, child.sharedMaterials, toPiece * child.transform.localToWorldMatrix, false, bag, materials);
            return bag.v.Count > 0 ? bag : null;
        }

        static readonly List<Vector3> ps = new List<Vector3>(), ns = new List<Vector3>();
        static readonly List<Color> cs = new List<Color>();
        static readonly List<Vector4> uvs = new List<Vector4>();
        static readonly List<Vector2> uv2s = new List<Vector2>();
        static readonly List<int> tris = new List<int>();

        static void Take(Mesh m, Material[] own, Matrix4x4 to, bool skin, Bag bag, List<Material> materials)
        {
            m.GetVertices(ps); m.GetNormals(ns); m.GetColors(cs); m.GetUVs(0, uvs); m.GetUVs(1, uv2s);
            var turn = to.inverse.transpose;
            Corner At(int i) => new Corner
            {
                p = to.MultiplyPoint3x4(ps[i]),
                n = i < ns.Count ? turn.MultiplyVector(ns[i]).normalized : Vector3.up,
                c = i < cs.Count ? cs[i] : Color.white,
                a = i < uvs.Count ? uvs[i] : Vector4.zero,
                b = i < uv2s.Count ? uv2s[i] : Vector2.zero
            };
            for (int s = 0; s < m.subMeshCount && s < own.Length; s++)
            {
                if (!own[s] || m.GetTopology(s) != MeshTopology.Triangles) continue;
                int material = materials.IndexOf(own[s]);
                if (material < 0) { material = materials.Count; materials.Add(own[s]); }
                m.GetTriangles(tris, s);
                for (int i = 0; i + 2 < tris.Count; i += 3) bag.Add(At(tris[i]), At(tris[i + 1]), At(tris[i + 2]), (material, skin));
            }
        }

        static bool Before(Vector3 a, Vector3 b) => a.x != b.x ? a.x < b.x : a.y != b.y ? a.y < b.y : a.z < b.z;

        // Two triangles that share an edge must get exactly the same point on it, whichever way round they have it
        static Corner Cross(in Corner x, in Corner y, float dx, float dy)
        {
            if (!Before(x.p, y.p)) return Mix(y, x, dy / (dy - dx));
            return Mix(x, y, dx / (dx - dy));
        }

        static Corner Mix(in Corner x, in Corner y, float t) => new Corner
        {
            p = Vector3.LerpUnclamped(x.p, y.p, t), n = Vector3.LerpUnclamped(x.n, y.n, t).normalized, c = Color.LerpUnclamped(x.c, y.c, t),
            a = Vector4.LerpUnclamped(x.a, y.a, t), b = Vector2.LerpUnclamped(x.b, y.b, t)
        };

        static readonly Corner[] low = new Corner[4], high = new Corner[4];

        static void Cut(Bag from, Vector3 normal, float at, Color bare, System.Random dice, Bag below, Bag above)
        {
            var rim = new Dictionary<Vector3, List<Vector3>>();                   // the cut through the solid, its inside on the left seen from above
            for (int i = 0; i < from.v.Count; i += 3)
            {
                var kind = from.t[i / 3];
                Corner a = from.v[i], b = from.v[i + 1], c = from.v[i + 2];
                float da = Vector3.Dot(a.p, normal) - at, db = Vector3.Dot(b.p, normal) - at, dc = Vector3.Dot(c.p, normal) - at;
                if (da < 0 && db < 0 && dc < 0) { below.Add(a, b, c, kind); continue; }
                if (da >= 0 && db >= 0 && dc >= 0) { above.Add(a, b, c, kind); continue; }
                int lows = 0, highs = 0;
                Vector3 first = default, second = default;
                bool one = false;
                for (int k = 0; k < 3; k++)
                {
                    Corner x = k == 0 ? a : k == 1 ? b : c, y = k == 0 ? b : k == 1 ? c : a;
                    float dx = k == 0 ? da : k == 1 ? db : dc, dy = k == 0 ? db : k == 1 ? dc : da;
                    if (dx < 0) low[lows++] = x; else high[highs++] = x;
                    if (dx < 0 == dy < 0) continue;
                    var m = Cross(x, y, dx, dy);
                    low[lows++] = high[highs++] = m;
                    if (one) second = m.p; else { first = m.p; one = true; }
                }
                for (int k = 2; k < lows; k++) below.Add(low[0], low[k - 1], low[k], kind);
                for (int k = 2; k < highs; k++) above.Add(high[0], high[k - 1], high[k], kind);
                if (!kind.skin || first == second) continue;
                var outward = Vector3.Cross(b.p - a.p, c.p - a.p);
                if (Vector3.Dot(Vector3.Cross(normal, outward), second - first) < 0) (first, second) = (second, first);
                if (!rim.TryGetValue(first, out var ends)) rim[first] = ends = new List<Vector3>(2);
                ends.Add(second);
            }
            Close(rim, normal, bare, dice, below, above);
        }

        // Follows the cut round and fills each loop on both sides
        static void Close(Dictionary<Vector3, List<Vector3>> rim, Vector3 normal, Color bare, System.Random dice, Bag below, Bag above)
        {
            var loop = new List<Vector3>();
            foreach (var start in new List<Vector3>(rim.Keys))
                while (rim[start].Count > 0)
                {
                    loop.Clear();
                    loop.Add(start);
                    Vector3 here = start, way = Vector3.zero;
                    while (rim.TryGetValue(here, out var ends) && ends.Count > 0)
                    {
                        int best = 0;
                        if (ends.Count > 1 && way != Vector3.zero)                // solids that touch here: stay with the same one
                        {
                            float turn = float.MinValue;
                            for (int i = 0; i < ends.Count; i++)
                            {
                                float angle = Vector3.SignedAngle(way, ends[i] - here, normal);
                                if (angle > turn) { turn = angle; best = i; }
                            }
                        }
                        var next = ends[best];
                        ends.RemoveAt(best);
                        way = next - here;
                        here = next;
                        if (here == start) break;
                        loop.Add(here);
                    }
                    if (loop.Count >= 3) Fill(loop, normal, bare, dice, below, above);
                }
        }

        const float Rough = .11f;                                                 // m that a broken face goes in and out

        // A rough face: a crooked line down the middle that the edge is joined to. Both sides get the same one, so they fit together.
        static void Fill(List<Vector3> loop, Vector3 normal, Color bare, System.Random dice, Bag below, Bag above)
        {
            Vector3 mid = Vector3.zero, area = Vector3.zero, along = Vector3.zero;
            for (int i = 0; i < loop.Count; i++)
            {
                mid += loop[i];
                area += Vector3.Cross(loop[i] - loop[0], loop[(i + 1) % loop.Count] - loop[0]);
            }
            if (area.magnitude < .004f) return;
            mid /= loop.Count;
            for (int i = 0; i < loop.Count; i++) if ((loop[i] - mid).sqrMagnitude > along.sqrMagnitude) along = loop[i] - mid;
            along.Normalize();
            var across = Vector3.Cross(normal, along);
            float lo = 0, hi = 0, side = 0;
            foreach (var p in loop)
            {
                float d = Vector3.Dot(p - mid, along);
                lo = Mathf.Min(lo, d); hi = Mathf.Max(hi, d);
                side = Mathf.Max(side, Mathf.Abs(Vector3.Dot(p - mid, across)));
            }
            lo *= .8f; hi *= .8f;
            int count = Mathf.Clamp(Mathf.RoundToInt((hi - lo) / .45f), 1, 10);
            var spine = new Vector3[count];
            float rough = Mathf.Min(Rough, side * .5f);
            for (int i = 0; i < count; i++)
                spine[i] = mid + along * (count == 1 ? 0 : Mathf.Lerp(lo, hi, i / (count - 1f)))
                    + across * (((float)dice.NextDouble() - .5f) * side * .5f) + normal * (((float)dice.NextDouble() * 2 - 1) * rough);
            int Near(Vector3 p) => count == 1 ? 0 : Mathf.Clamp(Mathf.RoundToInt((Vector3.Dot(p - mid, along) - lo) / (hi - lo) * (count - 1)), 0, count - 1);
            void Both(Vector3 a, Vector3 b, Vector3 c)
            {
                var n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-10f) return;
                n.Normalize();
                Corner Of(Vector3 p, Vector3 facing) => new Corner { p = p, n = facing, c = bare };
                below.Add(Of(a, n), Of(b, n), Of(c, n), (Cap, true));             // its top, looking up along the normal
                above.Add(Of(a, -n), Of(c, -n), Of(b, -n), (Cap, true));
            }
            for (int i = 0; i < loop.Count; i++)
            {
                Vector3 a = loop[i], b = loop[(i + 1) % loop.Count];
                int s = Near(a), e = Near(b);
                Both(a, b, spine[s]);
                for (; s != e; s += s < e ? 1 : -1) Both(b, spine[s + (s < e ? 1 : -1)], spine[s]);
            }
        }

        /// <summary>Cuts in two again and again until the parts are small enough: smaller close to the hit, larger farther off.</summary>
        static void Split(Bag bag, int n, int depth, Vector3 hit, float small, float large, Color bare, System.Random dice, List<Part> parts)
        {
            if (!bag.Bounds(out var box)) return;
            float R() => (float)dice.NextDouble() * 2 - 1;
            var s = box.size;
            float longest = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
            float enough = Mathf.Lerp(small, large, Vector3.Distance(hit, box.ClosestPoint(hit)) / 4);
            if (depth == 0 || longest <= enough) { parts.Add(new Part { n = n, bag = bag, box = box }); return; }
            // Across the longest side, but askew, so that it does not come apart like a chocolate bar
            var axis = new Vector3(s.x == longest ? 1 : R() * .55f * Mathf.Sqrt(s.x / longest), s.y == longest ? 1 : R() * .55f * Mathf.Sqrt(s.y / longest), s.z == longest ? 1 : R() * .55f * Mathf.Sqrt(s.z / longest)).normalized;
            var through = box.center + Vector3.Scale(box.extents, new Vector3(R(), R(), R())) * .25f;
            Bag below = new Bag { open = bag.open }, above = new Bag { open = bag.open };
            Cut(bag, axis, Vector3.Dot(axis, through), bare, dice, below, above);
            Split(below, n * 2, depth - 1, hit, small, large, bare, dice, parts);
            Split(above, n * 2 + 1, depth - 1, hit, small, large, bare, dice, parts);
        }

        static readonly List<Vector3> outP = new List<Vector3>(), outN = new List<Vector3>();
        static readonly List<Color> outC = new List<Color>();
        static readonly List<Vector4> outA = new List<Vector4>();
        static readonly List<Vector2> outB = new List<Vector2>();

        static void Write(Bag bag, Vector3 middle, Mesh mesh, List<Material> materials, List<Material> used)
        {
            outP.Clear(); outN.Clear(); outC.Clear(); outA.Clear(); outB.Clear();
            foreach (var c in bag.v) { outP.Add(c.p - middle); outN.Add(c.n); outC.Add(c.c); outA.Add(c.a); outB.Add(c.b); }
            mesh.Clear(false);
            mesh.indexFormat = outP.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(outP); mesh.SetNormals(outN); mesh.SetColors(outC); mesh.SetUVs(0, outA); mesh.SetUVs(1, outB);
            var by = new SortedDictionary<int, List<int>>();
            for (int i = 0; i < bag.t.Count; i++)
            {
                if (!by.TryGetValue(bag.t[i].material, out var list)) by[bag.t[i].material] = list = new List<int>();
                list.Add(i * 3); list.Add(i * 3 + 1); list.Add(i * 3 + 2);
            }
            mesh.subMeshCount = by.Count;
            int sub = 0;
            used.Clear();
            foreach (var pair in by) { mesh.SetTriangles(pair.Value, sub++, false); used.Add(materials[pair.Key]); }
            mesh.RecalculateBounds();
        }

        // ---- a great lump into chunks ----

        const int ChunkDepth = 4, ShardDepth = 4;
        const float SmallChunk = 1.2f, LargeChunk = 2.5f;                         // m, at the hit and 4 m from it
        const float SmallShard = .3f, LargeShard = .9f;
        const float CrackSpeed = 22f;                                             // m/s that the break runs through it
        const float FastestChunk = 17f;                                           // m/s for 1 m3

        struct Held { public Piece piece; public float at, since; public Vector3 velocity, spin, home, apart; }
        struct Waiting { public Piece piece; public Vector3 center, way; public float radius, speed; }

        readonly List<Held> held = new List<Held>();
        readonly Queue<Waiting> queue = new Queue<Waiting>();
        static PieceFracture runner;
        static PieceFracture Runner => runner ? runner : runner = new GameObject("Breaking rubble").AddComponent<PieceFracture>();

        internal static int Broken, Burst;                                        // for the tests: lumps split, chunks gone to shards
        internal static double WorstMs;

        /// <summary>Splits it up this frame, or in one of the next few if others are still to be cut.</summary>
        internal static void Break(Piece piece, Vector3 center, float radius, float speed, Vector3 way, bool now)
        {
            var w = new Waiting { piece = piece, center = center, radius = radius, speed = speed, way = way };
            if (now) Runner.Apart(w); else Runner.queue.Enqueue(w);
        }

        void Apart(Waiting w)
        {
            var p = w.piece;
            if (!p || !p.IsBroken || !p.Box.enabled || p.IsLatched) return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Vector3 hit = p.Box.ClosestPoint(w.center);
            int seed = Random.Range(1, int.MaxValue);
            var local = p.transform.InverseTransformPoint(hit);
            var chunks = Chunks(p, local, seed, false, true, out var crater, out var materials);
            if (chunks == null) { Pulverise(p, w.center, w.speed, Vector3.up * 2, true); return; }   // too small to split, or no picture of it that can be cut
            Broken++;
            CedarRally.StructuralReplication.Fractured(p, local, seed, false);
            foreach (var (piece, n) in chunks) CedarRally.StructuralReplication.Chunk(p, piece, n);
            Vector3 drift = p.Body && !p.Body.isKinematic ? p.Body.linearVelocity : Vector3.zero, turning = p.Body && !p.Body.isKinematic ? p.Body.angularVelocity : Vector3.zero, heart = p.transform.position;
            bool falling = drift.sqrMagnitude > 2;
            foreach (var (piece, _) in chunks)
            {
                piece.BecomeChunk();
                CedarRally.StructuralReplication.Detached(piece);
                Vector3 middle = piece.transform.position;
                float away = Vector3.Distance(hit, piece.Box.ClosestPoint(hit));
                float near = 1 - Mathf.Clamp01(Vector3.Distance(w.center, piece.Box.ClosestPoint(w.center)) / w.radius);
                Vector3 dir = (middle - w.center).normalized;
                if (w.way != Vector3.zero) dir -= w.way * Mathf.Max(0, Vector3.Dot(dir, w.way) * .7f);   // mostly out from under it, not farther in
                if (dir.y < 0) dir.y *= -.45f;                                    // it lies on something: that way is shut
                dir = (dir + Vector3.up * .35f + Random.insideUnitSphere * .28f).normalized;
                var size = piece.Box.size;
                float fast = Mathf.Min(w.speed * Mathf.Lerp(.16f, 1.05f, near * near) * Random.Range(.8f, 1.2f), FastestChunk * Mathf.Pow(Mathf.Max(.05f, size.x * size.y * size.z), -.2f));
                held.Add(new Held
                {
                    piece = piece, since = Time.time, at = Time.time + (falling ? 0 : away / CrackSpeed), home = middle, apart = dir * .09f,
                    velocity = dir * fast + drift + Vector3.Cross(turning, middle - heart),
                    spin = Vector3.Cross(Vector3.up, dir) * (fast * .28f) + Random.insideUnitSphere * (fast * .22f) + turning
                });
            }
            if (crater.bag != null) Shards(p, crater, materials, w.center, w.speed, true);
            BurstAt(hit, (hit - w.center).sqrMagnitude > .01f ? (w.center - hit).normalized : Vector3.up, 1, p);
            var look = p.GetComponent<MeshRenderer>();
            CedarRally.DirtSite.TryEmitMasonry(new Bounds(hit + Vector3.up * .3f, Vector3.one * 1.2f), Vector3.up * 4, look ? look.sharedMaterials : null, .6f);
            p.Vaporise();
            Destroy(p.gameObject);
            Release();
            WorstMs = System.Math.Max(WorstMs, clock.Elapsed.TotalMilliseconds);
        }

        // The same on the host and the clients
        static List<(Piece, int)> Chunks(Piece p, Vector3 hit, int seed, bool landed, bool show, out Part crater, out List<Material> materials)
        {
            CrushRooms(p, show);
            crater = default;
            materials = new List<Material>();
            var bag = Read(p, materials, out var bare);
            if (bag == null) return null;
            var parts = new List<Part>();
            Split(bag, 1, landed ? Longest(p) > LandGreat ? LandDepth + 1 : LandDepth : ChunkDepth, hit, landed ? LandSmall : SmallChunk, landed ? LandLarge : LargeChunk, bare, new System.Random(seed), parts);
            if (parts.Count < 2) return null;
            if (parts.Count > 3 && !landed)
            {
                // What the rocket hit is blown to bits
                int at = 0;
                for (int i = 1; i < parts.Count; i++) if (parts[i].box.SqrDistance(hit) < parts[at].box.SqrDistance(hit)) at = i;
                crater = parts[at];
                parts.RemoveAt(at);
            }
            var used = new List<Material>();
            var made = new List<(Piece, int)>();
            var look = p.GetComponent<MeshRenderer>();
            foreach (var part in parts)
            {
                var go = new GameObject("Chunk");
                go.transform.SetParent(p.transform.parent, false);
                go.transform.localScale = p.transform.localScale;
                go.transform.SetPositionAndRotation(p.transform.TransformPoint(part.box.center), p.transform.rotation);
                var mesh = new Mesh { name = "Chunk" };
                Write(part.bag, part.box.center, mesh, materials, used);
                mesh.RecalculateUVDistributionMetric(0);                          // for texture streaming
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = used.ToArray();
                r.shadowCastingMode = look.shadowCastingMode;
                go.AddComponent<BoxCollider>().size = Vector3.Max(part.box.size * .9f, Vector3.one * .12f);   // the cuts are askew, so whole boxes would overlap
                var piece = go.AddComponent<Piece>();
                piece.kind = p.kind;
                piece.floor = p.floor;
                piece.ownsMesh = true;
                piece.IsChunk = true;
                piece.Rammed = p.Rammed;
                made.Add((piece, part.n));
            }
            return made;
        }

        void Update()
        {
            Release();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (queue.Count > 0 && clock.Elapsed.TotalMilliseconds < 3) Apart(queue.Dequeue());
            while (down.Count > 0 && clock.Elapsed.TotalMilliseconds < 3) Land(down.Dequeue());
        }

        void Release()
        {
            for (int i = held.Count - 1; i >= 0; i--)
            {
                var h = held[i];
                if (!h.piece || !h.piece.Body || !h.piece.Box.enabled) { held.RemoveAt(i); continue; }
                if (Time.time < h.at)
                {
                    // The crack opens before it lets go
                    h.piece.transform.position = h.home + h.apart * Mathf.Clamp01((Time.time - h.since) / (h.at - h.since));
                    continue;
                }
                held.RemoveAt(i);
                h.piece.LetGo(h.velocity, h.spin);
                if (h.at <= h.since) continue;
                BurstAt(h.piece.Box.bounds.center, h.velocity.normalized, .35f, h.piece);
                if (GameAudio.Instance) GameAudio.Instance.Rubble(h.home, h.piece.Body.mass * 7);
            }
        }

        // ---- what comes down ----

        const float LandLump = 4.5f;                                              // m: anything longer cracks when it lands
        const float LandSmall = 2.2f, LandLarge = 4f;                             // m, where it struck and 4 m from there
        const float LandGreat = 9f;                                               // m: a whole mill floor is cut once more
        const int LandDepth = 3;
        const int LandRoom = 600;                                                 // moving lumps: with more it waits until it lies still, and then only what nothing holds moves on
        const float LandReach = 110f, LandReachGiant = 50f;                       // m from a player

        internal static bool BreakOnLanding = true;                               // off only for a test
        internal static int Cracked, Crushed;                                     // for the tests

        readonly Queue<(Piece piece, Vector3 at)> down = new Queue<(Piece, Vector3)>();
        readonly HashSet<Piece> landing = new HashSet<Piece>();

        internal static bool Slow(Rigidbody body) => body.linearVelocity.sqrMagnitude < 1 && body.angularVelocity.sqrMagnitude < .5f;

        static bool Steep(Piece p)
        {
            var size = p.Box.size;
            var flat = size.x < size.y && size.x < size.z ? p.transform.right : size.y < size.z ? p.transform.up : p.transform.forward;
            return Mathf.Abs(flat.y) < .7f;
        }

        static float Longest(Piece p)
        {
            var size = Vector3.Scale(p.Box.size, p.transform.lossyScale);
            return Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        }

        static bool Seen(Vector3 at)
        {
            float reach = CedarRally.CamBotRaid.Active ? LandReachGiant : LandReach;
            foreach (var player in CedarRally.PlayerRegistry.ConnectedPlayers)
                if (player && (player.Position - at).sqrMagnitude < reach * reach) return true;
            return false;
        }

        /// <summary>It struck hard or has come to rest: its rooms are crushed and a great lump cracks, this frame or in one of the next few.</summary>
        internal static void Landed(Piece p, Vector3 at)
        {
            if (!BreakOnLanding || p.IsFragment || p.IsChunk || p.SummitDebris || p.IsLatched || DebrisManager.HeavyCollapse) return;
            if (p.transform.childCount == 0 && (CedarRally.SessionManager.IsReplica || Longest(p) < LandLump)) return;
            if (!Seen(at) || !Runner.landing.Add(p)) return;
            Runner.down.Enqueue((p, at));
        }

        void Land((Piece piece, Vector3 at) d)
        {
            var p = d.piece;
            landing.Remove(p);
            if (!p || !p.IsBroken || !p.Box.enabled || p.IsLatched || p.Wall && p.Wall.Shattered) return;   // taken over by a flight: asked again once that is down
            if (p.GetComponentInParent<CedarRally.Blockage>() || p.GetComponentInChildren<Explosive>()) return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            CrushRooms(p, true);
            if (CedarRally.SessionManager.IsReplica || Longest(p) < LandLump) return;
            bool lies = p.Resting || p.Body && !p.Body.isKinematic && Slow(p.Body) && DebrisManager.HasSupportBelow(p);
            if (!lies && (!p.Body || p.Body.isKinematic || DebrisManager.Instance && DebrisManager.Instance.ActiveStructural > LandRoom)) return;
            Vector3 hit = p.Box.ClosestPoint(d.at), local = p.transform.InverseTransformPoint(hit);
            int seed = Random.Range(1, int.MaxValue);
            var chunks = Chunks(p, local, seed, true, true, out _, out _);
            if (chunks == null) return;
            Cracked++;
            CedarRally.StructuralReplication.Fractured(p, local, seed, true);
            foreach (var (piece, n) in chunks) CedarRally.StructuralReplication.Chunk(p, piece, n);
            Vector3 drift = lies ? Vector3.zero : p.Body.linearVelocity, turning = lies ? Vector3.zero : p.Body.angularVelocity, heart = p.transform.position;
            bool stays = lies && !Steep(p);                                       // on its edge nothing keeps the pieces in line
            p.Replaced();
            foreach (var (piece, _) in chunks)
            {
                var t = piece.transform;
                if (stays)
                {
                    // Out of line with the next one, so that the cracks show. The support checks find those that hang in the air.
                    t.SetPositionAndRotation(t.position + Random.insideUnitSphere * .05f, Quaternion.Euler(Random.insideUnitSphere * 2.5f) * t.rotation);
                    piece.LieDown();
                    CedarRally.StructuralReplication.Detached(piece);
                    continue;
                }
                piece.BecomeChunk();
                CedarRally.StructuralReplication.Detached(piece);
                Vector3 dir = t.position - hit;
                held.Add(new Held
                {
                    piece = piece, since = Time.time, at = Time.time, home = t.position,
                    velocity = (drift + Vector3.Cross(turning, t.position - heart)) * .8f + dir.normalized * Random.Range(.4f, 1.6f),
                    spin = turning * .7f + Random.insideUnitSphere * .8f
                });
            }
            if (!lies) BurstAt(hit, Vector3.up, .5f, p);
            Destroy(p.gameObject);
            Release();
            WorstMs = System.Math.Max(WorstMs, clock.Elapsed.TotalMilliseconds);
        }

        const string Stubs = "Room stubs";
        const float ShowRooms = 60f;                                              // m from the camera that bits of them are seen flying

        // No storey keeps its rooms once it has come down: the walls break off at a ragged height and the furniture is smashed
        static void CrushRooms(Piece p, bool show)
        {
            if (p.IsChunk || p.transform.childCount == 0) return;
            for (int i = p.transform.childCount - 1; i >= 0; i--)
            {
                var child = p.transform.GetChild(i);
                if (child.name == Stubs || child.childCount > 0 || !child.gameObject.activeSelf || child.TryGetComponent<Collider>(out _) || child.TryGetComponent<Explosive>(out _)
                    || !BuildingInterior.IsPart(child)
                    || !child.TryGetComponent(out MeshFilter f) || !f.sharedMesh || !f.sharedMesh.isReadable || !child.TryGetComponent(out MeshRenderer r)) continue;
                var eye = Camera.main;
                bool flying = show && eye && (eye.transform.position - child.position).sqrMagnitude < ShowRooms * ShowRooms;
                var materials = new List<Material>();
                var bag = new Bag { open = true };
                Take(f.sharedMesh, r.sharedMaterials, Matrix4x4.identity, false, bag, materials);
                Crushed++;
                var box = f.sharedMesh.bounds;
                Bag top = bag;
                if (!BuildingInterior.IsFurniture(child))
                {
                    for (int k = 0; k < 3; k++)
                    {
                        var normal = new Vector3(Random.Range(-.3f, .3f), 1, Random.Range(-.3f, .3f)).normalized;
                        var through = box.center + new Vector3(Random.Range(-.3f, .3f) * box.size.x, 0, Random.Range(-.3f, .3f) * box.size.z);
                        through.y = box.min.y + Random.Range(.35f, 1.3f);
                        Bag below = new Bag { open = true }, above = new Bag { open = true };
                        Cut(bag, normal, Vector3.Dot(normal, through), Color.white, null, below, above);
                        if (k == 0) top = above;
                        bag = below;
                    }
                    var used = new List<Material>();
                    var mesh = new Mesh { name = Stubs };
                    Write(bag, Vector3.zero, mesh, materials, used);
                    f.sharedMesh = mesh;
                    r.sharedMaterials = used.ToArray();
                    BuildingInterior.Own(child.gameObject, mesh);
                    child.name = Stubs;
                }
                if (flying)
                {
                    var bits = new List<Part>();
                    Split(top, 1, 4, box.center, .8f, 2f, Color.white, new System.Random(Random.Range(1, int.MaxValue)), bits);
                    foreach (var bit in bits) Shard(child, bit, materials, child.TransformPoint(new Vector3(box.center.x, box.min.y - 2, box.center.z)), 6);
                }
                if (child.name != Stubs) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
            }
        }

        static void BurstAt(Vector3 at, Vector3 way, float strength, Piece of)
        {
            if (DustEmitter.Instance) DustEmitter.Instance.Masonry(at, way, strength, CedarRally.DirtSite.SampleMasonryColor(of.TryGetComponent(out MeshRenderer look) ? look.sharedMaterials : null));
        }

        // ---- a chunk into shards ----

        /// <summary>Gone to pieces too small to stand on.</summary>
        internal static void Pulverise(Piece p, Vector3 center, float speed, Vector3 push, bool grains)
        {
            var look = p.GetComponent<MeshRenderer>();
            var bounds = p.Box.bounds;
            if (!p.Box.enabled || CedarRally.SessionManager.IsReplica) return;
            int seed = Random.Range(1, int.MaxValue);
            Show(p, center, speed, seed);
            if (grains) CedarRally.DirtSite.TryEmitMasonry(bounds, push * .5f, look ? look.sharedMaterials : null, 1f);
            if (!p.IsFragment) CedarRally.StructuralReplication.Cosmetic(p, center, Vector3.right * speed, seed);
            if (!p.Vaporise()) return;
            Burst++;
            Destroy(p.gameObject);
        }

        static void Show(Piece p, Vector3 center, float speed, int seed)
        {
            var materials = new List<Material>();
            var bag = Read(p, materials, out var bare);
            var bounds = p.Box.bounds;
            if (bag != null)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var parts = new List<Part>();
                Split(bag, 1, ShardDepth, p.transform.InverseTransformPoint(p.Box.ClosestPoint(center)), SmallShard, LargeShard, bare, new System.Random(seed), parts);
                foreach (var part in parts) Shard(p.transform, part, materials, center, speed);
                WorstMs = System.Math.Max(WorstMs, clock.Elapsed.TotalMilliseconds);
            }
            BurstAt(bounds.center, (bounds.center - center).normalized, 1, p);
            if (DustEmitter.Instance) DustEmitter.Instance.Burst(bounds, 2);
            if (GameAudio.Instance) GameAudio.Instance.Rubble(bounds.center, 9000);
        }

        static void Shards(Piece p, Part from, List<Material> materials, Vector3 center, float speed, bool fine)
        {
            var parts = new List<Part>();
            Split(from.bag, 1, 3, p.transform.InverseTransformPoint(center), SmallShard, fine ? SmallShard * 2 : LargeShard, materials[Cap].shader.name == "Alliant/VertexColor" ? Bare : Color.white, new System.Random(from.n), parts);
            foreach (var part in parts) Shard(p.transform, part, materials, center, speed);
        }

        static readonly List<Material> shardLook = new List<Material>();

        static void Shard(Transform of, Part part, List<Material> materials, Vector3 center, float speed)
        {
            Vector3 at = of.TransformPoint(part.box.center), dir = (at - center).normalized;
            if (dir.y < 0) dir.y *= -.5f;
            dir = (dir + Vector3.up * .45f + Random.insideUnitSphere * .5f).normalized;
            var size = part.box.size;
            float fast = speed * Random.Range(.12f, .95f) / (1 + Mathf.Sqrt(size.x * size.y * size.z));
            CosmeticDebris.Shard(mesh => Write(part.bag, part.box.center, mesh, materials, shardLook), shardLook, at, of.rotation, of.lossyScale, dir * fast, Mathf.Min(size.x, Mathf.Min(size.y, size.z)));
        }

        // ---- on a client ----

        internal static List<(Piece, int)> Replica(Piece p, Vector3 hit, int seed, bool landed, bool live)
        {
            var chunks = Chunks(p, hit, seed, landed, live, out var crater, out var materials);
            if (chunks == null) return null;
            foreach (var (piece, _) in chunks) piece.ReplicaChunk();
            if (!live || landed) return chunks;
            var at = p.transform.TransformPoint(hit);
            if (crater.bag != null) Shards(p, crater, materials, at + Vector3.up * .3f, 12, true);
            BurstAt(at, Vector3.up, 1, p);
            return chunks;
        }

        internal static void ReplicaPulverise(Piece p, Vector3 center, float speed, int seed, bool live)
        {
            if (!live || !p.Box.enabled) return;
            var look = p.GetComponent<MeshRenderer>();
            CedarRally.DirtSite.TryEmitMasonry(p.Box.bounds, (p.Box.bounds.center - center).normalized * speed * .4f, look ? look.sharedMaterials : null, 1f);
            Show(p, center, speed, seed);
        }
    }
}
