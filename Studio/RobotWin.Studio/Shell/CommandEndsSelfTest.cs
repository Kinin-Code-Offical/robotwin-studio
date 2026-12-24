using System;
using System.Diagnostics;
using System.IO;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// --selftest: a command without a window that meets an error ends, with 1, and says what it was. The app carries on after an
    /// error in a window; with none it stood there for good, and so did whoever waited for the command.
    /// </summary>
    internal static class CommandEndsSelfTest
    {
        public static string Check()
        {
            if (Environment.ProcessPath is not { } exe) return "no program to start";
            string profile = Path.Combine(Path.GetTempPath(), "robotwin-selftest-command-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(profile);
            try
            {
                // a report asked for in a folder that is not there
                var start = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true };
                foreach (string a in new[] { "--run-parity", Path.Combine(profile, "missing", "report.txt"), "--parity-only", "none" }) start.ArgumentList.Add(a);
                start.Environment["ROBOTWIN_PROFILE"] = profile;
                using var p = Process.Start(start);
                if (p == null) return "did not start";
                var said = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000))
                {
                    p.Kill(true);
                    return "still open a minute after its error";
                }

                if (p.ExitCode != 1) return "ended with " + p.ExitCode;
                return said.Result.Contains(nameof(DirectoryNotFoundException), StringComparison.Ordinal) ? string.Empty : "said: " + said.Result.Trim();
            }
            finally
            {
                try
                {
                    Directory.Delete(profile, true);
                }
                catch (IOException)
                {
                    // its files are let go of a moment after it ends; the folder is a temporary one
                }
            }
        }
    }
}
