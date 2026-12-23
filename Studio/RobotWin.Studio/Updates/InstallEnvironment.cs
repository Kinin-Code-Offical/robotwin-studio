using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Updates
{
    /// <summary>Facts about the running copy that the updater needs, read from disk and the registry.</summary>
    public static class InstallEnvironment
    {
        /// <summary>Written by Installer/setup.cpp (HKCU for a per-user install, HKLM for all users; not for /PORTABLE).</summary>
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\RobotWinStudio";

        public static string AppDirectory => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

        /// <summary>
        /// The running version: InformationalVersion (keeps a "-beta.1" label), else the assembly version.
        /// ROBOTWIN_UPDATE_TEST_VERSION=1.9.0 pretends to be an older copy (to try the update notice without a new release).
        /// </summary>
        public static SemVersion CurrentVersion
        {
            get
            {
                if (SemVersion.Parse(Environment.GetEnvironmentVariable("ROBOTWIN_UPDATE_TEST_VERSION")) is { } test) return test;
                var asm = typeof(InstallEnvironment).Assembly;
                string? info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                return SemVersion.Parse(info) ?? SemVersion.FromVersion(asm.GetName().Version ?? new Version(0, 0, 0));
            }
        }

        public static InstallInfo Detect()
        {
            string dir = AppDirectory;
            // [setup] Its own .NET: the installer's dotnet\ folder, or the runtime beside the exe (an older full package).
            bool selfContained = File.Exists(Path.Combine(dir, "coreclr.dll")) || Directory.Exists(Path.Combine(dir, "dotnet", "host", "fxr"));
            var profile = InstallProfile.Read(dir);
            var info = new InstallInfo
            {
                AppDirectory = dir,
                SelfContained = selfContained,
                Components = profile is { Components.Count: > 0 } ? profile.Components : InstallProfile.FromDisk(dir),
                Kind = profile?.Type ?? string.Empty,
                RuntimeAvailable = !selfContained || DesktopRuntimeInstalled(),
                Mode = UpdateLogic.DetectMode(dir, InstallLocation(Registry.CurrentUser), InstallLocation(LocalMachine()), File.Exists(Path.Combine(dir, "Uninstall.exe")))
            };
            if (profile?.SideBySide == true)
            {
                // [kurulum-yan-yana] beside the main installation: where its record says, its own shortcut's name
                info.SideBySide = true;
                info.Mode = profile.Where switch { "allusers" => InstallMode.AllUsers, "portable" => InstallMode.Portable, _ => InstallMode.PerUser };
            }

            bool allUsers = info.Mode == InstallMode.AllUsers;
            string desktop = Environment.GetFolderPath(allUsers ? Environment.SpecialFolder.CommonDesktopDirectory : Environment.SpecialFolder.DesktopDirectory);
            info.DesktopShortcut = File.Exists(Path.Combine(desktop, info.SideBySide ? "RobotWin Studio " + profile!.Version + ".lnk" : "RobotWin Studio.lnk"));
            try
            {
                info.FileTypesRegistered = FileAssociations.IsRegistered();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
            {
                info.FileTypesRegistered = false;
            }

            return info;
        }

        private static RegistryKey? LocalMachine()
        {
            try
            {
                // setup.exe is a 64-bit program, so its HKLM entry is in the 64-bit view.
                return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
            {
                return null;
            }
        }

        private static string? InstallLocation(RegistryKey? hive)
        {
            if (hive == null) return null;
            try
            {
                using var key = hive.OpenSubKey(UninstallKey);
                return key?.GetValue("InstallLocation") as string;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
            {
                return null;
            }
        }

        /// <summary>The PC has the .NET Desktop Runtime this app runs on (its major version: 10).</summary>
        public static bool DesktopRuntimeInstalled()
        {
            string major = Environment.Version.Major + ".";
            foreach (var root in new[] { Environment.GetEnvironmentVariable("DOTNET_ROOT"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet") })
            {
                if (string.IsNullOrEmpty(root)) continue;
                try
                {
                    string shared = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
                    if (Directory.Exists(shared) && Directory.EnumerateDirectories(shared).Any(d => Path.GetFileName(d).StartsWith(major, StringComparison.Ordinal))) return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }

            return false;
        }

        /// <summary>Can this user write into the folder (otherwise the installer must run elevated)?</summary>
        public static bool CanWrite(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".rw-write-test-" + Environment.ProcessId);
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// Starts setup.exe silently into the current folder (it waits for this app to exit, installs, and starts the
        /// new version). Elevated for an all-users install or a folder this user cannot write.
        /// </summary>
        public static void StartSilentInstall(string installer, InstallInfo info)
        {
            bool elevate = info.Mode == InstallMode.AllUsers || !CanWrite(info.AppDirectory);
            Start(installer, UpdateLogic.InstallerArguments(info, Shell.AppSettings.Current.UpdateDownloadLimitKBps), elevate);
        }

        /// <summary>
        /// [kurulum-yonetici] The copy's own setup (Uninstall.exe) repairs it: each component's files are checked against
        /// install.files and a component with a missing or damaged one is installed again from this release; the app is
        /// started again afterwards. It waits for this process to close.
        /// </summary>
        public static void StartRepair(InstallInfo info)
        {
            string args = "/REPAIR /PASSIVE /LAUNCH";
            int limit = Shell.AppSettings.Current.UpdateDownloadLimitKBps;
            if (limit > 0) args += " /LIMIT=" + limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Start(Path.Combine(info.AppDirectory, "Uninstall.exe"), args, info.Mode == InstallMode.AllUsers || !CanWrite(info.AppDirectory));
        }

        /// <summary>[kurulum-yan-yana] Another release's setup installs it beside this copy; this copy stays open.</summary>
        public static void StartBeside(string installer, InstallInfo info, string version) =>
            Start(installer, UpdateLogic.BesideArguments(info, version, Shell.AppSettings.Current.UpdateDownloadLimitKBps), info.Mode == InstallMode.AllUsers);

        /// <summary>
        /// [kurulum-yan-yana] The copies of RobotWin Studio on this computer that Apps &amp; features knows (the main
        /// installation and those installed beside it, for this user and for all): version, folder, side by side or not.
        /// </summary>
        public static List<(string Version, string Folder, bool SideBySide)> InstalledCopies()
        {
            var found = new List<(string, string, bool)>();
            foreach (var root in new[] { Registry.CurrentUser, LocalMachine() })
            {
                if (root == null) continue;
                try
                {
                    using var uninstall = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (uninstall == null) continue;
                    foreach (string name in uninstall.GetSubKeyNames())
                    {
                        bool side = name.StartsWith("RobotWinStudio-", StringComparison.OrdinalIgnoreCase);
                        if (!side && !name.Equals("RobotWinStudio", StringComparison.OrdinalIgnoreCase)) continue;
                        using var key = uninstall.OpenSubKey(name);
                        string? folder = key?.GetValue("InstallLocation") as string, version = key?.GetValue("DisplayVersion") as string;
                        if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(version) || !File.Exists(Path.Combine(folder, "RobotWinStudio.exe"))) continue;
                        if (found.Exists(f => UpdateLogic.SamePath(f.Item2, folder))) continue;
                        found.Add((version, folder, side));
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
                {
                }
            }

            found.Sort((a, b) => (SemVersion.Parse(b.Item1) ?? SemVersion.Parse("0.0.0")!).CompareTo(SemVersion.Parse(a.Item1) ?? SemVersion.Parse("0.0.0")!));
            return found;
        }

        /// <summary>[kurulum-yonetici] The copy can be checked and repaired: its setup is beside it and wrote install.files.</summary>
        public static bool CanRepair(InstallInfo info) => CanModify(info) && File.Exists(Path.Combine(info.AppDirectory, "install.files"));

        /// <summary>Opens the installer's wizard (development builds, or the user asked for it).</summary>
        public static void StartWizard(string installer) => Start(installer, string.Empty, false);

        /// <summary>
        /// [setup] This copy's components can be changed: the setup that installed it (Uninstall.exe, from 1.7 on: it
        /// wrote install.json) is beside the exe.
        /// </summary>
        public static bool CanModify(InstallInfo info) =>
            info.Mode != InstallMode.Development && File.Exists(Path.Combine(info.AppDirectory, "Uninstall.exe")) && InstallProfile.Read(info.AppDirectory) != null;

        /// <summary>
        /// [setup] Opens the setup's wizard on this copy (add or remove components); it closes the app when it applies them.
        /// With <paramref name="add"/> ("arduino", "occt" …) the wizard comes with that component ticked beside the copy's.
        /// </summary>
        public static void StartModify(InstallInfo info, string? add = null)
        {
            string args = "/MODIFY";
            if (add != null) args += " /COMPONENTS=" + string.Join(",", info.Components.Append(add).Distinct(StringComparer.OrdinalIgnoreCase));
            Start(Path.Combine(info.AppDirectory, "Uninstall.exe"), args, false);
        }

        private static void Start(string exe, string args, bool elevate)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty };
            if (elevate) psi.Verb = "runas";
            try
            {
                Process.Start(psi);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                throw new UpdateException("Yönetici izni verilmedi; güncelleme kurulmadı.", ex);
            }
            catch (Win32Exception ex)
            {
                throw new UpdateException("Kurulum programı başlatılamadı: " + RobotTwin.CoreSim.Told.Of(ex).Turkish, ex);
            }
        }
    }
}
