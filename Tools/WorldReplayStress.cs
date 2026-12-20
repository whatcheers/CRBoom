using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CedarRally;

// Synthetic ordered delivery over a lossy, jittered channel. No Unity simulation or sockets.
static class WorldReplayStress
{
    const int Steps = 600;

    sealed class Peer
    {
        public WorldState State;
        public int ReadyAt, Retries, Duplicates, SnapshotBytes;
        readonly Dictionary<int, List<WorldTransaction>> packets = new Dictionary<int, List<WorldTransaction>>();
        readonly Dictionary<long, WorldTransaction> pending = new Dictionary<long, WorldTransaction>();

        public void Send(WorldTransaction tx, int now, Random rng, int rtt, int loss)
        {
            int due = now + rtt / 2 + rng.Next(0, 36);
            while (rng.Next(100) < loss)
            {
                Retries++;
                due += rtt + 20;
            }
            void Schedule(int time)
            {
                if (!packets.TryGetValue(time, out var list))
                    packets.Add(time, list = new List<WorldTransaction>());
                list.Add(tx);
            }
            Schedule(due);
            if (tx.Revision % 13 == 0) Schedule(due + rtt);
        }

        public void Receive(int now)
        {
            if (!packets.TryGetValue(now, out var list)) return;
            packets.Remove(now);
            foreach (var tx in list)
            {
                if (tx.Revision <= State.Revision)
                {
                    if (State.Apply(tx)) throw new Exception("Duplicate applied");
                    Duplicates++;
                }
                else if (pending.ContainsKey(tx.Revision)) Duplicates++;
                else pending.Add(tx.Revision, tx);
            }
            while (pending.TryGetValue(State.Revision + 1, out var next))
            {
                pending.Remove(next.Revision);
                State.Apply(next);
            }
        }
    }

    static int Run(int rtt, int loss, StreamWriter csv)
    {
        var rng = new Random(1000 * rtt + loss);
        var host = new WorldState();
        var peers = Enumerable.Range(0, 7).Select(_ => new Peer()).ToArray();
        for (int now = 0; now < Steps * 20 + 5000; now++)
        {
            WorldTransaction tx = null;
            if (now % 20 == 0 && now < Steps * 20)
            {
                int tick = now / 20;
                var cell = (tick % 9 - 4, tick / 9 % 13 - 6);
                var payload = BitConverter.GetBytes(tick);
                tx = host.Commit(
                    new WorldChange((ulong)tick, WorldKind.Structure, cell, payload),
                    new WorldChange((ulong)(1000 + tick % 8), WorldKind.Vehicle, cell, payload),
                    tick % 5 == 0
                        ? new WorldChange((ulong)(2000 + tick % 31), WorldKind.Remove, cell, Array.Empty<byte>())
                        : new WorldChange((ulong)(2000 + tick % 31), WorldKind.Rubble, cell, payload));
            }
            for (int i = 0; i < peers.Length; i++)
            {
                var peer = peers[i];
                if (now == i * 1200)
                {
                    var bytes = host.Snapshot();
                    peer.SnapshotBytes = bytes.Length;
                    peer.State = WorldState.Restore(bytes);
                    peer.ReadyAt = now + rtt + 300;
                }
                if (peer.State == null || now < peer.ReadyAt) continue;
                if (now == peer.ReadyAt)
                {
                    if (!host.TryReplayAfter(peer.State.Revision, out var backlog))
                        throw new Exception("Snapshot expired during loading");
                    foreach (var change in backlog) peer.Send(change, now, rng, rtt, loss);
                }
                else if (tx != null) peer.Send(tx, now, rng, rtt, loss);
                peer.Receive(now);
            }
        }
        int failures = 0;
        string expected = Convert.ToBase64String(host.Checksum());
        for (int i = 0; i < peers.Length; i++)
        {
            var peer = peers[i];
            string actual = Convert.ToBase64String(peer.State.Checksum());
            bool pass = actual == expected && peer.State.Revision == host.Revision && peer.Duplicates > 0;
            if (!pass) failures++;
            csv.WriteLine($"{rtt},{loss},{i+1},{peer.SnapshotBytes},{peer.Retries},{peer.Duplicates},{host.Revision},{peer.State.Revision},{expected},{actual},{pass}");
        }
        return failures;
    }

    static int Main(string[] args)
    {
        using var csv = new StreamWriter(args[0]);
        csv.WriteLine("rtt_ms,loss_pct,peer,snapshot_bytes,retries,duplicates,host_revision,peer_revision,host_checksum,peer_checksum,pass");
        int failures = 0;
        foreach (int rtt in new[] { 30, 80, 150, 250 })
            foreach (int loss in new[] { 0, 1, 3, 5 })
                failures += Run(rtt, loss, csv);
        Console.WriteLine($"World replay: {112 - failures}/112 checks passed. {args[0]}");
        return failures == 0 ? 0 : 1;
    }
}
