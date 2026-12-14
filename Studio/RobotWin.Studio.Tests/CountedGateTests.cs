using System;
using System.Threading;
using RobotWin.Studio.Simulation;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>
    /// [akicilik-olcum] Who waits for the gate is counted, not flagged: with one asker served and another still waiting, the simulation
    /// thread has to know of the second, or it takes the gate again and again and the window stands still.
    /// </summary>
    public class CountedGateTests
    {
        [Fact]
        public void ASecondAskerIsStillSeenWhenTheFirstIsServed()
        {
            using var served = new SemaphoreSlim(0);
            using var go = new ManualResetEventSlim(false);
            var gate = new CountedGate();
            void Ask()
            {
                gate.Enter();
                served.Release();
                go.Wait(TimeSpan.FromSeconds(20));
                Monitor.Exit(gate.Lock);
            }

            var first = new Thread(Ask) { IsBackground = true };
            var second = new Thread(Ask) { IsBackground = true };
            Monitor.Enter(gate.Lock);
            try
            {
                first.Start();
                second.Start();
                Assert.True(SpinWait.SpinUntil(() => first.ThreadState.HasFlag(ThreadState.WaitSleepJoin) && second.ThreadState.HasFlag(ThreadState.WaitSleepJoin), 20000));
                Assert.True(gate.Waited);
            }
            finally
            {
                Monitor.Exit(gate.Lock);
            }

            Assert.True(served.Wait(20000));      // one has it
            Assert.True(gate.Waited);     // the other still asks
            go.Set();
            Assert.True(first.Join(20000) && second.Join(20000));
            Assert.False(gate.Waited);
        }
    }
}
