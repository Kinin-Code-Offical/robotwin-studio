using System;
using System.IO;
using System.Runtime.InteropServices;
using RobotTwin.CoreSim.Automation;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [ag-yolu] A file that another file names: a robot description's meshes and includes, a model's materials. Who wrote the
    /// first file chose the name, so it is followed only on the computer that file is on (looking for "\\host\share\x" sends
    /// this user's sign-in to the host, whether the file is there or not) and, in an API session, only in its workspace.
    /// </summary>
    internal static class NamedFile
    {
        /// <param name="from">the file or folder that names it</param>
        /// <param name="within">the folder it must lie in; null: anywhere</param>
        public static bool May(string path, string from, string? within)
        {
            try
            {
                string full = Path.GetFullPath(path);
                if (within != null && !WorkFolder.Holds(within, full, true)) return false;
                return Host(full) is not { } host || string.Equals(host, Host(Path.GetFullPath(from)), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException)
            {
                return false;
            }
        }

        /// <summary>Its whole path when it may be opened and is there.</summary>
        public static string? Find(string path, string from, string? within) => May(path, from, within) && File.Exists(path) ? Path.GetFullPath(path) : null;

        /// <summary>The computer of a network path; null for one on this computer.</summary>
        private static string? Host(string full) =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && full.StartsWith("\\\\", StringComparison.Ordinal) ? full.Substring(2).Split('\\')[0] : null;
    }
}
