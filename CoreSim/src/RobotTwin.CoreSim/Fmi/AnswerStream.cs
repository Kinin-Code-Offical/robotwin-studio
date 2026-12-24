using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>
    /// [fmu-saglam] The standard output kept for a host's answers. A binary loaded into the process may print (printf in someone else's
    /// FMU); its text stood between the answers and ended the simulation. The answers keep the stream they came with, and what is printed
    /// goes to the standard error, which the other side reads as the binary's messages.
    /// </summary>
    public static class AnswerStream
    {
        /// <summary>A writer on this process's standard output, which nothing else in the process writes to from now on.</summary>
        public static TextWriter Take()
        {
            var utf8 = new UTF8Encoding(false);
            SafeFileHandle? own = null;
            try
            {
                own = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? TakeOnWindows() : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? TakeOnLinux() : null;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
            }

            return new StreamWriter(own != null ? new FileStream(own, FileAccess.Write, 1) : Console.OpenStandardOutput(), utf8);
        }

        private static SafeFileHandle? TakeOnWindows()
        {
            const int Output = -11, Error = -12, SameAccess = 2;
            IntPtr output = GetStdHandle(Output), error = GetStdHandle(Error), self = GetCurrentProcess();
            if (output == IntPtr.Zero || output == new IntPtr(-1) || error == IntPtr.Zero || error == new IntPtr(-1)) return null;
            if (!DuplicateHandle(self, output, self, out IntPtr own, 0, false, SameAccess)) return null;
            SetStdHandle(Output, error);   // for a C library that comes with the binary (it reads the handles when it is loaded)
            _dup2(2, 1);   // for the system's, loaded with this process
            return new SafeFileHandle(own, true);
        }

        private static SafeFileHandle? TakeOnLinux()
        {
            int own = dup(1);
            if (own < 0) return null;
            dup2(2, 1);
            return new SafeFileHandle(new IntPtr(own), true);
        }

        [DllImport("kernel32")]
        private static extern IntPtr GetStdHandle(int which);

        [DllImport("kernel32")]
        private static extern bool SetStdHandle(int which, IntPtr handle);

        [DllImport("kernel32")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32")]
        private static extern bool DuplicateHandle(IntPtr sourceProcess, IntPtr source, IntPtr targetProcess, out IntPtr target, uint access, bool inherit, uint options);

        [DllImport("ucrtbase", CallingConvention = CallingConvention.Cdecl)]
        private static extern int _dup2(int from, int to);

        [DllImport("libc")]
        private static extern int dup(int fd);

        [DllImport("libc")]
        private static extern int dup2(int from, int to);
    }
}
