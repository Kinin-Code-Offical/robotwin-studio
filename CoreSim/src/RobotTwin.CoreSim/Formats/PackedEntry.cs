using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [bozuk-kayit] What a package (a world, a project, a saved analysis, an FMU: all zip files) holds under a name, compared with the
    /// checksum the package keeps of it. The library unpacks without comparing: a wrong bit on a disk then opened as another name or
    /// another number, and nothing said so.
    /// </summary>
    public static class PackedEntry
    {
        /// <summary>Opens one of the app's own packages to read. An entry whose name is damaged in the package's list would be taken for one that was never there.</summary>
        public static ZipArchive Open(string path)
        {
            var file = DocumentFile.Read(path);
            try
            {
                return Open(file);
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        /// <summary>As <see cref="Open(string)"/>, from a stream that can be sought in; the archive closes it.</summary>
        public static ZipArchive Open(Stream package)
        {
            CompareNames(package);
            package.Position = 0;
            return new ZipArchive(package, ZipArchiveMode.Read);
        }

        /// <summary>
        /// A zip names each entry twice: in the list at its end, which is what is read, and before the entry's own bytes. A list that cannot
        /// be followed is left to the archive to refuse; one of the large form (over 4 GB) is not compared.
        /// </summary>
        private static void CompareNames(Stream s)
        {
            const int EndLength = 22, RecordLength = 46, HeaderLength = 30;
            var tail = At(s, Math.Max(0, s.Length - EndLength - 0xFFFF), (int)Math.Min(s.Length, EndLength + 0xFFFF));
            int end = tail.Length - EndLength;
            while (end >= 0 && BitConverter.ToUInt32(tail, end) != 0x06054B50) end--;
            if (end < 0) return;
            uint size = BitConverter.ToUInt32(tail, end + 12), start = BitConverter.ToUInt32(tail, end + 16);
            if (start == uint.MaxValue || size > int.MaxValue || (long)start + size > s.Length) return;
            var list = At(s, start, (int)size);
            for (int p = 0; p + RecordLength <= list.Length && BitConverter.ToUInt32(list, p) == 0x02014B50;)
            {
                int name = BitConverter.ToUInt16(list, p + 28), next = p + RecordLength + name + BitConverter.ToUInt16(list, p + 30) + BitConverter.ToUInt16(list, p + 32);
                uint at = BitConverter.ToUInt32(list, p + 42);
                if (next > list.Length) return;
                if (at != uint.MaxValue)
                {
                    var own = At(s, at, HeaderLength + name);
                    if (own.Length < HeaderLength + name || BitConverter.ToUInt32(own, 0) != 0x04034B50 || BitConverter.ToUInt16(own, 26) != name
                        || !own.AsSpan(HeaderLength, name).SequenceEqual(list.AsSpan(p + RecordLength, name))) throw Damaged();
                }

                p = next;
            }
        }

        /// <summary>So many bytes of the stream from a place on, or those there are.</summary>
        private static byte[] At(Stream s, long place, int count)
        {
            if (place >= s.Length) return Array.Empty<byte>();
            var b = new byte[(int)Math.Min(count, s.Length - place)];
            s.Position = place;
            int have = 0;
            for (int n; have < b.Length && (n = s.Read(b, have, b.Length - have)) > 0;) have += n;
            return b;
        }

        /// <summary>The entry's bytes; refused when they are not the ones that were packed.</summary>
        public static byte[] Bytes(ZipArchiveEntry entry)
        {
            using var from = entry.Open();
            using var all = new MemoryStream((int)Math.Min(Math.Max(0, entry.Length), 1 << 20));   // the length is the file's word: no more is set aside for it
            var part = new byte[1 << 16];
            for (int n; (n = from.Read(part, 0, part.Length)) > 0;)
            {
                if (all.Length + n > entry.Length) throw Damaged();
                all.Write(part, 0, n);
            }

            var bytes = all.ToArray();
            if (bytes.LongLength != entry.Length) throw Damaged();
#if NET
            if (Crc32.Of(bytes) != entry.Crc32) throw Damaged();   // the other target's library does not tell the checksum
#endif
            return bytes;
        }

        /// <summary>The entry as text (UTF-8, or as its byte-order mark says).</summary>
        public static string Text(ZipArchiveEntry entry)
        {
            using var r = new StreamReader(new MemoryStream(Bytes(entry)), Encoding.UTF8);
            return r.ReadToEnd();
        }

        private static InvalidDataException Damaged() =>
            Told.BadData("Dosya bozuk ya da yarım kalmış. Yeniden indirin ya da bir yedeğini açın.", "The file is damaged or incomplete. Download it again, or open a backup.");
    }

    /// <summary>The checksum of zip, PNG and MCAP files (CRC-32, polynomial 0x04C11DB7), eight bytes at a step.</summary>
    internal static class Crc32
    {
        private static readonly uint[] Table = Tables();

        private static uint[] Tables()
        {
            var t = new uint[8 * 256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[i] = c;
            }

            for (int i = 256; i < t.Length; i++) t[i] = t[t[i - 256] & 0xFF] ^ (t[i - 256] >> 8);
            return t;
        }

        public static uint Of(ReadOnlySpan<byte> b) => ~Continue(0xFFFFFFFFu, b);

        /// <summary>The running value after more bytes: starts at all ones, and its complement is the checksum.</summary>
        public static uint Continue(uint c, ReadOnlySpan<byte> b)
        {
            var t = Table;
            while (b.Length >= 8)
            {
                c ^= (uint)(b[0] | b[1] << 8 | b[2] << 16 | b[3] << 24);
                c = t[7 * 256 + (c & 0xFF)] ^ t[6 * 256 + (c >> 8 & 0xFF)] ^ t[5 * 256 + (c >> 16 & 0xFF)] ^ t[4 * 256 + (c >> 24)]
                    ^ t[3 * 256 + b[4]] ^ t[2 * 256 + b[5]] ^ t[256 + b[6]] ^ t[b[7]];
                b = b.Slice(8);
            }

            foreach (byte x in b) c = t[(c ^ x) & 0xFF] ^ (c >> 8);
            return c;
        }
    }
}
