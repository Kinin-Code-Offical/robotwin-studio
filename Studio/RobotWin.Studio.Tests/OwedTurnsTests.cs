using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using RobotWin.Studio.Simulation;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[kare-beklemez] A frame that cannot have the simulation's gate goes on without it, and what it did not read is owed one turn.</summary>
    public class OwedTurnsTests
    {
        [Fact]
        public void TheGateIsWaitedForNoLongerThanAsked()
        {
            var gate = new CountedGate();
            using var held = new ManualResetEventSlim(false);
            using var end = new ManualResetEventSlim(false);
            var holder = new Thread(() =>
            {
                lock (gate.Lock)
                {
                    held.Set();
                    end.Wait(TimeSpan.FromSeconds(30));
                }
            }) { IsBackground = true };
            holder.Start();
            Assert.True(held.Wait(20000));
            var clock = Stopwatch.StartNew();
            Assert.False(gate.TryEnter(0.003, () => true));
            Assert.InRange(clock.Elapsed.TotalSeconds, 0.003, 5);   // (a busy machine may put the thread off; the lock is held for thirty)
            Assert.False(gate.Waited);
            Assert.False(Monitor.IsEntered(gate.Lock));
            end.Set();
            Assert.True(holder.Join(20000));
            Assert.True(gate.TryEnter(0, () => true));
            Assert.True(Monitor.IsEntered(gate.Lock));
            Monitor.Exit(gate.Lock);
        }

        [Fact]
        public void WhoeverHoldsItSeesTheWaiterAndWhatIsNotReadyGivesTheGateBack()
        {
            var gate = new CountedGate();
            bool seen = false;
            int asked = 0;
            Assert.False(gate.TryEnter(0.002, () =>
            {
                asked++;
                seen = gate.Waited;
                return false;
            }));
            Assert.True(asked > 0 && seen);
            Assert.False(Monitor.IsEntered(gate.Lock));

            // one whose look at it fails leaves nothing held
            Assert.Throws<InvalidOperationException>(() => gate.TryEnter(0, () => throw new InvalidOperationException()));
            Assert.False(Monitor.IsEntered(gate.Lock));
            Assert.False(gate.Waited);
        }

        [Fact]
        public void EachIsOwedOneTurnInTheOrderAsked()
        {
            var turns = new OwedTurns();
            Assert.False(turns.Any);
            Action frame = () => { }, panel = () => throw new InvalidOperationException(), after = () => { };
            turns.Owe(frame, true, after);
            Assert.True(turns.OnlyReading);
            turns.Owe(panel, false);
            Assert.False(turns.OnlyReading);
            turns.Owe(panel, false);
            var due = turns.Take();
            Assert.Equal(new[] { frame, panel }, due.Select(t => t.Work));
            Assert.Equal(new[] { after, null }, due.Select(t => t.After));
            Assert.False(turns.Any);
            Assert.Empty(turns.Take());

            // one that had its turn by itself is owed none
            turns.Owe(frame, true);
            turns.Owe(panel, false);
            turns.Paid(panel);
            Assert.Same(frame, Assert.Single(turns.Take()).Work);
        }
    }
}
