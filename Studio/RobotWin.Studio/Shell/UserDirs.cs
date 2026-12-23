using System;
using System.IO;
using System.Linq;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// The user's folders the app keeps its things in (settings, layouts, libraries, backups, projects). With
    /// ROBOTWIN_PROFILE set to a folder, all of them lie under it instead (Roaming, Local, Documents): a test run with the
    /// mouse and keyboard then neither reads nor changes the user's own settings, recent files or projects. An automated
    /// run (a snapshot, a bench, a report) with no profile keeps its settings, recent files, layouts and crash log in a
    /// temporary folder of its own: snapshots had written their crashes into the user's crash log. Its toolchains and
    /// build caches (Local) and Documents stay where they are, as builds and examples need them.
    /// </summary>
    public static class UserDirs
    {
        private static readonly string? Profile = Environment.GetEnvironmentVariable("ROBOTWIN_PROFILE") is { Length: > 0 } p ? p : null;

        /// <summary>The command-line switches of an automated run (as Shell/Unattended.cs lists them).</summary>
        private static readonly string[] AutomatedFlags =
        {
            "--snapshot", "--bench", "--soak", "--selftest", "--gallery", "--export-logo", "--overlap-report", "--startup-report", "--perf-check", "--run-parity", "--longrun", "--journeys", "--make-covers", "--frame-check", "--render-test", "--render-compat",
            "--esp32-compare", "--esp32-compat", "--esp32-libs", "--esp32-build",
        };

        private static readonly bool Automated = Environment.GetCommandLineArgs().Any(a => AutomatedFlags.Contains(a, StringComparer.OrdinalIgnoreCase));

        private static string Under(string root, string name)
        {
            string dir = Path.Combine(root, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>%APPDATA% (or the profile's Roaming; an automated run's own temporary one).</summary>
        public static string Roaming =>
            Profile != null ? Under(Profile, "Roaming")
            : Automated ? Under(Path.Combine(Path.GetTempPath(), "robotwin-automated"), "Roaming")
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        /// <summary>%LOCALAPPDATA% (or the profile's Local).</summary>
        public static string Local => Profile != null ? Under(Profile, "Local") : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        /// <summary>Documents (or the profile's Documents).</summary>
        public static string Documents => Profile != null ? Under(Profile, "Documents") : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        /// <summary>
        /// [klasor-dili] A folder the app makes under another, named in the interface's language (<paramref name="names"/>: its name in every language it
        /// has had). One made while the interface spoke another language is used on: nothing is moved, and nothing is looked for in two places.
        /// </summary>
        public static string Named(string parent, params string[] names)
        {
            string now = Path.Combine(parent, Lang.T(names[0]));
            return Directory.Exists(now) ? now : names.Select(n => Path.Combine(parent, n)).FirstOrDefault(Directory.Exists) ?? now;
        }

        /// <summary>Whether a test profile is in use.</summary>
        public static bool Sandboxed => Profile != null;
    }
}
