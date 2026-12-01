using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d12-9] What is running, for a result to be repeated: the program's version and the commit it was built from (the
    /// .NET SDK writes it after a "+" in the informational version), the system and the .NET runtime. The API's hello
    /// gives it and every experiment's report and experiment.json record it.
    /// </summary>
    public static class BuildInfo
    {
        private static readonly string Informational = Read();

        private static string Read()
        {
            // The program (the app or the headless tool) when it has a version; the core's own under another host.
            foreach (var asm in new[] { Assembly.GetEntryAssembly(), typeof(BuildInfo).Assembly })
            {
                string? v = asm?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (!string.IsNullOrWhiteSpace(v) && asm!.GetName().Name is string name && (name.StartsWith("RobotWin", StringComparison.Ordinal) || asm == typeof(BuildInfo).Assembly))
                    return v!.Trim();
            }

            return "0.0.0";
        }

        /// <summary>The version without the commit, e.g. "0.9.0".</summary>
        public static string Version
        {
            get
            {
                int plus = Informational.IndexOf('+');
                return plus < 0 ? Informational : Informational.Substring(0, plus);
            }
        }

        /// <summary>The full commit the program was built from, or "" when the build did not know it.</summary>
        public static string Commit
        {
            get
            {
                int plus = Informational.IndexOf('+');
                return plus < 0 ? string.Empty : Informational.Substring(plus + 1);
            }
        }

        /// <summary>The system and the processor, e.g. "Microsoft Windows 10.0.26300 X64".</summary>
        public static string Platform => RuntimeInformation.OSDescription.Trim() + " " + RuntimeInformation.ProcessArchitecture;

        /// <summary>The .NET runtime, e.g. ".NET 10.0.0".</summary>
        public static string Runtime => RuntimeInformation.FrameworkDescription.Trim();

        /// <summary>One line for a report: "RobotWin Studio 0.9.0 (commit 3f4275f), Microsoft Windows 10.0.26300 X64, .NET 10.0.0".</summary>
        public static string Line => "RobotWin Studio " + Version + (Commit.Length > 0 ? " (commit " + Commit.Substring(0, Math.Min(7, Commit.Length)) + ")" : string.Empty)
            + ", " + Platform + ", " + Runtime;

        /// <summary>The same as JSON: version, commit, platform, runtime.</summary>
        public static JsonObject ToJson() => new JsonObject
        {
            ["version"] = Version,
            ["commit"] = Commit,
            ["platform"] = Platform,
            ["runtime"] = Runtime,
        };
    }
}
