using System;
using System.IO;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [calisma-klasoru] The folder an API session's files stay in. A path given to a method was held to it; one that came
    /// inside a world (a board's program, a robot's project) was opened wherever it led, and a relative one was looked for in
    /// the folder the server was started in.
    /// </summary>
    internal static class WorkFolder
    {
        /// <summary>Whether <paramref name="full"/> (a whole path) lies in <paramref name="folder"/>; the folder itself does when asked for.</summary>
        public static bool Holds(string folder, string full, bool itself = false)
        {
            string root = Ended(Path.GetFullPath(folder));
            var cmp = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return full.StartsWith(root, cmp) || (itself && string.Equals(Ended(full), root, cmp));
        }

        /// <summary>The whole path of a file a document names, a relative one taken from the folder; null when it leads out of it or is no path. Without a folder the path as it is.</summary>
        public static string? Resolve(string? folder, string path)
        {
            if (folder == null) return path;
            try
            {
                string full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(folder, path));
                return Holds(folder, full, true) ? full : null;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException)
            {
                return null;
            }
        }

        private static string Ended(string path) => path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }
}
