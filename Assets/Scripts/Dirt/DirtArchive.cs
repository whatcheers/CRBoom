using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace CedarRally
{
    internal sealed class DirtArchive
    {
        const int Version = 1, DigestSize = 32;
        readonly string root;
        static readonly object Gate = new object();

        public DirtArchive(string root)
        {
            this.root = Path.GetFullPath(root);
            lock (Gate) Directory.CreateDirectory(this.root);
        }

        string Page(int key) => Path.Combine(root, $"soil-{key:X8}.dirt");

        public bool Has(int key)
        {
            lock (Gate) return File.Exists(Page(key)) || File.Exists(Page(key) + ".bak");
        }

        public void Write(int key, uint[] counts, uint[] covers, float laid, float road)
        {
            if (counts.Length != DirtSim.PageSize || covers.Length != DirtSim.PageSize)
                throw new ArgumentException("Incomplete soil page");
            lock (Gate)
            {
                string path = Page(key), temp = path + ".tmp";
                using var packed = new MemoryStream();
                using (var zip = new DeflateStream(packed, CompressionLevel.Fastest, true))
                using (var writer = new BinaryWriter(zip))
                {
                    writer.Write(Version); writer.Write(key); writer.Write(DirtSim.PageSize);
                    writer.Write(laid); writer.Write(road);
                    var bytes = new byte[DirtSim.PageSize * sizeof(uint)];
                    Buffer.BlockCopy(counts, 0, bytes, 0, bytes.Length); writer.Write(bytes);
                    Buffer.BlockCopy(covers, 0, bytes, 0, bytes.Length); writer.Write(bytes);
                }
                using var hash = SHA256.Create();
                packed.Position = 0;
                var digest = hash.ComputeHash(packed);
                try
                {
                    using (var file = File.Create(temp))
                    {
                        packed.WriteTo(file);
                        file.Write(digest, 0, digest.Length);
                        file.Flush(true);
                    }
                    if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                    else File.Move(temp, path);
                }
                finally { File.Delete(temp); }
            }
        }

        public (uint[] counts, uint[] covers, float laid, float road) Read(int key)
        {
            lock (Gate)
            {
                string path = Page(key);
                try { return Load(path, key); }
                catch (Exception e) when ((e is IOException || e is InvalidDataException) && File.Exists(path + ".bak"))
                {
                    return Load(path + ".bak", key);
                }
            }
        }

        static (uint[], uint[], float, float) Load(string path, int key)
        {
            var data = File.ReadAllBytes(path);
            int size = data.Length - DigestSize;
            if (size <= 0) throw new InvalidDataException("Truncated soil page");
            using var hash = SHA256.Create();
            var digest = hash.ComputeHash(data, 0, size);
            for (int i = 0; i < DigestSize; i++)
                if (digest[i] != data[size + i]) throw new InvalidDataException("Soil page checksum mismatch");

            using var zip = new DeflateStream(new MemoryStream(data, 0, size), CompressionMode.Decompress);
            using var reader = new BinaryReader(zip);
            if (reader.ReadInt32() != Version || reader.ReadInt32() != key || reader.ReadInt32() != DirtSim.PageSize)
                throw new InvalidDataException("Incompatible soil page");
            float laid = reader.ReadSingle(), road = reader.ReadSingle();
            var counts = new uint[DirtSim.PageSize];
            var covers = new uint[DirtSim.PageSize];
            int length = DirtSim.PageSize * sizeof(uint);
            var bytes = reader.ReadBytes(2 * length);
            if (bytes.Length != 2 * length || zip.ReadByte() != -1) throw new InvalidDataException("Invalid soil page size");
            Buffer.BlockCopy(bytes, 0, counts, 0, length);
            Buffer.BlockCopy(bytes, length, covers, 0, length);
            return (counts, covers, laid, road);
        }

        /// <summary>The empty folder goes too.</summary>
        public void Remove() { lock (Gate) try { Directory.Delete(root); } catch (IOException) { } }

        public void Reset()
        {
            lock (Gate)
            {
                foreach (string path in Directory.EnumerateFiles(root, "soil-????????.dirt*"))
                {
                    string ext = Path.GetExtension(path);
                    if (ext == ".dirt" || path.EndsWith(".dirt.bak") || path.EndsWith(".dirt.tmp")) File.Delete(path);
                }
            }
        }
    }
}
