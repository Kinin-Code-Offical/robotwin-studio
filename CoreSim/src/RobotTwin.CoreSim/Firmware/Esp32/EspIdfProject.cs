using System;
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
