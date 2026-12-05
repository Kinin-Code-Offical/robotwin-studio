using System;
using System.IO;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// The user's folders the app keeps its things in (settings, layouts, libraries, backups, projects). With
    /// ROBOTWIN_PROFILE set to a folder, all of them lie under it instead (Roaming, Local, Documents): a test run with the
    /// mouse and keyboard then neither reads nor changes the user's own settings, recent files or projects.
    /// </summary>
    public static class UserDirs
    {
        private static readonly string? Profile = Environment.GetEnvironmentVariable("ROBOTWIN_PROFILE") is { Length: > 0 } p ? p : null;

        private static string Under(string name, Environment.SpecialFolder real)
        {
            if (Profile == null) return Environment.GetFolderPath(real);
            string dir = Path.Combine(Profile, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>%APPDATA% (or the profile's Roaming).</summary>
        public static string Roaming => Under("Roaming", Environment.SpecialFolder.ApplicationData);

        /// <summary>%LOCALAPPDATA% (or the profile's Local).</summary>
        public static string Local => Under("Local", Environment.SpecialFolder.LocalApplicationData);

        /// <summary>Documents (or the profile's Documents).</summary>
        public static string Documents => Under("Documents", Environment.SpecialFolder.MyDocuments);

        /// <summary>Whether a test profile is in use.</summary>
        public static bool Sandboxed => Profile != null;
    }
}
