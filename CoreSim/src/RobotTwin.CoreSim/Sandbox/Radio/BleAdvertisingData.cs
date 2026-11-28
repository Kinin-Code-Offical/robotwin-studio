using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>
    /// [ble] Advertising data as it goes on the air: length-type-value AD structures (Core Specification Supplement, part A).
    /// The fast mode and the beacons describe an advertisement by its name, service UUID and manufacturer data; a host stack
    /// (an emulated board's Bluedroid) sends the structures themselves. One is made from the other both ways.
    /// </summary>
    public static class BleAdvertisingData
    {
        /// <summary>The advertisement (flags, a 128- or 16-bit service UUID, manufacturer data) and its scan response (the name), at most 31 octets each.</summary>
        public static (byte[] Adv, byte[] ScanResponse) Build(string name, string uuid, byte[] manufacturer)
        {
            var adv = new List<byte> { 2, 0x01, 0x06 };   // LE General Discoverable, BR/EDR not supported
            var u = UuidOctets(uuid);
            if (u.Length > 0 && adv.Count + 2 + u.Length <= 31)
            {
                adv.Add((byte)(1 + u.Length));
                adv.Add(u.Length == 2 ? (byte)0x03 : (byte)0x07);   // complete list of 16- or 128-bit service UUIDs
                adv.AddRange(u);
            }

            if (manufacturer.Length > 0 && adv.Count + 2 + manufacturer.Length <= 31)
            {
                adv.Add((byte)(1 + manufacturer.Length));
                adv.Add(0xFF);
                adv.AddRange(manufacturer);
            }

            var rsp = new List<byte>();
            var n = Encoding.UTF8.GetBytes(name ?? string.Empty);
            if (n.Length > 0)
            {
                bool whole = n.Length <= 29;
                n = n.Take(29).ToArray();
                if (adv.Count + 2 + n.Length <= 31 && whole)
                {
                    adv.Add((byte)(1 + n.Length));
                    adv.Add(0x09);   // complete local name
                    adv.AddRange(n);
                }
                else
                {
                    rsp.Add((byte)(1 + n.Length));
                    rsp.Add(whole ? (byte)0x09 : (byte)0x08);
                    rsp.AddRange(n);
                }
            }

            return (adv.ToArray(), rsp.ToArray());
        }

        /// <summary>The name, the first service UUID and the manufacturer data an advertisement (and its scan response) carries.</summary>
        public static (string Name, string Uuid, byte[] Manufacturer) Parse(byte[] data)
        {
            string name = string.Empty, uuid = string.Empty;
            byte[] mfr = Array.Empty<byte>();
            for (int i = 0; i + 1 < data.Length;)
            {
                int len = data[i];
                if (len == 0 || i + 1 + len > data.Length) break;
                byte type = data[i + 1];
                var v = data.Skip(i + 2).Take(len - 1).ToArray();
                if (type == 0x09 || (type == 0x08 && name.Length == 0)) name = Encoding.UTF8.GetString(v);
                else if ((type == 0x02 || type == 0x03) && uuid.Length == 0 && v.Length >= 2) uuid = (v[0] | v[1] << 8).ToString("X4", CultureInfo.InvariantCulture);
                else if ((type == 0x06 || type == 0x07) && uuid.Length == 0 && v.Length >= 16) uuid = Uuid128(v);
                else if (type == 0xFF) mfr = v;

                i += 1 + len;
            }

            return (name, uuid, mfr);
        }

        private static string Uuid128(byte[] le)
        {
            var h = string.Concat(le.Take(16).Reverse().Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
            return $"{h.Substring(0, 8)}-{h.Substring(8, 4)}-{h.Substring(12, 4)}-{h.Substring(16, 4)}-{h.Substring(20, 12)}";
        }

        /// <summary>A UUID's octets on the air, least significant first: 2 for a 16-bit one, 16 otherwise; none when it does not read.</summary>
        public static byte[] UuidOctets(string uuid)
        {
            string s = (uuid ?? string.Empty).Trim().Replace("-", string.Empty);
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            if (s.Length == 0) return Array.Empty<byte>();
            if (s.Length <= 4 && ushort.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort u16)) return new[] { (byte)u16, (byte)(u16 >> 8) };
            if (s.Length != 32 || !s.All(Uri.IsHexDigit)) return Array.Empty<byte>();
            var b = new byte[16];
            for (int i = 0; i < 16; i++) b[15 - i] = byte.Parse(s.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return b;
        }
    }
}
