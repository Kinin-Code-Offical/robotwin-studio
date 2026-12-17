using System;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>
    /// [esp32-linux] An FMU's native binary loaded and its functions found: kernel32 on Windows, dlopen on Linux (works on
    /// netstandard2.1 too, which has no NativeLibrary). The binary's folder and extension per platform are FMI's:
    /// win64 / x86_64-windows / aarch64-windows (.dll), linux64 / x86_64-linux / aarch64-linux (.so).
    /// </summary>
    internal static class FmuLibrary
    {
        public static bool Windows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        public static bool Linux => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);

        /// <summary>This process can load an FMU binary: 64-bit Windows or Linux.</summary>
        public static bool Supported => IntPtr.Size == 8 && (Windows || Linux);

        public static string Extension => Windows ? ".dll" : ".so";

        /// <summary>The binary folders FMI names for this system, the processor's first ([kurulum-arm64]: the x64 one is the last).</summary>
        public static string[] Platforms(bool fmi3) => Windows
            ? fmi3 ? new[] { "aarch64-windows", "x86_64-windows" } : new[] { "win64" }
            : fmi3 ? new[] { "aarch64-linux", "x86_64-linux" } : new[] { "linux64" };

        /// <summary>The 64-bit x86 binary's folder on this system (what an FMU is told it lacks).</summary>
        public static string X64Platform(bool fmi3) => Windows ? fmi3 ? "x86_64-windows" : "win64" : fmi3 ? "x86_64-linux" : "linux64";

        /// <summary>Loads a binary; throws with the system's reason when it cannot.</summary>
        public static IntPtr Load(string path)
        {
            if (Windows)
            {
                IntPtr module = LoadLibraryW(path);
                if (module == IntPtr.Zero) throw new InvalidOperationException($"FMU ikilisi yüklenemedi: '{path}' (Win32 hata kodu {Marshal.GetLastWin32Error()}).");
                return module;
            }

            IntPtr handle = dlopen(path, RtldNow | RtldLocal);
            if (handle == IntPtr.Zero) throw new InvalidOperationException($"FMU ikilisi yüklenemedi: '{path}' ({Marshal.PtrToStringAnsi(dlerror()) ?? "dlopen"}).");
            return handle;
        }

        /// <summary>A function of the binary, or zero when it has none by that name.</summary>
        public static IntPtr Symbol(IntPtr module, string name) => Windows ? GetProcAddress(module, name) : dlsym(module, name);

        /// <summary>
        /// Unloads a binary, except on Linux one built with .NET's NativeAOT (ours, robotwin_fmu.so): that runtime cannot be
        /// unloaded, and its signal handlers and threads would be left pointing into unmapped code, so the host process
        /// crashed at a random later signal (CI, 17 December). It stays mapped; its file can still be deleted.
        /// </summary>
        public static void Free(IntPtr module)
        {
            if (module == IntPtr.Zero) return;
            if (Windows) FreeLibrary(module);
            else if (!IsNativeAot(module)) dlclose(module);
        }

        /// <summary>The binary carries a NativeAOT runtime: it exports the runtime's debug header.</summary>
        public static bool IsNativeAot(IntPtr module) => module != IntPtr.Zero && Symbol(module, "DotNetRuntimeDebugHeader") != IntPtr.Zero;

        private const int RtldNow = 2, RtldLocal = 0;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr module);

        // libdl.so.2: glibc's; since 2.34 a stub over libc that every distribution still ships
        [DllImport("libdl.so.2")]
        private static extern IntPtr dlopen(string path, int flags);

        [DllImport("libdl.so.2")]
        private static extern IntPtr dlsym(IntPtr handle, string name);

        [DllImport("libdl.so.2")]
        private static extern int dlclose(IntPtr handle);

        [DllImport("libdl.so.2")]
        private static extern IntPtr dlerror();
    }
}
