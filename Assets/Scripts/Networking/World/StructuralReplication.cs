using AlliantTower;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CedarRally
{
    // High bits select a build-sorted source array. Remaining bits address the
    // cutter's piece and wall fragment, independent of runtime instantiation order.
    public sealed partial class StructuralReplication : MonoBehaviour
    {
        const ulong Building = 1UL << 60, Graph = 2UL << 60, Span = 3UL << 60,
            Tree = 4UL << 60, Prop = 5UL << 60, TypeMask = 15UL << 60;
        readonly string Channel = SessionManager.Channel("cr.world"), Motion = SessionManager.Channel("cr.rubble"),
            RepairChannel = SessionManager.Channel("cr.repair");
        enum ActionKind : byte { Split, Shatter, Loose, Removed, Collapse, Bridge, FarBridge, CityBody, Cosmetic, Rest, Fracture }
        struct Change : INetworkSerializeByMemcpy
        {
            public ulong id;
            public uint tick;
            public ActionKind action;
            public Vector3 position;
            public Quaternion rotation;
            public float value;
            public int seed;

            public WorldChange Record()
            {
                using var stream = new MemoryStream(40);
                using var w = new BinaryWriter(stream);
                w.Write(tick); w.Write((byte)action);
                w.Write(position.x); w.Write(position.y); w.Write(position.z);
                w.Write(rotation.x); w.Write(rotation.y); w.Write(rotation.z); w.Write(rotation.w);
                w.Write(value); w.Write(seed);
                var kind = (id & TypeMask) >= Tree ? WorldKind.StreetObject :
                    action is ActionKind.Loose or ActionKind.Rest ? WorldKind.Rubble : WorldKind.Structure;
                return new WorldChange(id, kind, InterestManager.Cell(position.x, position.z), stream.ToArray());
            }
            public static Change Decode(WorldChange r)
            {
                using var b = new BinaryReader(new MemoryStream(r.Data.ToArray()));
                return new Change { id = r.Id, tick = b.ReadUInt32(), action = (ActionKind)b.ReadByte(),
                    position = new Vector3(b.ReadSingle(), b.ReadSingle(), b.ReadSingle()),
                    rotation = new Quaternion(b.ReadSingle(), b.ReadSingle(), b.ReadSingle(), b.ReadSingle()),
                    value = b.ReadSingle(), seed = b.ReadInt32() };
            }
        }

        static StructuralReplication active;
        int payload;
        float sampleStart, rate;
        public static float DebrisBytesPerSecond => active ? active.rate : 0;
        readonly HashSet<ulong> resting = new();
        struct Blend
        {
            public Vector3 from;
            public Quaternion rotation;
            public float start, duration;
        }
        readonly Dictionary<ulong, Blend> blends = new();
        NetworkManager net;
        NetworkBootstrap map;
        readonly Dictionary<Component, ulong> sources = new();
        readonly Dictionary<Component, int> sections = new();
        readonly Dictionary<ulong, Transform> objects = new();
        readonly Dictionary<ulong, Change> moving = new(), dirty = new(), latest = new();
        readonly Dictionary<ulong, uint> applied = new();
        readonly Queue<Change> queue = new();
        WorldState state = new();
        uint tick;
        float next, verify;
        bool Server => net && net.IsServer && net.IsListening;
        readonly HashSet<ulong> loose = new();
        internal static int LooseCount => active ? active.loose.Count : 0;
        static bool Recording => active && active.Server;
        public static bool Loading => active && !active.Server && (active.waiting || active.queue.Count > 0);
        internal static int WorldCount => active ? active.state.Count : 0;
        internal static long WorldRevision => active ? active.state.Revision : 0;
        static ulong Root(ulong type, int i) => type | ((ulong)i << 32);
        static int Index(ulong id) => (int)((id & ~TypeMask) >> 32);

        public void Initialize(NetworkManager manager)
        {
            net = manager;
            active = this;
            map = FindAnyObjectByType<NetworkBootstrap>();
            for (int i = 0; i < map.buildings.Length; i++)
            {
                var b = map.buildings[i];
                sources[b] = Root(Building, i);
                if (b.Ready) Prepared(b);
            }
            for (int i = 0; i < map.graphs.Length; i++)
                if (!sources.ContainsKey(map.graphs[i])) sources[map.graphs[i]] = Root(Graph, i);
            for (int i = 0; i < map.bridges.Length; i++) sources[map.bridges[i]] = Root(Span, i);
            var m = net.CustomMessagingManager;
            m.RegisterNamedMessageHandler(Channel, Receive);
            m.RegisterNamedMessageHandler(Motion, ReceiveMotion);
            m.RegisterNamedMessageHandler(RepairChannel, RequestSnapshot);
            net.OnClientConnectedCallback += Joined;
            net.OnClientDisconnectCallback += Left;
            waiting = !net.IsServer;
            retryAt = Time.unscaledTime + 3;                                      // normally the host's snapshot is already on its way
            if (Server) foreach (var id in net.ConnectedClientsIds) Joined(id);
        }

        void OnDestroy()
        {
            if (active == this) active = null;
            if (!net) return;
            net.OnClientConnectedCallback -= Joined;
            net.OnClientDisconnectCallback -= Left;
            if (net.CustomMessagingManager == null) return;
            foreach (string channel in new[] { Channel, Motion, RepairChannel })
                net.CustomMessagingManager.UnregisterNamedMessageHandler(channel);
        }

        public static void Prepared(BreakableBuilding b)
        {
            if (!active || !active.sources.TryGetValue(b, out var id)) return;
            active.sources[b.Graph] = id;
            if (Recording) active.Store(id, ActionKind.Split, b.transform.position);
        }

        public static void Collapsed(BreakableBuilding b, Vector3 origin, float severity)
        {
            if (Recording && active.sources.TryGetValue(b, out var id))
                active.Store(id, ActionKind.Collapse, origin, severity);
        }

        public static void Bridge(Skywalk bridge, bool far)
        {
            if (Recording && active.sources.TryGetValue(bridge, out var id))
                active.Store(id, far ? ActionKind.FarBridge : ActionKind.Bridge, bridge.transform.position);
        }

        public static void Section(Component source, Piece piece)
        {
            if (!active || !source || !active.sources.TryGetValue(source, out ulong id)) return;
            active.sections.TryGetValue(source, out int n);
            active.sections[source] = ++n;
            piece.NetworkKey = id | ((ulong)n << 12);
            active.objects[piece.NetworkKey] = piece.transform;
        }

        ulong Key(Piece p)
        {
            if (p.NetworkKey != 0) return p.NetworkKey;
            var parent = p.IsFragment ? p.Wall.ParentPiece : p;
            if (!parent.Graph || !sources.TryGetValue(parent.Graph, out var id)) return 0;
            return p.NetworkKey = id | ((ulong)(parent.Index + 1) << 12) | (uint)p.FragmentIndex;
        }

        public static void Shattered(Piece p)
        {
            if (!Recording) return;
            ulong id = active.Key(p);
            if (id == 0) return;
            active.moving.Remove(id);
            active.resting.Remove(id);
            active.awake.Remove(id);
            // A wall that shatters on landing replaces its Loose record, so this has to say where it lies.
            active.Store(id, ActionKind.Shatter, p.transform.position, p.IsBroken ? 1 : 0, p.transform.rotation);
        }

        // Chunks of a split lump: the lump's number, and a fragment number that no wall has
        const ulong ChunkBit = 2048;
        readonly HashSet<ulong> split = new();

        /// <summary>A lump of rubble has split into chunks. The seed cuts it the same way on every machine.</summary>
        public static void Fractured(Piece p, Vector3 hit, int seed, bool landed)
        {
            if (!Recording) return;
            ulong id = active.Key(p);
            if (id == 0) return;
            active.moving.Remove(id);
            active.resting.Remove(id);
            active.awake.Remove(id);
            active.dirty[id] = new Change { id = id, tick = ++active.tick, action = ActionKind.Fracture, position = p.transform.position,
                rotation = new Quaternion(hit.x, hit.y, hit.z, landed ? 1 : 0), seed = seed, value = SessionManager.Clock };
        }

        public static void Chunk(Piece lump, Piece chunk, int n)
        {
            if (!active || lump.NetworkKey == 0) return;
            chunk.NetworkKey = lump.NetworkKey | ChunkBit | (uint)n;
            active.objects[chunk.NetworkKey] = chunk.transform;
        }

        // Reuse the pose payload for an impact and impulse. Only live deltas
        // carry a playable timestamp on the receiving side.
        public static void Cosmetic(Piece p, Vector3 impact, Vector3 impulse, int seed)
        {
            if (!Recording) return;
            ulong id = active.Key(p);
            if (id == 0) return;
            active.moving.Remove(id);
            active.resting.Remove(id);
            active.awake.Remove(id);
            active.dirty[id] = new Change { id = id, tick = ++active.tick,
                action = ActionKind.Cosmetic, position = impact, seed = seed,
                rotation = new Quaternion(impulse.x, impulse.y, impulse.z, 0),
                value = SessionManager.Clock };
        }

        public static void Detached(Piece p)
        {
            if (!Recording) return;
            ulong id = active.Key(p);
            if (id != 0) active.Track(id, p.transform, ActionKind.Loose);
        }

        public static void Gone(Piece p)
        {
            if (!Recording || p.NetworkKey == 0 || (!active.moving.Remove(p.NetworkKey) && !active.resting.Remove(p.NetworkKey))) return;
            active.awake.Remove(p.NetworkKey);
            active.Store(p.NetworkKey, ActionKind.Removed, p.transform.position);
            active.objects.Remove(p.NetworkKey);
        }

        public static void City(int index, bool tree, GameObject go)
        {
            if (!active) return;
            var id = Root(tree ? Tree : Prop, index);
            if (Recording)
            {
                if (go) active.Track(id, go.transform, ActionKind.CityBody);
                else active.Store(id, ActionKind.Removed, Vector3.zero);
            }
            else if (go)
            {
                go.GetComponent<Rigidbody>().isKinematic = true;
                active.objects[id] = go.transform;
            }
        }

        void Store(ulong id, ActionKind kind, Vector3 position, float value = 0, Quaternion rotation = default)
        {
            dirty[id] = new Change { id = id, action = kind, tick = ++tick, position = position, rotation = rotation, value = value };
        }

        void Track(ulong id, Transform t, ActionKind kind)
        {
            resting.Remove(id);
            objects[id] = t;
            dirty[id] = moving[id] = new Change { id = id, action = kind, position = t.position,
                rotation = t.rotation, tick = ++tick, value = SessionManager.Clock };
        }

        bool Apply(Change c)
        {
            ulong id = c.id;
            if (applied.TryGetValue(id, out uint previous) && previous >= c.tick) return true;
            int i = Index(id);
            var type = id & TypeMask;
            if (type == Tree || type == Prop)
            {
                if (!CityLifeManager.Instance || !CityLifeManager.Instance.Ready) return false;
                CityLifeManager.Instance.ReplicaObject(i, type == Tree, c.action == ActionKind.Removed, SessionManager.Clock - c.value);
                if (objects.TryGetValue(id, out var city) && city)
                {
                    if (c.action == ActionKind.Removed) Destroy(city.gameObject);
                    else city.SetPositionAndRotation(c.position, c.rotation);
                }
            }
            else if (c.action == ActionKind.Collapse)
                DistantCollapse.Hit(map.buildings[i], c.position, c.value);
            else if (c.action == ActionKind.Split)
                map.buildings[i].Prepare();
            else if (c.action == ActionKind.FarBridge) map.bridges[i].FallDistant();
            else if (c.action == ActionKind.Bridge) map.bridges[i].Fall(Vector3.zero);
            else
            {
                if (!objects.TryGetValue(id, out var t))
                {
                    if ((id & ChunkBit) != 0) return split.Contains(id & ~4095UL);   // it appears once its lump has split
                    if (type == Span) return false;                               // its sections appear once the bridge record is applied
                    if (type == Building && !map.buildings[i].Ready) return false;
                    var g = type == Building ? map.buildings[i].Graph : map.graphs[i];
                    int n = (int)((uint)id >> 12) - 1;
                    if (!g || n < 0 || n >= g.pieces.Length || !g.pieces[n])
                        throw new InvalidDataException("Missing structure " + id);
                    var part = g.pieces[n];
                    int fragment = (int)(id & 4095);
                    if (fragment != 0) part = part.Wall.NetworkFragment(fragment - 1);
                    if (c.action == ActionKind.Cosmetic)
                        t = part ? part.transform : null; // Already retired on repair replay.
                    else t = objects[id] = part.transform;
                }
                if (t)
                {
                    var piece = t.GetComponent<Piece>();
                    if (piece.Resting) DebrisManager.Instance?.ReplicaRest(piece, false);
                    if (c.action == ActionKind.Fracture)
                    {
                        loose.Remove(id);
                        if (split.Add(id))
                        {
                            piece.ApplyReplica(false);
                            piece.NetworkKey = id;
                            var chunks = PieceFracture.Replica(piece, new Vector3(c.rotation.x, c.rotation.y, c.rotation.z), c.seed, c.rotation.w > .5f,
                                c.value >= 0 && SessionManager.Clock - c.value < 1f);
                            if (chunks != null) foreach (var (chunk, n) in chunks) { Chunk(piece, chunk, n); loose.Add(chunk.NetworkKey); }
                            piece.ApplyReplica(true);
                        }
                    }
                    else if (c.action == ActionKind.Cosmetic && !piece.IsFragment)
                    {
                        PieceFracture.ReplicaPulverise(piece, c.position, c.rotation.x, c.seed, c.value >= 0 && SessionManager.Clock - c.value < 1f);
                        piece.ApplyReplica(true);
                        loose.Remove(id);
                    }
                    else if (c.action == ActionKind.Cosmetic)
                    {
                        var impulse = new Vector3(c.rotation.x, c.rotation.y, c.rotation.z);
                        piece.Wall.ReplicaCosmetic(piece, c.position, impulse, c.seed,
                            c.value >= 0 && SessionManager.Clock - c.value < 1f);
                    }
                    else if (c.action == ActionKind.Shatter)
                    {
                        loose.Remove(id);
                        if (c.value > 0)
                        {
                            piece.ApplyReplica(false);
                            t.SetPositionAndRotation(c.position, c.rotation);
                        }
                        piece.Wall.NetworkShatter(c.position);
                    }
                    else
                    {
                        piece.ApplyReplica(c.action == ActionKind.Removed);
                        if (c.action == ActionKind.Removed) loose.Remove(id);
                        else
                        {
                            loose.Add(id);
                            piece.Box.enabled = true;
                            t.SetPositionAndRotation(c.position, c.rotation);
                            if (c.action == ActionKind.Rest) DebrisManager.Instance?.ReplicaRest(piece, true);
                        }
                    }
                }
            }
            blends.Remove(id);
            applied[id] = c.tick;
            return true;
        }

        // What each peer has been sent. Everything goes out through Pump, so a big collapse
        // or a late joiner never has more queued than the transport can hold.
        sealed class Peer
        {
            public ulong id;
            public byte[] snapshot;
            public int offset;                                                    // -1: Start is still to go
            public long sent;
            public float budget;
        }
        const float MessagesPerSecond = 240, Burst = 48;                          // about 260 KB/s each
        readonly List<Peer> peers = new();
        readonly Dictionary<ulong, float> lastRepair = new();
        readonly List<ulong> ids = new();
        readonly List<Change> changes = new();
        readonly HashSet<ulong> awake = new();
        readonly MemoryStream incoming = new();
        bool waiting, receiving, logged;
        float retryAt;
        enum Message : byte { Start, Part, End, Delta, Verify }

        void Joined(ulong id)
        {
            if (!Server || id == 0 || Find(id) != null) return;
            var peer = new Peer { id = id, budget = Burst };
            peers.Add(peer);
            Begin(peer);
        }

        Peer Find(ulong id)
        {
            foreach (var peer in peers) if (peer.id == id) return peer;
            return null;
        }

        void Left(ulong id)
        {
            peers.RemoveAll(peer => peer.id == id);
            lastRepair.Remove(id);
        }

        void RequestSnapshot(ulong sender, FastBufferReader r)
        {
            var peer = Server && sender != 0 ? Find(sender) : null;
            if (peer == null || peer.snapshot != null && peer.offset < 0) return;
            if (lastRepair.TryGetValue(sender, out float until) && until > Time.unscaledTime) return;
            lastRepair[sender] = Time.unscaledTime + 2;
            Debug.Log($"CRNET repair peer={sender}");
            Begin(peer);
        }

        void Begin(Peer peer)
        {
            peer.snapshot = state.Snapshot();
            peer.sent = state.Revision;
            peer.offset = -1;
            Debug.Log($"CRNET snapshot peer={peer.id} revision={state.Revision} bytes={peer.snapshot.Length}");
        }

        void Pump(Peer peer)
        {
            peer.budget = Mathf.Min(Burst, peer.budget + Time.unscaledDeltaTime * MessagesPerSecond);
            using var writer = new FastBufferWriter(1120, Allocator.Temp);
            while (peer.budget >= 1 && peer.snapshot != null)
            {
                writer.Seek(0); writer.Truncate();
                if (peer.offset < 0)
                {
                    writer.WriteByteSafe((byte)Message.Start);
                    peer.offset = 0;
                }
                else if (peer.offset < peer.snapshot.Length)
                {
                    int size = Math.Min(1050, peer.snapshot.Length - peer.offset);
                    writer.WriteByteSafe((byte)Message.Part);
                    writer.WriteBytesSafe(peer.snapshot, size, peer.offset);
                    peer.offset += size;
                }
                else
                {
                    writer.WriteByteSafe((byte)Message.End);
                    peer.snapshot = null;
                }
                Send(peer.id, writer);
                peer.budget--;
            }
            if (peer.budget < 1 || peer.sent == state.Revision) return;
            // It fell too far behind for the journal: start over from a fresh snapshot.
            if (!state.TryReplayAfter(peer.sent, out var missed)) { Begin(peer); return; }
            foreach (var transaction in missed)
            {
                if (peer.budget < 1) return;
                writer.Seek(0); writer.Truncate();
                writer.WriteByteSafe((byte)Message.Delta);
                writer.WriteValueSafe(transaction.Revision);
                writer.WriteByteSafe((byte)transaction.Changes.Count);
                foreach (var change in transaction.Changes) writer.WriteValueSafe(Change.Decode(change));
                Send(peer.id, writer);
                peer.sent = transaction.Revision;
                peer.budget--;
            }
        }

        void Send(ulong id, FastBufferWriter w)
        {
            payload += w.Length;
            net.CustomMessagingManager.SendNamedMessage(Channel, id, w, NetworkDelivery.ReliableSequenced);
        }

        void Repair()
        {
            if (Time.unscaledTime < retryAt || !net.IsConnectedClient) return;
            retryAt = Time.unscaledTime + 3;
            waiting = true;
            using var w = new FastBufferWriter(1, Allocator.Temp);
            w.WriteByteSafe(1);
            net.CustomMessagingManager.SendNamedMessage(RepairChannel, 0, w);
        }

        void Receive(ulong sender, FastBufferReader r)
        {
            if (sender != 0 || Server) return;
            payload += r.Length;
            r.ReadByteSafe(out byte mode);
            switch ((Message)mode)
            {
                case Message.Start:
                    incoming.SetLength(0);
                    waiting = receiving = true;
                    retryAt = Time.unscaledTime + 10;
                    break;
                case Message.Part:
                    if (!receiving) return;                                       // the tail of one that began before this peer was ready
                    retryAt = Time.unscaledTime + 10;
                    int size = r.Length - r.Position;
                    if (incoming.Length + size > 150000000) throw new InvalidDataException("World snapshot too large");
                    var part = new byte[size];
                    r.ReadBytesSafe(ref part, size);
                    incoming.Write(part, 0, size);
                    break;
                case Message.End:
                    if (!receiving) return;
                    receiving = false;
                    state = WorldState.Restore(incoming.ToArray());
                    queue.Clear();
                    applied.Clear();
                    loose.Clear();
                    latest.Clear();
                    blends.Clear();
                    foreach (var record in state.Records)
                    {
                        var c = Change.Decode(record);
                        if (c.action is ActionKind.Cosmetic or ActionKind.Fracture) c.value = -1;
                        queue.Enqueue(c);
                    }
                    waiting = false;
                    Debug.Log($"CRNET restored revision={state.Revision} count={state.Count}");
                    break;
                case Message.Delta:
                    if (waiting) return;
                    r.ReadValueSafe(out long revision);
                    if (revision <= state.Revision) return;
                    if (revision != state.Revision + 1) { Repair(); return; }
                    r.ReadByteSafe(out byte count);
                    var records = new WorldChange[count];
                    for (int i = 0; i < count; i++)
                    {
                        r.ReadValueSafe(out Change c);
                        records[i] = c.Record();
                        queue.Enqueue(c);
                    }
                    state.Apply(new WorldTransaction(revision, records));
                    break;
                case Message.Verify:
                    if (waiting) return;
                    r.ReadValueSafe(out long watermark);
                    var hash = new byte[32];
                    r.ReadBytesSafe(ref hash, hash.Length);
                    if (watermark != state.Revision || !hash.SequenceEqual(state.Checksum())) Repair();
                    else Debug.Log($"CRNET world verified revision={watermark}");
                    break;
            }
        }

        void ReceiveMotion(ulong sender, FastBufferReader r)
        {
            if (sender != 0 || Server || waiting) return;
            payload += r.Length;
            r.ReadByteSafe(out byte count);
            for (int i = 0; i < count; i++)
            {
                r.ReadValueSafe(out Change c);
                if (applied.TryGetValue(c.id, out var last) && last >= c.tick) continue;
                if (latest.TryGetValue(c.id, out var old) && old.tick >= c.tick) continue;
                latest[c.id] = c;
                blends.Remove(c.id);
            }
        }

        void Render()
        {
            if (waiting)
            {
                if (net.IsConnectedClient && Time.unscaledTime > retryAt) Repair();
                return;
            }
            var budget = System.Diagnostics.Stopwatch.StartNew();
            for (int n = queue.Count; n > 0 && budget.Elapsed.TotalMilliseconds < 3; n--)
            {
                Change c = queue.Dequeue();
                if (!Apply(c)) queue.Enqueue(c);
            }
            ids.Clear();
            foreach (var entry in latest)
            {
                if (!applied.TryGetValue(entry.Key, out uint last)) continue;
                if (last < entry.Value.tick && objects.TryGetValue(entry.Key, out var t) && t)
                {
                    if (!blends.TryGetValue(entry.Key, out var blend))
                    {
                        if (t.TryGetComponent<Piece>(out var piece) && piece.Resting)
                            DebrisManager.Instance?.ReplicaRest(piece, false);
                        var d = Player.Instance ? entry.Value.position - Player.Instance.Position : Vector3.zero;
                        blends[entry.Key] = blend = new Blend { from = t.position, rotation = t.rotation,
                            start = Time.unscaledTime, duration = InterestManager.SnapshotHz(d.x, d.z) == 5 ? .2f : .05f };
                    }
                    float alpha = (Time.unscaledTime - blend.start + Time.unscaledDeltaTime) / blend.duration;
                    t.SetPositionAndRotation(Vector3.Lerp(blend.from, entry.Value.position, alpha),
                        Quaternion.Slerp(blend.rotation, entry.Value.rotation, alpha));
                    if (alpha < 1) continue;
                    applied[entry.Key] = entry.Value.tick;
                }
                ids.Add(entry.Key);
            }
            foreach (ulong id in ids) { latest.Remove(id); blends.Remove(id); }
            if (queue.Count == 0 && state.Count > 0 && !logged)
            {
                logged = true;
                Debug.Log($"CRNET world applied revision={state.Revision} count={state.Count}");
            }
        }

        void Flush()
        {
            if (dirty.Count == 0) return;
            changes.Clear();
            changes.AddRange(dirty.Values);
            dirty.Clear();
            for (int start = 0; start < changes.Count; start += 18)
            {
                int count = Math.Min(18, changes.Count - start);
                var records = new WorldChange[count];
                for (int i = 0; i < count; i++) records[i] = changes[start + i].Record();
                state.Commit(records);
            }
        }

        int frame;
        void StreamMotion()
        {
            ++frame;
            changes.Clear();
            ids.Clear();
            ids.AddRange(moving.Keys);
            foreach (ulong id in ids)
            {
                var t = objects[id];
                if (!t)
                {
                    moving.Remove(id);
                    objects.Remove(id);
                    awake.Remove(id);
                    Store(id, ActionKind.Removed, Vector3.zero);
                    continue;
                }
                var c = moving[id];
                if (c.action == ActionKind.Loose && t.TryGetComponent<Piece>(out var piece) && piece.Resting)
                {
                    moving.Remove(id);
                    awake.Remove(id);
                    resting.Add(id);
                    Store(id, ActionKind.Rest, t.position, rotation: t.rotation);
                    continue;
                }
                if (c.position == t.position && c.rotation == t.rotation)
                {
                    if (awake.Remove(id)) { c.tick = ++tick; dirty[id] = moving[id] = c; }
                    continue;
                }
                c.position = t.position;
                c.rotation = t.rotation;
                c.tick = ++tick;
                moving[id] = c;
                if (awake.Add(id)) dirty[id] = c;
                changes.Add(c);
            }
            foreach (var peer in peers)
            {
                var player = PlayerRegistry.LookupPlayer(peer.id);
                if (!player) continue;
                var at = player.Position;
                using var w = new FastBufferWriter(1120, Allocator.Temp);
                byte count = 0;
                w.WriteByteSafe(0);
                foreach (var c in changes)
                {
                    var d = c.position - at;
                    int rate = InterestManager.SnapshotHz(d.x, d.z);
                    if (rate == 0 || rate == 5 && frame % 4 != 0) continue;
                    w.WriteValueSafe(c);
                    if (++count < 18) continue;
                    PushMotion(peer.id, w, count);
                    w.Seek(0); w.Truncate(); w.WriteByteSafe(0);
                    count = 0;
                }
                if (count != 0) PushMotion(peer.id, w, count);
            }
        }

        void PushMotion(ulong peer, FastBufferWriter w, byte count)
        {
            int end = w.Position;
            w.Seek(0); w.WriteByteSafe(count); w.Seek(end);
            payload += end;
            net.CustomMessagingManager.SendNamedMessage(Motion, peer, w, NetworkDelivery.UnreliableSequenced);
        }

        bool exercised;
        void LateUpdate()
        {
            if (!net || !net.IsListening) return;
            float elapsed = Time.unscaledTime - sampleStart;
            if (elapsed >= 1)
            {
                rate = payload / elapsed;
                payload = 0;
                sampleStart = Time.unscaledTime;
            }
            if (!Server) { Render(); return; }
            if (!exercised && NetworkPlayer.Exercise && peers.Count >= 2)
            {
                exercised = true;
                var origin = Player.Instance.Position;
                var building = map.buildings.Where(b => b && b.isActiveAndEnabled && b.GetComponent<MeshFilter>())
                    .OrderBy(b => b.GetComponent<Renderer>().bounds.SqrDistance(origin)).First();
                var point = building.GetComponent<MeshCollider>().ClosestPointOnBounds(origin);
                building.Hit(point, 6, 5000, 12);
                StartCoroutine(ExerciseBreak(building));
            }
            if (Time.unscaledTime >= next)
            {
                next = Time.unscaledTime + .05f;
                StreamMotion();
            }
            Flush();
            foreach (var peer in peers) Pump(peer);
            if (Time.unscaledTime >= verify && peers.Count != 0)
            {
                verify = Time.unscaledTime + 10;
                using var w = new FastBufferWriter(48, Allocator.Temp);
                w.WriteByteSafe((byte)Message.Verify);
                w.WriteValueSafe(state.Revision);
                w.WriteBytesSafe(state.Checksum(), 32);
                foreach (var peer in peers)
                    if (peer.snapshot == null && peer.sent == state.Revision) Send(peer.id, w);
            }
        }

        System.Collections.IEnumerator ExerciseBreak(BreakableBuilding building)
        {
            while (!building.Ready) yield return null;
            foreach (var p in building.Graph.pieces)
                if (p && !p.IsBroken && p.kind != PieceKind.Column)
                {
                    p.Break(Vector3.up * 4);
                    Debug.Log($"CRNET host broke piece={p.NetworkKey}");
                    yield break;
                }
        }
    }
}
