using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace CedarRally
{
    public sealed partial class WorldState
    {
        const int Format = 1;
        const int MaxRecords = 500000;
        const int MaxPayload = 128 * 1024 * 1024;

        // Canonical object order, independent of insertion order or revision history.
        public byte[] Checksum((int x, int z)? cell = null)
        {
            using var sha = SHA256.Create();
            using var hash = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);
            using var writer = new BinaryWriter(hash);
            foreach (var record in cell.HasValue ? InCell(cell.Value) : records.Values)
                record.Write(writer);
            writer.Flush();
            hash.FlushFinalBlock();
            return sha.Hash;
        }

        public byte[] Snapshot()
        {
            if (Count > MaxRecords) throw new InvalidDataException("Too many world records");
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, true))
            using (var writer = new BinaryWriter(gzip))
            {
                writer.Write(Format);
                writer.Write(Revision);
                writer.Write(Count);
                int remaining = MaxPayload;
                foreach (var record in records.Values)
                {
                    remaining -= record.Data.Length;
                    if (remaining < 0) throw new InvalidDataException("Snapshot exceeds payload limit");
                    record.Write(writer);
                }
                writer.Write(Checksum());
            }
            return buffer.ToArray();
        }

        // Decode in isolation. A partial or corrupt snapshot never mutates the live city.
        public static WorldState Restore(byte[] snapshot)
        {
            using var buffer = new MemoryStream(snapshot, false);
            using var gzip = new GZipStream(buffer, CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip);
            if (reader.ReadInt32() != Format) throw new InvalidDataException("Unknown world format");
            var state = new WorldState { Revision = reader.ReadInt64() };
            int count = reader.ReadInt32();
            if (state.Revision < 0 || count < 0 || count > MaxRecords)
                throw new InvalidDataException("Invalid snapshot header");
            int remaining = MaxPayload;
            for (int i = 0; i < count; i++)
            {
                ulong id = reader.ReadUInt64();
                var kind = (WorldKind)reader.ReadByte();
                var cell = (reader.ReadInt32(), reader.ReadInt32());
                int size = reader.ReadInt32();
                if (size < 0 || size > WorldChange.MaxBytes || size > remaining ||
                    kind == WorldKind.Remove || (byte)kind > (byte)WorldKind.Interior || state.records.ContainsKey(id))
                    throw new InvalidDataException("Invalid snapshot record");
                remaining -= size;
                var data = reader.ReadBytes(size);
                if (data.Length != size) throw new EndOfStreamException();
                state.Replace(new WorldChange(id, kind, cell, data));
            }
            foreach (byte expected in state.Checksum())
                if (reader.ReadByte() != expected) throw new InvalidDataException("World checksum mismatch");
            if (gzip.ReadByte() != -1) throw new InvalidDataException("Trailing snapshot data");
            return state;
        }
    }
}
