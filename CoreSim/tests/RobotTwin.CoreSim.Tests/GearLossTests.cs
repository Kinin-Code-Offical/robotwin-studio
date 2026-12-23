using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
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
    /// [disli-verim] A gear motor loses the same share in its gears whichever side drives them, in a world as on a vehicle.
    /// </summary>
    public class GearLossTests
    {
        private readonly ITestOutputHelper _out;

        public GearLossTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private static (AnalogSimulator Sim, DcMotor Motor, Resistor Wire) Bench(double volts, double eta, double load)
        {
            var c = new AnalogCircuit();
            int p = c.Node("p"), q = c.Node("q");
            c.Add(new VoltageSource("V1", p, 0, volts));
            var wire = c.Add(new Resistor("R1", p, q, 1.0));
            var m = c.Add(new DcMotor("M1", q, 0));
            m.SetFromDatasheet(ratedVoltage: 6, noLoadRpm: 280, noLoadCurrent: 0.1, stallCurrent: 1.5, gearRatio: 30);
            m.GearEfficiency = eta;
            var sim = new AnalogSimulator(c);
            sim.Initialize();
            m.LoadTorque = load;
            return (sim, m, wire);
        }

        /// <summary>
        /// A weight on the drum of a gear motor, raised, let down under power, and running down on its own with the terminals
        /// joined: what the supply and the weight give is what turns to heat, and the gears let through η of what drives them. The
        /// loss was put on the load both ways, and a weight coming down gave the motor 1/0.7 of what it had.
        /// </summary>
        [Theory]
        [InlineData(6.0, 0.05)]
        [InlineData(-3.0, 0.05)]
        [InlineData(0.0, 0.05)]
        [InlineData(0.0, -0.05)]
        [InlineData(3.0, -0.05)]
        public void AGearMotorMakesNoEnergyWhicheverSideDrives(double volts, double load)
        {
            const double eta = 0.7, dt = 1e-4;
            var (sim, m, wire) = Bench(volts, eta, load);
            for (int i = 0; i < 20000; i++) sim.Step(dt);
            double heat = 0, gears = 0, given = 0, raised = 0;
            for (int i = 0; i < 10000; i++)
            {
                sim.Step(dt);
                heat += (m.CopperLoss + wire.Resistance * m.Current * m.Current + m.FrictionLoss + m.GearLoss) * dt;
                gears += m.GearLoss * dt;
                given += volts * m.Current * dt;
                raised += load * m.AngularVelocity / m.GearRatio * dt;
            }

            _out.WriteLine($"{volts} V, {load} N·m: {m.OutputRpm:F1} rpm, {m.Current * 1e3:F0} mA; supply {given:F4} J, weight {-raised:F4} J, heat {heat:F4} J of it gears {gears:F4} J");
            Assert.True(Math.Abs(raised) > 0.1);
            Assert.InRange(given - raised - heat, -1e-3 * Math.Abs(raised), 1e-3 * Math.Abs(raised));
            Assert.Equal(raised > 0 ? raised * (1 / eta - 1) : -raised * (1 - eta), gears, 4);
        }

        /// <summary>At rest the gears hold too: a weight on a motor left open hangs until it is more than the rotor's friction holds through them.</summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(0.6)]
        public void ALoadHangsStillOnTheGearsOfAMotorLeftOpen(double eta)
        {
            // what the rotor's own friction holds at the output is C·G; with the gears' share a load up to C·G/η hangs
            var (sim, m, wire) = Bench(0, eta, 0);
            wire.Resistance = 1e9;
            double holds = m.CoulombFriction * m.GearRatio / eta;
            m.LoadTorque = 0.98 * holds;
            for (int i = 0; i < 20000; i++) sim.Step(1e-4);
            double under = Math.Abs(m.OutputRpm), sank = Math.Abs(m.OutputAngle) * 180 / Math.PI;
            m.LoadTorque = 1.2 * holds;
            for (int i = 0; i < 20000; i++) sim.Step(1e-4);
            _out.WriteLine($"efficiency {eta}: {0.98 * holds * 1e3:F2} mN·m sinks {sank:E1}° in 2 s and goes at {under:E1} rpm, {1.2 * holds * 1e3:F2} mN·m runs at {Math.Abs(m.OutputRpm):F1} rpm");
            Assert.True(under < 1e-6 && sank < 1e-3);   // [motor-durma] nine tenths of the load crept at 0.23 rpm
            Assert.True(Math.Abs(m.OutputRpm) > 5);
        }

        /// <summary>
        /// In a world: an arm with a weight on it, the motor's current raised slowly and let down slowly again. Going up, the arm
        /// carries η of what the rotor gives past its own dry friction; coming down it stands until the weight is 1/η of what the rotor
        /// and that friction hold, and follows there. The gears of a world's motor lost nothing (a vehicle's did): the arm carried all of it both ways.
        /// </summary>
        [Theory]
        [InlineData("motor-tt", 0.0, 0.729)]
        [InlineData("motor-tt", 55.0, 0.55)]
        [InlineData("motor-n20", 0.0, 0.7164)]
        [InlineData("motor-n20", 100.0, 1.0)]
        public void AWorldsMotorLiftsWithWhatItsGearsLetThrough(string preset, double percent, double eta)
        {
            const double ball = 0.9, arm = 0.06;
            var rig = RotorInertiaTests.Hang(preset, "bat-4aa", ball, 0.05, -arm, m => { if (percent > 0) m.Parameters["efficiency"] = percent.ToString(System.Globalization.CultureInfo.InvariantCulture); });
            var device = rig.Device;
            Assert.Equal(eta, device.GearEfficiency, 3);
            var body = rig.Physics.Scene.FindBody(rig.Ball.Id)!;
            var at = rig.Shaft.WorldAnchor;
            double winding = device.Resistance, dry = device.CoulombFriction * device.GearRatio, up = 0, down = 0, highest = 0, still = 0;
            const int half = 8000;
            for (int i = 0; i < 2 * half; i++)
            {
                double way = (i < half ? half - i : i - half) / (double)half;   // 1 → 0 → 1
                device.Resistance = winding * Math.Pow(20, way);
                rig.Step();
                var d = body.Position - at;
                var across = d - rig.Shaft.WorldAxis * d.Dot(rig.Shaft.WorldAxis);
                double carries = ball * 9.81 * Math.Sqrt(across.X * across.X + across.Y * across.Y), gives = Math.Abs(rig.Shaft.DriveTorque);
                if (i == half - 1) (up, highest) = (carries / (gives - dry), carries);
                if (i > half && carries > 0.96 * highest) still = carries / (gives + dry);
                if (i == half + half / 2) down = carries / (gives + dry);
            }

            _out.WriteLine($"{preset}, efficiency {eta}: carries {highest * 1e3:F1} mN·m; going up {up:P1} of what the rotor gives, stands to {still:P1}, coming down {down:P1}");
            Assert.InRange(up, eta * 0.97, eta * 1.03);
            Assert.InRange(still, 0.95 / eta, 1.05 / eta);
            Assert.InRange(down, 0.95 / eta, 1.05 / eta);
        }

        /// <summary>
        /// In a world: an arm the motor drives against a steel stop presses it with η of what the rotor gives past its own dry friction, as a push scale under a
        /// servo's or a gear motor's arm reads.
        /// </summary>
        [Theory]
        [InlineData("motor-tt", 0.0, 0.729)]
        [InlineData("motor-tt", 55.0, 0.55)]
        [InlineData("motor-n20", 0.0, 0.7164)]
        [InlineData("motor-n20", 100.0, 1.0)]
        public void AWorldsMotorPressesAStopWithWhatItsGearsLetThrough(string preset, double percent, double eta)
        {
            const double size = 0.05, arm = 0.06;
            var rig = RotorInertiaTests.Hang(preset, "bat-4aa", 0.1, size, -arm, m => { if (percent > 0) m.Parameters["efficiency"] = percent.ToString(System.Globalization.CultureInfo.InvariantCulture); },
                (w, ball, axis) =>
                {
                    var side = axis.Cross(new Vec3(0, 0, 1));
                    foreach (double way in new[] { -1.0, 1.0 })
                    {
                        var stop = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = ball.Pose.X + way * side.X * (size / 2 + 0.012), Y = ball.Pose.Y + way * side.Y * (size / 2 + 0.012), Z = ball.Pose.Z + size / 2 - 0.01 }, "ÇELİK");
                        stop.IsStatic = true;
                    }
                });
            var scene = rig.Physics.Scene;
            var on = scene.FindBody(rig.Ball.Id)!;
            // While the current comes up, slowly: an arm that struck the stop at speed, or that any push drove on it once, stays wedged
            // there by its gears' friction, harder than this. The weight hanging aside takes its small share.
            double winding = rig.Device.Resistance, pressed = 0, given = 0;
            var touches = new System.Collections.Generic.List<ContactSample>();
            for (int i = 0; i < 1000; i++)
            {
                rig.Device.Resistance = winding * 1000 / (i + 1);
                rig.Step();
                if (i < 800) continue;
                given += Math.Abs(rig.Shaft.DriveTorque) - rig.Device.CoulombFriction * rig.Device.GearRatio;
                var at = rig.Shaft.WorldAnchor;
                pressed += Math.Abs((on.Position - at).Cross(new Vec3(0, 0, -on.Mass * 9.81)).Dot(rig.Shaft.WorldAxis));
                touches.Clear();
                scene.CopyContacts(touches);
                foreach (var c in touches)
                    if (c.A == on || c.B == on) pressed += Math.Abs((c.Point - at).Cross(c.ForceOnA).Dot(rig.Shaft.WorldAxis));
            }

            _out.WriteLine($"{preset}, efficiency {eta}: gives {given * 5:F1} mN·m, the stop and the weight take {pressed * 5:F1} mN·m: {pressed / given:P1}; shaft at {rig.Shaft.Angle * 180 / Math.PI:F2}°, {rig.Shaft.Speed * 1e3:F3} mrad/s, friction {rig.Shaft.Friction * 1e3:F1} mN·m");
            Assert.InRange(pressed / given, eta * 0.98, eta * 1.02);
        }

        /// <summary>
        /// [rotor-kuru] A level arm on a motor without current: it stands where it was up to what the rotor's dry friction holds through
        /// the gears, C·N/η, and goes down past that. The friction was a curve through zero speed, and a third of that load sank 14° a minute.
        /// </summary>
        [Theory]
        [InlineData("motor-tt", 0.5, true)]
        [InlineData("motor-tt", 0.95, true)]
        [InlineData("motor-tt", 1.1, false)]
        [InlineData("motor-n20", 0.95, true)]
        [InlineData("motor-n20", 1.1, false)]
        [InlineData("motor-jga25-12v", 0.95, true)]
        [InlineData("motor-130", 0.9, true)]
        [InlineData("motor-130", 1.2, false)]
        public void AMotorWithoutCurrentHoldsWhatItsFrictionHolds(string preset, double share, bool stands)
        {
            const double arm = 0.05;
            var at = RotorInertiaTests.Hang(preset, null, 0.01, 0.02, 0, _ => { }).Device;
            double holds = at.CoulombFriction * at.GearRatio / at.GearEfficiency;
            var rig = RotorInertiaTests.Hang(preset, null, share * holds / (9.81 * arm), 0.02, 0, _ => { }, (w, ball, axis) =>
            {
                var side = axis.Cross(new Vec3(0, 0, 1));
                (ball.Pose.X, ball.Pose.Y) = (ball.Pose.X + side.X * arm, ball.Pose.Y + side.Y * arm);
            });
            for (int i = 0; i < 3000; i++) rig.Step();
            double sank = Math.Abs(rig.Shaft.Angle) * 180 / Math.PI;
            _out.WriteLine($"{preset}: holds {holds * 1e3:F2} mN·m, {share:P0} of it on the arm: {sank:F4}° in 3 s");
            if (stands) Assert.True(sank < 0.01, $"{sank:F4}°");
            else Assert.True(sank > 5, $"{sank:F4}°");
        }

        /// <summary>[mil-kure] A ball fixed to a motor's shaft turns with it wherever it hangs: under the motor's bottom it was taken for a caster's, free in a socket.</summary>
        [Fact]
        public void ABallOnAShaftUnderTheMotorTurnsWithIt()
        {
            var rig = RotorInertiaTests.Hang("motor-tt", "bat-4aa", 0.05, 0.03, -0.06, _ => { });
            for (int i = 0; i < 100; i++) rig.Step();
            var ball = rig.Physics.Scene.FindBody(rig.Ball.Id)!;
            double shaft = rig.Shaft.Speed, turns = ball.AngularVelocity.Dot(rig.Shaft.WorldAxis);
            _out.WriteLine($"shaft {shaft:F3} rad/s, ball {turns:F3} rad/s");
            Assert.True(Math.Abs(shaft) > 1);
            Assert.InRange(turns / shaft, 0.98, 1.02);
        }

        /// <summary>One motor, one loss: on a vehicle as in a world, and a direct one without gears loses nothing.</summary>
        [Theory]
        [InlineData("motor-tt", 0.729)]
        [InlineData("motor-jga25-12v", 0.7164)]
        [InlineData("motor-n20-encoder", 0.7164)]
        [InlineData("motor-130", 1.0)]
        [InlineData("motor-8520", 1.0)]
        public void APartsGearsLoseTheSameEverywhere(string preset, double eta)
        {
            var w = new WorldDocument();
            var o = w.AddComponent(Lib, preset, new WorldPose { Z = 0.2 });
            var circuit = WorldCompiler.Compile(w, Lib, c => 0.25);
            Assert.Equal(eta, circuit.Compiled.DevicesOf(circuit.ComponentRef(o.Id)).OfType<DcMotor>().First().GearEfficiency, 3);
            var sch = new Schematic();
            var part = sch.AddPart(Lib, preset, new GridPoint(0, 0));
            Assert.Equal(eta, CircuitCompiler.Compile(sch, Lib).DevicesOf(part.RefDes).OfType<DcMotor>().First().GearEfficiency, 3);
        }
    }
}
