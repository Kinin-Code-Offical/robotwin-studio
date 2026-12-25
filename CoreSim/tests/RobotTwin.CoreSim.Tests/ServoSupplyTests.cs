using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[servo-akim] A servo behind a filter's coil or a motor's winding: its load belongs to time, not to the solver's steps.</summary>
    public class ServoSupplyTests
    {
        private readonly ITestOutputHelper _out;

        public ServoSupplyTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(10e-6, false)]
        [InlineData(100e-6, false)]
        [InlineData(1e-3, false)]
        [InlineData(10e-3, false)]
        [InlineData(0.5e-3, true)]
        public void AServoBehindACoilGetsItsSupply(double henries, bool winding)
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), fed = c.Node("fed"), sig = c.Node("sig");
            c.Add(new VoltageSource("V", vcc, 0, 5) { SeriesResistance = 0.05 });
            if (winding) c.Add(new DcMotor("M", vcc, fed) { Resistance = 1, Inductance = henries, Jammed = true });
            else c.Add(new Inductor("L", vcc, fed, henries) { SeriesResistance = 0.1 });
            var servo = c.Add(new Servo("S", fed, 0, sig));
            // 1.9 ms every 20 ms: it goes off from 90° and draws its moving current
            c.Add(new VoltageSource("P", sig, 0, new PulseWaveform(0, 5, 20e-3, 1.9e-3, 1e-3)));
            var sim = new AnalogSimulator(c, new AnalogOptions { EnableDamage = false });
            sim.Initialize();
            double most = 0, least = 9, drew = 0;
            int steps = 0;
            sim.Observe(new[] { fed }, t =>
            {
                steps++;
                double v = sim.NodeVoltage("fed");
                if (t > 1e-3) (most, least) = (Math.Max(most, v), Math.Min(least, v));
                drew = Math.Max(drew, servo.SupplyCurrent);
            });
            for (int k = 0; k < 60; k++) sim.Step(1e-3);
            _out.WriteLine(FormattableString.Invariant($"{henries * 1e6} uH: {least:0.00} to {most:0.00} V, at most {drew:0.000} A, {steps} steps"));
            // turning off 0.25 A over a millisecond the largest coil gives it 2.5 V
            Assert.InRange(most, 5 - 0.3, 5.01 + 0.25 * henries / 1e-3);
            Assert.InRange(least, 4.65 - 0.25 * henries / 1e-3, 5);
            Assert.InRange(drew, 0.2, 0.27);
            Assert.InRange(steps, 60, 3000);
        }
    }
}
