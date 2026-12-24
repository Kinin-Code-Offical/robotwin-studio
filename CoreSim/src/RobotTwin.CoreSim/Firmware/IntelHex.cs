using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// Intel HEX image: contiguous flash blocks. [yarim-dosya] A file without its end record is refused: every record before the cut
    /// is right by its own checksum, and the chip would run into empty flash.
    /// </summary>
    public static class IntelHex
    {
        public static List<(uint Address, byte[] Data)> Parse(string text)
        {
            var bytes = new SortedDictionary<uint, byte>();
            uint upper = 0;
            int lineNo = 0, records = 0;
            foreach (var raw in text.Split('\n'))
            {
                lineNo++;
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] != ':') throw Told.BadData($"HEX satır {lineNo}: ':' ile başlamıyor.", $"HEX line {lineNo}: it does not begin with ':'.");
                records++;
                byte[] rec = new byte[(line.Length - 1) / 2];
                for (int i = 0; i < rec.Length; i++)
                {
                    if (!byte.TryParse(line.Substring(1 + 2 * i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rec[i]))
                        throw Told.BadData($"HEX satır {lineNo}: onaltılık olmayan bir karakter var.", $"HEX line {lineNo}: it has a character that is not hexadecimal.");
                }

                int count = rec.Length > 0 ? rec[0] : 0;
                if (line.Length % 2 == 0 || rec.Length < count + 5 || (rec[3] == 0x02 || rec[3] == 0x04) && count < 2) throw Told.BadData($"HEX satır {lineNo}: kısa kayıt.", $"HEX line {lineNo}: the record is cut short.");
                byte sum = 0;
                foreach (byte b in rec) sum += b;
                if (sum != 0) throw Told.BadData($"HEX satır {lineNo}: sağlama toplamı hatalı.", $"HEX line {lineNo}: its checksum is wrong.");
                uint address = (uint)((rec[1] << 8) | rec[2]);
                switch (rec[3])
                {
                    case 0x00:
                        for (int i = 0; i < count; i++) bytes[upper + address + (uint)i] = rec[4 + i];
                        break;
                    case 0x01:
                        goto done;
                    case 0x02:
                        upper = (uint)(((rec[4] << 8) | rec[5]) << 4);
                        break;
                    case 0x04:
                        upper = (uint)(((rec[4] << 8) | rec[5]) << 16);
                        break;
                }
            }

            if (records > 0) throw Told.BadData("HEX dosyası yarım: bitiş kaydı yok.", "the HEX file is cut off: it has no end record.");

            done:
            var blocks = new List<(uint, byte[])>();
            var current = new List<byte>();
            uint start = 0, next = 0;
            foreach (var kv in bytes)
            {
                if (current.Count > 0 && kv.Key != next)
                {
                    blocks.Add((start, current.ToArray()));
                    current.Clear();
                }

                if (current.Count == 0) start = kv.Key;
                current.Add(kv.Value);
                next = kv.Key + 1;
            }

            if (current.Count > 0) blocks.Add((start, current.ToArray()));
            return blocks;
        }
    }
}
