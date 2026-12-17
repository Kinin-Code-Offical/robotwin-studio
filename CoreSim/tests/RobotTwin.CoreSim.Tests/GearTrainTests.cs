using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [couple] A hundred gears in one train (YOL_HARITASI d20-7): each meshes with the next, 20 teeth with 40 and 40 with
    /// 20 in turn, so the speed halves and doubles along it and the last gear turns at the first's speed times the
    /// product of the 99 ratios. Its load reaches the motor through every mesh: with each one 98 % efficient the motor
    /// pays 1/0.98⁹⁹ (7.4 times) the load's torque, and the train runs steady. The meshes are solved as one chain: one
    /// by one, each gave under the load as a spring as stiff as its own gear (the soft step's m·ω²), and over two seconds
    /// the last gear fell 12 % of its turn behind the first's (0.2 % now, from the start's jolt).
    /// </summary>
    public class GearTrainTests
    {
        private readonly ITestOutputHelper _out;

        public GearTrainTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, List<SceneJoint> Shafts, List<SceneCoupling> Meshes, double Product) Train(int count, double efficiency)
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            var shafts = new List<SceneJoint>();
            var meshes = new List<SceneCoupling>();
            double product = 1;
            for (int i = 0; i < count; i++)
            {
                // 1 mm module, 20 or 40 teeth: Ø20 or Ø40 mm, 8 mm wide steel
                double r = i % 2 == 0 ? 0.01 : 0.02;
                var p = new Vec3(0.032 * i, 0, 0.5);   // 30 mm between centres, and 2 mm so the blanks do not touch
                var gear = scene.AddBody(SceneBody.Cylinder($"g{i}", r, 0.004, 7850 * Math.PI * r * r * 0.008, p, "steel"));
                var shaft = scene.AddJoint(JointKind.Hinge, gear, null, p, Vec3.UnitZ, $"s{i}");
                shafts.Add(shaft);
                if (i > 0)
                {
                    double ratio = -(i % 2 == 1 ? 0.5 : 2.0);   // a 20-tooth gear drives a 40 at half speed, a 40 a 20 at double
                    var mesh = scene.AddCoupling(shafts[i - 1], shaft, ratio, $"m{i}");
                    mesh.Efficiency = efficiency;
                    meshes.Add(mesh);
                    product *= ratio;
                }
            }

            var motor = shafts[0];
            motor.Drive = JointDrive.Velocity;
            motor.TargetSpeed = 20;
            motor.MaxTorque = 50;
            return (scene, shafts, meshes, product);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(10)]
        [InlineData(100)]
        public void AGearTrainTurnsAtItsRatioAndPassesTheLoadBackAtItsEfficiency(int count)
        {
            const double eta = 0.98, load = 0.05;   // N·m at the last gear's 10 rad/s, viscous
            var (scene, shafts, meshes, product) = Train(count, eta);
            var last = shafts[^1];
            double theta0 = shafts[0].Angle, thetaN = last.Angle;
            var speeds = new List<double>();
            var torques = new List<double>();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 2000; i++)
            {
                // the load resists the last gear's turning
                last.MotorTorque = -load * last.Speed / 10;   // viscous: the load at the 10 rad/s it runs at
                scene.Step(1e-3);
                if (i >= 1000)
                {
                    speeds.Add(last.Speed);
                    torques.Add(shafts[0].DriveTorque);
                }
            }

            double ms = watch.Elapsed.TotalMilliseconds / 2000;
            double ratio = speeds.Average() / shafts[0].Speed, swing = (speeds.Max() - speeds.Min()) / Math.Abs(speeds.Average());
            double slip = Math.Abs(product * (shafts[0].Angle - theta0) - (last.Angle - thetaN)) / Math.Abs(last.Angle - thetaN);
            double ideal = load * Math.Abs(product), expected = ideal / Math.Pow(eta, count - 1), torque = torques.Average();
            double worstMesh = meshes.Max(m => Math.Abs(m.Ratio * m.A.Speed - m.B.Speed) / Math.Max(1e-9, Math.Abs(m.B.Speed)));
            _out.WriteLine($"{count} gears: product of ratios {product}, last/first speed {ratio:F5}; speed swing {swing * 100:F3} %, the teeth slip {slip * 100:F4} % of the turn; worst mesh off its ratio {worstMesh * 100:F4} %");
            _out.WriteLine($"motor torque {torque * 1000:F3} mN·m: ideal {ideal * 1000:F3}, through {count - 1} meshes at {eta} {expected * 1000:F3} ({torque / expected:F4} × that); {ms:F3} ms a step");
            if (count == 100)   // [d21-1b]
                ValidationRecord.Cells("mech.gear-train", ValidationRecord.Cell.Of("1; 1; 0"),
                    ValidationRecord.Text("{0}; {1}; turunun %{2}'i", "{0}; {1}; {2} % of its turn", ValidationRecord.Num(ratio / product, "0.0000"), ValidationRecord.Num(torque / expected, "0.0000"),
                        ValidationRecord.Num(slip * 100, "0.00")),
                    ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("≈0; ≈0"));
            Assert.InRange(ratio / product, 0.9999, 1.0001);
            Assert.True(swing < 1e-3, "the train runs steady");
            Assert.True(slip < 1e-5, "the teeth do not slip: a rigid mesh holds its ratio in angle too");
            Assert.InRange(torque / expected, 0.99, 1.01);
            Assert.Equal(count > 2 ? 1 : 0, scene.CouplingChains);   // a single mesh is solved on its own
        }

        /// <summary>
        /// [bag-yonu] The rule a coupling's direction follows, on shafts that cross (a propeller shaft along x driving a
        /// wheel about y, as a bevel pair does): each joint's positive turn is right-handed about its own axis, a gear pair
        /// turns the driven joint the negative way of its axis while the driving one turns the positive way of its own,
        /// and "the other way round" turns it the positive way. The app draws these two turns as arrows round the shafts.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AGearBetweenCrossedShaftsTurnsEachAboutItsOwnAxis(bool reverse)
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            var a = new Vec3(0, 0, 0.5);
            var b = new Vec3(0.05, 0, 0.5);
            var shaftBody = scene.AddBody(SceneBody.Cylinder("shaft", 0.002, 0.03, 0.004, a, "steel"));
            var wheelBody = scene.AddBody(SceneBody.Cylinder("wheel", 0.016, 0.006, 0.006, b, "rubber"));
            var shaft = scene.AddJoint(JointKind.Hinge, shaftBody, null, a, Vec3.UnitX, "shaft");
            var wheel = scene.AddJoint(JointKind.Hinge, wheelBody, null, b, Vec3.UnitY, "wheel");
            var mesh = new RobotTwin.CoreSim.Sandbox.WorldCoupling { Kind = RobotTwin.CoreSim.Sandbox.WorldCoupling.Gear, SizeA = 20, SizeB = 20, Reverse = reverse };
            double ratio = mesh.Ratio(RobotTwin.CoreSim.Sandbox.WorldJointKind.Hinge, RobotTwin.CoreSim.Sandbox.WorldJointKind.Hinge)!.Value;
            scene.AddCoupling(shaft, wheel, ratio, "mesh");
            shaft.Drive = JointDrive.Velocity;
            shaft.TargetSpeed = 10;
            shaft.MaxTorque = 1;
            for (int i = 0; i < 500; i++) scene.Step(1e-3);

            double aboutX = shaftBody.AngularVelocity.Dot(Vec3.UnitX), aboutY = wheelBody.AngularVelocity.Dot(Vec3.UnitY);
            _out.WriteLine($"reverse {reverse}: ratio {ratio:+0;-0}; the shaft turns {aboutX:F3} rad/s about +x, the wheel {aboutY:F3} rad/s about +y");
            Assert.Equal(reverse ? 1 : -1, ratio);
            Assert.InRange(aboutX, 9.99, 10.01);                 // the driving joint's positive turn: right-handed about its own axis
            Assert.InRange(aboutY * ratio, 9.99, 10.01);         // the driven one's: the ratio's sign about ITS own axis
            Assert.InRange(shaft.Speed, 9.99, 10.01);
            Assert.InRange(wheel.Speed * ratio, 9.99, 10.01);
        }
    }
}
