using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [trust] As VS Code's workspace trust: a file Windows marked as coming from the internet or another computer (its
    /// Zone.Identifier stream) that carries code this PC would run directly — an FMU's native library, C# world scripts —
    /// asks once before that code runs. Trusting it unblocks the file as Windows' own "Unblock" does, so it is not asked
    /// again. ESP32 sketches run in their sandbox and Arduino (AVR) code in the emulator: they need no trust; but when the
    /// sandbox cannot be had, a sketch of an untrusted file from elsewhere does not run at all (<see cref="BeforeRun"/>).
    /// </summary>
    public static class CodeTrust
    {
        private static readonly HashSet<string> Trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The code a circuit's parts would run on this PC: FMU parts (native libraries).</summary>
        public static List<string> CodeIn(RobotTwin.CoreSim.Design.Schematic schematic)
        {
            var found = new List<string>();
            foreach (string id in schematic.Parts.Select(p => p.PresetId).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var part = Libraries.LibraryManager.FindUserPart(id);
                if (part?.Definition?.Model.Kind == UserModelKind.Fmu) found.Add("FMU: " + part.Name);
            }

            return found;
        }

        /// <summary>
        /// The code a world would run on this PC: its enabled C# scripts. [e-ayri-surec] None when they can run in a process of
        /// their own (the app's script host is here): a file from elsewhere then runs its scripts apart, without asking.
        /// </summary>
        public static List<string> CodeIn(WorldDocument world) =>
            RobotTwin.CoreSim.Fmi.SandboxedFmuInstance.FindHost() != null
                ? new List<string>()
                : world.Sdk.Scripts.Where(s => s.Enabled).Select(s => Lang.T("C# betiği: ") + s.Name).ToList();

        /// <summary>
        /// [e-ayri-surec] Whether a world's C# scripts run in a process of their own: always when the setting says so, else for a
        /// file from elsewhere that was not trusted.
        /// </summary>
        public static bool IsolateScripts(string? path) =>
            AppSettings.Current.ScriptsIsolated || path != null && !Trusted.Contains(path) && ZoneMark.FromElsewhere(path);

        /// <summary>
        /// [isolation] Before a run: whether this file's ESP32 sketches may fall back to less than their sandbox (its own
        /// file, or one the user trusted); an untrusted file from elsewhere may not (K25).
        /// </summary>
        public static void BeforeRun(string? path) =>
            RobotTwin.CoreSim.Firmware.Esp32.Esp32CoSimulation.WeakerIsolationAllowed = path == null || Trusted.Contains(path) || !ZoneMark.FromElsewhere(path);

        /// <summary>
        /// True when the code may run: there is none, the file is this PC's own, it was trusted already, or the user trusts it
        /// now (the file is then unblocked). False: the user does not, and the simulation does not start.
        /// </summary>
        public static bool Confirm(Window? owner, string? path, IReadOnlyList<string> code)
        {
            if (code.Count == 0 || Unattended.Active || path == null || Trusted.Contains(path) || !ZoneMark.FromElsewhere(path)) return true;
            string list = string.Join("\n", code.Take(8).Select(c => "  • " + c)) + (code.Count > 8 ? "\n  • …" : string.Empty);
            string message = Lang.T("Bu dosya internetten ya da başka bir bilgisayardan geldi ve bilgisayarınızda doğrudan çalışacak kod içeriyor:") + "\n\n" + list + "\n\n" +
                             Lang.T("Bu kod dosyalarınıza ve ağa uygulamanın kendisi kadar erişebilir. ESP32 kodu korumalı alanda, Arduino kodu emülatörde çalışır; onlar için onay gerekmez (korumalı alan kurulamazsa bu dosyanın ESP32 kodu hiç çalışmaz). Kaynağına güveniyorsanız çalıştırın.");
            var window = owner ?? Application.Current?.MainWindow;
            if (window == null) return false;
            int choice = Dialog.Show(window, Lang.T("Bu dosyanın kaynağına güveniyor musunuz?"), message, Lang.T("Güven ve çalıştır"), Lang.T("Çalıştırma"));
            if (choice != 0) return false;
            Trusted.Add(path);
            ZoneMark.Unblock(path);
            return true;
        }
    }
}
