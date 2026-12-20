using System;
using System.Collections.Generic;
using System.IO;

namespace CedarRally
{
    public enum WorldKind : byte
    {
        Remove, Structure, Rubble, StreetObject, Vehicle, Player, Charge, Artillery, Effect, Interior
    }

    // One immutable replacement per globally unique object ID. A destroyed authored
    // object has a persistent damage record. Remove only erases transient records.
    public sealed class WorldChange
    {
        public readonly ulong Id;
        public readonly WorldKind Kind;
        public readonly (int x, int z) Cell;
        readonly byte[] data;
        public ReadOnlySpan<byte> Data => data;
        internal const int MaxBytes = 1024 * 1024;

        public WorldChange(ulong id, WorldKind kind, (int x, int z) cell, byte[] payload)
        {
            if ((byte)kind > (byte)WorldKind.Interior || payload == null || payload.Length > MaxBytes ||
                (kind == WorldKind.Remove && payload.Length != 0))
                throw new ArgumentException("Invalid world record");
            Id = id;
            Kind = kind;
            Cell = cell;
            data = (byte[])payload.Clone();
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write(Id);
            writer.Write((byte)Kind);
            writer.Write(Cell.x);
            writer.Write(Cell.z);
            writer.Write(data.Length);
            writer.Write(data);
        }
    }

    public sealed class WorldTransaction
    {
        public readonly long Revision;
        public readonly IReadOnlyList<WorldChange> Changes;

        public WorldTransaction(long revision, params WorldChange[] changes)
        {
            if (revision <= 0 || changes == null || changes.Length == 0 ||
                Array.IndexOf(changes, null) >= 0) throw new ArgumentException("Invalid world transaction");
            Revision = revision;
            Changes = Array.AsReadOnly((WorldChange[])changes.Clone());
        }
    }

    // Main-thread journal. Take a compressed snapshot, then request all revisions
    // after its watermark once the joining peer has finished reconstructing it.
    public sealed partial class WorldState
    {
        readonly SortedDictionary<ulong, WorldChange> records = new SortedDictionary<ulong, WorldChange>();
        readonly Dictionary<(int, int), SortedSet<ulong>> cells = new Dictionary<(int, int), SortedSet<ulong>>();
        readonly Queue<WorldTransaction> history = new Queue<WorldTransaction>();
        const int HistoryLimit = 1024;
        const int HistoryBytes = 32 * 1024 * 1024;
        long retainedBytes;
        public long Revision { get; private set; }
        public int Count => records.Count;
        public IEnumerable<WorldChange> Records => records.Values;
        public IEnumerable<(int x, int z)> ActiveCells => cells.Keys;

        public IEnumerable<WorldChange> InCell((int x, int z) cell)
        {
            if (cells.TryGetValue(cell, out var ids))
                foreach (ulong id in ids) yield return records[id];
        }

        void Replace(WorldChange entry)
        {
            if (records.TryGetValue(entry.Id, out var prior))
            {
                var previous = cells[prior.Cell];
                previous.Remove(entry.Id);
                if (previous.Count == 0) cells.Remove(prior.Cell);
            }
            if (entry.Kind == WorldKind.Remove)
            {
                records.Remove(entry.Id);
                return;
            }
            records[entry.Id] = entry;
            if (!cells.TryGetValue(entry.Cell, out var ids))
                cells.Add(entry.Cell, ids = new SortedSet<ulong>());
            ids.Add(entry.Id);
        }

        public WorldTransaction Commit(params WorldChange[] changes)
        {
            var transaction = new WorldTransaction(checked(Revision + 1), changes);
            Apply(transaction);
            return transaction;
        }

        public bool Apply(WorldTransaction transaction)
        {
            if (transaction.Revision <= Revision) return false;
            if (transaction.Revision != Revision + 1) throw new InvalidDataException("Missing world revision");
            foreach (var change in transaction.Changes)
            {
                Replace(change);
                retainedBytes += change.Data.Length + 64;
            }
            Revision = transaction.Revision;
            history.Enqueue(transaction);
            while (history.Count > HistoryLimit || retainedBytes > HistoryBytes)
                foreach (var old in history.Dequeue().Changes)
                    retainedBytes -= old.Data.Length + 64;
            return true;
        }

        // A false result means the peer needs a fresh snapshot.
        public bool TryReplayAfter(long revision, out List<WorldTransaction> result)
        {
            result = new List<WorldTransaction>();
            if (revision < Revision - history.Count || revision > Revision) return false;
            foreach (var entry in history)
                if (entry.Revision > revision) result.Add(entry);
            return true;
        }
    }
}
