using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [per-gpu] Compiled GPU kernels kept on disk between runs: the picture rays' alone takes the compiler four to five seconds,
    /// and every program that drew one waited for it at its first picture. A file is named by the kernel's source, its entry and
    /// how it is compiled, so a changed kernel is never met by an old file.
    /// </summary>
    internal static class KernelCache
    {
        /// <summary>Where they are kept (%LOCALAPPDATA%/RobotWin/kernels); null: in memory only.</summary>
        public static string? Root { get; set; } = DefaultRoot();

        /// <summary>Most files kept; past it the oldest half goes.</summary>
        private const int Files = 64;

        private static string? DefaultRoot()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrEmpty(local) ? null : Path.Combine(local, "RobotWin", "kernels");
        }

        /// <summary>The file of a kernel, or null without a folder.</summary>
        public static string? PathOf(string source, string entry, string how) => string.IsNullOrEmpty(Root) ? null
            : Path.Combine(Root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(how + "\n" + entry + "\n" + source))) + ".cso");

        /// <summary>What is kept there, or null (nothing, or a file that does not read whole; the device checks the code's own sum).</summary>
        public static byte[]? Read(string? path)
        {
            try
            {
                if (path == null || !File.Exists(path)) return null;
                var code = File.ReadAllBytes(path);
                // a DXBC container says its own length at byte 24
                return code.Length > 32 && code[0] == 'D' && code[1] == 'X' && code[2] == 'B' && code[3] == 'C' && BitConverter.ToInt32(code, 24) == code.Length ? code : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Keeps it (as far as the disk allows: a full or read-only one only costs the next run the compiling).</summary>
        public static void Write(string? path, byte[] code)
        {
            if (path == null) return;
            try
            {
                string dir = Path.GetDirectoryName(path)!;
                Directory.CreateDirectory(dir);
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temp, code);
                try
                {
                    File.Move(temp, path, overwrite: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    File.Delete(temp);   // another run is reading or keeping the same one
                }

                var files = new DirectoryInfo(dir).GetFiles("*.cso");
                if (files.Length > Files)
                    foreach (var old in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length / 2)) old.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
