using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sigorta-uc-kapak] A 5 × 20 mm glass fuse's element leads its heat into brass end caps that warm up and pass it to
    /// their clips, rather than into ends held at the room's temperature. Its long-run fusing current and its short-fault
    /// I²t stay as they were, and it keeps inside IEC 60127-2's gates. In a glass tube the element loses most of its heat by
    /// radiation and little along itself, and the caps (0.15 J/K behind 30 mW/K) warm over seconds: they move the middle
    /// of its curve by a few per cent, later where the cold caps first draw more than the ambient ends did.
    /// </summary>
    [Trait("Category", "Analog")]
    public class FuseEndCapTests
    {
        private readonly ITestOutputHelper _out;

        public FuseEndCapTests(ITestOutputHelper output) => _out = output;

        private static double BlowTime(Func<int, HeatedWire> make, double rating, double multiple, double seconds)
        {
            var c = new AnalogCircuit();
            int top = c.Node("top"), mid = c.Node("mid");
            c.Add(new VoltageSource("V1", top, AnalogCircuit.Ground, 1000));
            c.Add(new Resistor("R1", top, mid, 1000 / (multiple * rating)));
            var f = c.Add(make(mid));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, QuietMaxStep = 0.5 });
            sim.Initialize();
            double step = Math.Min(0.05, seconds / 200);
            for (double t = 0; t < seconds && !f.IsFailed; t += step) sim.Step(step);
            return f.IsFailed ? sim.DrainEvents().First(e => e.Code == EventCodes.FuseBlown).Time : double.NaN;
        }

        [Theory]
        [InlineData("fast", 1.0)]
        [InlineData("slow", 1.0)]
        public void TheCapsOpenAMiddleOverloadSoonerInsideTheGates(string kind, double rating)
        {
            HeatedWire Capped(int mid) => HeatedWire.Fuse("F1", mid, AnalogCircuit.Ground, rating, kind);
            HeatedWire Cold(int mid)
            {
                var f = HeatedWire.Fuse("F1", mid, AnalogCircuit.Ground, rating, kind);
                double series = f.EndConductance * f.CapConductance / (f.EndConductance + f.CapConductance);
                f.CapHeatCapacity = 0;
                f.EndConductance = series;   // the same long-run loss, into ends at the ambient (as before)
                return f;
            }

            var probe = Capped(1);
            _out.WriteLine($"{kind} {rating} A: caps {probe.CapHeatCapacity:0.000} J/K, holder {probe.CapConductance * 1000:0.0} mW/K, element's ends {probe.EndConductance * 1000:0.0} mW/K");
            Assert.True(probe.CapHeatCapacity > 0);
            Assert.True(double.IsNaN(BlowTime(Capped, rating, 1.5, 300)), "it holds 1.5 × its rating");
            var gates = kind == "fast"
                ? new[] { (2.1, 0.0, 1800.0), (2.75, 0.010, 2.0), (4.0, 0.003, 0.3), (10.0, 0.0, 0.020) }
                : new[] { (2.1, 0.0, 120.0), (2.75, 0.2, 10.0), (4.0, 0.040, 3.0), (10.0, 0.010, 0.3) };
            foreach (var (multiple, min, max) in gates)
            {
                double withCaps = BlowTime(Capped, rating, multiple, max * 1.5 + 0.05), without = BlowTime(Cold, rating, multiple, max * 1.5 + 0.05);
                _out.WriteLine($"  {multiple}×: {withCaps * 1000:0.0} ms with the caps, {without * 1000:0.0} ms with the ends at the ambient (gate {min * 1000:0} … {max * 1000:0} ms)");
                Assert.InRange(withCaps, min, max);
                Assert.InRange(withCaps / without, 0.85, 1.15);   // the element's end path is small beside its radiation: the caps move it little
                if (multiple >= 10) Assert.InRange(withCaps / without, 0.98, 1.02);   // a short fault: no time to reach the caps
            }
        }
    }
}
