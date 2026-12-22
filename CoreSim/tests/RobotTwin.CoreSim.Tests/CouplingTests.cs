using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[couple] Gears, belts and lead screws as constraints: the speed ratio, and the load felt back through them.</summary>
    public class CouplingTests
    {
        private readonly ITestOutputHelper _out;

        public CouplingTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneJoint Drive, SceneJoint Driven) TwoShafts(JointKind second = JointKind.Hinge)
        {
            var scene = new PhysicsScene();
            var a = SceneBody.Cylinder("a", 0.03, 0.01, 0.1, new Vec3(0, 0, 1));
            var b = second == JointKind.Slider ? SceneBody.Box("b", new Vec3(0.05, 0.05, 0.05), 0.5, new Vec3(0.2, 0, 1)) : SceneBody.Cylinder("b", 0.06, 0.01, 0.4, new Vec3(0.2, 0, 1));
            scene.AddBody(a);
            scene.AddBody(b);
            var ja = scene.AddJoint(JointKind.Hinge, a, null, new Vec3(0, 0, 1), Vec3.UnitZ, "ja");
            var jb = scene.AddJoint(second, b, null, new Vec3(0.2, 0, 1), second == JointKind.Slider ? Vec3.UnitX : Vec3.UnitZ, "jb");
            ja.Drive = JointDrive.Velocity;
            ja.TargetSpeed = 10;
            ja.MaxTorque = 5;
            return (scene, ja, jb);
        }

        [Fact]
        public void AGearPairTurnsTheOtherWayAtItsRatioAndFeelsItsLoad()
        {
            var (scene, drive, driven) = TwoShafts();
            var gear = scene.AddCoupling(drive, driven, -0.5);   // 20 teeth driving 40: half the speed, the other way
            driven.MotorTorque = 0.2;   // a load resisting the driven shaft's (negative) turning
            for (int i = 0; i < 1000; i++) scene.Step(1e-3);
            _out.WriteLine($"sürücü {drive.Speed:0.000} rad/s, sürülen {driven.Speed:0.000} rad/s, sürücünün torku {drive.DriveTorque:0.0000} N·m, dişlinin yükü {gear.Load:0.0000}");
            Assert.InRange(drive.Speed, 9.99, 10.01);
            Assert.InRange(driven.Speed, -5.01, -4.99);
            // Power through the mesh: 0.2 N·m at 5 rad/s on the driven side is 0.1 N·m at 10 rad/s on the driving one.
            Assert.InRange(drive.DriveTorque, 0.095, 0.105);
            Assert.InRange(Math.Abs(0.5 * drive.Angle + driven.Angle), 0, 1e-3);   // the teeth do not slip
        }

        [Fact]
        public void ALeadScrewMovesItsNutByThePitchPerTurn()
        {
            var (scene, screw, nut) = TwoShafts(JointKind.Slider);
            double pitch = 0.004;   // 4 mm a turn
            scene.AddCoupling(screw, nut, pitch / (2 * Math.PI));
            screw.TargetSpeed = 2 * Math.PI;   // one turn a second
            for (int i = 0; i < 1000; i++) scene.Step(1e-3);
            _out.WriteLine($"vida {screw.Angle / (2 * Math.PI):0.000} tur, somun {nut.Angle * 1000:0.000} mm, {nut.Speed * 1000:0.000} mm/s");
            Assert.InRange(nut.Speed, 0.00399, 0.00401);
            Assert.InRange(nut.Angle, pitch * screw.Angle / (2 * Math.PI) - 1e-5, pitch * screw.Angle / (2 * Math.PI) + 1e-5);
        }

        [Fact]
        public void ASlowScrewKeepsItsNutAwake()
        {
            // 1 mm/s is below the speed at which a resting body falls asleep: the nut must stay in its screw's island.
            var (scene, screw, nut) = TwoShafts(JointKind.Slider);
            scene.SleepEnabled = true;
            scene.AddCoupling(screw, nut, 0.004 / (2 * Math.PI));
            screw.TargetSpeed = 2 * Math.PI / 4;   // a quarter turn a second: 1 mm/s
            for (int i = 0; i < 2000; i++) scene.Step(1e-3);
            _out.WriteLine($"somun 2 s'de {nut.Angle * 1000:0.000} mm, uyuyor mu: {scene.IsSleeping(nut.A)}");
            Assert.InRange(nut.Angle, 0.00195, 0.00205);
            Assert.False(scene.IsSleeping(nut.A));
        }

        [Fact]
        public void PlayLetsTheDrivenGearLagUntilTheFlanksMeet()
        {
            // Reversing through 1° of play: the driven gear stands while the driver crosses the gap, then follows.
            var (scene, drive, driven) = TwoShafts();
            var gear = scene.AddCoupling(drive, driven, -1);
            gear.Backlash = Math.PI / 180;
            driven.Friction = 0.01;   // a little drag keeps it on the flank it was pushed to
            drive.TargetSpeed = 0.1;   // slowly forward: the driven gear does not coast through the play
            for (int i = 0; i < 300; i++) scene.Step(1e-3);
            double before = driven.Angle;
            drive.TargetSpeed = -0.1;   // reverse slowly
            double reversedAt = drive.Angle;
            int still = 0;
            for (int i = 0; i < 400; i++)
            {
                scene.Step(1e-3);
                if (driven.Angle - before < 1e-3) still = i + 1;   // not yet turned back
            }

            double crossed = (reversedAt - drive.Angle) * 180 / Math.PI;
            _out.WriteLine($"geri dönüşte sürülen {still} ms bekledi (boşluk 1° / 0,1 rad/s = 175 ms), sürücü {crossed:0.00}° döndü, sonra sürülen {(driven.Angle - before) * 180 / Math.PI:0.00}°");
            Assert.InRange(still, 165, 200);
            Assert.InRange(driven.Angle - before, 0.0225 - 0.002, 0.0225 + 0.002);   // then it follows: 0.04 rad less the play
        }

        [Fact]
        public void ABeltStretchesUnderLoadByItsStiffness()
        {
            var (scene, drive, driven) = TwoShafts();
            var belt = scene.AddCoupling(drive, driven, 1);
            belt.Stiffness = 2;   // 2 N·m a radian at the driven pulley
            drive.TargetSpeed = 0;
            driven.MotorTorque = -0.1;   // a load the belt holds
            for (int i = 0; i < 2000; i++) scene.Step(1e-3);
            double stretch = drive.Angle - driven.Angle;
            _out.WriteLine($"kayış {stretch * 180 / Math.PI:0.000}° esnedi (kuram {0.1 / 2 * 180 / Math.PI:0.000}°), yük {belt.Load:0.0000} N·m");
            Assert.InRange(stretch, 0.05 * 0.97, 0.05 * 1.03);   // 0.1 N·m / 2 N·m/rad
        }

        /// <summary>
        /// [bag-defteri] Two free pulleys on a belt that stretches, one turned at 5 rad/s: they swing against each other through the belt, whose
        /// own damping (5 % of critical) takes the swing's energy off. What the belt holds and the heat it made close the books at every step, and
        /// once they turn together the heat is ½·(I₁I₂/(I₁+I₂))·ω².
        /// </summary>
        [Theory]
        [InlineData(1e-3)]
        [InlineData(2.5e-4)]
        public void AStretchingBeltsBooksClose(double dt)
        {
            var (scene, drive, driven) = TwoShafts();
            (scene.Gravity, scene.AirDensity) = (Vec3.Zero, 0);
            drive.Drive = JointDrive.None;
            foreach (var b in scene.Bodies) (b.LinearDrag, b.AngularDrag, b.LinearDamping, b.AngularDamping) = (0, 0, 0, 0);
            var belt = scene.AddCoupling(drive, driven, 1);
            belt.Stiffness = 2;
            drive.ChildBody.AngularVelocity = Vec3.UnitZ * 5;
            double i1 = drive.ChildBody.Inertia.Z, i2 = driven.ChildBody.Inertia.Z, e0 = scene.KineticEnergy(), heat = 0, off = 0, most = 0;
            for (double t = 0; t < 1.0; t += dt)
            {
                scene.Step(dt);
                heat += belt.TakeWork().Heat;
                most = Math.Max(most, belt.StretchEnergy);
                off = Math.Max(off, Math.Abs(scene.KineticEnergy() + belt.StretchEnergy + heat - e0));
            }

            double swing = 0.5 * i1 * i2 / (i1 + i2) * 25;
            _out.WriteLine($"{dt * 1e3} ms: {e0:E3} J, the belt held up to {most:E2}, made {heat / swing:F4} of the swing's {swing:E3} J heat; the books at most {off / e0:E1} off");
            Assert.InRange(off / e0, 0, 1e-9);
            Assert.InRange(heat / swing, 0.999, 1.001);
        }

        /// <summary>[bag-defteri] A gear that crosses its play and meets the other: what the two lose as their teeth meet is booked, ½·(I₁I₂/(I₁+I₂))·ω².</summary>
        [Fact]
        public void TeethMeetingAcrossTheirPlayAreBooked()
        {
            var (scene, drive, driven) = TwoShafts();
            (scene.Gravity, scene.AirDensity) = (Vec3.Zero, 0);
            drive.Drive = JointDrive.None;
            foreach (var b in scene.Bodies) (b.LinearDrag, b.AngularDrag, b.LinearDamping, b.AngularDamping) = (0, 0, 0, 0);
            var gear = scene.AddCoupling(drive, driven, 1);
            gear.Backlash = 0.04;
            drive.ChildBody.AngularVelocity = Vec3.UnitZ * 5;
            double i1 = drive.ChildBody.Inertia.Z, i2 = driven.ChildBody.Inertia.Z, e0 = scene.KineticEnergy(), heat = 0, off = 0;
            for (int i = 0; i < 100; i++)
            {
                scene.Step(1e-3);
                heat += gear.TakeWork().Heat;
                off = Math.Max(off, Math.Abs(scene.KineticEnergy() + heat - e0));
            }

            double blow = 0.5 * i1 * i2 / (i1 + i2) * 25;
            _out.WriteLine($"teeth met at 5 rad/s: {heat / blow:F4} of {blow:E3} J; the books at most {off / e0:E1} off; {drive.Speed:F3} and {driven.Speed:F3} rad/s after");
            Assert.InRange(off / e0, 0, 1e-9);
            Assert.InRange(heat / blow, 0.99, 1.01);
        }

        /// <summary>A vertical axis on a lead screw with the motor off: the carriage's weight tries to turn the screw back.</summary>
        private static (double Drop, double Spin) HangOnAScrew(double efficiency)
        {
            var scene = new PhysicsScene();
            var rod = SceneBody.Cylinder("rod", 0.004, 0.2, 0.05, new Vec3(0, 0, 0.3));
            var carriage = SceneBody.Box("carriage", new Vec3(0.04, 0.04, 0.02), 2.0, new Vec3(0.05, 0, 0.3));
            scene.AddBody(rod);
            scene.AddBody(carriage);
            var screw = scene.AddJoint(JointKind.Hinge, rod, null, new Vec3(0, 0, 0.3), Vec3.UnitZ, "screw");
            var nut = scene.AddJoint(JointKind.Slider, carriage, null, new Vec3(0.05, 0, 0.3), Vec3.UnitZ, "nut");
            var c = scene.AddCoupling(screw, nut, 0.008 / (2 * Math.PI));   // T8×8: 8 mm a turn
            c.Efficiency = efficiency;
            for (int i = 0; i < 200; i++) scene.Step(1e-3);
            return (-nut.Angle, screw.Angle / (2 * Math.PI));
        }

        [Fact]
        public void AFineLeadScrewHoldsItsLoadAndASteepOneLetsItFall()
        {
            var steep = HangOnAScrew(0.66);   // T8×8 with a plastic nut: back-drivable
            var fine = HangOnAScrew(0.36);   // T8×2's thread angle: self-locking
            _out.WriteLine($"verim %66: taşıyıcı 0,2 s'de {steep.Drop * 1000:0.0} mm düştü, mil {steep.Spin:0.00} tur döndü; verim %36: {fine.Drop * 1000:0.000} mm, {fine.Spin:0.000} tur");
            // Back-driven, the thread passes on (2 − 1/η) of the force: the screw's inertia seen from the carriage grows by its
            // inverse, a = g·m / (m + I / (r²·(2 − 1/η))), slower than free fall (0.196 m in 0.2 s).
            double r = 0.008 / (2 * Math.PI), inertia = 0.5 * 0.05 * 0.004 * 0.004, back = 2 - 1 / 0.66;
            double expected = 0.5 * 9.81 * 2.0 / (2.0 + inertia / (r * r * back)) * 0.2 * 0.2;
            Assert.InRange(steep.Drop, expected * 0.95, expected * 1.05);
            Assert.InRange(fine.Drop, -1e-3, 1e-3);   // a self-locking screw holds
        }

        [Fact]
        public void DrivingThroughALossyGearCostsMoreTorque()
        {
            var (scene, drive, driven) = TwoShafts();
            var gear = scene.AddCoupling(drive, driven, -0.5);
            gear.Efficiency = 0.8;
            driven.MotorTorque = 0.2;
            for (int i = 0; i < 1000; i++) scene.Step(1e-3);
            _out.WriteLine($"verim %80: sürücünün torku {drive.DriveTorque:0.0000} N·m (kayıpsız 0,1000)");
            Assert.InRange(driven.Speed, -5.01, -4.99);
            Assert.InRange(drive.DriveTorque, 0.1 / 0.8 - 0.006, 0.1 / 0.8 + 0.006);   // 1/η of the ideal torque
        }

        /// <summary>
        /// [mafsal-surucu] A car's front wheel driven by a shaft through a gear, turning in a 2.5 g steering knuckle: the drive's
        /// reaction leans on the knuckle, and the knuckle's hinge holds it. Left to the soft step's give, the knuckle turned 8° about
        /// the axle at 15 km/h and 20° the other way under the brake (the torque against its own inertia over a substep squared).
        /// [tasiyici] The gear's row takes the knuckle through the joints that hold it: counted as a free body there and its push held by
        /// them all the same, the gear reached the wheel with a fiftieth of each push, and the braked wheel ran on at 310 rad/s.
        /// </summary>
        [Fact]
        public void AGearDrivenWheelDoesNotTurnTheLightKnuckleItTurnsIn()
        {
            var scene = new PhysicsScene { AirDensity = 0 };
            var chassis = SceneBody.StaticBox("chassis", new Vec3(0.2, 0.1, 0.03), new Vec3(0, 0, 0.2), Quat.Identity);
            var knuckle = SceneBody.Box("knuckle", new Vec3(0.005, 0.006, 0.006), 0.0025, new Vec3(0, 0.03, 0.5));
            var wheel = SceneBody.Cylinder("wheel", 0.015, 0.013, 0.006, new Vec3(0, 0.045, 0.5));
            wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // its axle along y
            var shaft = SceneBody.Cylinder("shaft", 0.0015, 0.1, 0.004, new Vec3(-0.08, 0, 0.5));
            shaft.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);   // along x
            foreach (var b in new[] { chassis, knuckle, wheel, shaft }) scene.AddBody(b);
            var steer = scene.AddJoint(JointKind.Hinge, chassis, knuckle, new Vec3(0, 0.03, 0.5), Vec3.UnitZ, "steer");
            steer.Lower = steer.Upper = 0;
            var axle = scene.AddJoint(JointKind.Hinge, knuckle, wheel, new Vec3(0, 0.045, 0.5), Vec3.UnitY, "axle");
            var drive = scene.AddJoint(JointKind.Hinge, chassis, shaft, new Vec3(-0.08, 0, 0.5), Vec3.UnitX, "drive");
            drive.Drive = JointDrive.Velocity;
            drive.MaxTorque = 0.1;
            scene.AddCoupling(drive, axle, 1);
            double most = 0;
            foreach (var (speed, load) in new[] { (60.0, -0.01), (0.0, -0.01) })   // driven against its load, then braked
            {
                drive.TargetSpeed = speed;
                axle.MotorTorque = load;
                for (int i = 0; i < 300; i++)
                {
                    scene.Step(1e-3);
                    var turn = knuckle.Orientation;   // the chassis stands square
                    most = Math.Max(most, 2 * Math.Acos(Math.Min(1, Math.Abs(turn.W))));
                }
            }

            _out.WriteLine($"wheel {axle.Speed:F1} rad/s, the knuckle turned at most {most * 180 / Math.PI:F3}°");
            Assert.True(most < 0.5 * Math.PI / 180, $"{most * 180 / Math.PI:F2}°");
            Assert.InRange(axle.Speed, -0.5, 0.5);   // braked
        }

        /// <summary>
        /// [sert-bag] A belt from a servo's 0.4 g horn to a 2.5 g steering knuckle that a tyre pulls back with 1 mN·m: the knuckle stands
        /// where the horn does. Held with the soft step's give, a spring of the light parts' inertia × ω², it lagged the horn by degrees.
        /// </summary>
        [Fact]
        public void ABeltHoldsTheLightKnuckleWhereItsHornIs()
        {
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var chassis = SceneBody.StaticBox("chassis", new Vec3(0.2, 0.1, 0.02), new Vec3(0, 0, 0), Quat.Identity);
            var horn = SceneBody.Box("horn", new Vec3(0.004, 0.016, 0.0016), 0.0004, new Vec3(0, 0, 0.03));
            var knuckle = SceneBody.Box("knuckle", new Vec3(0.005, 0.006, 0.006), 0.0025, new Vec3(0.06, 0.035, 0.03));
            foreach (var b in new[] { chassis, horn, knuckle }) scene.AddBody(b);
            var servo = scene.AddJoint(JointKind.Hinge, chassis, horn, new Vec3(0, 0, 0.03), Vec3.UnitZ, "servo");
            servo.Drive = JointDrive.Position;
            servo.Stiffness = 2;
            servo.Damping = 0.005;
            servo.MaxTorque = 0.18;
            var steer = scene.AddJoint(JointKind.Hinge, chassis, knuckle, new Vec3(0.06, 0.035, 0.03), Vec3.UnitZ, "steer");
            scene.AddCoupling(servo, steer, 1);
            steer.MotorTorque = -0.001;   // the tyre's pull back toward straight
            double lag = 0;
            foreach (double target in new[] { 0.45, -0.4 })
            {
                servo.TargetAngle = target;
                for (int i = 0; i < 500; i++)
                {
                    scene.Step(1e-3);
                    if (i >= 200) lag = Math.Max(lag, Math.Abs(steer.Angle - servo.Angle));
                }
            }

            _out.WriteLine($"horn {servo.Angle * 180 / Math.PI:F2}°, knuckle {steer.Angle * 180 / Math.PI:F2}°, at most {lag * 180 / Math.PI:F4}° apart once still");
            Assert.InRange(servo.Angle, -0.41, -0.39);
            Assert.True(lag < 0.01 * Math.PI / 180, $"{lag * 180 / Math.PI:F3}°");
        }
    }
}
