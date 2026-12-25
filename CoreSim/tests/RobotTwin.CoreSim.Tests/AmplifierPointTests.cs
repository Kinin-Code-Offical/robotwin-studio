using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[cikis-kipi] Amplifiers, comparators and resistors wired at random: no node of theirs can leave the supplies, at an operating point either.</summary>
    public class AmplifierPointTests
    {
        private readonly ITestOutputHelper _out;

        public AmplifierPointTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void NoAmplifiersOutputLeavesItsSupply()
        {
            var bad = new List<string>();
            int unsolved = 0, outside = 0;
            for (int seed = 0; seed < 1500; seed++)
            {
                var rng = new Random(seed);
                double Log(double lo, double hi) => lo * Math.Pow(hi / lo, rng.NextDouble());
                double high = 5 + 10 * rng.NextDouble(), low = rng.Next(2) == 0 ? 0 : -high;
                var c = new AnalogCircuit();
                int nodes = 3 + rng.Next(5);
                var n = new int[nodes + 3];
                n[1] = c.Node("high");
                n[2] = c.Node("low");
                for (int i = 3; i < n.Length; i++) n[i] = c.Node("n" + i);
                c.Add(new VoltageSource("VH", n[1], 0, high));
                c.Add(new VoltageSource("VL", n[2], 0, low));
                for (int i = 3; i < n.Length; i++) c.Add(new Resistor("R" + i, n[i], n[rng.Next(i)], Log(100, 1e6)));
                for (int i = 0; i < 1 + rng.Next(nodes); i++)
                {
                    int a = rng.Next(n.Length), b = rng.Next(n.Length);
                    if (a != b) c.Add(new Resistor("Q" + i, n[a], n[b], Log(100, 1e6)));
                }

                for (int i = 0; i < 1 + rng.Next(3); i++)
                    c.Add(new OpAmp("U" + i, n[rng.Next(n.Length)], n[rng.Next(n.Length)], n[3 + rng.Next(nodes)], n[1], n[2]));
                var sim = new AnalogSimulator(c, new AnalogOptions { EnableDamage = false });
                try { sim.Initialize(InitialState.OperatingPoint); }
                catch (Exception ex)
                {
                    unsolved++;
                    bad.Add(seed + ": " + ex.Message);
                    continue;
                }

                double least = 0, most = 0;
                for (int i = 1; i < n.Length; i++) (least, most) = (Math.Min(least, sim.NodeVoltage(n[i])), Math.Max(most, sim.NodeVoltage(n[i])));
                if (least < low - 0.01 || most > high + 0.01)
                {
                    outside++;
                    bad.Add(FormattableString.Invariant($"{seed}: {least:G5} .. {most:G5} V on {low:G4} .. {high:G4} V"));
                }
            }

            _out.WriteLine($"{unsolved} unsolved, {outside} outside");
            foreach (string s in bad.Take(20)) _out.WriteLine(s);
            Assert.Empty(bad);
        }
    }
}
