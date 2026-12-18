using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lab-mekanizma] Open differentials of random sizes on a bench: a carrier turned by a motor at a steady speed, a pinion turning on
    /// a pin across it, and two side gears (the wheels) meshing with the pinion, each held back by its own brake. Judged by what a
    /// differential is: the wheels turn at twice the carrier's speed between them, ωL + ωR = 2ωc, at every step; the pinion passes the
    /// same torque to both, so the wheels' speeds part at (T_R − T_L) / (I_L + I_R + I_p/r²) and the motor gives T_L + T_R + (I_L − I_R)·α_L;
    /// and the motor's work is the brakes' and what the parts hold.
    /// </summary>
    public class RandomLabDifferentialTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabDifferentialTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ADifferentialSplitsItsTorqueAndKeepsItsSpeeds()
        {
            double worstSum = 0, worstSplit = 0, worstMotor = 0, worstBook = 0;
            for (int seed = 0; seed < 12; seed++)
            {
                var rng = new Random((int)(((uint)seed + 1) * 2654435761u >> 1));   // (seeds spread: near ones gave near first numbers)
                double In(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0, HoldJoints = rng.NextDouble() < 0.5 };
                var carrier = SceneBody.Box("carrier", new Vec3(0.04, 0.06, 0.06), In(0.05, 0.3), Vec3.Zero);
                var left = SceneBody.Cylinder("left", In(0.02, 0.06), 0.01, In(0.05, 0.4), new Vec3(-0.06, 0, 0));
                var right = SceneBody.Cylinder("right", In(0.02, 0.06), 0.01, In(0.05, 0.4), new Vec3(0.06, 0, 0));
                var pinion = SceneBody.Cylinder("pinion", 0.008, 0.006, In(0.002, 0.02), new Vec3(0, 0, 0.02));
                foreach (var b in new[] { carrier, left, right, pinion })
                {
                    b.LinearDrag = b.AngularDrag = 0;
                    s.AddBody(b);
                }

                foreach (var (a, b) in new[] { (carrier, left), (carrier, right), (carrier, pinion), (left, right), (left, pinion), (right, pinion) }) s.NoCollide.Add((a, b));
                var drive = s.AddJoint(JointKind.Hinge, carrier, null, Vec3.Zero, Vec3.UnitX, "carrier");
                var axleL = s.AddJoint(JointKind.Hinge, carrier, left, left.Position, Vec3.UnitX, "left");
                var axleR = s.AddJoint(JointKind.Hinge, carrier, right, right.Position, Vec3.UnitX, "right");
                var pin = s.AddJoint(JointKind.Hinge, carrier, pinion, pinion.Position, Vec3.UnitZ, "pin");
                // the pinion's teeth over a side gear's: each side gear turns against the carrier as ±r × the pinion on its pin
                double r = new[] { 0.5, 0.625, 0.8 }[rng.Next(3)];
                s.AddCoupling(pin, axleL, r);
                s.AddCoupling(pin, axleR, -r);
                double speed = In(5, 30), brakeL = In(0, 0.05), brakeR = In(0, 0.05);
                drive.Drive = JointDrive.Velocity;
                drive.TargetSpeed = speed;
                drive.MaxTorque = 50;
                // the wheels' and the pinion's turning inertia about their own axes, as the scene has them
                double iL = AxisInertia(left, Vec3.UnitX), iR = AxisInertia(right, Vec3.UnitX), iP = AxisInertia(pinion, Vec3.UnitZ);
                double Turn(SceneBody b) => b.AngularVelocity.Dot(Vec3.UnitX);
                double sum = 0, wL0 = 0, torque = 0, work = 0, braked = 0;
                int samples = 0;
                double e0 = 0;
                for (int k = 0; k < 1500; k++)
                {
                    left.AddTorque(Vec3.UnitX * -brakeL);
                    right.AddTorque(Vec3.UnitX * -brakeR);
                    double aL = Turn(left), aR = Turn(right);
                    s.Step(1e-3);
                    double wL = Turn(left), wR = Turn(right), wc = Turn(carrier);
                    // the brakes' work over the step: their torque × the turn (the mean of the speeds, as the step goes)
                    if (k >= 500)
                    {
                        braked += -(brakeL * (aL + wL) + brakeR * (aR + wR)) / 2 * 1e-3;
                        work += drive.TakeDriveWork();
                        torque += drive.DriveTorque;
                        samples++;
                    }
                    else drive.TakeDriveWork();

                    if (k >= 500) sum = Math.Max(sum, Math.Abs(wL + wR - 2 * wc) / Math.Max(1e-9, Math.Abs(wc)));
                    if (k == 499)
                    {
                        wL0 = wL;
                        e0 = s.KineticEnergy();
                    }
                }

                double alpha = (Turn(left) - wL0) / 1.0, closed = (brakeR - brakeL) / (iL + iR + iP / (r * r));
                double motor = torque / samples, closedMotor = brakeL + brakeR + (iL - iR) * closed;
                double stored = s.KineticEnergy() - e0, book = (work + braked - stored) / Math.Max(1e-9, Math.Abs(work));
                _out.WriteLine($"seed {seed}: r {r}, carrier {speed:F1} rad/s, brakes {brakeL * 1000:F1}/{brakeR * 1000:F1} mN·m, inertias {iL * 1e6:F1}/{iR * 1e6:F1}/{iP * 1e9:F1}e-9; wheels' sum off 2ωc by {sum:E1}; α_L {alpha:F4} rad/s² (closed form {closed:F4}); motor {motor * 1000:F3} mN·m ({closedMotor * 1000:F3}); books open {book:P3} (held {s.HoldJoints})");
                worstSum = Math.Max(worstSum, sum);
                worstSplit = Math.Max(worstSplit, Math.Abs(alpha - closed) / Math.Max(Math.Abs(closed), 0.05));
                worstMotor = Math.Max(worstMotor, Math.Abs(motor - closedMotor) / Math.Max(closedMotor, 1e-3));
                worstBook = Math.Max(worstBook, Math.Abs(book));
            }

            _out.WriteLine($"sum {worstSum:E1}; split {worstSplit:P2}; motor {worstMotor:P2}; books {worstBook:P3}");
            Assert.True(worstSum < 1e-4, $"{worstSum:E1}");
            Assert.True(worstSplit < 0.02, $"{worstSplit:P2}");
            Assert.True(worstMotor < 0.02, $"{worstMotor:P2}");
            Assert.True(worstBook < 0.01, $"{worstBook:P3}");
        }

        /// <summary>A body's moment of inertia about an axis through its centre (world frame).</summary>
        private static double AxisInertia(SceneBody b, Vec3 axis)
        {
            return axis.Dot(b.InverseInertiaWorld().Inverse() * axis);
        }
    }
}
