using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-sigorta-enerji] A 0.5 A fuse blowing on a cell and a load: the books close whatever the load. An outside tester
    /// found the unexplained share growing as the load fell (22 Ω 0.04 %, 3 Ω 11 %, 1 Ω 85 %).
    /// </summary>
    public class FuseEnergyTests
    {
        private readonly ITestOutputHelper _out;

        public FuseEnergyTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private (WorldPhysics P, AnalogSimulator Sim) Run(double ohms, double seconds, double step)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.2 });
            var fuse = w.AddComponent(Lib, "fuse", new WorldPose { X = 0.0 });
            fuse.Parameters["rating"] = "0.5";
            var res = w.AddComponent(Lib, "resistor", new WorldPose { X = 0.2 });
            res.Parameters["resistance"] = ohms.ToString(CultureInfo.InvariantCulture);
            res.Parameters["power"] = "50";
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = fuse.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = fuse.Id, Pin = "B" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = res.Id, Pin = "B" }, new CableEnd { ObjectId = bat.Id, Pin = "-" }, 22);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = step });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, wc);
            p.FollowCircuit(sim);
            p.EnergyBalance();
            int n = (int)Math.Round(seconds / step);
            for (int i = 0; i < n; i++)
            {
                sim.Step(step);
                p.Advance(step, sim);
            }

            return (p, sim);
        }

        /// <summary>
        /// [devre-defteri] The same, the circuit called in long steps: the solver cuts them where the fuse melts, and what flowed
        /// before the cut counts as what it was, not as the step's last (zero) current. With 0.5 Ω and 20 ms steps 42 % of all
        /// that flowed was in no book; a near short (0.1 Ω) still leaves a little under 1 %.
        /// </summary>
        [Theory]
        [InlineData(0.1, 0.02)]
        [InlineData(0.5, 0.02)]
        [InlineData(1.0, 0.01)]
        [InlineData(2.0, 0.005)]
        public void TheBooksCloseWhateverStepTheCircuitIsCalledIn(double ohms, double step)
        {
            var (p, sim) = Run(ohms, 0.5, step);
            double flow = p.Energy.TotalFlow, worst = p.EnergyBalance().Max(l => Math.Abs(l.Unaccounted));
            _out.WriteLine($"{ohms} Ω in {step * 1000} ms steps: flow {flow:F4} J, worst short {worst:F5} J ({worst / flow:P3})");
            Assert.Contains(sim.Events, e => e.Code == EventCodes.FuseBlown);
            Assert.True(worst < 0.01 * flow, $"unexplained {worst / flow:P3} of {flow:F3} J");
        }

        [Theory]
        [InlineData(22.0)]
        [InlineData(10.0)]
        [InlineData(3.0)]
        [InlineData(1.0)]
        public void TheBooksCloseWhenTheFuseBlows(double ohms)
        {
            var (p, sim) = Run(ohms, 5.0, 1e-3);
            bool blown = sim.Events.Any(e => e.Code == EventCodes.FuseBlown);
            double flow = Math.Max(p.Energy.TotalFlow, 1e-12), worst = 0;
            foreach (var l in p.EnergyBalance())
            {
                _out.WriteLine($"{ohms} Ω {l.Account}: store {l.Store:F4} in {l.In:F4} out {l.Out:F4} short {l.Unaccounted:F5} J");
                worst = Math.Max(worst, Math.Abs(l.Unaccounted));
            }

            foreach (var s in p.Energy.Sites) _out.WriteLine($"  {s.Site}: {s.From} → {s.To} {s.Joules:F4} J");
            _out.WriteLine($"blown {blown}, flow {flow:F4} J, worst short {worst:F5} J ({worst / flow:P3})");
            // four AA cells (≈ 6 V) through the load: 1 Ω and 3 Ω draw ≥ 3× the rating and blow it; 10 Ω (≈ 1.2×) and
            // 22 Ω (≈ 0.55×) are within what a fuse carries (IEC 60127: ≥ 1 h at 1.5×)
            Assert.Equal(ohms <= 3, blown);
            Assert.True(worst < 0.005 * flow, $"unexplained {worst / flow:P3} of {flow:F3} J");
        }

        /// <summary>Energy a 10 Ω load on four AA cells turned into the parts' heat over 2 s, its switch on throughout or toggled every 25 ms.</summary>
        private double SwitchedHeat(bool toggled)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.2 });
            var sw = w.AddComponent(Lib, "toggle-spst", new WorldPose { X = 0.0, Y = 0.1 });
            var res = w.AddComponent(Lib, "resistor", new WorldPose { X = 0.2 });
            res.Parameters["resistance"] = "10";
            res.Parameters["power"] = "50";
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = sw.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = sw.Id, Pin = "B" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = res.Id, Pin = "B" }, new CableEnd { ObjectId = bat.Id, Pin = "-" }, 22);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, wc);
            p.EnergyBalance();
            for (int i = 0; i < 2000; i++)
            {
                if (i == 0 || (toggled && i % 25 == 0)) p.SetSwitch(sw.Id, !toggled || i % 50 == 0);
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            double flow = Math.Max(p.Energy.TotalFlow, 1e-12), worst = p.EnergyBalance().Max(l => Math.Abs(l.Unaccounted));
            Assert.True(worst < 0.005 * flow, $"unexplained {worst / flow:P3} of {flow:F3} J");
            return p.Energy.Sites.Where(s => s.Site == "parça kaybı").Sum(s => s.Joules);
        }

        [Fact]
        public void ALoadSwitchedAtTheThermalStepsPeriodHeatsByItsDuty()
        {
            // on 25 ms, off 25 ms: the thermal step's own 50 ms. Sampled at that step, the load heated at its full power
            // or not at all, whichever half the samples fell in; over the steps it is half the load switched on throughout.
            double full = SwitchedHeat(false), half = SwitchedHeat(true);
            _out.WriteLine($"on throughout {full:F4} J, switched {half:F4} J ({half / full:P2})");
            Assert.InRange(half / full, 0.47, 0.53);
        }
    }
}
