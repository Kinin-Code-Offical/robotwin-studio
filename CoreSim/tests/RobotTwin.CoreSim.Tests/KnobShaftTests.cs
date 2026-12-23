using System;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [pot-mil] A potentiometer's shaft turned in the world turns its wiper: it is how an arm's angle is read. The shaft holds by
    /// its friction, stops at its ends, starts where the part's value says and weighs as part of its part.
    /// </summary>
    public class KnobShaftTests
    {
        private readonly ITestOutputHelper _out;

        public KnobShaftTests(ITestOutputHelper output) => _out = output;

        /// <summary>A pot lying with its shaft along the world's x, an arm on the shaft reaching out along y, 9 V over the pot.</summary>
        private static (WorldRunner Run, WorldObject Pot, Potentiometer Device) ArmOnAPot(double grams, double position, string preset = "pot-10k")
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var pot = w.AddComponent(lib, preset, new WorldPose { Z = 0.3, Pitch = 90 });
            pot.IsStatic = true;
            pot.Parameters["position"] = position.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var geometry = new ApproximateGeometry(w, lib);
            var g = geometry.GeometryOf(pot);
            var tip = pot.Pose.ToWorld(g.PortPivot);
            var arm = w.AddBody("box", 0.005, 0.06, 0.01, new WorldPose { X = tip.X + 0.004, Y = tip.Y + 0.03, Z = tip.Z - 0.005 }, "PLA");
            arm.MassKg = grams * 1e-3;
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = arm.Id, ObjectB = pot.Id, PortB = "knob", AnchorX = tip.X, AnchorY = tip.Y, AnchorZ = tip.Z });
            var cell = w.AddComponent(lib, "bat-9v", new WorldPose { X = -0.3 });
            cell.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "+" }, new CableEnd { ObjectId = pot.Id, Pin = "B" }, 26);
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "-" }, new CableEnd { ObjectId = pot.Id, Pin = "A" }, 26);
            var run = new WorldRunner(w, new RunnerOptions { Firmware = false }, geometry);
            return (run, pot, run.Circuit!.Compiled.DevicesOf(run.Circuit.ComponentRef(pot.Id)!).OfType<Potentiometer>().Single());
        }

        private static double Volts(WorldRunner run, WorldObject o, string pin) => run.Circuit!.Compiled.PinVoltage(run.Simulator!, run.Circuit.ComponentRef(o.Id)!, pin);

        [Fact]
        public void AnArmFallsOnItsPotUntilTheShaftsFrictionHoldsItAndIsReadThere()
        {
            const double grams = 40;
            var (run, pot, device) = ArmOnAPot(grams, 0.5);
            using (run)
            {
                var shaft = run.Physics!.PortJoint(pot.Id)!;
                run.Step(0.01);
                double start = device.Position;
                run.Step(2);
                double turned = shaft.Angle * 180 / Math.PI;
                // m·g·(l/2)·cos θ no more than the friction where it stopped, and it did stop
                double pull = grams * 1e-3 * 9.80665 * 0.03 * Math.Cos(shaft.Angle);
                _out.WriteLine($"turned {turned:F1}°, still pulled by {pull * 1e3:F2} mN·m of {WorldPhysics.KnobShaft.PotTorque * 1e3:F0}; the wiper from {start:F3} to {device.Position:F3}, {device.WiperVoltage:F3} V");
                // let go level, it turns on until its friction has taken all its weight gave: m·g·(l/2)·sin θ = τ·θ
                double weight = grams * 1e-3 * 9.80665 * 0.03, reach = 2;
                for (int k = 0; k < 50; k++) reach = weight * Math.Sin(reach) / WorldPhysics.KnobShaft.PotTorque;
                Assert.InRange(Math.Abs(shaft.Angle) / reach, 0.99, 1.01);
                Assert.True(Math.Abs(pull) <= WorldPhysics.KnobShaft.PotTorque * 1.02, "its friction could not hold it there");
                Assert.InRange(Math.Abs(shaft.Speed), 0, 1e-3);
                Assert.InRange(device.Position - (0.5 - turned / WorldPhysics.KnobShaft.PotTravel), -1e-4, 1e-4);
                double low = Volts(run, pot, "A"), supply = Volts(run, pot, "B") - low;
                Assert.InRange((Volts(run, pot, "W") - low) / supply - device.Position, -2e-3, 2e-3);
            }
        }

        [Fact]
        public void AShaftStopsAtItsEnd()
        {
            foreach (double position in new[] { 0.05, 0.95 })
            {
                var (run, pot, device) = ArmOnAPot(200, position);
                using (run)
                {
                    run.Step(1);
                    double turned = run.Physics!.PortJoint(pot.Id)!.Angle * 180 / Math.PI;
                    _out.WriteLine($"from {position}: turned {turned:F2}°, the wiper at {device.Position:F4}");
                    double room = turned > 0 ? position : 1 - position;
                    if (room > 0.5) continue;   // (it falls away from the near stop)
                    Assert.InRange(Math.Abs(turned) / WorldPhysics.KnobShaft.PotTravel, room - 0.004, room + 0.004);
                    Assert.InRange(device.Position, turned > 0 ? 0 : 0.996, turned > 0 ? 0.004 : 1);
                }
            }
        }

        [Fact]
        public void AValueTurnedByHandWhileItRunsStays()
        {
            var (run, pot, device) = ArmOnAPot(2, 0.5);
            using (run)
            {
                run.Step(0.05);
                Assert.Equal(0.5, device.Position, 9);   // two grams do not turn it: its value is to the last bit what was typed
                device.Position = 0.8;
                run.Step(0.2);
                Assert.Equal(0.8, device.Position, 6);
                var shaft = run.Physics!.PortJoint(pot.Id)!;
                Assert.InRange((shaft.Upper!.Value - shaft.Angle) * 180 / Math.PI / WorldPhysics.KnobShaft.PotTravel, 0.799, 0.801);   // and its stops are as far as it leaves them
            }
        }

        [Fact]
        public void APotWeighsWhatItWeighsWithItsShaft()
        {
            var w = new WorldDocument();
            var pot = w.AddComponent(PartLibrary.Default, "pot-10k", new WorldPose { Z = 0.05 });
            using var run = new WorldRunner(w, new RunnerOptions { Firmware = false });
            double mass = run.Physics!.Scene.Bodies.Where(b => b.Id == pot.Id || b.Id == pot.Id + ":knob").Sum(b => b.Mass);
            Assert.InRange(mass, 0.00149, 0.00151);
        }

        [Fact]
        public void ATrimmersScrewDoesNotTurnByItself()
        {
            var w = new WorldDocument();
            var pot = w.AddComponent(PartLibrary.Default, "trimpot-10k", new WorldPose { Z = 0.05 });
            using var run = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var screw = run.Physics!.PortJoint(pot.Id)!;
            Assert.Equal(25 * 360 / 2.0, screw.Upper!.Value * 180 / Math.PI, 6);
            run.Step(0.3);   // dropped 5 cm onto the floor: it does not turn by itself
            Assert.InRange(Math.Abs(screw.Angle), 0, 0.02);
        }

        [Fact]
        public void AThumbStickLeansOnItsSpringsAndComesBack()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var stick = w.AddComponent(lib, "joystick-axis", new WorldPose { Z = 0.1 });
            stick.IsStatic = true;
            var cell = w.AddComponent(lib, "bat-4nimh", new WorldPose { X = -0.3 });
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "+" }, new CableEnd { ObjectId = stick.Id, Pin = "VCC" }, 26);
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "-" }, new CableEnd { ObjectId = stick.Id, Pin = "GND" }, 26);
            using var run = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var device = run.Circuit!.Compiled.DevicesOf(run.Circuit.ComponentRef(stick.Id)!).OfType<ControlledSource>().Single();
            var shaft = run.Physics!.PortJoint(stick.Id)!;
            run.Step(0.05);
            Assert.InRange(device.Level, 0.4999, 0.5001);
            // half its full torque: half way to the stop
            double push = 0.5 * WorldPhysics.KnobShaft.StickTorque;
            for (int k = 0; k < 400; k++)
            {
                shaft.ChildBody.AddTorque(shaft.WorldAxis * push);
                run.Step(0.001);
            }

            double leaned = device.Level;
            run.Step(0.4);
            _out.WriteLine($"pushed with {push * 1e3:F1} mN·m: {leaned:F3}; let go: {device.Level:F3}");
            Assert.InRange(leaned, 0.23, 0.27);
            Assert.InRange(device.Level, 0.49, 0.51);
        }
    }
}
