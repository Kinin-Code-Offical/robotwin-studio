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
    /// [rotor-tepki] What a motor's own rotor turns away from, its stator turns against: a floating motor's spin and its rotor's add up to nothing.
    /// </summary>
    public class DriveSpinTests
    {
        private readonly ITestOutputHelper _out;

        public DriveSpinTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneBody Stator, SceneBody Wheel, SceneJoint Shaft) Craft()
        {
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false };
            var stator = s.AddBody(SceneBody.Box("stator", new Vec3(0.1, 0.1, 0.04), 0.4, new Vec3(0, 0, 0.5)));
            var wheel = s.AddBody(SceneBody.Cylinder("wheel", 0.02, 0.005, 0.02, new Vec3(0, 0, 0.5)));
            foreach (var b in s.Bodies) (b.Collides, b.LinearDrag, b.AngularDrag, b.LinearDamping, b.AngularDamping) = (false, 0, 0, 0, 0);
            return (s, stator, wheel, s.AddJoint(JointKind.Hinge, stator, wheel, stator.Position, Vec3.UnitZ, "shaft"));
        }

        /// <summary>
        /// A rotor of 1e-6 kg·m² behind 20:1 speeding a wheel up on a craft that floats: the craft turns the other way by what the wheel and the
        /// rotor have between them, J·N·ω + I_w·ω_w = I_s·ω_s, whatever the substep.
        /// </summary>
        [Fact]
        public void TheCraftTurnsAgainstItsMotorsRotor()
        {
            var (s, stator, wheel, shaft) = Craft();
            const double j = 1e-6, n = 20;
            shaft.Drive = JointDrive.Velocity;
            (shaft.DriveInertia, shaft.DriveSpin) = (j * n * n, j * n);
            for (int i = 0; i < 500; i++)
            {
                shaft.TargetSpeed = shaft.DriveRun + (i < 400 ? 0.05 / shaft.DriveInertia * 1e-3 : 0);   // 0.05 N·m for 0.4 s, then left alone
                s.Step(1e-3);
            }

            double held = stator.Inertia.Z * stator.AngularVelocity.Z, wheels = wheel.Inertia.Z * wheel.AngularVelocity.Z, rotor = j * n * shaft.DriveRun;
            var all = s.BodiesMomentum().Angular;
            _out.WriteLine($"the craft {held:E4}, the wheel {wheels:E4}, the rotor {rotor:E4} N·m·s; together {all.Length:E1}; the shaft at {shaft.Speed:F2} rad/s");
            Assert.InRange(rotor / Math.Abs(held), 0.3, 1);
            Assert.InRange(Math.Abs(held + wheels + rotor) / rotor, 0, 1e-9);
            Assert.InRange(all.Length / rotor, 0, 1e-9);
        }

        /// <summary>
        /// A craft carrying a running rotor, given a turn across its axis: the rotor's momentum turns with it, the craft leans (at about S·ω/I
        /// rad/s), and the two hold their angular momentum, as a vector, and the craft its energy; also where S·ω is ten times what the craft's own turning has.
        /// </summary>
        [Theory]
        [InlineData(2e-5, 100)]
        [InlineData(2e-4, 200)]
        public void ACraftCarriesItsRotorsMomentumRound(double spin, double speed)
        {
            var (s, stator, wheel, shaft) = Craft();
            shaft.Drive = JointDrive.Velocity;
            (shaft.DriveInertia, shaft.DriveSpin, shaft.DriveRun, shaft.TargetSpeed) = (spin * 20, spin, speed, speed);
            wheel.AngularVelocity = Vec3.UnitZ * speed;
            for (int i = 0; i < 5; i++) s.Step(1e-3);   // the rotor's run is met
            foreach (var b in s.Bodies) b.AngularVelocity += Vec3.UnitX * 1.0;
            var before = s.BodiesMomentum().Angular;
            double most = 0, across = 0, e0 = double.NaN, off = 0;
            for (int i = 0; i < 1000; i++)
            {
                shaft.TargetSpeed = shaft.DriveRun;
                s.Step(1e-3);
                most = Math.Max(most, (s.BodiesMomentum().Angular - before).Length / before.Length);
                var w = stator.Orientation.InverseRotate(stator.AngularVelocity);
                across = Math.Max(across, Math.Abs(w.Y));
                double e = w.X * w.X + w.Y * w.Y;
                if (double.IsNaN(e0)) e0 = e;
                off = Math.Max(off, Math.Abs(e / e0 - 1));
            }

            _out.WriteLine($"S·ω {spin * speed:E1} N·m·s on {stator.Inertia.X:E1} kg·m²: the momentum moved {most:E1} of itself in a second; the turn went {across:F3} rad/s across, its energy {off:E1} off");
            Assert.InRange(most, 0, 2e-3);
            Assert.InRange(across, 0.99, 1.01);   // it leans the other way about: the turn goes round
            Assert.InRange(off, 0, 0.01);
        }

        /// <summary>A motor and its battery, floating: with its rotor they hold what the earth's field gave its magnets, and nothing else.</summary>
        [Theory]
        [InlineData("motor-25ga370", "bat-2s-lipo", 1e-9)]
        [InlineData("motor-130", "bat-4aa", 1e-4)]   // (its weight lies off its shaft, so it sways as it turns: 5e-5 out by the step, half that with half the step)
        public void AFloatingMotorAndItsRotorHoldNothingOfTheirOwn(string preset, string battery, double most)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var motor = w.AddComponent(lib, preset, new WorldPose { Z = 0.5 });
            var bat = w.AddComponent(lib, battery, new WorldPose { X = -0.3 });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 22);
            var circuit = WorldCompiler.Compile(w, lib, c => 0.25);
            var sim = new AnalogSimulator(circuit.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, lib).GeometryOf, circuit);
            (p.Scene.Gravity, p.Scene.GroundEnabled, p.Scene.AirDensity) = (Vec3.Zero, false, 0);
            foreach (var b in p.Scene.Bodies) (b.LinearDrag, b.AngularDrag, b.LinearDamping, b.AngularDamping) = (0, 0, 0, 0);
            for (int i = 0; i < 400; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var shaft = p.Scene.Joints.Find(j => j.DriveSpin > 0)!;
            double rotor = shaft.DriveSpin * shaft.DriveRun;
            var all = p.Scene.BodiesMomentum().Angular;
            var books = p.MomentumBalance();
            double unbooked = books.UnaccountedAngular.Length, outside = books.Sources.Sum(x => x.Angular.Length);
            _out.WriteLine($"{preset}: the shaft at {shaft.Speed:F1} rad/s, its rotor's {rotor:E3} N·m·s; together with the bodies' {all.Length:E1}, the field on its magnets {outside:E1}, unbooked {unbooked:E1}");
            Assert.True(Math.Abs(rotor) > 1e-6);
            Assert.InRange(unbooked / Math.Abs(rotor), 0, most);
            Assert.InRange(outside / Math.Abs(rotor), 0, 0.2);
        }
    }
}
