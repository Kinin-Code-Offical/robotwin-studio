using System;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[perf] The solver's work team: every index once per pass, errors carried back, one caller at a time.</summary>
    public class WorkTeamTests
    {
        private static void RunOrQueue(int count, int chunk, Action<int, int> body)
        {
            // Another test may hold the team (tests run in parallel): wait for it, as a solver would fall back.
            while (!WorkTeam.Shared.TryRun(count, chunk, body)) Thread.Yield();
        }

        [Fact]
        public void EveryIndexIsDoneOncePerPassOverManyPasses()
        {
            if (WorkTeam.Shared.Workers == 0) return;
            var hits = new int[3001];
            for (int pass = 1; pass <= 400; pass++)
            {
                int count = 1 + pass * 7 % 3001;
                RunOrQueue(count, 1 + pass % 97, (from, to) =>
                {
                    for (int i = from; i < to; i++) Interlocked.Increment(ref hits[i]);
                });
                for (int i = 0; i < hits.Length; i++)
                {
                    Assert.Equal(i < count ? 1 : 0, hits[i]);
                    hits[i] = 0;
                }
            }
        }

        [Fact]
        public void AnErrorInAChunkComesBackToTheCallerAndTheTeamGoesOn()
        {
            if (WorkTeam.Shared.Workers == 0) return;
            var error = Assert.Throws<AggregateException>(() => RunOrQueue(1000, 10, (from, to) =>
            {
                if (from <= 500 && 500 < to) throw new InvalidOperationException("chunk 50");
            }));
            Assert.IsType<InvalidOperationException>(error.InnerException);
            int sum = 0;
            RunOrQueue(1000, 10, (from, to) => Interlocked.Add(ref sum, to - from));
            Assert.Equal(1000, sum);
        }

        [Fact]
        public void APassAskedForInsideAPassIsRefusedSoTheCallerCanDoItAnotherWay()
        {
            if (WorkTeam.Shared.Workers == 0) return;
            // (by calls, not 8 of them: a worker late from another pass takes a piece of that pass's size)
            int refused = 0, calls = 0, items = 0;
            RunOrQueue(64, 8, (from, to) =>
            {
                Interlocked.Increment(ref calls);
                Interlocked.Add(ref items, to - from);
                if (!WorkTeam.Shared.TryRun(4, 1, (a, b) => { })) Interlocked.Increment(ref refused);
            });
            Assert.Equal(64, items);
            Assert.Equal(calls, refused);
        }

        [Fact]
        public void TwoThreadsAskingAtOnceBothGetTheirWorkDone()
        {
            if (WorkTeam.Shared.Workers == 0) return;
            int a = 0, b = 0;
            Parallel.Invoke(
                () => { for (int k = 0; k < 200; k++) RunOrQueue(500, 16, (f, t) => Interlocked.Add(ref a, t - f)); },
                () => { for (int k = 0; k < 200; k++) RunOrQueue(500, 16, (f, t) => Interlocked.Add(ref b, t - f)); });
            Assert.Equal(200 * 500, a);
            Assert.Equal(200 * 500, b);
        }

        [Fact]
        public void ASecondThreadWaitsItsTurnAndAPassWithinAPassRunsOnItsOwn()
        {
            if (WorkTeam.Shared.Workers == 0) return;
            // [per-takim] two threads asking at once both get the team (the second waits instead of going to the pool)
            int a = 0, b = 0, onTeam = 0;
            Parallel.Invoke(
                () => { for (int k = 0; k < 200; k++) if (WorkTeam.Shared.RunOrWait(500, 16, (f, t) => Interlocked.Add(ref a, t - f))) Interlocked.Increment(ref onTeam); },
                () => { for (int k = 0; k < 200; k++) if (WorkTeam.Shared.RunOrWait(500, 16, (f, t) => Interlocked.Add(ref b, t - f))) Interlocked.Increment(ref onTeam); });
            Assert.Equal(200 * 500, a);
            Assert.Equal(200 * 500, b);
            Assert.Equal(400, onTeam);
            // a job asked for inside a pass cannot wait for the team it is part of: refused at once, done by the caller
            int nested = 0, done = 0, calls = 0, items = 0;
            WorkTeam.Shared.RunOrWait(64, 8, (from, to) =>
            {
                Interlocked.Increment(ref calls);
                Interlocked.Add(ref items, to - from);
                if (!WorkTeam.Shared.RunOrWait(4, 1, (x, y) => { })) Interlocked.Increment(ref nested);
                WorkTeam.For(4, 1, i => Interlocked.Increment(ref done));
            });
            Assert.Equal(64, items);
            Assert.Equal(calls, nested);
            Assert.Equal(4 * calls, done);
        }
    }
}
