using System;
using System.IO;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>[belge-goruntu] An 8-bit RGB picture as a PNG file (one IDAT, no filter), written without an imaging library.</summary>
    public static class PngImage
    {
        private static readonly uint[] Crc = BuildCrc();

        private static uint[] BuildCrc()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }

            return t;
        }

        public static byte[] Encode(byte[] rgb, int width, int height)
        {
            if (rgb.Length != width * height * 3) throw new ArgumentException("rgb must hold width × height × 3 bytes", nameof(rgb));
            var raw = new byte[(width * 3 + 1) * height];
            for (int y = 0; y < height; y++) Buffer.BlockCopy(rgb, y * width * 3, raw, y * (width * 3 + 1) + 1, width * 3);
            using var ms = new MemoryStream();
            ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            var ihdr = new byte[13];
            Put(ihdr, 0, (uint)width);
            Put(ihdr, 4, (uint)height);
            ihdr[8] = 8;   // bits a channel
            ihdr[9] = 2;   // RGB
            Chunk(ms, "IHDR", ihdr);
            Chunk(ms, "IDAT", PdfFile.Zlib(raw));
            Chunk(ms, "IEND", Array.Empty<byte>());
            return ms.ToArray();
        }

        private static void Put(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4];
            Put(len, 0, (uint)data.Length);
            s.Write(len, 0, 4);
            var head = new byte[4 + data.Length];
            for (int i = 0; i < 4; i++) head[i] = (byte)type[i];
            Buffer.BlockCopy(data, 0, head, 4, data.Length);
            s.Write(head, 0, head.Length);
            uint c = 0xFFFFFFFFu;
            foreach (byte x in head) c = Crc[(c ^ x) & 0xFF] ^ (c >> 8);
            var crc = new byte[4];
            Put(crc, 0, c ^ 0xFFFFFFFFu);
            s.Write(crc, 0, 4);
        }
    }
}
