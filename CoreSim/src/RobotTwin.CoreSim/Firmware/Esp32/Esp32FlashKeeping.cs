using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using RobotTwin.CoreSim.Firmware.Xtensa;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [nvs] What an ESP32's flash holds beyond its program, kept with the world as the chip keeps it through a power cut:
    /// stopping the world and running it again is switching the board off and on, and the NVS (Preferences, the saved
    /// Wi-Fi network), EEPROM and the file system are still there. Uploading a new program does not erase them either:
    /// the emulator's saved sectors go back only into the data partitions of the new image (its program comes from the
    /// build). Erasing the board's flash (the inspector, as Arduino's "Erase All Flash") empties it.
    /// </summary>
    public sealed class BoardFlash
    {
        /// <summary>The fast mode's flash: key → bytes (base64).</summary>
        public Dictionary<string, string>? Fast { get; set; }

        /// <summary>The emulator's flash: the 4 KiB sectors of data partitions that differ from the build's image (deflated, base64).</summary>
        public string? Sectors { get; set; }

        /// <summary>The emulator's Wi-Fi driver NVS: the station's and the soft AP's saved configuration (base64, or null).</summary>
        public string? WifiSta { get; set; }

        public string? WifiAp { get; set; }

        public bool IsEmpty => (Fast == null || Fast.Count == 0) && Sectors == null && WifiSta == null && WifiAp == null;

        /// <summary>What is kept, in a few words (for the inspector and the log).</summary>
        public string Summary() => string.Join(", ", SummaryParts());

        /// <summary>What is kept, piece by piece ("2 NVS anahtarı", "EEPROM", "1 dosya" …; "boş" when nothing), each translatable; in <paramref name="english"/> for the API.</summary>
        public List<string> SummaryParts(bool english = false)
        {
            var parts = new List<string>();
            if (Fast is { Count: > 0 } fast)
            {
                int nvs = fast.Keys.Count(k => k.StartsWith("nvs/", StringComparison.Ordinal) && k != "nvs/wifi.sta");
                int files = fast.Keys.Count(k => k.StartsWith("fs/spiffs/f", StringComparison.Ordinal));
                if (nvs > 0) parts.Add(nvs + (english ? nvs == 1 ? " NVS key" : " NVS keys" : " NVS anahtarı"));
                if (fast.ContainsKey("eeprom")) parts.Add("EEPROM");
                if (files > 0) parts.Add(files + (english ? files == 1 ? " file" : " files" : " dosya"));
                if (fast.ContainsKey("nvs/wifi.sta")) parts.Add(english ? "a saved Wi-Fi network" : "kayıtlı Wi-Fi ağı");
            }

            if (Sectors != null) parts.Add(SectorCount(Sectors) + (!english ? " flash sektörü" : SectorCount(Sectors) == 1 ? " flash sector" : " flash sectors"));
            if (WifiSta != null) parts.Add(english ? "a saved Wi-Fi network" : "kayıtlı Wi-Fi ağı");
            return parts.Count == 0 ? new List<string> { english ? "empty" : "boş" } : parts.Distinct().ToList();
        }

        private static int SectorCount(string sectors)
        {
            try
            {
                return Decode(sectors).Count;
            }
            catch (InvalidDataException)
            {
                return 0;
            }
            catch (FormatException)
            {
                return 0;
            }
        }

        internal static List<(uint Offset, byte[] Data)> Decode(string sectors)
        {
            var list = new List<(uint, byte[])>();
            using var input = new DeflateStream(new MemoryStream(Convert.FromBase64String(sectors)), CompressionMode.Decompress);
            using var all = new MemoryStream();
            input.CopyTo(all);
            byte[] b = all.ToArray();
            for (int at = 0; at + 4 + Esp32FlashKeeping.Sector <= b.Length; at += 4 + Esp32FlashKeeping.Sector)
            {
                uint offset = BitConverter.ToUInt32(b, at);
                var data = new byte[Esp32FlashKeeping.Sector];
                Array.Copy(b, at + 4, data, 0, data.Length);
                list.Add((offset, data));
            }

            return list;
        }

        internal static string Encode(IEnumerable<(uint Offset, byte[] Data)> sectors)
        {
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
            {
                foreach (var (offset, data) in sectors)
                {
                    deflate.Write(BitConverter.GetBytes(offset), 0, 4);
                    deflate.Write(data, 0, data.Length);
                }
            }

            return Convert.ToBase64String(output.ToArray());
        }
    }

    /// <summary>[nvs] Takes a board's flash out at the end of a run and puts it back at the start of the next.</summary>
    public static class Esp32FlashKeeping
    {
        public const int Sector = 4096;

        /// <summary>The fast mode's flash as kept, or null when it holds nothing.</summary>
        public static BoardFlash? Capture(Esp32CoSimulation board)
        {
            if (board.Flash.Count == 0) return null;
            return new BoardFlash { Fast = board.Flash.ToDictionary(kv => kv.Key, kv => Convert.ToBase64String(kv.Value), StringComparer.Ordinal) };
        }

        public static void Restore(Esp32CoSimulation board, BoardFlash? kept)
        {
            if (kept?.Fast == null) return;
            board.LoadFlash(kept.Fast.Select(kv => new KeyValuePair<string, byte[]>(kv.Key, Convert.FromBase64String(kv.Value))));
        }

        /// <summary>The emulator's flash as kept: the data partitions' sectors that differ from the build's image, the Wi-Fi driver's NVS.</summary>
        public static BoardFlash? Capture(Esp32EmulatedBoard board)
        {
            var kept = new BoardFlash();
            if (board.FlashContents is { } flash && board.BuildImage is { } image) kept.Sectors = ChangedSectors(flash, image);

            if (board.WifiNvs.Config[0] is { } sta) kept.WifiSta = Convert.ToBase64String(sta);
            if (board.WifiNvs.Config[1] is { } ap) kept.WifiAp = Convert.ToBase64String(ap);
            return kept.IsEmpty ? null : kept;
        }

        public static void Restore(Esp32EmulatedBoard board, BoardFlash? kept)
        {
            if (kept == null) return;
            if (kept.WifiSta != null) board.WifiNvs.Config[0] = Convert.FromBase64String(kept.WifiSta);
            if (kept.WifiAp != null) board.WifiNvs.Config[1] = Convert.FromBase64String(kept.WifiAp);
            if (kept.Sectors == null || board.BuildImage is not { } image) return;
            board.KeepFlash(Merge(image, kept.Sectors));
        }

        /// <summary>The data partitions' sectors of <paramref name="flash"/> that differ from <paramref name="image"/>, encoded; null when none.</summary>
        public static string? ChangedSectors(byte[] flash, byte[] image)
        {
            var changed = new List<(uint, byte[])>();
            foreach (var (start, size) in DataPartitions(image))
                for (uint at = start; at + Sector <= start + size && at + Sector <= flash.Length; at += Sector)
                    if (!SameAsImage(flash, image, at))
                    {
                        var data = new byte[Sector];
                        Array.Copy(flash, at, data, 0, Sector);
                        changed.Add((at, data));
                    }

            return changed.Count > 0 ? BoardFlash.Encode(changed) : null;
        }

        /// <summary>
        /// The flash a board with <paramref name="image"/> (a build, perhaps a new one) starts from: the image, with the kept
        /// sectors back only where its own data partitions are (its bootloader, partition table and program are the build's).
        /// </summary>
        public static byte[] Merge(byte[] image, string sectors)
        {
            var flash = new byte[Esp32Soc.FlashSize];
            for (int i = 0; i < flash.Length; i++) flash[i] = 0xFF;
            Array.Copy(image, flash, Math.Min(image.Length, flash.Length));
            var data = DataPartitions(image);
            foreach (var (offset, bytes) in BoardFlash.Decode(sectors))
                if (data.Any(p => offset >= p.Start && offset + Sector <= p.Start + p.Size) && offset + Sector <= flash.Length)
                    Array.Copy(bytes, 0, flash, offset, Sector);
            return flash;
        }

        /// <summary>The image's data partitions (type 1: NVS, otadata, phy, the file system), from its partition table at 0x8000.</summary>
        public static List<(uint Start, uint Size)> DataPartitions(byte[] image)
        {
            var list = new List<(uint, uint)>();
            for (int at = 0x8000; at + 32 <= Math.Min(image.Length, 0x8000 + 0xC00); at += 32)
            {
                if (image[at] != 0xAA || image[at + 1] != 0x50) break;   // the end (0xFF) or the table's MD5 entry
                if (image[at + 2] != 1) continue;
                list.Add((BitConverter.ToUInt32(image, at + 4), BitConverter.ToUInt32(image, at + 8)));
            }

            return list;
        }

        private static bool SameAsImage(byte[] flash, byte[] image, uint at)
        {
            for (uint i = 0; i < Sector; i++)
            {
                byte expected = at + i < image.Length ? image[at + i] : (byte)0xFF;
                if (flash[at + i] != expected) return false;
            }

            return true;
        }
    }
}
