using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [phys] Conservation over minutes, not seconds: what a long run of a jointed, a free and a resting system must keep.
    /// A solver that leaks or makes a little energy each step shows it only after tens of thousands of steps.
    /// </summary>
    public class LongRunConservationTests
    {
        private readonly ITestOutputHelper _out;

        public LongRunConservationTests(ITestOutputHelper output) => _out = output;

        private static SceneBody Free(SceneBody b)
        {
            b.LinearDrag = 0;
            b.AngularDrag = 0;
            b.DragArea = Vec3.Zero;
            return b;
        }

        private static Vec3 AngularMomentum(params SceneBody[] bodies)
        {
            var l = Vec3.Zero;
            foreach (var b in bodies)
                l += Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) * b.AngularVelocity + b.Position.Cross(b.Velocity * b.Mass);
            return l;
        }

        private static double Kinetic(params SceneBody[] bodies)
        {
            double e = 0;
            foreach (var b in bodies)
            {
                var w = b.AngularVelocity;
                e += 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * w.Dot(Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) * w);
            }

            return e;
        }

        [Fact]
        public void AFreeBodySpinningAboutItsMajorAxisKeepsItsSpinForTwoMinutes()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var b = s.AddBody(Free(SceneBody.Box("b", new Vec3(0.3, 0.2, 0.1), 1.5)));
            b.AngularVelocity = new Vec3(0.05, 0.05, 8);   // about the major (z) axis, a little off: stable
            var l0 = AngularMomentum(b);
            double e0 = Kinetic(b);
            for (int i = 0; i < 120000; i++) s.Step(1e-3);
            var l1 = AngularMomentum(b);
            double e1 = Kinetic(b), turned = Math.Acos(Math.Clamp(l0.Normalized().Dot(l1.Normalized()), -1, 1)) * 180 / Math.PI;
            _out.WriteLine($"120 s: |L| {(l1.Length / l0.Length - 1) * 100:+0.000;-0.000} %, turned {turned:F4}°, E {(e1 / e0 - 1) * 100:+0.000;-0.000} %");
            ValidationRecord.Cells("mech.major-axis", ValidationRecord.Cell.Of("korunur", "conserved"),   // [d21-1b]
                ValidationRecord.Text("{0} % / {1} %", "{0} % / {1} %", ValidationRecord.Num((l1.Length / l0.Length - 1) * 100, "+0.000"), ValidationRecord.Num((e1 / e0 - 1) * 100, "+0.000")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(l1.Length / l0.Length, 0.995, 1.005);
            Assert.True(turned < 0.5);
            Assert.InRange(e1 / e0, 0.99, 1.01);
        }

        [Fact]
        public void TwoHingedBodiesTumblingInSpaceKeepTheirMomentaForAMinute()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var a = s.AddBody(Free(SceneBody.Box("a", new Vec3(0.2, 0.04, 0.04), 1.0, new Vec3(-0.1, 0, 0))));
            var c = s.AddBody(Free(SceneBody.Box("c", new Vec3(0.2, 0.04, 0.04), 0.5, new Vec3(0.1, 0, 0))));
            s.AddJoint(JointKind.Hinge, c, a, Vec3.Zero, Vec3.UnitZ, "hinge");
            a.Velocity = new Vec3(0, 0.4, 0.1);
            a.AngularVelocity = new Vec3(0.3, -0.2, 2);
            c.AngularVelocity = new Vec3(0.3, -0.2, -3);   // turning against each other about the hinge only
            // the hinge's two ends moving together (else its first impulse is a perfectly inelastic knock, a real loss)
            c.Velocity = a.Velocity + a.AngularVelocity.Cross(new Vec3(0.1, 0, 0)) - c.AngularVelocity.Cross(new Vec3(-0.1, 0, 0));
            var p0 = a.Velocity * a.Mass + c.Velocity * c.Mass;
            var l0 = AngularMomentum(a, c);
            double e0 = Kinetic(a, c);
            double worstE = 0;
            for (int i = 0; i < 60000; i++)
            {
                s.Step(1e-3);
                if (i % 1000 == 999) worstE = Math.Max(worstE, Kinetic(a, c) / e0);
            }

            var p1 = a.Velocity * a.Mass + c.Velocity * c.Mass;
            var l1 = AngularMomentum(a, c);
            double e1 = Kinetic(a, c);
            _out.WriteLine($"60 s: p off {(p1 - p0).Length:E2} of {p0.Length:F4}; L {(l1 - l0).Length / l0.Length * 100:F3} % off; E {(e1 / e0 - 1) * 100:+0.00;-0.00} %, at most {(worstE - 1) * 100:+0.00;-0.00} %");
            ValidationRecord.Cells("mech.hinged-pair", ValidationRecord.Cell.Of("korunur", "conserved"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} % / {2} %", "{0} / {1} % / {2} %", ValidationRecord.Sci((p1 - p0).Length), ValidationRecord.Num((l1 - l0).Length / l0.Length * 100, "0.0"),
                    ValidationRecord.Num((e1 / e0 - 1) * 100, "+0.00")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True((p1 - p0).Length < 1e-6 * p0.Length, "momentum");
            Assert.True((l1 - l0).Length < 0.03 * l0.Length, "angular momentum (1.5 % in a minute)");
            Assert.True(worstE < 1.005, "no energy made");
            Assert.True(e1 > 0.99 * e0, "and little lost (0.5 % in a minute)");
        }

        /// <summary>
        /// A frictionless double pendulum released level swings chaotically for a minute at a 1 ms step and keeps its swing
        /// energy to 0.2 %. With the anchors' arms from the substep's start in the relaxation it lost 87 %; with the joints'
        /// points aimed along the tangent instead of where the anchors' arcs take them (f-eklem-sonum), 8 %.
        /// </summary>
        [Fact]
        public void ADoublePendulumReleasedLevelKeepsItsEnergyForAMinute()
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            double len = 0.2, t = 0.01;
            var upper = s.AddBody(Free(SceneBody.Box("upper", new Vec3(len, t, t), 0.2, new Vec3(len / 2, 0, 1.0))));
            var lower = s.AddBody(Free(SceneBody.Box("lower", new Vec3(len, t, t), 0.2, new Vec3(1.5 * len, 0, 1.0))));
            s.AddJoint(JointKind.Hinge, upper, null, new Vec3(0, 0, 1.0), Vec3.UnitY, "shoulder");
            s.AddJoint(JointKind.Hinge, lower, upper, new Vec3(len, 0, 1.0), Vec3.UnitY, "elbow");
            double E() => s.KineticEnergy() + s.PotentialEnergy();
            double e0 = E(), drop = 0.2 * 9.81 * (len / 2 + 1.5 * len), worstUp = 0, worstDown = 0;   // what it has to swing with: both halves falling from level
            for (int i = 0; i < 60000; i++)
            {
                s.Step(1e-3);
                if (i % 100 != 99) continue;
                double d = (E() - e0) / drop;
                worstUp = Math.Max(worstUp, d);
                worstDown = Math.Min(worstDown, d);
            }

            _out.WriteLine($"60 s chaotic: energy at most {worstUp * 100:+0.00} %, at least {worstDown * 100:+0.00;-0.00} % of its swing energy; ends {(E() - e0) / drop * 100:+0.00;-0.00} %");
            ValidationRecord.Cells("mech.double-pendulum", ValidationRecord.Cell.Of("korunur", "conserved"),   // [d21-1b]
                ValidationRecord.Text("en çok {0} %, en az {1} % (salınım enerjisinin)", "at most {0} %, at least {1} % (of its swing energy)",
                    ValidationRecord.Num(worstUp * 100, "+0.00"), ValidationRecord.Num(worstDown * 100, "+0.00")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(worstUp < 0.01, "no energy made");
            Assert.True(worstDown > -0.02, "and little lost (0.17 % at most on Windows)");
        }

        [Fact]
        public void BoxesAtRestStayAtRestForTwoMinutes()
        {
            var s = new PhysicsScene { AirDensity = 0 };
            var flat = s.AddBody(SceneBody.Box("flat", new Vec3(0.1, 0.06, 0.04), 0.3, new Vec3(0, 0, 0.02), "steel"));
            // on a 15° rubber slope, under its friction angle (rubber on steel μs ≈ 1)
            double slope = 15 * Math.PI / 180;
            var tilt = Quat.FromAxisAngle(Vec3.UnitY, slope);
            var ramp = s.AddBody(SceneBody.Box("ramp", new Vec3(0.6, 0.3, 0.02), 1, new Vec3(1, 0, 0.2), "rubber"));
            ramp.IsStatic = true;
            ramp.Orientation = tilt;
            var onRamp = s.AddBody(SceneBody.Box("on", new Vec3(0.08, 0.06, 0.04), 0.3, new Vec3(1, 0, 0.2) + tilt.Rotate(new Vec3(0, 0, 0.03)), "steel"));
            onRamp.Orientation = tilt;
            for (int i = 0; i < 2000; i++) s.Step(1e-3);   // settle
            var f0 = flat.Position;
            var r0 = onRamp.Position;
            double fastest = 0;
            for (int i = 0; i < 120000; i++)
            {
                s.Step(1e-3);
                if (i % 100 == 99) fastest = Math.Max(fastest, Math.Max(flat.Velocity.Length, onRamp.Velocity.Length));
            }

            _out.WriteLine($"120 s: the box on the floor moved {(flat.Position - f0).Length * 1e6:F1} µm, on the slope {(onRamp.Position - r0).Length * 1e6:F1} µm; fastest {fastest * 1000:F3} mm/s");
            ValidationRecord.Cells("mech.boxes-rest", ValidationRecord.Cell.Of("0"),   // [d21-1b]
                ValidationRecord.Text("{0} µm / {1} mm/s", "{0} µm / {1} mm/s", ValidationRecord.Num(Math.Max((flat.Position - f0).Length, (onRamp.Position - r0).Length) * 1e6, "0.0"),
                    ValidationRecord.Num(fastest * 1000, "0.000")),
                ValidationRecord.Cell.Of("0"), ValidationRecord.Cell.Of("—"));
            Assert.True((flat.Position - f0).Length < 1e-4, "no drift on the floor");
            Assert.True((onRamp.Position - r0).Length < 1e-3, "no creep down the slope under its friction angle");
            Assert.True(fastest < 0.01, "no jitter");
        }
    }
}
