using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [on-oncelik] While a simulation runs and the app is the one in use, its threads go before other programs' work of
    /// ordinary priority: a frame waits for the piece of the run under way, and that for its helper threads, so a build or a
    /// test run beside the app made the picture stand still while one of them had no core. With another program in front, or
    /// nothing running, the app is as every other. An app started at another priority keeps it.
    /// [uc-serit] A run keeps up with the clock whether its window is looked at or not: while one goes on, Windows is told not to
    /// save power on the app's threads. Behind another window they were put on a hybrid processor's efficiency cores.
    /// </summary>
    internal static class RunPriority
    {
        private static readonly object Lock = new object();
        private static bool _running, _inFront, _raised;

        /// <summary>A simulation runs.</summary>
        public static bool Running
        {
            set
            {
                lock (Lock)
                {
                    _running = value;
                    Set();
                }
            }
        }

        /// <summary>One of the app's windows has the focus.</summary>
        public static bool InFront
        {
            set
            {
                lock (Lock)
                {
                    _inFront = value;
                    Set();
                }
            }
        }

        private static bool _full;

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerThrottling
        {
            public uint Version, ControlMask, StateMask;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessInformation(IntPtr process, int kind, ref PowerThrottling information, int size);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        /// <summary>Full speed for the app's threads while a run goes on; Windows' own choice again after it.</summary>
        private static void FullSpeed(bool on)
        {
            if (on == _full) return;
            _full = on;
            try
            {
                // PROCESS_POWER_THROTTLING_EXECUTION_SPEED said to be ours (the mask) and off (the state); nothing said: Windows'
                var said = new PowerThrottling { Version = 1, ControlMask = on ? 1u : 0u, StateMask = 0 };
                SetProcessInformation(GetCurrentProcess(), 4 /* ProcessPowerThrottling */, ref said, Marshal.SizeOf<PowerThrottling>());
            }
            catch (EntryPointNotFoundException)
            {
                // a Windows without it: as it was
            }
        }

        private static void Set()
        {
            FullSpeed(_running);
            bool raise = _running && _inFront;
            if (raise == _raised) return;
            _raised = raise;
            try
            {
                using var app = Process.GetCurrentProcess();
                var (from, to) = raise ? (ProcessPriorityClass.Normal, ProcessPriorityClass.AboveNormal) : (ProcessPriorityClass.AboveNormal, ProcessPriorityClass.Normal);
                if (app.PriorityClass == from) app.PriorityClass = to;
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException || ex is NotSupportedException || ex is PlatformNotSupportedException)
            {
                // refused: the run goes on at the priority it has
            }
        }
    }
}
