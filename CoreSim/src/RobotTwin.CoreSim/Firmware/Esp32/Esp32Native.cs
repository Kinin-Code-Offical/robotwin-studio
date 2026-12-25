using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>Interop declarations mirroring native/esp32hal/rw_host_api.h (keep in sync).</summary>
    internal static class Esp32Abi
    {
        public const int Version = 2;   // 2: radio_request (Wi-Fi / BLE / Bluepad32 through the host's radio medium)

        public const int StatusOk = 0;
        public const int StatusWatchdog = 1;
        public const int StatusCrashed = 2;
        public const int StatusNotRunning = 3;
        public const int StatusBreak = 4;   // [d8-7] a task reached a breakpoint: the chip stands still until resumed

        public const int EventRestart = 1;
        public const int EventDeepSleep = 2;
        public const int EventWifi = 3;
        public const int EventExt0Wakeup = 4;
        public const int EventLightSleep = 5;   // arg 1 asleep, 0 awake
        public const int EventBt = 6;           // [radio-current] arg 1 Bluetooth controller on, 0 off

        public const int LogError = 1;
        public const int LogWarn = 2;
        public const int LogInfo = 3;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void LogFn(IntPtr user, int level, IntPtr message);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void PinModeFn(IntPtr user, int gpio, int mode);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void DigitalWriteFn(IntPtr user, int gpio, int level);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int DigitalReadFn(IntPtr user, int gpio);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate double AnalogReadFn(IntPtr user, int gpio);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void PwmWriteFn(IntPtr user, int gpio, double frequency, double duty);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void DacWriteFn(IntPtr user, int gpio, double volts);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int TouchReadFn(IntPtr user, int gpio);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void SerialBeginFn(IntPtr user, int port, uint baud);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void SerialWriteFn(IntPtr user, int port, IntPtr data, int length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int I2cStartFn(IntPtr user, int bus, int address, int read);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int I2cWriteFn(IntPtr user, int bus, int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int I2cReadFn(IntPtr user, int bus, int ack);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void I2cStopFn(IntPtr user, int bus);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void SystemEventFn(IntPtr user, int kind, long arg);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int RadioRequestFn(IntPtr user, int op, IntPtr input, int inputLength, IntPtr output, int outputCapacity);

        [StructLayout(LayoutKind.Sequential)]
        public struct HostApi
        {
            public uint AbiVersion;
            public uint StructSize;
            public IntPtr User;
            public IntPtr Log;
            public IntPtr PinMode;
            public IntPtr DigitalWrite;
            public IntPtr DigitalRead;
            public IntPtr AnalogRead;
            public IntPtr PwmWrite;
            public IntPtr DacWrite;
            public IntPtr TouchRead;
            public IntPtr SerialBegin;
            public IntPtr SerialWrite;
            public IntPtr I2cStart;
            public IntPtr I2cWrite;
            public IntPtr I2cRead;
            public IntPtr I2cStop;
            public IntPtr SystemEvent;
            public IntPtr RadioRequest;   // ABI 2
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Config
        {
            public uint StructSize;
            public uint WatchdogMs;
            public ulong TimeOriginNs;
            public ulong RandomSeed;
            public int AdcModel;
            public int ResetReason;
            public int WakeupCause;
            public int Reserved0;
            public double CostScale;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int AbiVersionFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int InitFn(ref HostApi api, ref Config config);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int StartFn(ulong startNs);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int RunUntilFn(ulong timeNs);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void StopFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void PinChangedFn(int gpio, int level, ulong timeNs);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int SerialRxFn(int port, byte[] data, int length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate ulong NowFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int StatusMessageFn(byte[] buffer, int capacity);

        /// <summary>[mem-budget] rw_memory: the sketch's heap and its tasks' stacks (bytes); absent in builds before it.</summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void MemoryFn(out ulong heap, out ulong stacks);

        /// <summary>[d8-7] rw_set_breakpoints, rw_break_next, rw_break_where, rw_resume; absent in builds before them.</summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void SetBreakpointsFn([In] int[] where, int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void VoidFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int IntFn();
    }

    /// <summary>
    /// A loaded sketch DLL (LoadLibrary/GetProcAddress through kernel32, so it works on
    /// netstandard2.1 as well). Each instance owns its own copy of the module's globals:
    /// when the same file is already loaded by another instance, a private copy is loaded.
    /// </summary>
    internal sealed class Esp32SketchModule : IEsp32SketchModule
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, int> LoadedPaths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private IntPtr _handle;
        private readonly string _loadedPath;
        private readonly bool _isCopy;

        /// <param name="kept">[uyku-bellegi] The RTC memory this start finds (<see cref="Esp32RtcMemory"/>), read while the module loads.</param>
        public Esp32SketchModule(string dllPath, string? kept = null)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                throw new PlatformNotSupportedException("ESP32 kodu MSVC ile derlenir ve yalnızca Windows x64'te çalışır.");
            }

            if (IntPtr.Size != 8) throw new PlatformNotSupportedException("ESP32 kodu x64 olarak derlenir; uygulamanın 64 bit çalışması gerekir.");
            string full = Path.GetFullPath(dllPath);
            if (!File.Exists(full)) throw new FileNotFoundException("Derlenmiş ESP32 kodu (DLL) bulunamadı.", full);

            lock (Gate)
            {
                _loadedPath = full;
                if (LoadedPaths.ContainsKey(full))
                {
                    // Already mapped by another board: LoadLibrary would share its globals, so load a copy.
                    string copy = Path.Combine(Path.GetDirectoryName(full)!,
                        Path.GetFileNameWithoutExtension(full) + ".i" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".dll");
                    File.Copy(full, copy, true);
                    _loadedPath = copy;
                    _isCopy = true;
                }

                if (kept != null) Kernel32.SetEnvironmentVariableW(Esp32RtcMemory.Variable, kept);
                _handle = Kernel32.LoadLibraryW(_loadedPath);
                int err = Marshal.GetLastWin32Error();
                if (kept != null) Kernel32.SetEnvironmentVariableW(Esp32RtcMemory.Variable, null);
                if (_handle == IntPtr.Zero)
                {
                    throw new InvalidOperationException($"Derlenmiş ESP32 kodu yüklenemedi: '{_loadedPath}' (Win32 hata kodu {err}).");
                }

                LoadedPaths[_loadedPath] = LoadedPaths.TryGetValue(_loadedPath, out int n) ? n + 1 : 1;
            }

            _abiVersion = Get<Esp32Abi.AbiVersionFn>("rw_abi_version");
            _init = Get<Esp32Abi.InitFn>("rw_init");
            _start = Get<Esp32Abi.StartFn>("rw_start");
            _runUntil = Get<Esp32Abi.RunUntilFn>("rw_run_until");
            _stop = Get<Esp32Abi.StopFn>("rw_stop");
            _pinChanged = Get<Esp32Abi.PinChangedFn>("rw_pin_changed");
            _serialRx = Get<Esp32Abi.SerialRxFn>("rw_serial_rx");
            _now = Get<Esp32Abi.NowFn>("rw_now_ns");
            _statusMessage = Get<Esp32Abi.StatusMessageFn>("rw_status_message");
            IntPtr memory = Kernel32.GetProcAddress(_handle, "rw_memory");
            _memory = memory == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<Esp32Abi.MemoryFn>(memory);
            _setBreaks = Optional<Esp32Abi.SetBreakpointsFn>("rw_set_breakpoints");
            _breakNext = Optional<Esp32Abi.VoidFn>("rw_break_next");
            _breakWhere = Optional<Esp32Abi.IntFn>("rw_break_where");
            _resume = Optional<Esp32Abi.VoidFn>("rw_resume");
            int abi = _abiVersion();
            if (abi != Esp32Abi.Version)
            {
                Dispose();
                throw new InvalidOperationException($"Derlenmiş ESP32 kodu bu sürümle uyumsuz (ABI {abi}, beklenen {Esp32Abi.Version}); kodu yeniden derleyin.");
            }
        }

        private readonly Esp32Abi.AbiVersionFn _abiVersion;
        private readonly Esp32Abi.InitFn _init;
        private readonly Esp32Abi.StartFn _start;
        private readonly Esp32Abi.RunUntilFn _runUntil;
        private readonly Esp32Abi.StopFn _stop;
        private readonly Esp32Abi.PinChangedFn _pinChanged;
        private readonly Esp32Abi.SerialRxFn _serialRx;
        private readonly Esp32Abi.NowFn _now;
        private readonly Esp32Abi.StatusMessageFn _statusMessage;
        private readonly Esp32Abi.MemoryFn? _memory;
        private readonly Esp32Abi.SetBreakpointsFn? _setBreaks;
        private readonly Esp32Abi.VoidFn? _breakNext;
        private readonly Esp32Abi.IntFn? _breakWhere;
        private readonly Esp32Abi.VoidFn? _resume;

        public int Init(ref Esp32Abi.HostApi api, ref Esp32Abi.Config config) => _init(ref api, ref config);
        public int Start(ulong startNs) => _start(startNs);
        public int RunUntil(ulong timeNs) => _runUntil(timeNs);
        public void Stop() => _stop();
        public void PinChanged(int gpio, int level, ulong timeNs) => _pinChanged(gpio, level, timeNs);
        public int SerialRx(int port, byte[] data, int length) => _serialRx(port, data, length);
        public ulong Now() => _now();

        /// <summary>[mem-budget] The sketch's heap allocations and its tasks' stacks (bytes), or null for a build without it.</summary>
        public (long Heap, long Stacks)? Memory()
        {
            if (_memory == null) return null;
            _memory(out ulong heap, out ulong stacks);
            return ((long)heap, (long)stacks);
        }

        public Told StatusMessage()
        {
            var buffer = new byte[4096];
            int n = _statusMessage(buffer, buffer.Length);
            string said = n <= 0 ? string.Empty : Encoding.UTF8.GetString(buffer, 0, Math.Min(n, buffer.Length));
            return (said, said);
        }

        public bool Break(Esp32BreakOp op, int[]? where, out int at)
        {
            at = 0;
            if (_setBreaks == null || _breakNext == null || _breakWhere == null || _resume == null) return false;
            switch (op)
            {
                case Esp32BreakOp.Set:
                    var list = where ?? Array.Empty<int>();
                    _setBreaks(list, list.Length);
                    break;
                case Esp32BreakOp.Next: _breakNext(); break;
                case Esp32BreakOp.Where: at = _breakWhere(); break;
                case Esp32BreakOp.Resume: _resume(); break;
            }

            return true;
        }

        private T? Optional<T>(string name) where T : Delegate
        {
            IntPtr p = Kernel32.GetProcAddress(_handle, name);
            return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(p);
        }

        private T Get<T>(string name) where T : Delegate
        {
            IntPtr p = Kernel32.GetProcAddress(_handle, name);
            if (p == IntPtr.Zero) throw new InvalidOperationException($"Derlenmiş ESP32 kodunda '{name}' yok; kod RobotWin'in ESP32 katmanıyla derlenmemiş olabilir, yeniden derleyin.");
            return Marshal.GetDelegateForFunctionPointer<T>(p);
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (_handle == IntPtr.Zero) return;
                Kernel32.FreeLibrary(_handle);
                _handle = IntPtr.Zero;
                if (LoadedPaths.TryGetValue(_loadedPath, out int n))
                {
                    if (n <= 1) LoadedPaths.Remove(_loadedPath);
                    else LoadedPaths[_loadedPath] = n - 1;
                }
            }

            if (_isCopy)
            {
                try { File.Delete(_loadedPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static class Kernel32
        {
            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
            public static extern IntPtr LoadLibraryW(string path);

            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
            public static extern bool SetEnvironmentVariableW(string name, string? value);

            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Ansi, ExactSpelling = true, BestFitMapping = false)]
            public static extern IntPtr GetProcAddress(IntPtr module, string name);

            [DllImport("kernel32", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool FreeLibrary(IntPtr module);
        }
    }
}
