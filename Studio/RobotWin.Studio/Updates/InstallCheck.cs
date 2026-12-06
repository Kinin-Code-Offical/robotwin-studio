using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RobotWin.Studio.Updates
{
    /// <summary>
    /// [kurulum-yonetici] What the setup installed, file by file: install.files beside install.log, each component's files
    /// under its "[id]" as "sha256&lt;TAB&gt;size&lt;TAB&gt;path" lines. The app checks the copy against it without closing;
    /// the setup's repair (Uninstall.exe /REPAIR) installs again the components whose files no longer match.
    /// </summary>
    public static class InstallCheck
    {
        /// <summary>One installed file as the setup wrote it.</summary>
        public sealed record ListedFile(string Path, string Sha256, long Size);

        /// <summary>A component with files that are missing or not as installed: how many, and the first of them.</summary>
        public sealed record Damage(string Component, int Files, string First);

        /// <summary>The copy's list by component id, or null when the setup that installed it wrote none (before 0.14).</summary>
        public static Dictionary<string, List<ListedFile>>? Read(string appDirectory)
        {
            string path = System.IO.Path.Combine(appDirectory, "install.files");
            if (!File.Exists(path)) return null;
            try
            {
                return Parse(File.ReadAllText(path, Encoding.UTF8));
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

        public static Dictionary<string, List<ListedFile>> Parse(string text)
        {
            var sections = new Dictionary<string, List<ListedFile>>(StringComparer.OrdinalIgnoreCase);
            List<ListedFile>? now = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;
                if (line.Length > 2 && line[0] == '[' && line[^1] == ']')
                {
                    string id = line.Substring(1, line.Length - 2).ToLowerInvariant();
                    if (!sections.TryGetValue(id, out now)) sections[id] = now = new List<ListedFile>();
                    continue;
                }

                var parts = line.Split('\t', 3);
                if (now == null || parts.Length != 3 || parts[0].Length != 64) continue;
                if (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long size)) continue;
                if (!Safe(parts[2])) continue;
                now.Add(new ListedFile(parts[2], parts[0].ToLowerInvariant(), size));
            }

            return sections;
        }

        /// <summary>
        /// Every listed file read and hashed (on the calling thread: call it off the UI's). The components whose files are
        /// missing or changed, in the list's order; empty when the copy is as installed.
        /// </summary>
        public static List<Damage> Verify(string appDirectory, Dictionary<string, List<ListedFile>> lists, IProgress<int>? checkedFiles = null, CancellationToken ct = default)
        {
            var damaged = new List<Damage>();
            int done = 0;
            foreach (var (id, files) in lists)
            {
                int bad = 0;
                string first = string.Empty;
                foreach (var f in files)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!Matches(System.IO.Path.Combine(appDirectory, f.Path), f))
                    {
                        if (bad++ == 0) first = f.Path;
                    }

                    checkedFiles?.Report(++done);
                }

                if (bad > 0) damaged.Add(new Damage(id, bad, first));
            }

            return damaged;
        }

        private static bool Matches(string path, ListedFile f)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != f.Size) return false;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
                return Convert.ToHexString(SHA256.HashData(stream)).Equals(f.Sha256, StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        // a relative path inside the copy, as the setup accepts it
        private static bool Safe(string rel) =>
            rel.Length > 0 && !System.IO.Path.IsPathRooted(rel) && !rel.Split('\\', '/').Any(p => p == ".." || p.Length == 0);
    }
}
