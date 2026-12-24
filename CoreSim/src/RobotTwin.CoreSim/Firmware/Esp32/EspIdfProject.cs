using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [d8-3] An ESP32 program built outside RobotWin with ESP-IDF (idf.py build, app_main) run on the Xtensa emulator as the
    /// real chip would run it: a board's firmware may name the .elf itself, the project's build/project_description.json, or
    /// the project's folder (its build folder's description is read, or its one application .elf is taken). A merged flash
    /// image beside it (&lt;name&gt;.merged.bin or flash_image.bin) is used when there is one, for the partitions and NVS.
    /// </summary>
    public static class EspIdfProject
    {
        /// <summary>The program's ELF and its merged flash image (null when there is none), or null when the path is not one.</summary>
        public static (string Elf, string? Image)? Find(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            string p = path!.Trim();
            if (p.StartsWith("elf:", StringComparison.OrdinalIgnoreCase)) p = p.Substring(4);
            string? elf = null;
            if (File.Exists(p) && p.EndsWith(".elf", StringComparison.OrdinalIgnoreCase)) elf = p;
            else if (File.Exists(p) && Path.GetFileName(p).Equals("project_description.json", StringComparison.OrdinalIgnoreCase)) elf = FromDescription(p);
            else if (Directory.Exists(p))
            {
                string description = Path.Combine(p, "build", "project_description.json");
                if (File.Exists(description)) elf = FromDescription(description);
                if (elf == null && File.Exists(Path.Combine(p, "project_description.json"))) elf = FromDescription(Path.Combine(p, "project_description.json"));
                if (elf == null)
                {
                    string build = Directory.Exists(Path.Combine(p, "build")) ? Path.Combine(p, "build") : p;
                    var apps = Directory.GetFiles(build, "*.elf").Where(f => !Path.GetFileName(f).StartsWith("bootloader", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (apps.Count == 1) elf = apps[0];
                }
            }

            if (elf == null) return null;
            string dir = Path.GetDirectoryName(Path.GetFullPath(elf))!;
            string? image = new[] { Path.ChangeExtension(elf, ".merged.bin"), Path.Combine(dir, "flash_image.bin"), Path.Combine(dir, "merged.bin") }.FirstOrDefault(File.Exists);
            return (Path.GetFullPath(elf), image);
        }

        /// <summary>
        /// [esp-elf] A program the ESP32's emulator can start: an Xtensa ELF whose entry is in the ESP32's instruction RAM, where the
        /// bootloader leaves it, and whose segments are no bigger than the chip's address ranges. One built for another
        /// chip, or a damaged file, failed every step of the run once the board had power.
        /// </summary>
        /// <exception cref="InvalidDataException">Why it cannot.</exception>
        public static void Check(byte[] elf)
        {
            var image = Debug.ElfImage.Read(elf);
            if (image.Machine != 94)
            {
                string made = image.Machine switch { 243 => "RISC-V (ESP32-C3, C6, H2 …)", 83 => "AVR", 40 => "ARM", 3 => "x86", var m => "#" + m.ToString(CultureInfo.InvariantCulture) };
                throw Told.BadData($"Program başka bir işlemci için derlenmiş ({made}); ESP32'ninki Xtensa.", $"The program was built for another processor ({made}); the ESP32's is Xtensa.");
            }

            if (image.Entry < Xtensa.Esp32Soc.IramBase || image.Entry >= Xtensa.Esp32Soc.IramBase + Xtensa.Esp32Soc.IramSize)
                throw Told.BadData($"Program ESP32 için derlenmemiş (ESP32-S2, S3 …?): giriş adresi 0x{image.Entry:X8} komut belleğinde değil.",
                    $"The program was not built for the ESP32 (ESP32-S2, S3 …?): its entry 0x{image.Entry:X8} is not in the instruction RAM.");
            foreach (var (address, _, size) in image.Segments)
                if (size > 0x1000000) throw Told.BadData($"Program bozuk: 0x{address:X8} adresindeki parça {size} bayt.", $"The program is damaged: its segment at 0x{address:X8} has {size} bytes.");
        }

        /// <summary>Whether a folder is an ESP-IDF project (its CMakeLists.txt includes IDF's project.cmake).</summary>
        public static bool IsProject(string folder)
        {
            string cmake = Path.Combine(folder, "CMakeLists.txt");
            if (!File.Exists(cmake)) return false;
            string text = File.ReadAllText(cmake);
            return text.IndexOf("project.cmake", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("IDF_PATH", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string? FromDescription(string description)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(description));
                var root = doc.RootElement;
                string dir = root.TryGetProperty("build_dir", out var b) && b.GetString() is { Length: > 0 } bd && Directory.Exists(bd) ? bd : Path.GetDirectoryName(description)!;
                if (root.TryGetProperty("app_elf", out var e) && e.GetString() is { Length: > 0 } name)
                {
                    string elf = Path.Combine(dir, name);
                    if (File.Exists(elf)) return elf;
                    elf = Path.Combine(Path.GetDirectoryName(description)!, name);   // a project copied elsewhere: its build folder
                    if (File.Exists(elf)) return elf;
                }
            }
            catch (JsonException)
            {
            }

            return null;
        }
    }
}
