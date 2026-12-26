using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>A loaded sketch: in the app's process (<see cref="Esp32SketchModule"/>) or in one of its own (<see cref="Esp32SketchProcess"/>).</summary>
    internal interface IEsp32SketchModule : IDisposable
    {
        int Init(ref Esp32Abi.HostApi api, ref Esp32Abi.Config config);
        int Start(ulong startNs);
        int RunUntil(ulong timeNs);
        void Stop();
        void PinChanged(int gpio, int level, ulong timeNs);
        int SerialRx(int port, byte[] data, int length);
        ulong Now();
        Told StatusMessage();
        (long Heap, long Stacks)? Memory();

        /// <summary>
        /// [d8-7] The sketch's breakpoints (file * 100000 + line), "stop at the next line" (a step), where it stands
        /// (0 = running) and resume; false when the build has no line hooks (built before them).
        /// </summary>
        bool Break(Esp32BreakOp op, int[]? where, out int at);
    }

    /// <summary>[d8-7] What <see cref="IEsp32SketchModule.Break"/> does.</summary>
    internal enum Esp32BreakOp
    {
        Set = 1,
        Next = 2,
        Where = 3,
        Resume = 4,
    }

    /// <summary>[isolation] How a running sketch is kept apart from the app.</summary>
    public enum Esp32Isolation
    {
        /// <summary>In the app's own process (no sketch host, or it could not start).</summary>
        InProcess,

        /// <summary>In a process of its own, in a job: a memory limit, no child processes, no desktop; it ends with the app.</summary>
        Process,

        /// <summary>As <see cref="Process"/>, and in an AppContainer: no network, none of the user's files, no other program's objects.</summary>
        Sandbox
    }

    /// <summary>[isolation] Where the sketch host of a compiled sketch is.</summary>
    public static class Esp32SketchHost
    {
        public const string FileName = "rw_sketch_host.exe";

        /// <summary>Beside each sketch DLL: a text file naming the host it was built with.</summary>
        public const string SidecarExtension = ".host";

        /// <summary>The sketch host a DLL was built with, or null (an older build: it runs in the app's process).</summary>
        public static string? Find(string dllPath)
        {
            try
            {
                string sidecar = dllPath + SidecarExtension;
                if (!File.Exists(sidecar)) return null;
                string host = File.ReadAllText(sidecar).Trim();
                return host.Length > 0 && File.Exists(host) ? host : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                return null;
            }
        }
    }

    /// <summary>[isolation] The sketch host could not be started or stopped answering; the sketch can still run in the app's process.</summary>
    public sealed class Esp32IsolationException : InvalidOperationException
    {
        public Esp32IsolationException(string turkish, string english) : base(turkish) => English = english;

        /// <summary>[api-dil] The message in English (<see cref="Exception.Message"/> is the Turkish one).</summary>
        public string English { get; }
    }

    /// <summary>The app's side of rw_host_api: what the sketch's calls reach.</summary>
    internal sealed class Esp32Callbacks
    {
        public Esp32Abi.LogFn Log = null!;
        public Esp32Abi.PinModeFn PinMode = null!;
        public Esp32Abi.DigitalWriteFn DigitalWrite = null!;
        public Esp32Abi.DigitalReadFn DigitalRead = null!;
        public Esp32Abi.AnalogReadFn AnalogRead = null!;
        public Esp32Abi.PwmWriteFn PwmWrite = null!;
        public Esp32Abi.DacWriteFn DacWrite = null!;
        public Esp32Abi.TouchReadFn TouchRead = null!;
        public Esp32Abi.SerialBeginFn SerialBegin = null!;
        public Esp32Abi.SerialWriteFn SerialWrite = null!;
        public Esp32Abi.I2cStartFn I2cStart = null!;
        public Esp32Abi.I2cWriteFn I2cWrite = null!;
        public Esp32Abi.I2cReadFn I2cRead = null!;
        public Esp32Abi.I2cStopFn I2cStop = null!;
        public Esp32Abi.SystemEventFn SystemEvent = null!;
        public Esp32Abi.RadioRequestFn RadioRequest = null!;

        /// <summary>[kesme-ucu] The pins whose level the sketch's own bus transactions move.</summary>
        public readonly System.Collections.Generic.List<int> Heard = new System.Collections.Generic.List<int>();
    }

    /// <summary>
    /// [isolation] A sketch in a process of its own (native/esp32hal/host/rw_sketch_host.cpp): a sketch that crashes the
    /// process, hangs it or leaks memory takes down only its host, and in the sandbox it cannot reach the network or the
    /// user's files. The host and the app share one section: the sketch's writes are queued with its time and taken here,
    /// in order, at each exchange; its pin reads come from a snapshot written before each command (the circuit does not
    /// move while the sketch runs a slice); I²C bytes and radio / SPI / LED requests are answered one by one. Everything
    /// the host writes is checked before it is used: the sketch is not trusted.
    /// </summary>
    internal sealed class Esp32SketchProcess : IEsp32SketchModule
    {
        // ---- the section's layout (rw_sketch_host.cpp)
        private const uint Magic = 0x31585752;   // "RWX1"
        private const uint LayoutVersion = 2;   // 2: 64 pins (a Nucleo-64's 52 digital pins)
        private const int Gpios = 64;
        private const int OffDown = 64, OffUp = 128, OffLevel = 192, OffTouch = 256, OffVolts = 512, OffQueueUsed = 1024, OffHeard = 1088, OffDownData = 2048;
        private const int DataSize = 65536;
        private const int OffUpData = OffDownData + DataSize;
        private const int OffQueue = OffUpData + DataSize;
        private const int QueueSize = 262144;
        private const int SectionSize = OffQueue + QueueSize;
        private const int RecordSize = 48;

        // packet fields
        private const int POp = 0, PI0 = 4, PI1 = 8, PI2 = 12, PL0 = 16, PL1 = 24, PU0 = 32, PLen = 56, PCap = 60;

        private const int CmdInit = 1, CmdStart = 2, CmdRunUntil = 3, CmdStop = 4, CmdPinChanged = 5, CmdSerialRx = 6, CmdStatus = 8, CmdMemory = 9, CmdExit = 10, CmdBreak = 11;
        private const int Ack = 200;
        private const int UpDone = 100, UpDrain = 101, UpI2cStart = 102, UpI2cWrite = 103, UpI2cRead = 104, UpRadio = 105, UpReady = 106;
        private const int RecLog = 1, RecPinMode = 2, RecDigitalWrite = 3, RecPwm = 4, RecDac = 5, RecSerialBegin = 6, RecSerialWrite = 7, RecSystemEvent = 8, RecI2cStop = 9;

        /// <summary>A command that has not finished in this long (wall clock) means the host hangs beyond the sketch's own watchdog.</summary>
        private const int CommandTimeoutMs = 60000;

        private readonly Esp32Callbacks _cb;
        private readonly ISketchLink _link;
        private IntPtr _view;
        private ulong _now;
        private bool _dead;
        private Told _deathMessage = (string.Empty, string.Empty);

        public Esp32Isolation Isolation { get; }

        /// <summary>[cizim-sirasi] The process's priority class, as Windows numbers it (0 elsewhere).</summary>
        public uint PriorityClass => (_link as WindowsSketchLink)?.PriorityClass ?? 0;

        /// <summary>Why the sketch is not in the sandbox although it was asked for (null when it is, or was not asked).</summary>
        public Told? SandboxNote { get; }

        public Esp32SketchProcess(string dllPath, string hostPath, Esp32Callbacks callbacks, bool sandbox, string? kept = null)
        {
            bool windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            if (IntPtr.Size != 8 || (!windows && !RuntimeInformation.IsOSPlatform(OSPlatform.Linux)))
                throw new Esp32IsolationException("çizim süreci yalnızca 64 bit Windows'ta ve Linux'ta çalışır", "the sketch process runs on 64-bit Windows and Linux only");
            _cb = callbacks ?? throw new ArgumentNullException(nameof(callbacks));
            string dll = Path.GetFullPath(dllPath);
            string host = Path.GetFullPath(hostPath);
            _link = windows ? new WindowsSketchLink(SectionSize) : (ISketchLink)new LinuxSketchLink(SectionSize);
            try
            {
                _view = _link.View;
                Marshal.WriteInt32(_view, 0, unchecked((int)Magic));
                Marshal.WriteInt32(_view, 4, (int)LayoutVersion);
                Isolation = _link.Start(dll, host, sandbox, kept, out Told? note);
                SandboxNote = note;

                // The host loads the sketch and says whether it could.
                if (!WaitUp(10000)) throw new Esp32IsolationException("çizim süreci başlamadı: " + _deathMessage.Turkish, "the sketch process did not start: " + _deathMessage.English);
                int op = Marshal.ReadInt32(_view, OffUp + POp);
                long status = Marshal.ReadInt64(_view, OffUp + PL0);
                long detail = Marshal.ReadInt64(_view, OffUp + PL1);
                if (op != UpReady) throw new Esp32IsolationException("çizim süreci beklenmeyen bir yanıt verdi", "the sketch process gave an unexpected answer");
                if (status == -1) throw new Esp32IsolationException("çizim süreci derlenmiş kodu yükleyemedi (Win32 hata kodu " + detail + ")", "the sketch process could not load the compiled code (Win32 error " + detail + ")");
                if (status != 0) throw new InvalidOperationException("Derlenmiş ESP32 kodunda gerekli işlevler yok; kod RobotWin'in ESP32 katmanıyla derlenmemiş olabilir, yeniden derleyin.");
                if (detail != Esp32Abi.Version)
                    throw new InvalidOperationException($"Derlenmiş ESP32 kodu bu sürümle uyumsuz (ABI {detail}, beklenen {Esp32Abi.Version}); kodu yeniden derleyin.");
                if (!windows && sandbox)
                {
                    // [esp32-linux] the host shuts itself in and says so
                    if (Marshal.ReadInt32(_view, OffUp + PI0) == 1) Isolation = Esp32Isolation.Sandbox;
                    else SandboxNote = new Told("çekirdek seccomp süzgecini kabul etmedi", "the kernel refused the seccomp filter");
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        // ------------------------------------------------------------------ commands

        public int Init(ref Esp32Abi.HostApi api, ref Esp32Abi.Config config)
        {
            if (_dead) return -100;
            int size = Marshal.SizeOf<Esp32Abi.Config>();
            Marshal.StructureToPtr(config, _view + OffDownData, false);
            return Command(CmdInit, len: size) ? (int)Marshal.ReadInt64(_view, OffUp + PL0) : -100;
        }

        public int Start(ulong startNs) => Command(CmdStart, u0: startNs) ? (int)Marshal.ReadInt64(_view, OffUp + PL0) : -100;

        /// <summary>
        /// [bos-dilim] Runs the sketch to a time. One whose tasks all wait for a later one, and to which nothing has come since it said so,
        /// is not asked: the next command tells it which slices went by.
        /// </summary>
        public int RunUntil(ulong timeNs)
        {
            if (timeNs < _due && timeNs > _limit)
            {
                (_skipStart, _limit) = (_limit, timeNs);
                _skipped = true;
                _now = Math.Max(_now, _skipStart);   // (the chip's clock stands at the start of a slice in which nothing ran)
                Skips++;
                return Esp32Abi.StatusOk;
            }

            if (!Command(CmdRunUntil, u0: timeNs)) return Esp32Abi.StatusCrashed;
            int status = (int)Marshal.ReadInt64(_view, OffUp + PL0);
            _limit = Math.Max(_limit, timeNs);
            _due = status == Esp32Abi.StatusOk ? unchecked((ulong)Marshal.ReadInt64(_view, OffUp + PL1)) : 0;
            return status;
        }

        /// <summary>[bos-dilim] How many slices the sketch was not asked for: all its tasks were waiting.</summary>
        public long Skips { get; private set; }

        private ulong _due, _limit, _skipStart;   // until when nothing happens by itself, the last slice's end, the last skipped one's start
        private bool _skipped;

        public void Stop() => Command(CmdStop);

        public void PinChanged(int gpio, int level, ulong timeNs) => Command(CmdPinChanged, gpio, level, timeNs);

        public int SerialRx(int port, byte[] data, int length)
        {
            if (_dead || data == null) return 0;
            int n = Math.Max(0, Math.Min(Math.Min(length, data.Length), DataSize));
            Marshal.Copy(data, 0, _view + OffDownData, n);
            return Command(CmdSerialRx, port, len: n) ? (int)Marshal.ReadInt64(_view, OffUp + PL0) : 0;
        }

        /// <summary>The sketch's time: of the write or request being handled, otherwise where the last command left it.</summary>
        public ulong Now() => _now;

        public Told StatusMessage()
        {
            if (_dead) return _deathMessage;
            const int cap = 4096;
            if (!Command(CmdStatus, cap: cap, snapshot: false)) return _deathMessage;
            int n = (int)Math.Max(0, Math.Min(Marshal.ReadInt64(_view, OffUp + PL0), cap));
            if (n == 0) return (string.Empty, string.Empty);
            var bytes = new byte[n];
            Marshal.Copy(_view + OffUpData, bytes, 0, n);
            int end = Array.IndexOf(bytes, (byte)0);
            string said = Encoding.UTF8.GetString(bytes, 0, end >= 0 ? end : n);
            return (said, said);   // the chip's own words
        }

        public (long Heap, long Stacks)? Memory()
        {
            if (!Command(CmdMemory, snapshot: false) || Marshal.ReadInt32(_view, OffUp + PI0) != 1) return null;
            return (Math.Max(0, Marshal.ReadInt64(_view, OffUp + PL0)), Math.Max(0, Marshal.ReadInt64(_view, OffUp + PL1)));
        }

        public bool Break(Esp32BreakOp op, int[]? where, out int at)
        {
            at = 0;
            int n = 0;
            if (op == Esp32BreakOp.Set && where != null)
            {
                n = Math.Min(where.Length, DataSize / sizeof(int));
                if (!_dead && n > 0) Marshal.Copy(where, 0, _view + OffDownData, n);
            }

            if (!Command(CmdBreak, (int)op, len: n, snapshot: false) || Marshal.ReadInt32(_view, OffUp + PI0) != 1) return false;
            if (op == Esp32BreakOp.Where) at = (int)Marshal.ReadInt64(_view, OffUp + PL0);
            return true;
        }

        private bool Command(int op, int i0 = 0, int i1 = 0, ulong u0 = 0, int len = 0, int cap = 0, bool snapshot = true)
        {
            if (_dead) return false;
            if (snapshot) Snapshot();
            IntPtr p = _view + OffDown;
            Marshal.WriteInt32(p, POp, op);
            Marshal.WriteInt32(p, PI0, i0);
            Marshal.WriteInt32(p, PI1, i1);
            Marshal.WriteInt64(p, PU0, unchecked((long)u0));
            Marshal.WriteInt64(p, PL0, _skipped ? unchecked((long)_skipStart) : 0);
            Marshal.WriteInt64(p, PL1, _skipped ? unchecked((long)_limit) : 0);
            _skipped = false;
            if (op != CmdStatus && op != CmdMemory) _due = 0;   // what comes in may wake a task
            Marshal.WriteInt32(p, PLen, len);
            Marshal.WriteInt32(p, PCap, cap);
            Thread.MemoryBarrier();
            _link.Signal();
            return Serve();
        }

        /// <summary>The pins as the sketch reads them during the command: the circuit stands still meanwhile.</summary>
        private void Snapshot()
        {
            int n = Gpios;   // the board's own pins answer, the rest read 0
            for (int g = 0; g < n; g++)
            {
                Marshal.WriteByte(_view, OffLevel + g, (byte)(_cb.DigitalRead(IntPtr.Zero, g) != 0 ? 1 : 0));
                Marshal.WriteInt32(_view, OffTouch + 4 * g, _cb.TouchRead(IntPtr.Zero, g));
                Marshal.WriteInt64(_view, OffVolts + 8 * g, BitConverter.DoubleToInt64Bits(_cb.AnalogRead(IntPtr.Zero, g)));
            }

            foreach (int g in _cb.Heard)
                if (g >= 0 && g < Gpios) Marshal.WriteByte(_view, OffHeard + g, 1);
        }

        /// <summary>Answers the host until it reports the command done (false: it died or hung).</summary>
        private bool Serve()
        {
            while (true)
            {
                if (!WaitUp(CommandTimeoutMs)) return false;
                TakeQueue();
                IntPtr p = _view + OffUp;
                int op = Marshal.ReadInt32(p, POp);
                _now = unchecked((ulong)Marshal.ReadInt64(p, PU0));
                int i0 = Marshal.ReadInt32(p, PI0), i1 = Marshal.ReadInt32(p, PI1), i2 = Marshal.ReadInt32(p, PI2);
                switch (op)
                {
                    case UpDone:
                        return true;
                    case UpDrain:
                        Answer(0);
                        break;
                    case UpI2cStart:
                        Answer(_cb.I2cStart(IntPtr.Zero, i0, i1, i2));
                        break;
                    case UpI2cWrite:
                        Answer(_cb.I2cWrite(IntPtr.Zero, i0, i1));
                        break;
                    case UpI2cRead:
                        Answer(_cb.I2cRead(IntPtr.Zero, i0, i1));
                        break;
                    case UpRadio:
                    {
                        int len = Clamp(Marshal.ReadInt32(p, PLen), DataSize);
                        int cap = Clamp(Marshal.ReadInt32(p, PCap), DataSize);
                        Answer(_cb.RadioRequest(IntPtr.Zero, i0, _view + OffUpData, len, cap > 0 ? _view + OffDownData : IntPtr.Zero, cap));
                        break;
                    }
                    default:
                        Kill("çizim süreci anlaşılmayan bir istek gönderdi (" + op + ")", "the sketch process sent a request that makes no sense (" + op + ")");
                        return false;
                }
            }
        }

        private static int Clamp(int value, int max) => value < 0 ? 0 : value > max ? max : value;

        private void Answer(long value)
        {
            foreach (int g in _cb.Heard)   // what was queued may have moved them
                if (g >= 0 && g < Gpios) Marshal.WriteByte(_view, OffLevel + g, (byte)(_cb.DigitalRead(IntPtr.Zero, g) != 0 ? 1 : 0));
            IntPtr p = _view + OffDown;
            Marshal.WriteInt32(p, POp, Ack);
            Marshal.WriteInt64(p, PL0, value);
            Thread.MemoryBarrier();
            _link.Signal();
        }

        /// <summary>The sketch's writes since the last exchange, in the order it made them, each at its own time.</summary>
        private void TakeQueue()
        {
            int used = Clamp(Marshal.ReadInt32(_view, OffQueueUsed), QueueSize);
            int at = 0;
            while (at + RecordSize <= used)
            {
                IntPtr r = _view + OffQueue + at;
                int op = Marshal.ReadInt32(r, 0), i0 = Marshal.ReadInt32(r, 4), i1 = Marshal.ReadInt32(r, 8);
                int len = Marshal.ReadInt32(r, 12);
                if (len < 0 || len > used - at - RecordSize) break;   // damaged: the rest is dropped
                long l0 = Marshal.ReadInt64(r, 16);
                _now = unchecked((ulong)Marshal.ReadInt64(r, 24));
                double d0 = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(r, 32));
                double d1 = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(r, 40));
                IntPtr data = r + RecordSize;
                switch (op)
                {
                    case RecLog:
                        if (len > 0)
                        {
                            Marshal.WriteByte(data, len - 1, 0);   // ends where its length says
                            _cb.Log(IntPtr.Zero, i0, data);
                        }

                        break;
                    case RecPinMode:
                        _cb.PinMode(IntPtr.Zero, i0, i1);
                        break;
                    case RecDigitalWrite:
                        _cb.DigitalWrite(IntPtr.Zero, i0, i1);
                        break;
                    case RecPwm:
                        _cb.PwmWrite(IntPtr.Zero, i0, d0, d1);
                        break;
                    case RecDac:
                        _cb.DacWrite(IntPtr.Zero, i0, d0);
                        break;
                    case RecSerialBegin:
                        _cb.SerialBegin(IntPtr.Zero, i0, unchecked((uint)l0));
                        break;
                    case RecSerialWrite:
                        if (len > 0) _cb.SerialWrite(IntPtr.Zero, i0, data, len);
                        break;
                    case RecSystemEvent:
                        _cb.SystemEvent(IntPtr.Zero, i0, l0);
                        break;
                    case RecI2cStop:
                        _cb.I2cStop(IntPtr.Zero, i0);
                        break;
                }

                at += RecordSize + ((len + 7) & ~7);
            }

            Marshal.WriteInt32(_view, OffQueueUsed, 0);
        }

        /// <summary>
        /// [perf] How long the app polls the host's answer before sleeping on it: an exchange (a slice, an I²C byte, a radio
        /// or LED request) is usually answered within microseconds, and a sleep and a wake-up cost a thread switch each, which
        /// thousands of exchanges a simulated second turned into most of an ESP32 sketch's cost in its own process.
        /// </summary>
        private static readonly long SpinTicks = System.Diagnostics.Stopwatch.Frequency / 20_000;   // 50 µs

        private bool WaitUp(int timeoutMs)
        {
            if (_dead) return false;
            if (Environment.ProcessorCount > 1)
            {
                long until = System.Diagnostics.Stopwatch.GetTimestamp() + SpinTicks;
                int spins = 0;
                do
                {
                    if (_link.Poll())
                    {
                        Thread.MemoryBarrier();
                        return true;
                    }

                    // never sleeps (SpinWait's own Sleep(1) would cost a millisecond): spins, and now and then gives the core away
                    if ((++spins & 15) == 0) Thread.Yield();
                    else Thread.SpinWait(20);
                }
                while (System.Diagnostics.Stopwatch.GetTimestamp() < until);
            }

            // [yuk-bekcisi] on a loaded computer it may have had next to no time on a core: as long as it goes on it is waited for, up to six times as long
            var answer = _link.Wait(timeoutMs);
            double busy = answer == SketchLinkWait.TimedOut ? _link.Busy() : 0, from = busy;
            for (int more = 0; more < 5 && answer == SketchLinkWait.TimedOut && busy - from < timeoutMs; more++)
            {
                answer = _link.Wait(timeoutMs);
                if (answer != SketchLinkWait.TimedOut) break;
                double now = _link.Busy();
                if (now - busy < 1) break;
                busy = now;
            }

            switch (answer)
            {
                case SketchLinkWait.Answered:
                    Thread.MemoryBarrier();
                    return true;
                case SketchLinkWait.TimedOut:
                    Kill("çizim süreci " + timeoutMs / 1000 + " s yanıt vermedi ve durduruldu", "the sketch process did not answer for " + timeoutMs / 1000 + " s and was stopped");
                    return false;
                default:
                    _dead = true;
                    var why = _link.ExitReason();
                    _deathMessage = ("(simülatör: çizimin süreci beklenmedik biçimde kapandı: " + why.Turkish + ")", "(simulator: the sketch's process ended unexpectedly: " + why.English + ")");
                    return false;
            }
        }

        private void Kill(string turkish, string english)
        {
            _dead = true;
            _deathMessage = ("(simülatör: " + turkish + ")", "(simulator: " + english + ")");
            _link.Kill();
        }

        public void Dispose()
        {
            if (!_dead && _view != IntPtr.Zero)
            {
                Marshal.WriteInt32(_view, OffDown + POp, CmdExit);
                Thread.MemoryBarrier();
                _link.Signal();
                if (!_link.WaitExit(2000)) _link.Kill();
            }

            _dead = true;
            _view = IntPtr.Zero;
            _link.Dispose();
        }
    }
}
