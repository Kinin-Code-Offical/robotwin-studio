using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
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

        /// <summary>
        /// The binary this process can load (co-simulation, else [fmi-me] model exchange), or null when the FMU has none for
        /// its processor.
        /// </summary>
        public string? BinaryPath => BinaryFor(RuntimeInformation.ProcessArchitecture);

        /// <summary>
        /// [kurulum-arm64] The FMU's 64-bit binary for a processor on this system: FMI 3.0's aarch64-windows or x86_64-windows,
        /// FMI 2.0's win64 ([esp32-linux] on Linux aarch64-linux, x86_64-linux, linux64), each taken only when its machine code
        /// is that processor's (its PE or ELF header says): an x64 binary cannot be loaded by an ARM64 process, which on
        /// Windows runs it in the x64 FMU host instead (Fmi/Fmu3Instance.cs, FmuInstance).
        /// </summary>
        public string? BinaryFor(Architecture processor)
        {
            if (Description.BinaryId.Length == 0) return null;
            foreach (string platform in FmuLibrary.Platforms(Description.IsFmi3))
            {
                string path = Path.Combine(Folder, "binaries", platform, Description.BinaryId + FmuLibrary.Extension);
                if (File.Exists(path) && MachineOf(path) == processor) return path;
            }

            return null;
        }

        /// <summary>
        /// [kurulum-arm64] The processor a Windows DLL is built for, from its PE header (x64, ARM64, x86; ARM64EC counts as
        /// x64, which loads it), [esp32-linux] or a 64-bit Linux library from its ELF header (x64, ARM64); null when it is none
        /// of them.
        /// </summary>
        public static Architecture? MachineOf(string dll)
        {
            try
            {
                using var file = File.OpenRead(dll);
                using var r = new BinaryReader(file);
                if (file.Length < 0x40) return null;
                if (r.ReadUInt32() == 0x464C457F)   // \x7FELF
                {
                    if (r.ReadByte() != 2) return null;   // 64-bit
                    file.Position = 0x12;
                    return r.ReadUInt16() switch
                    {
                        0x3E => Architecture.X64,
                        0xB7 => Architecture.Arm64,
                        _ => (Architecture?)null,
                    };
                }

                file.Position = 0;
                if (r.ReadUInt16() != 0x5A4D) return null;   // MZ
                file.Position = 0x3C;
                int pe = r.ReadInt32();
                if (pe <= 0 || pe + 6 > file.Length) return null;
                file.Position = pe;
                if (r.ReadUInt32() != 0x00004550) return null;   // PE\0\0
                return r.ReadUInt16() switch
                {
                    0x8664 => Architecture.X64,
                    0xA641 => Architecture.X64,
                    0xAA64 => Architecture.Arm64,
                    0x014C => Architecture.X86,
                    _ => (Architecture?)null,
                };
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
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
                        File.Delete(marker);   // [fmu-saglam] first: a folder half removed is not to be taken for a whole one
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
                using var zip = new ZipArchive(new MemoryStream(fmu, false), ZipArchiveMode.Read);
                if (Whole(folder, zip)) Touch(marker);
                else folder = Unpack(zip, folder, fmu.LongLength);
            }

            Prune(folder);
            string xml = Path.Combine(folder, "modelDescription.xml");
            if (!File.Exists(xml)) throw new InvalidDataException("FMU'da modelDescription.xml yok.");
            return new FmuArchive(folder, FmuDescription.Parse(File.ReadAllText(xml))) { Packed = fmu };
        }

        /// <summary>
        /// [fmu-saglam] The folder holds every file of the FMU. It lies among the system's temporary files, and what sweeps those may
        /// leave the marker and take the rest: the FMU then had no description until the folder was removed by hand.
        /// </summary>
        private static bool Whole(string folder, ZipArchive zip) =>
            File.Exists(Path.Combine(folder, ".unpacked"))
            && zip.Entries.All(e => e.FullName.EndsWith("/", StringComparison.Ordinal) || File.Exists(Path.Combine(folder, e.FullName.Replace('/', Path.DirectorySeparatorChar))));

        /// <summary>
        /// Unpacks beside the folder and puts it in its place whole, so another process opening the same FMU never reads half of it.
        /// Where the place is taken by one in use, the unpacked copy is used where it is (and swept like the others).
        /// </summary>
        private static string Unpack(ZipArchive zip, string folder, long packed)
        {
            long size = 0;
            foreach (var entry in zip.Entries) size += Math.Max(0, entry.Length);
            if (size > 1L << 30 && size / 20 > packed)
                throw Told.BadData($"FMU açılınca {size >> 20} MB tutuyor, dosyası {packed >> 10} KB: bozuk ya da zararlı.", $"The FMU unpacks to {size >> 20} MB from a file of {packed >> 10} KB: it is damaged or harmful.");
            string part = folder + "." + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                Directory.CreateDirectory(part);
                string root = Path.GetFullPath(part) + Path.DirectorySeparatorChar;
                foreach (var entry in zip.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(part, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"FMU'da klasörünün dışına çıkan bir dosya var: '{entry.FullName}'.");
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Formats.PackedEntry.Bytes(entry);   // [bozuk-kayit] a library with a wrong bit is not to be run
                    entry.ExtractToFile(target, true);
                }

                File.WriteAllText(Path.Combine(part, ".unpacked"), DateTime.UtcNow.ToString("o"));
            }
            catch
            {
                Remove(part);
                throw;
            }

            try
            {
                if (Whole(folder, zip))   // another process has put it there meanwhile
                {
                    Remove(part);
                    return folder;
                }

                if (Directory.Exists(folder))
                {
                    File.Delete(Path.Combine(folder, ".unpacked"));
                    Directory.Delete(folder, true);
                }

                Directory.Move(part, folder);
                return folder;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return part;
            }
        }

        private static void Remove(string folder)
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }
    }
}
