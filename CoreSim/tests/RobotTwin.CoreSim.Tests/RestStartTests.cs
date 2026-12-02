using System;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [rest-start] A run can start with its circuit discharged and at rest, powered up at t = 0 (the test session: an RC's
    /// charging curve could not be watched, the run began with the capacitor already charged). A 10 kΩ, 100 µF RC on a
    /// 9 V battery: from rest it charges as 9·(1 − e^(−t/τ)), τ = 1 s; from its operating point (the default) it is
    /// already at the battery's voltage.
    /// </summary>
    public class RestStartTests
    {
        private readonly ITestOutputHelper _out;

        public RestStartTests(ITestOutputHelper output) => _out = output;

        private static WorldDocument Rc()
        {
            var w = new WorldDocument();
            var lib = PartLibrary.Default;
            var bat = w.AddComponent(lib, "bat-9v", new WorldPose { X = -0.1 });
            var r = w.AddComponent(lib, "resistor", new WorldPose());
            r.Parameters["resistance"] = "10k";
            var c = w.AddComponent(lib, "capacitor", new WorldPose { X = 0.1 });
            c.Parameters["capacitance"] = "100u";
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = r.Id, Pin = "A" });
            w.Connect(new CableEnd { ObjectId = r.Id, Pin = "B" }, new CableEnd { ObjectId = c.Id, Pin = "A" });
            w.Connect(new CableEnd { ObjectId = c.Id, Pin = "B" }, new CableEnd { ObjectId = bat.Id, Pin = "-" });
            return w;
        }

        private static (double At0, double At1, double Battery) Run(bool atRest)
        {
            var w = Rc();
            string cap = w.Objects[2].Id, bat = w.Objects[0].Id;
            using var runner = new WorldRunner(w, new RunnerOptions { Firmware = false, StartAtRest = atRest });
            double V() => runner.NodeVoltage(cap + ":A") - runner.NodeVoltage(cap + ":B");
            runner.Step(1e-3);
            double at0 = V();
            runner.Step(1 - 1e-3);
            return (at0, V(), runner.NodeVoltage(bat + ":+") - runner.NodeVoltage(bat + ":-"));
        }

        [Fact]
        public void FromRestTheCapacitorChargesThroughItsResistor()
        {
            var rest = Run(atRest: true);
            var steady = Run(atRest: false);
            double expected = rest.Battery * (1 - Math.Exp(-1));
            _out.WriteLine($"from rest: {rest.At0:F3} V after 1 ms, {rest.At1:F3} V after 1 s (V·(1 − 1/e) = {expected:F3} V); from the operating point: {steady.At0:F3} V, {steady.At1:F3} V (battery {steady.Battery:F3} V)");
            Assert.InRange(rest.At0, 0, 0.05 * rest.Battery);
            Assert.InRange(rest.At1, expected * 0.97, expected * 1.03);
            Assert.InRange(steady.At0, 0.99 * steady.Battery, 1.01 * steady.Battery);
        }
    }
}
