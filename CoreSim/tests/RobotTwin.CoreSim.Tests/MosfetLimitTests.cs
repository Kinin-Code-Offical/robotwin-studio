using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [mosfet-ters] A MOSFET lying backwards is looked for from where it is. Its gate and its channel were cut to the
    /// iteration's longest step each by itself, so one with no voltage between its gate and the end that was its source was
    /// taken for one 2.5 V open: at the first step from a dark circuit the iteration ran off to a million volts, and the step
    /// was given as it lay. Resistors, MOSFETs and one supply know no other voltages than those between ground and the supply.
    /// </summary>
    public sealed class MosfetLimitTests
    {
        private readonly ITestOutputHelper _out;

        public MosfetLimitTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void NoNodeLeavesTheSupplyInACircuitOfResistorsAndMosfets()
        {
            int forced = 0, stopped = 0, outside = 0;
            for (int seed = 0; seed < 400; seed++)
            {
                var rng = new Random(seed);
                double Log(double lo, double hi) => lo * Math.Pow(hi / lo, rng.NextDouble());
                int nodes = 3 + rng.Next(6);
                double volts = 5 + 7 * rng.NextDouble();
                var c = new AnalogCircuit();
                var n = new int[nodes + 1];
                for (int i = 1; i <= nodes; i++) n[i] = c.Node("n" + i);
                c.Add(new VoltageSource("VS", n[nodes], 0, volts) { SeriesResistance = Log(0.05, 5) });
                for (int i = 1; i < nodes; i++) c.Add(new Resistor("R" + i, n[i], n[rng.Next(i)], Log(30, 5e4)));
                for (int i = 0; i < 2 + rng.Next(nodes); i++)
                {
                    int drain = rng.Next(nodes + 1), source = rng.Next(nodes + 1), gate = rng.Next(nodes + 1);
                    if (drain == source) continue;
                    c.Add(new Mosfet("M" + i, n[drain], n[gate], n[source]) { Threshold = 1 + 2 * rng.NextDouble(), Transconductance = Log(0.1, 20) });
                }

                var sim = new AnalogSimulator(c, new AnalogOptions { EnableDamage = false });
                sim.Initialize();
                double low = 0, high = 0;
                sim.Observe(Array.Empty<int>(), _ =>
                {
                    for (int i = 1; i <= nodes; i++)
                    {
                        low = Math.Min(low, sim.NodeVoltage(i));
                        high = Math.Max(high, sim.NodeVoltage(i));
                    }
                });
                try
                {
                    forced += sim.Step(1e-3).ForcedSteps;
                }
                catch (AnalogSimulationException ex)
                {
                    stopped++;
                    _out.WriteLine($"{seed}: {ex.Message}");
                }

                if (low < -0.01 || high > volts + 0.01)
                {
                    outside++;
                    _out.WriteLine($"{seed}: {low:G4} .. {high:G4} V on {volts:G4} V");
                }
            }

            _out.WriteLine($"{forced} steps unsolved, {stopped} stopped, {outside} left the supply");
            Assert.Equal((0, 0, 0), (forced, stopped, outside));
        }
    }
}
