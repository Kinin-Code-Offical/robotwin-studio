using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>
    /// [e-ayri-surec] What holds a process that runs someone else's binary (an FMU from another project), on Windows:
    /// <list type="bullet">
    /// <item>a job object around it: a memory limit (past it the process's allocations fail), killed when its owner closes
    /// the job or dies, and an unhandled exception ends it without a dialog;</item>
    /// <item>its own token lowered to low integrity at its start: it can read what the user can but write only where low
    /// processes may (%LOCALAPPDATA%\Temp\Low), not the user's files, settings or other processes.</item>
    /// </list>
    /// On Linux the memory is held by <see cref="LinuxMemoryHold"/> and the rest are no-ops (the separate process still keeps
    /// a crash or a hang away from the simulation).
    /// </summary>
    public static class SandboxSecurity
    {
        public static bool Supported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        /// <summary>
        /// The folder a low-integrity process may write to (its TEMP), or null where there is none. A profile that has never
        /// had one (a service account, a CI runner) gets it made and labelled low here: without it the sandboxes would run at
        /// the caller's own level.
        /// </summary>
        public static string? LowTemp
        {
            get
            {
                if (!Supported) return null;
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", "Low");
                return Directory.Exists(dir) || MakeLowFolder(dir) ? dir : null;
            }
        }

        /// <summary>Makes a folder (if it is not there) that low-integrity processes may write to: its mandatory label set to low, inherited by what is made in it.</summary>
        public static bool MakeLowFolder(string dir)
        {
            if (!Supported) return false;
            bool made = !Directory.Exists(dir);
            try
            {
                Directory.CreateDirectory(dir);
                if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("S:(ML;OICI;NW;;;LW)", 1, out var sd, IntPtr.Zero)) throw new IOException("the low label could not be made");
                try
                {
                    if (!GetSecurityDescriptorSacl(sd, out bool present, out var sacl, out _) || !present) throw new IOException("the low label has no list");
                    if (SetNamedSecurityInfoW(dir, SeFileObject, LabelSecurityInformation, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, sacl) != 0) throw new IOException("the folder could not be labelled low");
                }
                finally
                {
                    LocalFree(sd);
                }

                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (made)
                    try { Directory.Delete(dir); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }

                return false;
            }
        }

        /// <summary>A file or folder's mandatory label level (0x1000 low, 0x2000 medium …; 0x2000 when it has none, as Windows takes it); −1 where unknown.</summary>
        public static int LabelLevel(string path)
        {
            if (!Supported || GetNamedSecurityInfoW(path, SeFileObject, LabelSecurityInformation, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var sacl, out var sd) != 0) return -1;
            try
            {
                if (sacl == IntPtr.Zero || !GetAce(sacl, 0, out var ace)) return 0x2000;
                // SYSTEM_MANDATORY_LABEL_ACE: header (4 bytes), mask (4), then the SID
                var sid = ace + 8;
                byte count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                return Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
            }
            finally
            {
                LocalFree(sd);
            }
        }

        /// <summary>[esp32-linux] What the memory limit needs before the process starts (nothing on Windows).</summary>
        public static void Prepare(ProcessStartInfo start, double memoryMb)
        {
            if (LinuxMemoryHold.Supported) LinuxMemoryHold.Prepare(start, memoryMb);
        }

        /// <summary>[esp32-linux] The process was stopped because it went over its memory limit (Linux; on Windows its allocations fail instead).</summary>
        public static bool MemoryExceeded(IntPtr job) => !Supported && LinuxMemoryHold.Of(job)?.Exceeded == true;

        /// <summary>Puts a process in a new job: at most <paramref name="memoryMb"/> committed, killed with the job; the job's handle (close it to kill the process).</summary>
        public static IntPtr Confine(Process process, double memoryMb)
        {
            if (LinuxMemoryHold.Supported) return LinuxMemoryHold.Start(process, memoryMb);
            if (!Supported) return IntPtr.Zero;
            var job = CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return IntPtr.Zero;
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION { LimitFlags = LimitProcessMemory | LimitKillOnJobClose | LimitDieOnUnhandledException },
                ProcessMemoryLimit = (UIntPtr)(ulong)(memoryMb * 1024 * 1024)
            };
            int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
            var p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, p, false);
                if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, p, (uint)size) || !AssignProcessToJobObject(job, process.Handle))
                {
                    CloseHandle(job);
                    return IntPtr.Zero;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(p);
            }

            return job;
        }

        /// <summary>The memory limit (MB) a job holds its processes to; 0 for none.</summary>
        public static double MemoryLimitMb(IntPtr job)
        {
            if (!Supported) return LinuxMemoryHold.Of(job)?.LimitMb ?? 0;
            if (job == IntPtr.Zero) return 0;
            int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
            var p = Marshal.AllocHGlobal(size);
            try
            {
                if (!QueryInformationJobObject(job, JobObjectExtendedLimitInformation, p, (uint)size, IntPtr.Zero)) return 0;
                var info = Marshal.PtrToStructure<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(p);
                return (info.BasicLimitInformation.LimitFlags & LimitProcessMemory) != 0 ? info.ProcessMemoryLimit.ToUInt64() / (1024.0 * 1024) : 0;
            }
            finally
            {
                Marshal.FreeHGlobal(p);
            }
        }

        public static void Release(IntPtr job)
        {
            if (job == IntPtr.Zero) return;
            if (Supported) CloseHandle(job);
            else LinuxMemoryHold.Release(job);
        }

        /// <summary>Lowers this process's own token to low integrity (a process may lower, never raise, its own); false where it cannot.</summary>
        public static bool LowerSelf()
        {
            if (!Supported) return false;
            if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustDefault | TokenQuery, out var token)) return false;
            IntPtr sid = IntPtr.Zero;
            try
            {
                if (!ConvertStringSidToSidW("S-1-16-4096", out sid)) return false;   // the low mandatory level
                var label = new TOKEN_MANDATORY_LABEL { Label = new SID_AND_ATTRIBUTES { Sid = sid, Attributes = SeGroupIntegrity } };
                int size = Marshal.SizeOf<TOKEN_MANDATORY_LABEL>();
                var p = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(label, p, false);
                    return SetTokenInformation(token, TokenIntegrityLevel, p, (uint)(size + GetLengthSid(sid)));
                }
                finally
                {
                    Marshal.FreeHGlobal(p);
                }
            }
            finally
            {
                if (sid != IntPtr.Zero) LocalFree(sid);
                CloseHandle(token);
            }
        }

        /// <summary>A process's integrity level (its mandatory label's RID: 0x1000 low, 0x2000 medium, 0x3000 high); −1 where unknown.</summary>
        public static int IntegrityLevel(Process process)
        {
            if (!Supported || !OpenProcessToken(process.Handle, TokenQuery, out var token)) return -1;
            try
            {
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out uint needed);
                var p = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!GetTokenInformation(token, TokenIntegrityLevel, p, needed, out _)) return -1;
                    var label = Marshal.PtrToStructure<TOKEN_MANDATORY_LABEL>(p);
                    byte count = Marshal.ReadByte(GetSidSubAuthorityCount(label.Label.Sid));
                    return Marshal.ReadInt32(GetSidSubAuthority(label.Label.Sid, (uint)(count - 1)));
                }
                finally
                {
                    Marshal.FreeHGlobal(p);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }

        private const int JobObjectExtendedLimitInformation = 9, TokenIntegrityLevel = 25;
        private const uint LimitProcessMemory = 0x100, LimitDieOnUnhandledException = 0x400, LimitKillOnJobClose = 0x2000;
        private const uint TokenQuery = 0x0008, TokenAdjustDefault = 0x0080, SeGroupIntegrity = 0x20;
        private const int SeFileObject = 1;
        private const uint LabelSecurityInformation = 0x10;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out IntPtr sd, IntPtr size);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetSecurityDescriptorSacl(IntPtr sd, out bool present, out IntPtr sacl, out bool defaulted);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint SetNamedSecurityInfoW(string name, int type, uint info, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetNamedSecurityInfoW(string name, int type, uint info, IntPtr owner, IntPtr group, IntPtr dacl, out IntPtr sacl, out IntPtr sd);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetAce(IntPtr acl, uint index, out IntPtr ace);

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SID_AND_ATTRIBUTES
        {
            public IntPtr Sid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_MANDATORY_LABEL
        {
            public SID_AND_ATTRIBUTES Label;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length, IntPtr returned);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr mem);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSidToSidW(string sid, out IntPtr psid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SetTokenInformation(IntPtr token, int infoClass, IntPtr info, uint length);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, uint length, out uint returned);

        [DllImport("advapi32.dll")]
        private static extern uint GetLengthSid(IntPtr sid);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    }
}
