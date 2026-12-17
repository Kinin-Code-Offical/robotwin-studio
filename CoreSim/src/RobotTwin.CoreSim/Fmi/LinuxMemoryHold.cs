using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>
    /// [esp32-linux] A process's memory held on Linux, where there is no job object and an address-space limit would stop the
    /// .NET runtime from starting (it reserves far more than it uses): the runtime's own heap is given a limit at the start
    /// (past it the code gets an OutOfMemoryException), and what the process really holds, native memory too, is read every
    /// 50 ms; past the limit the process is stopped.
    /// </summary>
    internal sealed class LinuxMemoryHold
    {
        private const int PeriodMs = 50;

        /// <summary>The share of the limit the managed heap may take; the rest is the runtime's own.</summary>
        private const double HeapShare = 0.8;

        private static readonly object Gate = new object();
        private static readonly Dictionary<long, LinuxMemoryHold> Holds = new Dictionary<long, LinuxMemoryHold>();
        private static long _next;

        private readonly Process _process;
        private readonly int _pid;
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private volatile bool _exceeded;

        private LinuxMemoryHold(Process process, double limitMb)
        {
            _process = process;
            _pid = process.Id;
            LimitMb = limitMb;
        }

        public static bool Supported => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);

        public double LimitMb { get; }

        /// <summary>The process held more than its limit and was stopped for it.</summary>
        public bool Exceeded => _exceeded;

        /// <summary>The runtime's heap limit, set before the process starts.</summary>
        public static void Prepare(ProcessStartInfo start, double limitMb) =>
            start.Environment["DOTNET_GCHeapHardLimit"] = ((long)(limitMb * HeapShare * 1024 * 1024)).ToString("X", CultureInfo.InvariantCulture);

        public static IntPtr Start(Process process, double limitMb)
        {
            var hold = new LinuxMemoryHold(process, limitMb);
            long id;
            lock (Gate) Holds[id = ++_next] = hold;
            // a thread of its own: the thread pool may be kept busy by the world's physics
            new Thread(hold.Watch) { IsBackground = true, Name = "Memory of process " + hold._pid.ToString(CultureInfo.InvariantCulture) }.Start();
            return new IntPtr(id);
        }

        public static LinuxMemoryHold? Of(IntPtr handle)
        {
            lock (Gate) return Holds.TryGetValue(handle.ToInt64(), out var hold) ? hold : null;
        }

        public static void Release(IntPtr handle)
        {
            LinuxMemoryHold? hold;
            lock (Gate)
                if (Holds.TryGetValue(handle.ToInt64(), out hold)) Holds.Remove(handle.ToInt64());
            hold?._stop.Set();
        }

        /// <summary>
        /// What a process holds of its own (bytes), from the text of /proc/&lt;pid&gt;/statm (pages: size, resident, shared …);
        /// the files it maps are not counted. −1 where the text is not that.
        /// </summary>
        public static long OwnBytes(string statm, int pageSize)
        {
            var f = statm.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return f.Length >= 3 && long.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out long resident)
                   && long.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out long shared)
                ? Math.Max(0, resident - shared) * pageSize
                : -1;
        }

        private void Watch()
        {
            string statm = "/proc/" + _pid.ToString(CultureInfo.InvariantCulture) + "/statm";
            double limit = LimitMb * 1024 * 1024;
            try
            {
                while (!_stop.WaitOne(PeriodMs))
                {
                    if (OwnBytes(File.ReadAllText(statm), Environment.SystemPageSize) <= limit) continue;
                    _exceeded = true;
                    _process.Kill();
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is Win32Exception)
            {
                // the process has ended
            }
        }
    }
}
