using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [isolation] Windows: a section and two events inherited by the sketch host (rw_sketch_host.exe), which runs in a job and,
    /// in the sandbox, in an AppContainer.
    /// </summary>
    internal sealed class WindowsSketchLink : ISketchLink
    {
        private const string AppContainerName = "RobotWin.Esp32Sketch";

        /// <summary>The most memory the sketch's process may commit (a real ESP32 has 520 KB; this is only a guard).</summary>
        private const long MemoryLimit = 1L << 30;

        private IntPtr _section, _view, _hostEvent, _job;
        private NativeWaitHandle? _upEvent, _process;
        private WaitHandle[] _waits = Array.Empty<WaitHandle>();

        public WindowsSketchLink(int size)
        {
            try
            {
                var inheritable = new Native.SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<Native.SECURITY_ATTRIBUTES>(), bInheritHandle = 1 };
                _section = Native.CreateFileMappingW(new IntPtr(-1), ref inheritable, Native.PAGE_READWRITE, 0, (uint)size, null);
                if (_section == IntPtr.Zero) throw Fail("paylaşılan bellek ayrılamadı", "the shared memory could not be allocated");
                _view = Native.MapViewOfFile(_section, Native.FILE_MAP_ALL_ACCESS, 0, 0, new UIntPtr((uint)size));
                if (_view == IntPtr.Zero) throw Fail("paylaşılan bellek eşlenemedi", "the shared memory could not be mapped");
                IntPtr up = Native.CreateEventW(ref inheritable, false, false, null);
                if (up == IntPtr.Zero) throw Fail("olay nesnesi oluşturulamadı", "the event object could not be created");
                _upEvent = new NativeWaitHandle(up);
                _hostEvent = Native.CreateEventW(ref inheritable, false, false, null);
                if (_hostEvent == IntPtr.Zero) throw Fail("olay nesnesi oluşturulamadı", "the event object could not be created");
                _job = CreateJob();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public IntPtr View => _view;

        public Esp32Isolation Start(string dll, string host, bool sandbox, string? kept, out Told? note)
        {
            note = null;
            _environment = SketchEnvironment(kept);
            IntPtr up = _upEvent!.Raw, process = IntPtr.Zero;
            var isolation = Esp32Isolation.Process;
            string cmd = "\"" + host + "\" \"" + dll + "\" " + (ulong)_section.ToInt64() + " " + (ulong)up.ToInt64() + " " + (ulong)_hostEvent.ToInt64();
            var handles = new[] { _section, up, _hostEvent };
            if (sandbox)
            {
                try
                {
                    IntPtr sid = AppContainerSid();
                    Grant(host, sid);
                    Grant(dll, sid);
                    process = Launch(host, cmd, handles, sid);
                    isolation = Esp32Isolation.Sandbox;
                }
                catch (Esp32IsolationException ex)
                {
                    note = new Told(ex.Message, ex.English);
                }
            }

            if (process == IntPtr.Zero) process = Launch(host, cmd, handles, IntPtr.Zero);
            _process = new NativeWaitHandle(process);
            _waits = new WaitHandle[] { _upEvent, _process };
            return isolation;
        }

        public void Signal() => Native.SetEvent(_hostEvent);

        /// <summary>[cizim-sirasi] The process's priority class, as Windows numbers it (0: no process).</summary>
        public uint PriorityClass => _process == null ? 0 : Native.GetPriorityClass(_process.Raw);

        public bool Poll() => _upEvent != null && _upEvent.WaitOne(0);

        public SketchLinkWait Wait(int timeoutMs)
        {
            if (_process == null) return SketchLinkWait.Ended;
            int which = WaitHandle.WaitAny(_waits, timeoutMs);
            return which == 0 ? SketchLinkWait.Answered : which == WaitHandle.WaitTimeout ? SketchLinkWait.TimedOut : SketchLinkWait.Ended;
        }

        public double Busy() => _process != null && Native.GetProcessTimes(_process.Raw, out _, out _, out long kernel, out long user) ? (kernel + user) / 1e4 : 0;

        public bool WaitExit(int timeoutMs) => _process == null || _process.WaitOne(timeoutMs);

        public Told ExitReason() => ExitReason(_process != null && Native.GetExitCodeProcess(_process.Raw, out uint code) ? code : 0);

        private static Told ExitReason(uint code)
        {
            switch (code)
            {
                case 0xC0000005: return ("bellek erişim hatası (0xC0000005)", "memory access violation (0xC0000005)");
                case 0xC00000FD: return ("yığın taştı (0xC00000FD)", "stack overflow (0xC00000FD)");
                case 0xC0000409: return ("yığın arabelleği taştı ya da C kitaplığı süreci durdurdu (0xC0000409)", "a stack buffer overrun, or the C library stopped the process (0xC0000409)");
                case 0xC0000017: case 0xC000012D: return ($"bellek sınırı aşıldı (0x{code:X8})", $"memory limit exceeded (0x{code:X8})");
                case 0xC0000374: return ("yığın (heap) bozuldu (0xC0000374)", "heap corruption (0xC0000374)");
                default:
                    string shown = code >= 0x80000000 ? "0x" + code.ToString("X8") : code.ToString();
                    return ("çıkış kodu " + shown, "exit code " + shown);
            }
        }

        public void Kill()
        {
            if (_process != null) Native.TerminateProcess(_process.Raw, 1);
        }

        public void Dispose()
        {
            if (_job != IntPtr.Zero)
            {
                Native.CloseHandle(_job);   // ends whatever is left of the host
                _job = IntPtr.Zero;
            }

            _process?.Dispose();
            _process = null;
            _upEvent?.Dispose();
            _upEvent = null;
            if (_hostEvent != IntPtr.Zero) Native.CloseHandle(_hostEvent);
            _hostEvent = IntPtr.Zero;
            if (_view != IntPtr.Zero) Native.UnmapViewOfFile(_view);
            _view = IntPtr.Zero;
            if (_section != IntPtr.Zero) Native.CloseHandle(_section);
            _section = IntPtr.Zero;
        }

        // ------------------------------------------------------------------ starting the host

        private static Esp32IsolationException Fail(string turkish, string english) => Fail(turkish, english, Marshal.GetLastWin32Error());

        private static Esp32IsolationException Fail(string turkish, string english, long error) =>
            new Esp32IsolationException(turkish + " (Win32 hata kodu " + error + ")", english + " (Win32 error " + error + ")");

        /// <summary>The job the host runs in: killed with the app, one process only, a memory limit, no desktop or clipboard.</summary>
        private static IntPtr CreateJob()
        {
            IntPtr job = Native.CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero) throw Fail("iş nesnesi oluşturulamadı", "the job object could not be created");
            var info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = Native.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | Native.JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION |
                                                    Native.JOB_OBJECT_LIMIT_ACTIVE_PROCESS | Native.JOB_OBJECT_LIMIT_PROCESS_MEMORY;
            info.BasicLimitInformation.ActiveProcessLimit = 1;
            info.ProcessMemoryLimit = new UIntPtr((ulong)MemoryLimit);
            if (!Native.SetInformationJobObject(job, Native.JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
            {
                Native.CloseHandle(job);
                throw Fail("iş nesnesinin sınırları kurulamadı", "the job object's limits could not be set");
            }

            int ui = Native.JOB_OBJECT_UILIMIT_ALL;
            Native.SetInformationJobObject(job, Native.JobObjectBasicUIRestrictions, ref ui, 4);
            return job;
        }

        private string _environment = "\0\0";

        /// <summary>
        /// [uyku-bellegi] The sketch's whole environment: what Windows needs to start a process and the RTC memory it wakes with.
        /// Nothing of the user's reaches it (their name, their folders, what other programs keep there).
        /// </summary>
        private static string SketchEnvironment(string? kept)
        {
            var block = new StringBuilder();
            if (kept != null) block.Append(Esp32RtcMemory.Variable).Append('=').Append(kept).Append('\0');   // (names in order)
            foreach (string name in new[] { "SystemDrive", "SystemRoot", "windir" })
                if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value) block.Append(name).Append('=').Append(value).Append('\0');
            return block.Append('\0').ToString();
        }

        private IntPtr Launch(string host, string commandLine, IntPtr[] handles, IntPtr appContainerSid)
        {
            IntPtr size = IntPtr.Zero;
            Native.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            IntPtr list = Marshal.AllocHGlobal(size);
            IntPtr handleArray = Marshal.AllocHGlobal(IntPtr.Size * handles.Length);
            IntPtr token = IntPtr.Zero, environment = Marshal.StringToHGlobalUni(_environment);
            bool listReady = false;
            try
            {
                if (!Native.InitializeProcThreadAttributeList(list, 1, 0, ref size)) throw Fail("süreç öznitelikleri hazırlanamadı", "the process attributes could not be prepared");
                listReady = true;
                for (int i = 0; i < handles.Length; i++) Marshal.WriteIntPtr(handleArray, i * IntPtr.Size, handles[i]);
                // Only these three handles reach the host.
                if (!Native.UpdateProcThreadAttribute(list, 0, new IntPtr(Native.PROC_THREAD_ATTRIBUTE_HANDLE_LIST), handleArray,
                        new IntPtr(IntPtr.Size * handles.Length), IntPtr.Zero, IntPtr.Zero))
                    throw Fail("süreç öznitelikleri hazırlanamadı", "the process attributes could not be prepared");
                if (appContainerSid != IntPtr.Zero) token = LowBoxToken(appContainerSid);

                var si = new Native.STARTUPINFOEX();
                si.StartupInfo.cb = Marshal.SizeOf<Native.STARTUPINFOEX>();
                si.lpAttributeList = list;
                var cmd = new StringBuilder(commandLine);
                string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
                uint flags = Native.EXTENDED_STARTUPINFO_PRESENT | Native.CREATE_SUSPENDED | Native.CREATE_NO_WINDOW | Native.CREATE_UNICODE_ENVIRONMENT | Native.OneAbove(Native.GetPriorityClass(Native.GetCurrentProcess()));
                Native.PROCESS_INFORMATION pi;
                bool started = token != IntPtr.Zero
                    ? Native.CreateProcessAsUserW(token, host, cmd, IntPtr.Zero, IntPtr.Zero, true, flags, environment, system, ref si, out pi)
                    : Native.CreateProcessW(host, cmd, IntPtr.Zero, IntPtr.Zero, true, flags, environment, system, ref si, out pi);
                if (!started) throw token != IntPtr.Zero ? Fail("korumalı alanda (AppContainer) süreç başlatılamadı", "the process could not start in the sandbox (AppContainer)")
                    : Fail("çizim süreci başlatılamadı", "the sketch process could not start");
                if (!Native.AssignProcessToJobObject(_job, pi.hProcess))
                {
                    var error = Fail("çizim süreci iş nesnesine alınamadı", "the sketch process could not be put in its job object");
                    Native.TerminateProcess(pi.hProcess, 1);
                    Native.CloseHandle(pi.hThread);
                    Native.CloseHandle(pi.hProcess);
                    throw error;
                }

                Native.ResumeThread(pi.hThread);
                Native.CloseHandle(pi.hThread);
                return pi.hProcess;
            }
            finally
            {
                if (listReady) Native.DeleteProcThreadAttributeList(list);
                Marshal.FreeHGlobal(list);
                Marshal.FreeHGlobal(handleArray);
                Marshal.FreeHGlobal(environment);
                if (token != IntPtr.Zero) Native.CloseHandle(token);
            }
        }

        private static readonly object DirectoryGate = new object();
        private static IntPtr _directory;

        /// <summary>
        /// An AppContainer ("lowbox") token from the app's own, with no capabilities: what CreateProcess makes for a registered
        /// AppContainer profile, made here so nothing is registered on the PC (as Chromium's sandbox does). The container's
        /// named-object directory is the app's, kept open for its lifetime.
        /// </summary>
        private static IntPtr LowBoxToken(IntPtr sid)
        {
            IntPtr directory = LowBoxDirectory(sid);
            if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_DUPLICATE | Native.TOKEN_QUERY | Native.TOKEN_ASSIGN_PRIMARY | Native.TOKEN_ADJUST_DEFAULT,
                    out IntPtr own))
                throw Fail("uygulamanın erişim belirteci açılamadı", "the app's access token could not be opened");
            try
            {
                var attributes = new Native.OBJECT_ATTRIBUTES { Length = Marshal.SizeOf<Native.OBJECT_ATTRIBUTES>() };
                var keep = directory != IntPtr.Zero ? new[] { directory } : Array.Empty<IntPtr>();
                int status = Native.NtCreateLowBoxToken(out IntPtr token, own, Native.TOKEN_ALL_ACCESS, ref attributes, sid, 0, IntPtr.Zero, (uint)keep.Length,
                    keep.Length > 0 ? keep : null);
                if (status != 0) throw new Esp32IsolationException("korumalı alan belirteci oluşturulamadı (NTSTATUS 0x" + status.ToString("X8") + ")", "the sandbox token could not be created (NTSTATUS 0x" + status.ToString("X8") + ")");
                return token;
            }
            finally
            {
                Native.CloseHandle(own);
            }
        }

        /// <summary>\Sessions\&lt;n&gt;\AppContainerNamedObjects\&lt;sid&gt;: where the container's named objects would live (zero when it cannot be made).</summary>
        private static IntPtr LowBoxDirectory(IntPtr sid)
        {
            lock (DirectoryGate)
            {
                if (_directory != IntPtr.Zero) return _directory;
                if (!Native.ConvertSidToStringSidW(sid, out IntPtr text)) return IntPtr.Zero;
                string sidText = Marshal.PtrToStringUni(text) ?? string.Empty;
                Native.LocalFree(text);
                Native.ProcessIdToSessionId((uint)System.Diagnostics.Process.GetCurrentProcess().Id, out uint session);
                string path = "\\Sessions\\" + session + "\\AppContainerNamedObjects\\" + sidText;
                IntPtr buffer = Marshal.StringToHGlobalUni(path);
                IntPtr name = Marshal.AllocHGlobal(Marshal.SizeOf<Native.UNICODE_STRING>());
                try
                {
                    Marshal.StructureToPtr(new Native.UNICODE_STRING { Length = (ushort)(path.Length * 2), MaximumLength = (ushort)(path.Length * 2 + 2), Buffer = buffer }, name, false);
                    var attributes = new Native.OBJECT_ATTRIBUTES
                    {
                        Length = Marshal.SizeOf<Native.OBJECT_ATTRIBUTES>(), ObjectName = name, Attributes = Native.OBJ_CASE_INSENSITIVE | Native.OBJ_OPENIF
                    };
                    int status = Native.NtCreateDirectoryObject(out IntPtr directory, Native.DIRECTORY_ALL_ACCESS, ref attributes);
                    return _directory = status >= 0 ? directory : IntPtr.Zero;   // kept for the app's lifetime
                }
                finally
                {
                    Marshal.FreeHGlobal(name);
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }

        private static readonly object SidGate = new object();
        private static IntPtr _sid;

        /// <summary>The AppContainer's SID, derived from its name (no profile is created: nothing is registered on the PC).</summary>
        private static IntPtr AppContainerSid()
        {
            lock (SidGate)
            {
                if (_sid != IntPtr.Zero) return _sid;
                int hr = Native.DeriveAppContainerSidFromAppContainerName(AppContainerName, out IntPtr sid);
                if (hr != 0 || sid == IntPtr.Zero) throw new Esp32IsolationException("korumalı alan (AppContainer) kimliği alınamadı (0x" + hr.ToString("X8") + ")", "the sandbox (AppContainer) identity could not be had (0x" + hr.ToString("X8") + ")");
                return _sid = sid;   // kept for the process' lifetime
            }
        }

        /// <summary>Lets the AppContainer read and run one file (the host or the sketch): nothing else of the user's is open to it.</summary>
        private static void Grant(string path, IntPtr sid)
        {
            int rc = Native.GetNamedSecurityInfoW(path, Native.SE_FILE_OBJECT, Native.DACL_SECURITY_INFORMATION, IntPtr.Zero, IntPtr.Zero, out IntPtr dacl, IntPtr.Zero, out IntPtr sd);
            if (rc != 0) throw Fail("dosya izinleri okunamadı: " + path, "a file's permissions could not be read: " + path, rc);
            try
            {
                var access = new Native.EXPLICIT_ACCESS_W
                {
                    grfAccessPermissions = Native.GENERIC_READ | Native.GENERIC_EXECUTE,
                    grfAccessMode = Native.GRANT_ACCESS,
                    grfInheritance = 0,
                    Trustee = new Native.TRUSTEE_W { TrusteeForm = Native.TRUSTEE_IS_SID, TrusteeType = Native.TRUSTEE_IS_UNKNOWN, ptstrName = sid }
                };
                rc = Native.SetEntriesInAclW(1, ref access, dacl, out IntPtr newDacl);
                if (rc != 0) throw Fail("dosya izni hazırlanamadı", "a file permission could not be prepared", rc);
                try
                {
                    rc = Native.SetNamedSecurityInfoW(path, Native.SE_FILE_OBJECT, Native.DACL_SECURITY_INFORMATION, IntPtr.Zero, IntPtr.Zero, newDacl, IntPtr.Zero);
                    if (rc != 0) throw Fail("dosyaya korumalı alan izni verilemedi: " + path, "the sandbox could not be given access to a file: " + path, rc);
                }
                finally
                {
                    Native.LocalFree(newDacl);
                }
            }
            finally
            {
                Native.LocalFree(sd);
            }
        }

        private sealed class NativeWaitHandle : WaitHandle
        {
            public NativeWaitHandle(IntPtr handle)
            {
                SafeWaitHandle = new SafeWaitHandle(handle, true);
            }

            public IntPtr Raw => SafeWaitHandle.DangerousGetHandle();
        }

        private static class Native
        {
            public const uint PAGE_READWRITE = 0x04;
            public const uint FILE_MAP_ALL_ACCESS = 0xF001F;
            public const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
            public const uint CREATE_SUSPENDED = 0x00000004;
            public const uint CREATE_NO_WINDOW = 0x08000000;
            public const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

            /// <summary>
            /// [cizim-sirasi] The priority class a sketch's process starts with. It works for microseconds at a time while the simulation
            /// waits for its answer; as a normal process it waited its turn on a busy computer, up to 70 ms at once. It stands one class
            /// over the app's own; under an app put in the background it stays there with it.
            /// </summary>
            public static uint OneAbove(uint own) => own switch
            {
                0x20 => 0x8000u,   // normal: above normal
                0x8000 or 0x80 or 0x100 => 0x80u,   // above normal, high, realtime: high
                _ => 0u   // below normal, idle: taken from the app
            };

            [DllImport("kernel32.dll")]
            public static extern uint GetPriorityClass(IntPtr process);

            public const int PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 0x00020002;
            public const uint TOKEN_ASSIGN_PRIMARY = 0x0001, TOKEN_DUPLICATE = 0x0002, TOKEN_QUERY = 0x0008, TOKEN_ADJUST_DEFAULT = 0x0080, TOKEN_ALL_ACCESS = 0xF01FF;
            public const uint OBJ_CASE_INSENSITIVE = 0x40, OBJ_OPENIF = 0x80;
            public const uint DIRECTORY_ALL_ACCESS = 0xF000F;
            public const int JobObjectBasicUIRestrictions = 4;
            public const int JobObjectExtendedLimitInformation = 9;
            public const uint JOB_OBJECT_LIMIT_ACTIVE_PROCESS = 0x00000008;
            public const uint JOB_OBJECT_LIMIT_PROCESS_MEMORY = 0x00000100;
            public const uint JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION = 0x00000400;
            public const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;
            public const int JOB_OBJECT_UILIMIT_ALL = 0xFF;
            public const int SE_FILE_OBJECT = 1;
            public const int DACL_SECURITY_INFORMATION = 4;
            public const uint GENERIC_READ = 0x80000000;
            public const uint GENERIC_EXECUTE = 0x20000000;
            public const int GRANT_ACCESS = 1;
            public const int TRUSTEE_IS_SID = 0;
            public const int TRUSTEE_IS_UNKNOWN = 0;

            [StructLayout(LayoutKind.Sequential)]
            public struct SECURITY_ATTRIBUTES
            {
                public int nLength;
                public IntPtr lpSecurityDescriptor;
                public int bInheritHandle;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct STARTUPINFO
            {
                public int cb;
                public IntPtr lpReserved, lpDesktop, lpTitle;
                public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
                public short wShowWindow, cbReserved2;
                public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct STARTUPINFOEX
            {
                public STARTUPINFO StartupInfo;
                public IntPtr lpAttributeList;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct PROCESS_INFORMATION
            {
                public IntPtr hProcess, hThread;
                public int dwProcessId, dwThreadId;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct UNICODE_STRING
            {
                public ushort Length, MaximumLength;
                public IntPtr Buffer;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct OBJECT_ATTRIBUTES
            {
                public int Length;
                public IntPtr RootDirectory, ObjectName;
                public uint Attributes;
                public IntPtr SecurityDescriptor, SecurityQualityOfService;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
                public uint LimitFlags;
                public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
                public uint ActiveProcessLimit;
                public UIntPtr Affinity;
                public uint PriorityClass, SchedulingClass;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct IO_COUNTERS
            {
                public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
                public IO_COUNTERS IoInfo;
                public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct TRUSTEE_W
            {
                public IntPtr pMultipleTrustee;
                public int MultipleTrusteeOperation;
                public int TrusteeForm;
                public int TrusteeType;
                public IntPtr ptstrName;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct EXPLICIT_ACCESS_W
            {
                public uint grfAccessPermissions;
                public int grfAccessMode;
                public uint grfInheritance;
                public TRUSTEE_W Trustee;
            }

            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
            public static extern IntPtr CreateFileMappingW(IntPtr file, ref SECURITY_ATTRIBUTES attributes, uint protect, uint sizeHigh, uint sizeLow, string? name);

            [DllImport("kernel32", SetLastError = true)]
            public static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint offsetHigh, uint offsetLow, UIntPtr bytes);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool UnmapViewOfFile(IntPtr view);

            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
            public static extern IntPtr CreateEventW(ref SECURITY_ATTRIBUTES attributes, bool manualReset, bool initialState, string? name);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetEvent(IntPtr handle);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool CloseHandle(IntPtr handle);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetProcessTimes(IntPtr process, out long made, out long ended, out long kernel, out long user);

            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
            public static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref int info, int length);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returnSize);

            [DllImport("kernel32", SetLastError = true)]
            public static extern void DeleteProcThreadAttributeList(IntPtr list);

            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
                bool inheritHandles, uint flags, IntPtr environment, string currentDirectory, ref STARTUPINFOEX startupInfo, out PROCESS_INFORMATION processInformation);

            [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool CreateProcessAsUserW(IntPtr token, string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
                bool inheritHandles, uint flags, IntPtr environment, string currentDirectory, ref STARTUPINFOEX startupInfo, out PROCESS_INFORMATION processInformation);

            [DllImport("kernel32")]
            public static extern IntPtr GetCurrentProcess();

            [DllImport("advapi32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

            [DllImport("ntdll")]
            public static extern int NtCreateLowBoxToken(out IntPtr token, IntPtr existingToken, uint access, ref OBJECT_ATTRIBUTES attributes, IntPtr packageSid,
                uint capabilityCount, IntPtr capabilities, uint handleCount, IntPtr[]? handles);

            [DllImport("ntdll")]
            public static extern int NtCreateDirectoryObject(out IntPtr handle, uint access, ref OBJECT_ATTRIBUTES attributes);

            [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool ConvertSidToStringSidW(IntPtr sid, out IntPtr text);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

            [DllImport("kernel32", SetLastError = true)]
            public static extern uint ResumeThread(IntPtr thread);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool TerminateProcess(IntPtr process, uint exitCode);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

            [DllImport("userenv", CharSet = CharSet.Unicode)]
            public static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);

            [DllImport("advapi32", CharSet = CharSet.Unicode)]
            public static extern int GetNamedSecurityInfoW(string name, int objectType, int securityInfo, IntPtr owner, IntPtr group, out IntPtr dacl, IntPtr sacl, out IntPtr securityDescriptor);

            [DllImport("advapi32", CharSet = CharSet.Unicode)]
            public static extern int SetNamedSecurityInfoW(string name, int objectType, int securityInfo, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

            [DllImport("advapi32", CharSet = CharSet.Unicode)]
            public static extern int SetEntriesInAclW(int count, ref EXPLICIT_ACCESS_W entries, IntPtr oldAcl, out IntPtr newAcl);

            [DllImport("kernel32")]
            public static extern IntPtr LocalFree(IntPtr memory);
        }
    }
}
