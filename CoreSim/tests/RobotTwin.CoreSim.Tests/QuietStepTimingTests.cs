using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [quiet] A circuit at rest takes long steps (<see cref="AnalogOptions.QuietMaxStep"/>); what happens inside one at a
    /// known time (a fuse melting, a protection chip's delay running out, a junction's surge limit) still happens then, as
    /// with short steps and as the part's own curve says.
    /// </summary>
    [Trait("Category", "Analog")]
    public class QuietStepTimingTests
    {
        private static readonly AnalogOptions Fine = new AnalogOptions { MaxStep = 2e-5, QuietMaxStep = 2e-5 };

        /// <summary>Runs the circuit in 50 ms calls (a host's pace) and gives when each event happened.</summary>
        private static AnalogEvent[] Run(Func<AnalogCircuit> build, AnalogOptions? options, double seconds)
        {
            var sim = options == null ? new AnalogSimulator(build()) : new AnalogSimulator(build(), options);
            sim.Initialize();
            for (double t = 0; t < seconds - 1e-9; t += 0.05) sim.Step(0.05);
            return sim.DrainEvents().Where(e => e.Kind != AnalogEventKind.Warning).ToArray();
        }

        private static AnalogCircuit FuseAtTwiceItsRating()
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), mid = c.Node("mid");
            c.Add(new VoltageSource("V1", vcc, AnalogCircuit.Ground, 5.0));
            c.Add(new Resistor("R1", vcc, mid, 2.5));
            c.Add(new Fuse("F1", mid, AnalogCircuit.Ground, 1.0));
            return c;
        }

        [Fact]
        public void AFuseBlowsOnItsTimeCurrentCurveThoughTheCircuitIsAtRest()
        {
            var quiet = Run(FuseAtTwiceItsRating, null, 0.2).Single(e => e.DeviceId == "F1");
            var fine = Run(FuseAtTwiceItsRating, Fine, 0.2).Single(e => e.DeviceId == "F1");

            // heat' = I² − heat/τ melts at (1.35·I_rated)²·τ: t = τ·ln(I² / (I² − 1.35²))
            double i = 5.0 / 2.55, expected = 0.1 * Math.Log(i * i / (i * i - 1.35 * 1.35));
            Assert.InRange(quiet.Time, expected - 1e-4, expected + 1e-4);
            Assert.InRange(quiet.Time - fine.Time, -1e-4, 1e-4);
        }

        private static AnalogCircuit ShortedCell()
        {
            var c = new AnalogCircuit();
            int plus = c.Node("cell+"), packMinus = c.Node("pack-");
            c.Add(new VoltageSource("B1", plus, AnalogCircuit.Ground, 3.7));
            var fet = c.Add(new Switch("Q1", AnalogCircuit.Ground, packMinus, true));
            c.Add(new LithiumProtection("U1", plus, AnalogCircuit.Ground, fet, 1));
            c.Add(new Resistor("RL", plus, packMinus, 1.0));
            return c;
        }

        [Fact]
        public void AProtectionChipCutsAfterItsDelayAndRetriesASecondLater()
        {
            var quiet = Run(ShortedCell, null, 1.1).Where(e => e.DeviceId == "U1").ToArray();
            var fine = Run(ShortedCell, Fine, 1.1).Where(e => e.DeviceId == "U1").ToArray();

            Assert.True(quiet.Length >= 2, string.Join("; ", quiet.Select(e => $"{e.Time:0.0000} {e.Message}")));
            Assert.InRange(quiet[0].Time, 0.010 - 1e-4, 0.010 + 1e-4);   // 3.7 A > 3 A for the 10 ms delay
            Assert.Contains("kesti", quiet[0].Message);
            Assert.InRange(quiet[1].Time, quiet[0].Time + 1.0 - 1e-4, quiet[0].Time + 1.0 + 1e-4);
            Assert.Contains("yeniden bağladı", quiet[1].Message);
            for (int k = 0; k < 2; k++) Assert.InRange(quiet[k].Time - fine[k].Time, -1e-4, 1e-4);
        }

        private static AnalogCircuit OverloadedDiode()
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), a = c.Node("a");
            c.Add(new VoltageSource("V1", vcc, AnalogCircuit.Ground, 5.0));
            c.Add(new Resistor("R1", vcc, a, 1.0));
            c.Add(new Diode("D1", a, AnalogCircuit.Ground) { MaxCurrent = 0.3 });
            return c;
        }

        [Fact]
        public void ADiodeFailsAtItsSurgeLimitAsWithShortSteps()
        {
            var quiet = Run(OverloadedDiode, null, 0.2).Single(e => e.DeviceId == "D1");
            var fine = Run(OverloadedDiode, Fine, 0.2).Single(e => e.DeviceId == "D1");
            Assert.InRange(quiet.Time - fine.Time, -2e-4, 2e-4);
            Assert.InRange(quiet.Time, 0.005, 0.1);   // ~4 A against a 9 A, 8.3 ms surge rating: tens of milliseconds
        }
    }
}
