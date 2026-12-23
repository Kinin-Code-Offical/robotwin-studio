using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[b52-rota-en-iyi] The autorouter on boards too dense for it: what it keeps of its attempts, how it is watched and stopped.</summary>
    public class AutoRouterTests
    {
        private readonly ITestOutputHelper _out;

        public AutoRouterTests(ITestOutputHelper output) => _out = output;

        /// <summary>DIP-14s and resistors placed by the placer, their pads joined at random into nets of two to four.</summary>
        private static BoardDocument Dense(int seed, int chips, int resistors)
        {
            var random = new Random(seed);
            var board = new BoardDocument();
            var pads = new List<(BoardComponent C, string Pad)>();
            void Add(string refDes, string footprint)
            {
                var c = new BoardComponent { RefDes = refDes, FootprintId = footprint };
                board.Components.Add(c);
                pads.AddRange(FootprintLibrary.Get(footprint)!.Pads.Select(p => (c, p.Name)));
            }

            for (int i = 1; i <= chips; i++) Add("U" + i, "DIP-14");
            for (int i = 1; i <= resistors; i++) Add("R" + i, "AXIAL-400");
            pads = pads.OrderBy(_ => random.Next()).ToList();
            for (int i = 0, net = 1; i + 1 < pads.Count; net++)
            {
                int size = Math.Min(2 + random.Next(3), pads.Count - i);
                for (int k = 0; k < size; k++) pads[i + k].C.PadNets[pads[i + k].Pad] = "N" + net;
                i += size;
            }

            AutoPlacer.Place(board);
            return board;
        }

        /// <summary>What the routing broke: errors other than the connections it could not draw.</summary>
        private static List<string> Broken(BoardDocument b) =>
            DesignRuleChecker.Check(b).Where(v => v.Severity == DrcSeverity.Error && v.Rule != "Bağlanmamış").Select(v => v.ToString()).ToList();

        /// <summary>The last of the four attempts was kept: 22 connections open on the first of these boards, where the first attempt left 10.</summary>
        [Theory]
        [InlineData(3, 5, 30)]
        [InlineData(4, 5, 30)]
        [InlineData(1, 8, 40)]
        [InlineData(1, 4, 24)]
        public void TheBestAttemptIsKept(int seed, int chips, int resistors)
        {
            var (one, four) = (Dense(seed, chips, resistors), Dense(seed, chips, resistors));
            var first = new AutoRouter(one) { Passes = 1 }.Route();
            var all = new AutoRouter(four).Route();
            _out.WriteLine($"{all.Connections} connections: {first.Failed.Count} open after the first attempt, {all.Failed.Count} in the best (attempt {all.Attempt})");
            Assert.True(all.Failed.Count <= first.Failed.Count);
            Assert.Equal(all.Connections, all.Routed + all.Failed.Count);
            Assert.Equal(all.ViasAdded, four.Vias.Count);
            Assert.Equal(all.TotalLength, four.Tracks.Sum(t => t.Length), 6);
            Assert.Empty(Broken(four));
        }

        [Fact]
        public void ItTellsHowFarItIsAndStopsWithinAMoment()
        {
            var board = Dense(4, 12, 60);
            using var stop = new CancellationTokenSource();
            var told = new List<RoutingProgress>();
            var since = new Stopwatch();
            var router = new AutoRouter(board) { Stop = stop.Token };
            router.Progress = p =>
            {
                told.Add(p);
                if (told.Count < 40) return;
                since.Start();
                stop.Cancel();
            };
            var result = router.Route();
            _out.WriteLine($"stopped {since.ElapsedMilliseconds} ms after it was told to, with {result.Routed} of {result.Connections} connections drawn");
            Assert.True(result.Stopped);
            Assert.InRange(since.Elapsed.TotalSeconds, 0, 1);
            Assert.Equal(40, told.Count);
            Assert.Equal(told[^1].Routed, result.Routed);
            Assert.Equal(result.Connections, result.Routed + result.Failed.Count);
            Assert.NotEmpty(board.Tracks);
            Assert.Empty(Broken(board));
            Assert.All(told, p => Assert.Equal((1, 4, result.Connections), (p.Attempt, p.Attempts, p.Connections)));
        }

        [Fact]
        public void StoppedInALaterAttemptItKeepsTheBestSoFar()
        {
            var (one, board) = (Dense(3, 5, 30), Dense(3, 5, 30));
            var first = new AutoRouter(one) { Passes = 1 }.Route();
            using var stop = new CancellationTokenSource();
            var router = new AutoRouter(board) { Stop = stop.Token };
            router.Progress = p =>
            {
                if (p.Attempt == 2 && p.Routed == 5) stop.Cancel();
            };
            var result = router.Route();
            Assert.Equal((1, true, first.Failed.Count), (result.Attempt, result.Stopped, result.Failed.Count));
            Assert.Equal(one.Tracks.Select(t => (t.Net, t.X1, t.Y1, t.X2, t.Y2)), board.Tracks.Select(t => (t.Net, t.X1, t.Y1, t.X2, t.Y2)));
        }

        /// <summary>Each connection took 13 MB of its own for the search.</summary>
        [Fact]
        public void ConnectionsShareTheSearchsMemory()
        {
            var board = Dense(2, 4, 24);
            var router = new AutoRouter(board) { Passes = 1 };
            long before = GC.GetAllocatedBytesForCurrentThread();
            var result = router.Route();
            double mb = (GC.GetAllocatedBytesForCurrentThread() - before) / 1e6;
            _out.WriteLine($"{result.Connections} connections, {mb:0.0} MB");
            Assert.InRange(mb, 0, 30);
        }
    }
}
