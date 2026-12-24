using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tests] Everything the tests put in the temporary folder (sketch builds, FMUs, worlds, exports), and the programs
    /// they start (the compiler, the sketch host), goes to a folder of this run under <c>%TEMP%\robotwin-tests</c>,
    /// removed when the run ends. What cannot be removed then (a sketch DLL the run still has loaded) is removed by the
    /// next run, once the process that made it is gone. Each full run used to leave ~200 folders in %TEMP% (4000 had
    /// gathered, one FMU cache of 819 MB).
    /// </summary>
    internal static class TestTempFolder
    {
        /// <summary>This run's folder.</summary>
        public static string Run { get; private set; } = string.Empty;

#pragma warning disable CA2255 // the test assembly's own start: the redirect must come before any test asks for the temporary folder
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void Redirect()
        {
            string root = Path.Combine(Path.GetTempPath(), "robotwin-tests");
            Sweep(root);
            Run = Path.Combine(root, Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(Run);
            // the process's own variables, which Path.GetTempPath reads each time and child processes inherit
            Environment.SetEnvironmentVariable("TMP", Run);
            Environment.SetEnvironmentVariable("TEMP", Run);
            Automation.StateSeal.FolderOverride = Path.Combine(Run, "key");   // [durum-imza] the run's own, not the user's
            AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(Run);
        }

        /// <summary>Earlier runs' folders whose process has ended (or that are a day old).</summary>
        private static void Sweep(string root)
        {
            if (!Directory.Exists(root)) return;
            foreach (string dir in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(dir);
                int dash = name.IndexOf('-');
                bool alive = dash > 0 && int.TryParse(name.Substring(0, dash), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) && Running(pid);
                if (!alive || Directory.GetCreationTimeUtc(dir) < DateTime.UtcNow.AddDays(-1)) TryDelete(dir);
            }
        }

        private static bool Running(int pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static void TryDelete(string dir)
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException)
            {
                // a file still in use (a loaded sketch DLL): the next run removes it
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
