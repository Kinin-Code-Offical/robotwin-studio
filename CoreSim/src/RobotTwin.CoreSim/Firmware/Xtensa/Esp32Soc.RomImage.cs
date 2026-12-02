using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Firmware.Debug;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    public sealed partial class Esp32Soc
    {
        // ================================================================ the mask ROM's own code
        //
        // The emulator serves the ROM functions firmware calls in C#. A program built with ESP-IDF's defaults also links
        // newlib's stdio from the ROM (__sfp, __sinit, fflush …: ESP-IDF 5.5's console set-up calls them). With the ROM's
        // ELF that ESP-IDF itself installs (esp-rom-elfs, esp32_rev300_rom.elf), a ROM function the emulator does not
        // serve runs as the chip's own code; its data (.rodata) is there too. The functions served in C# stay served.

        /// <summary>
        /// The ROM ELF to run the unserved functions from: set here, or RW_ESP32_ROM_ELF, or found in ESP-IDF's tools
        /// (IDF_TOOLS_PATH, else ~/.espressif/tools/esp-rom-elfs/*/esp32_rev300_rom.elf). Null: none.
        /// </summary>
        public static string? RomElfPath { get; set; }

        private static byte[]? _romImageCache;
        private static string? _romImageFrom;
        private static readonly object RomImageGate = new object();

        /// <summary>The ROM's code (0x40000000–0x40070000) when an image was found, else null.</summary>
        private byte[]? _romCode;

        /// <summary>Whether the mask ROM's own code is loaded (functions not served in C# run from it).</summary>
        public bool HasRomImage => _romCode != null;

        /// <summary>Where the ROM ELF is, or null.</summary>
        public static string? FindRomElf()
        {
            if (!string.IsNullOrEmpty(RomElfPath) && File.Exists(RomElfPath)) return RomElfPath;
            string? env = Environment.GetEnvironmentVariable("RW_ESP32_ROM_ELF");
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            try
            {
                string? tools = Environment.GetEnvironmentVariable("IDF_TOOLS_PATH");
                if (string.IsNullOrEmpty(tools)) tools = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".espressif");
                string dir = Path.Combine(tools, "tools", "esp-rom-elfs");
                if (!Directory.Exists(dir)) return null;
                return Directory.GetFiles(dir, "esp32_rev300_rom.elf", SearchOption.AllDirectories).OrderByDescending(f => f, StringComparer.Ordinal).FirstOrDefault();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Puts the ROM ELF's code and read-only data in place (before the ROM data the emulator fills itself).</summary>
        private void LoadRomImage()
        {
            string? path = FindRomElf();
            if (path == null) return;
            byte[] bytes;
            lock (RomImageGate)
            {
                if (_romImageFrom != path)
                {
                    try
                    {
                        _romImageCache = File.ReadAllBytes(path);
                        _romImageFrom = path;
                    }
                    catch (IOException)
                    {
                        return;
                    }
                }

                bytes = _romImageCache!;
            }

            ElfImage rom;
            try
            {
                rom = ElfImage.Read(bytes);
            }
            catch (InvalidDataException)
            {
                return;
            }

            var code = new byte[RomEnd - RomBase];
            foreach (var (address, data, _) in rom.Segments)
            {
                if (address >= RomBase && address + (uint)data.Length <= RomEnd) Array.Copy(data, 0, code, address - RomBase, data.Length);
                else if (address >= RomDataBase && address + (uint)data.Length <= RomDataEnd) Array.Copy(data, 0, _romData, address - RomDataBase, data.Length);
            }

            _romCode = code;
        }
    }
}
