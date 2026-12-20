using System;
using System.IO;
using System.Linq;

namespace CedarRally.EditorTools
{
    public static class WorldStateCheck
    {
#if UNITY_EDITOR
        [UnityEditor.MenuItem("Tools/Cedar Rally/Check World State")]
#endif
        public static void Run()
        {
            void Check(bool ok, string test)
            {
                if (!ok) throw new InvalidOperationException("World state failed: " + test);
            }

            Check(InterestManager.Cell(-.01f, 256f) == (-1, 1), "negative and boundary cells");
            Check(InterestManager.SnapshotHz(512, 0) == 20 && InterestManager.SnapshotHz(513, 0) == 5 &&
                InterestManager.SnapshotHz(0, 1500) == 5 && InterestManager.SnapshotHz(1501, 0) == 0 &&
                InterestManager.SnapshotHz(1700, 0, threat: true) == 20 &&
                InterestManager.SnapshotHz(1700, 0, player: true) == 5, "relevance");

            var host = new WorldState();
            var data = new byte[4096];
            var wall = new WorldChange(4, WorldKind.Structure, (1, 2), data);
            var slab = new WorldChange(2, WorldKind.Rubble, (1, 2), data);
            data[0] = 1;
            Check(wall.Data[0] == 0, "immutable payload");
            host.Commit(wall, slab);
            var snapshot = host.Snapshot();
            Check(snapshot.Length < data.Length, "compression");
            var peer = WorldState.Restore(snapshot);
            Check(peer.Revision == 1 && peer.Count == 2, "snapshot");
            var other = new WorldState();
            other.Commit(slab, wall);
            Check(peer.Checksum().SequenceEqual(other.Checksum()), "stable ordering");
            var moved = host.Commit(new WorldChange(2, WorldKind.Rubble, (-1, 0), data));
            Check(host.InCell((1, 2)).Count() == 1 && host.InCell((-1, 0)).Single().Id == 2, "cell transfer");
            Check(!peer.Checksum((1, 2)).SequenceEqual(host.Checksum((1, 2))), "regional mismatch");
            var removed = host.Commit(new WorldChange(2, WorldKind.Remove, default, Array.Empty<byte>()));
            try { peer.Apply(removed); throw new Exception("Accepted revision gap"); }
            catch (InvalidDataException) { }
            Check(peer.Revision == 1 && host.TryReplayAfter(peer.Revision, out _), "replay available");
            host.TryReplayAfter(peer.Revision, out var pending);
            foreach (var transaction in pending) peer.Apply(transaction);
            Check(!peer.Apply(moved) && host.Checksum().SequenceEqual(peer.Checksum()) &&
                peer.ActiveCells.Count() == 1 && peer.Revision == 3, "duplicate and replay");
            try { WorldState.Restore(snapshot.Take(snapshot.Length / 2).ToArray()); throw new Exception("Accepted truncated snapshot"); }
            catch (InvalidDataException) { }
            catch (EndOfStreamException) { }
            for (int i = 0; i < 1025; i++) host.Commit(wall);
            Check(!host.TryReplayAfter(peer.Revision, out _), "expired history requires resnapshot");
#if UNITY_EDITOR
            UnityEngine.Debug.Log("World state checks passed");
#endif
        }
    }
}
