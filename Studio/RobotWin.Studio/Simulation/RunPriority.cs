using System;
using System.ComponentModel;
using System.Diagnostics;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [on-oncelik] While a simulation runs and the app is the one in use, its threads go before other programs' work of
    /// ordinary priority: a frame waits for the piece of the run under way, and that for its helper threads, so a build or a
    /// test run beside the app made the picture stand still while one of them had no core. With another program in front, or
    /// nothing running, the app is as every other. An app started at another priority keeps it.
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

        private static void Set()
        {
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
