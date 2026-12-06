using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>
    /// [fmi] An FMU file (a zip: modelDescription.xml, binaries/&lt;platform&gt;/, resources/) unpacked into a folder of its
    /// own, named by the file's content hash so that the same FMU is unpacked once. Entries that would land outside the
    /// folder are refused.
    /// </summary>
    public sealed class FmuArchive
    {
        private FmuArchive(string folder, FmuDescription description)
        {
            Folder = folder;
            Description = description;
        }

        /// <summary>Where the FMU is unpacked.</summary>
        public string Folder { get; }

        /// <summary>[e-ayri-surec] The FMU as it was given (for a process of its own to open); null when opened from a folder.</summary>
        public byte[]? Packed { get; private set; }

        public FmuDescription Description { get; }

        /// <summary>The binary for 64-bit Windows (co-simulation, else [fmi-me] model exchange), or null when the FMU has none.</summary>
        public string? BinaryPath
        {
            get
            {
                if (Description.BinaryId.Length == 0) return null;
                // [fmi3] FMI 3.0 names the platform x86_64-windows; 2.0 win64
                string path = Path.Combine(Folder, "binaries", Description.IsFmi3 ? "x86_64-windows" : "win64", Description.BinaryId + ".dll");
                return File.Exists(path) ? path : null;
            }
        }

        /// <summary>The folder FMUs are unpacked under (the system's temporary folder by default).</summary>
        public static string CacheRoot { get; set; } = Path.Combine(Path.GetTempPath(), "robotwin-fmu");

        public static FmuArchive Open(string fmuPath) => Open(File.ReadAllBytes(fmuPath));

        /// <summary>[fmi] Unpacked FMUs not opened for this long are removed (once per process): the cache grew without end.</summary>
        public static TimeSpan KeepUnused { get; set; } = TimeSpan.FromDays(14);

        private static bool _pruned;

        private static void Touch(string marker)
        {
            try
            {
                File.SetLastWriteTimeUtc(marker, DateTime.UtcNow);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>Removes the other unpacked FMUs whose marker says they were last opened before <see cref="KeepUnused"/>.</summary>
        private static void Prune(string keep)
        {
            if (_pruned) return;
            _pruned = true;
            try
            {
                foreach (string dir in Directory.GetDirectories(CacheRoot))
                {
                    if (string.Equals(Path.GetFullPath(dir), Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
                    string marker = Path.Combine(dir, ".unpacked");
                    var last = File.Exists(marker) ? File.GetLastWriteTimeUtc(marker) : Directory.GetLastWriteTimeUtc(dir);
                    if (DateTime.UtcNow - last < KeepUnused) continue;
                    try
                    {
                        Directory.Delete(dir, true);
                    }
                    catch (IOException)
                    {
                        // its DLL is loaded by another program now: next time
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static readonly object UnpackGate = new object();

        /// <summary>Unpacks an FMU given as its bytes (as a project keeps it) and reads its description.</summary>
        public static FmuArchive Open(byte[] fmu)
        {
            string hash;
            using (var sha = SHA256.Create()) hash = string.Concat(sha.ComputeHash(fmu).Take(10).Select(b => b.ToString("x2")));
            string folder = Path.Combine(CacheRoot, hash);
            string marker = Path.Combine(folder, ".unpacked");
            lock (UnpackGate)   // [e-ayri-surec] two instances of one FMU opened at once unpacked it over each other
            {
            if (!File.Exists(marker))
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                Directory.CreateDirectory(folder);
                string root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
                using (var zip = new ZipArchive(new MemoryStream(fmu), ZipArchiveMode.Read))
                {
                    foreach (var entry in zip.Entries)
                    {
                        string target = Path.GetFullPath(Path.Combine(folder, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"FMU'da klasörünün dışına çıkan bir dosya var: '{entry.FullName}'.");
                        if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                        {
                            Directory.CreateDirectory(target);
                            continue;
                        }

                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        entry.ExtractToFile(target, true);
                    }
                }

                File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
            }
            else
            {
                Touch(marker);
            }
            }

            Prune(folder);
            string xml = Path.Combine(folder, "modelDescription.xml");
            if (!File.Exists(xml)) throw new InvalidDataException("FMU'da modelDescription.xml yok.");
            return new FmuArchive(folder, FmuDescription.Parse(File.ReadAllText(xml))) { Packed = fmu };
        }
    }
}
