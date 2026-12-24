using System;
using System.Threading;

namespace RobotWin.Studio.Simulation
{
    /// <summary>[kare-beklemez] The self-test's simulation: nothing but steps that take long, one after another, with no pause between.</summary>
    internal sealed class LongStep : ISimThreadWork
    {
        private readonly double _seconds;
        private int _steps, _inStep;

        public LongStep(double seconds) => _seconds = seconds;

        public int Steps => Volatile.Read(ref _steps);
        public bool InStep => Volatile.Read(ref _inStep) != 0;

        public bool AdvanceOnSimThread(double maxWall)
        {
            Interlocked.Increment(ref _steps);
            Volatile.Write(ref _inStep, 1);
            Thread.Sleep(TimeSpan.FromSeconds(_seconds));
            Volatile.Write(ref _inStep, 0);
            return true;
        }

        public void FailedOnSimThread(Exception error)
        {
        }
    }
}
