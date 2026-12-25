using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ters-besleme] An op-amp among random resistors and supplies, its rails wherever they fall: it takes power or none, never gives
    /// any, and a circuit of fixed voltages comes to rest. With its supply pulled round by its own output it had switched off and on
    /// for good, and gave power while it was on.
    /// </summary>
    public class OpAmpSupplyTests
    {
        private readonly ITestOutputHelper _out;

        public OpAmpSupplyTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("mcp6002")]
        [InlineData("lm358")]
        public void ItGivesNoPowerAndComesToRestWhateverItsRailsAre(string preset)
        {
            var found = SpiceExportTests.Library.FindPreset(preset);
            Assert.NotNull(found);
            var definition = SpiceExportTests.Library.Get(found!.PartId);
            int runs = (int.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_HUNT"), out int n) ? n : 1) * 60, reversed = 0, starved = 0, failed = 0;
            var wrong = new List<string>();
            for (int seed = 0; seed < runs; seed++)
            {
                var solver = ToldPowerTests.Network(preset, definition, seed);
                var ops = solver.Circuit.Devices.OfType<OpAmp>().ToList();
                double[] Outs() => ops.SelectMany(o => new[] { o.OutputVoltage, o.OutputCurrent * 1000, solver.NodeVoltage(o.PositiveRail), solver.NodeVoltage(o.NegativeRail) }).ToArray();
                try
                {
                    solver.Initialize();
                    double[] last = Outs();
                    int burnt = 0, before = 0;
                    for (int ms = 1; ms <= 60; ms++)
                    {
                        solver.Step(1e-3);
                        foreach (var o in ops)
                            if (o.HeatNow < -1e-7) wrong.Add(FormattableString.Invariant($"{preset}#{seed} {o.Id} gives {-o.HeatNow:G4} W at {ms} ms"));
                        var now = Outs();
                        int gone = solver.Circuit.Devices.Count(d => d.Failure != FailureMode.None);
                        double moved = now.Zip(last, (a, b) => Math.Abs(a - b)).Max();
                        if (ms > 50 && gone == before && moved > 0.01 + 0.01 * now.Max(Math.Abs)) wrong.Add(FormattableString.Invariant($"{preset}#{seed} still moves by {moved:G3} at {ms} ms"));
                        (last, before, burnt) = (now, burnt, gone);   // (a resistor that burns through moves everything)
                    }
                }
                catch (AnalogSimulationException e)
                {
                    failed++;
                    wrong.Add(preset + "#" + seed + " " + e.Message);
                    continue;
                }

                double rails = ops.Min(o => solver.NodeVoltage(o.PositiveRail) - solver.NodeVoltage(o.NegativeRail));
                if (rails < 0) reversed++;
                else if (rails < 0.5) starved++;
            }

            _out.WriteLine(preset + ": " + runs + " circuits, " + reversed + " with a reversed supply, " + starved + " under half a volt, " + failed + " unsolved");
            Assert.True(reversed > runs / 10, reversed + " reversed");
            Assert.True(wrong.Count == 0, wrong.Count + " wrong of " + runs + ":\n" + string.Join("\n", wrong.GroupBy(w => w.Split(' ')[0]).Select(g => g.First()).Take(12)));
        }
    }
}
