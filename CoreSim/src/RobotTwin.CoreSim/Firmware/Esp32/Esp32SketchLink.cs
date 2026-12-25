using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    internal enum SketchLinkWait
    {
        Answered,
        TimedOut,
        Ended,
    }

    /// <summary>
    /// [esp32-linux] The sketch's process and the memory shared with it, as the operating system has them. What is said over it
    /// (<see cref="Esp32SketchProcess"/>) is the same on both.
    /// </summary>
    internal interface ISketchLink : IDisposable
    {
        /// <summary>The shared section.</summary>
        IntPtr View { get; }

        /// <summary>Starts the process; it runs in the sandbox when asked for and it can be had (<paramref name="note"/>: why not). <paramref name="kept"/>: the RTC memory this start finds (<see cref="Esp32RtcMemory"/>).</summary>
        Esp32Isolation Start(string program, string host, bool sandbox, string? kept, out Told? note);

        /// <summary>A packet waits for the host.</summary>
        void Signal();

        /// <summary>Takes the host's signal if it is there.</summary>
        bool Poll();

        SketchLinkWait Wait(int timeoutMs);

        /// <summary>[yuk-bekcisi] How long the process has been on a core, all its threads together (ms).</summary>
        double Busy();

        /// <summary>Why the process ended, in words.</summary>
        Told ExitReason();

        bool WaitExit(int timeoutMs);

        void Kill();
    }

    /// <summary>
    /// [esp32-linux] Linux: a file in /dev/shm mapped by both, two words at its start as the events (futex), and the sketch's own
    /// program, which shuts itself in (rw_sketch_host.cpp: seccomp, a memory limit) before the sketch's first line.
    /// </summary>
    internal sealed unsafe class LinuxSketchLink : ISketchLink
    {
        private const int OffAppEvent = 8, OffHostEvent = 12;
        private const int FUTEX_WAIT = 0, FUTEX_WAKE = 1;

        private readonly string _path;
        private readonly MemoryMappedFile _file;
        private readonly MemoryMappedViewAccessor _accessor;
        private byte* _at;
        private Process? _process;

        public LinuxSketchLink(int size)
        {
            string dir = Directory.Exists("/dev/shm") ? "/dev/shm" : Path.GetTempPath();
            _path = Path.Combine(dir, "robotwin-sketch-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var made = new FileStream(_path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    chmod(_path, 0x180);   // 0600: this user's only
                    made.SetLength(size);
                }

                _file = MemoryMappedFile.CreateFromFile(_path, FileMode.Open, null, size, MemoryMappedFileAccess.ReadWrite);
                _accessor = _file.CreateViewAccessor(0, size, MemoryMappedFileAccess.ReadWrite);
                _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref _at);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _accessor?.Dispose();
                _file?.Dispose();
                Remove();
                throw new Esp32IsolationException("paylaşılan bellek ayrılamadı (" + Told.Of(ex).Turkish + ")", "the shared memory could not be allocated (" + Told.Of(ex).English + ")");
            }
        }

        public IntPtr View => (IntPtr)_at;

        public Esp32Isolation Start(string program, string host, bool sandbox, string? kept, out Told? note)
        {
            note = null;
            var psi = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = "/" };
            psi.ArgumentList.Add(_path);
            if (!sandbox) psi.ArgumentList.Add("open");
            psi.Environment.Clear();   // nothing of the user's environment reaches the sketch
            if (kept != null) psi.Environment[Esp32RtcMemory.Variable] = kept;
            try
            {
                _process = Process.Start(psi) ?? throw new Esp32IsolationException("çizim süreci başlatılamadı", "the sketch process could not start");
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new Esp32IsolationException("çizim süreci başlatılamadı (" + Told.Of(ex).Turkish + ")", "the sketch process could not start (" + Told.Of(ex).English + ")");
            }

            return Esp32Isolation.Process;   // the host says in its first answer whether it is in its sandbox
        }

        public void Signal()
        {
            Interlocked.Exchange(ref *(int*)(_at + OffHostEvent), 1);
            syscall(FutexCall, (int*)(_at + OffHostEvent), FUTEX_WAKE, 1, null, null, 0);
        }

        public bool Poll() => Interlocked.CompareExchange(ref *(int*)(_at + OffAppEvent), 0, 1) == 1;

        public SketchLinkWait Wait(int timeoutMs)
        {
            long until = Stopwatch.GetTimestamp() + (long)timeoutMs * Stopwatch.Frequency / 1000;
            var slice = new Timespec { Nanoseconds = 100_000_000 };   // between looks at whether the process still lives
            while (true)
            {
                if (Poll()) return Answered();
                syscall(FutexCall, (int*)(_at + OffAppEvent), FUTEX_WAIT, 0, &slice, null, 0);
                if (Poll()) return Answered();
                if (_process == null || _process.HasExited) return Poll() ? Answered() : SketchLinkWait.Ended;
                if (Stopwatch.GetTimestamp() > until) return SketchLinkWait.TimedOut;
            }
        }

        public double Busy()
        {
            try
            {
                if (_process == null) return 0;
                _process.Refresh();
                return _process.TotalProcessorTime.TotalMilliseconds;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is NotSupportedException || ex is System.ComponentModel.Win32Exception)
            {
                return 0;
            }
        }

        /// <summary>The host has the memory open: its name is not needed any more.</summary>
        private SketchLinkWait Answered()
        {
            Remove();
            return SketchLinkWait.Answered;
        }

        public Told ExitReason()
        {
            int code = _process == null || !_process.HasExited ? 0 : _process.ExitCode;
            switch (code)
            {
                case 128 + 11: case 128 + 7: return ($"bellek erişim hatası (sinyal {code - 128})", $"memory access violation (signal {code - 128})");
                case 128 + 6: return ("abort() çağrıldı (sinyal 6)", "abort() was called (signal 6)");
                case 128 + 9: return ("sistem süreci kapattı (sinyal 9; bellek yetmemiş olabilir)", "the system ended the process (signal 9; it may have run out of memory)");
                default: return code > 128 ? ($"sinyal {code - 128}", $"signal {code - 128}") : ($"çıkış kodu {code}", $"exit code {code}");
            }
        }

        public bool WaitExit(int timeoutMs) => _process == null || _process.WaitForExit(timeoutMs);

        public void Kill()
        {
            try
            {
                if (_process is { HasExited: false }) _process.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
            }
        }

        private bool _removed;

        private void Remove()
        {
            if (_removed) return;
            _removed = true;
            try { File.Delete(_path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public void Dispose()
        {
            Kill();
            _process?.Dispose();
            _process = null;
            if (_at != null)
            {
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
                _at = null;
            }

            _accessor.Dispose();
            _file.Dispose();
            Remove();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Timespec
        {
            public long Seconds, Nanoseconds;
        }

        private static readonly long FutexCall = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 98 : 202;

        [DllImport("libc")]
        private static extern long syscall(long number, int* word, long operation, long value, Timespec* timeout, int* other, long third);

        [DllImport("libc", CharSet = CharSet.Ansi, BestFitMapping = false)]
        private static extern int chmod(string path, uint mode);
    }
}
