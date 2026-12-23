using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [atomic] The app's small stores (settings, panel layouts, workspaces): written through a temporary file and a
    /// replace, so a crash or a full disk never leaves half a file; and a store that does not read is kept aside before
    /// anything writes over it. They were written in place and a broken one fell back to the defaults in silence, the
    /// first save then losing the theme, the shortcuts, the favourites and the backup settings for good (K3 of the 0.8.0
    /// review).
    /// </summary>
    internal static class SafeFile
    {
        public static void WriteAllText(string path, string text) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));

        public static void WriteAllBytes(string path, byte[] bytes)
        {
            string full = Path.GetFullPath(path);
            if (File.Exists(full)) full = File.ResolveLinkTarget(full, true)?.FullName ?? full;   // a link stays a link: what it points at is written
            string dir = Path.GetDirectoryName(full)!;
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp");
            try
            {
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(full)) File.Replace(tmp, full, null, true);
                else File.Move(tmp, full);
            }
            finally
            {
                try
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }

        /// <summary>
        /// A store that did not read, kept beside it as "name.bozuk-yyyyMMdd-HHmmss.ext" so the next save does not lose it.
        /// The copy's path, or null when there was nothing to keep or it could not be copied.
        /// </summary>
        public static string? SetAside(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,
                    Path.GetFileNameWithoutExtension(path) + ".bozuk-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + Path.GetExtension(path));
                File.Copy(path, target, true);
                return target;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
