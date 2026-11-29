using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace WTTG2MP.Core.Versus
{
    /// <summary>One serialised save object of the web (the game side writes and reads the bytes with the game's BinaryFormatter).</summary>
    public sealed class WebSeedEntry
    {
        public const int MaxKind = 64;

        /// <summary>The save type's name ("MasterKeyData", "WikiSiteData", "WebSitesData", "WifiNetworkData").</summary>
        public string Kind = "";
        /// <summary>The DataManager id it is stored under (1010, 1919, 2020, a wifi network's name hash).</summary>
        public int Id;
        public byte[] Data = new byte[0];
    }

    /// <summary>
    /// The framing of the web seed (<c>VersusSeed</c>; decisions R119): the host's web save objects, so the guest's world builds the
    /// same web. Layout: magic "WSED", format, flags (1 = gzip), the raw length, an FNV-1a hash of the raw bytes, then the payload
    /// (gzip or raw). Raw: an entry count, then per entry the kind, the id and the bytes. Packed and raw are each capped at
    /// <see cref="MaxBytes"/>. Every fault (cap, truncation, wrong magic or format, a gzip error, a hash mismatch) is an
    /// <see cref="IOException"/>, never InvalidDataException (it does not exist in the game's Mono). The gzip flag lets the game
    /// fall back to raw bytes if its Mono cannot compress (the raw seed is about 24 KB). No Unity.
    /// </summary>
    public static class WebSeed
    {
        public const uint Magic = 0x44455357; // "WSED" little endian
        public const byte Format = 1;
        public const byte FlagGzip = 1;
        public const int MaxBytes = 512 * 1024;
        public const int MaxEntries = 4096;
        const int HeaderBytes = 4 + 1 + 1 + 4 + 4;

        static readonly Encoding Utf8 = new UTF8Encoding(false);

        public static byte[] Pack(IList<WebSeedEntry> entries, bool gzip)
        {
            if (entries == null) throw new ArgumentNullException("entries");
            if (entries.Count > MaxEntries) throw new IOException("too many web seed entries " + entries.Count);
            byte[] raw;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Utf8))
            {
                w.Write(entries.Count);
                foreach (WebSeedEntry e in entries)
                {
                    w.Write(VersusNames.Cap(e.Kind, WebSeedEntry.MaxKind));
                    w.Write(e.Id);
                    byte[] d = e.Data ?? new byte[0];
                    w.Write(d.Length);
                    w.Write(d);
                }
                w.Flush();
                raw = ms.ToArray();
            }
            if (raw.Length > MaxBytes) throw new IOException("web seed too large (" + raw.Length + " bytes)");
            byte[] payload = gzip ? Compress(raw) : raw;
            if (payload.Length + HeaderBytes > MaxBytes) throw new IOException("packed web seed too large (" + payload.Length + " bytes)");
            using (var ms = new MemoryStream(payload.Length + HeaderBytes))
            using (var w = new BinaryWriter(ms, Utf8))
            {
                w.Write(Magic);
                w.Write(Format);
                w.Write(gzip ? FlagGzip : (byte)0);
                w.Write(raw.Length);
                w.Write(Hash(raw));
                w.Write(payload);
                w.Flush();
                return ms.ToArray();
            }
        }

        public static List<WebSeedEntry> Unpack(byte[] blob)
        {
            if (blob == null || blob.Length < HeaderBytes) throw new IOException("web seed truncated");
            if (blob.Length > MaxBytes) throw new IOException("web seed over the cap (" + blob.Length + " bytes)");
            uint magic = BitConverter.ToUInt32(blob, 0);
            if (magic != Magic) throw new IOException("not a web seed");
            byte format = blob[4];
            if (format != Format) throw new IOException("web seed format " + format + " (this build reads " + Format + ")");
            byte flags = blob[5];
            if ((flags & ~FlagGzip) != 0) throw new IOException("unknown web seed flags " + flags);
            int rawLength = BitConverter.ToInt32(blob, 6);
            uint hash = BitConverter.ToUInt32(blob, 10);
            if (rawLength < 4 || rawLength > MaxBytes) throw new IOException("bad web seed length " + rawLength);
            byte[] raw;
            if ((flags & FlagGzip) != 0) raw = Decompress(blob, HeaderBytes, blob.Length - HeaderBytes, rawLength);
            else
            {
                if (blob.Length - HeaderBytes != rawLength) throw new IOException("web seed truncated");
                raw = new byte[rawLength];
                Buffer.BlockCopy(blob, HeaderBytes, raw, 0, rawLength);
            }
            if (Hash(raw) != hash) throw new IOException("web seed damaged (hash)");
            return ReadEntries(raw);
        }

        static List<WebSeedEntry> ReadEntries(byte[] raw)
        {
            var list = new List<WebSeedEntry>();
            try
            {
                using (var ms = new MemoryStream(raw, false))
                using (var r = new BinaryReader(ms, Utf8))
                {
                    int n = r.ReadInt32();
                    if (n < 0 || n > MaxEntries) throw new IOException("bad web seed entry count " + n);
                    for (int i = 0; i < n; i++)
                    {
                        var e = new WebSeedEntry();
                        e.Kind = r.ReadString();
                        if (e.Kind.Length > WebSeedEntry.MaxKind) throw new IOException("web seed kind too long");
                        e.Id = r.ReadInt32();
                        int len = r.ReadInt32();
                        if (len < 0 || len > ms.Length - ms.Position) throw new IOException("web seed entry truncated");
                        e.Data = r.ReadBytes(len);
                        list.Add(e);
                    }
                    if (ms.Position != ms.Length) throw new IOException("web seed has trailing bytes");
                }
            }
            catch (IOException)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new IOException("bad web seed: " + e.Message, e);
            }
            return list;
        }

        static byte[] Compress(byte[] raw)
        {
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionMode.Compress, true)) gz.Write(raw, 0, raw.Length);
                return ms.ToArray();
            }
        }

        /// <summary>Inflates at most <paramref name="expected"/> bytes; more, less, or a gzip error is an IOException.</summary>
        static byte[] Decompress(byte[] blob, int offset, int count, int expected)
        {
            try
            {
                using (var ms = new MemoryStream(blob, offset, count, false))
                using (var gz = new GZipStream(ms, CompressionMode.Decompress))
                {
                    var raw = new byte[expected];
                    int got = 0;
                    while (got < expected)
                    {
                        int n = gz.Read(raw, got, expected - got);
                        if (n <= 0) break;
                        got += n;
                    }
                    if (got != expected) throw new IOException("web seed truncated (" + got + " of " + expected + " bytes)");
                    var probe = new byte[1];
                    if (gz.Read(probe, 0, 1) > 0) throw new IOException("web seed longer than announced");
                    return raw;
                }
            }
            catch (IOException)
            {
                throw;
            }
            catch (Exception e)
            {
                // InvalidDataException in .NET; it is not referenced by name (the game's Mono lacks the type)
                throw new IOException("web seed gzip error: " + e.Message, e);
            }
        }

        /// <summary>FNV-1a, 32 bit.</summary>
        public static uint Hash(byte[] data)
        {
            uint h = 2166136261;
            unchecked
            {
                for (int i = 0; i < data.Length; i++)
                {
                    h ^= data[i];
                    h *= 16777619;
                }
            }
            return h;
        }
    }
}
