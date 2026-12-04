using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [phys] [d2-1] Joined bodies of very different masses (YOL_HARITASI d20-13): a weight hanging from two 10 g steel links
    /// on hinges, 1 to 100 000 times their mass. Solved one joint after the other, a joint's give was the soft step's, the
    /// light link's effective mass × ω², and grew with the weight: 0.9 mm at rest at 100:1, 8.8 mm at 1000:1 (15 mm as it
    /// took the weight), and 17 000:1 broke the solver. Solved as one system (Mechanics/PhysicsScene.JointChains.cs), each
    /// joint is as stiff as the chain it holds back: they open the same few micrometres at every ratio.
    /// </summary>
    public class MassRatioChainTests
    {
        private readonly ITestOutputHelper _out;

        public MassRatioChainTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneBody Weight, SceneJoint[] Joints) Hang(double ratio)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            double light = 0.01, l = 0.05;
            Vec3 Below(double d) => new Vec3(0, 0, 1 - d);
            var size = new Vec3(0.01, 0.01, l);
            var l1 = s.AddBody(SceneBody.Box("l1", size, light, Below(l / 2), "steel"));
            var l2 = s.AddBody(SceneBody.Box("l2", size, light, Below(1.5 * l), "steel"));
            var w = s.AddBody(SceneBody.Box("w", new Vec3(0.05, 0.05, 0.05), light * ratio, Below(2 * l + 0.025), "steel"));
            var joints = new[]
            {
                s.AddJoint(JointKind.Hinge, l1, null, Below(0), Vec3.UnitY, "j1"),
                s.AddJoint(JointKind.Hinge, l2, l1, Below(l), Vec3.UnitY, "j2"),
                s.AddJoint(JointKind.Hinge, w, l2, Below(2 * l), Vec3.UnitY, "j3")
            };
            return (s, w, joints);
        }

        private static double Opening(SceneJoint[] joints)
        {
            double now = 0;
            foreach (var j in joints)
            {
                var pa = j.A.ToWorld(j.LocalAnchorA);
                var pb = j.B != null ? j.B.ToWorld(j.LocalAnchorB) : j.LocalAnchorB;
                now = Math.Max(now, (pa - pb).Length);
            }

            return now;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(100)]
        [InlineData(1000)]
        [InlineData(17000)]
        [InlineData(100000)]
        public void AWeightHangsFromLightLinksAndTheJointsHold(double ratio)
        {
            var (s, w, joints) = Hang(ratio);
            double worst = 0, now = 0;
            for (int i = 0; i < 2000; i++)
            {
                s.Step(1e-3);
                now = Opening(joints);
                worst = Math.Max(worst, now);
            }

            _out.WriteLine($"{ratio}:1 — the joints open {now * 1000:F4} mm at rest, at most {worst * 1000:F4} mm; the weight at {(1 - w.Position.Z) * 1000:F2} mm below the pivot (rigid: 125.00); {s.JointChains} chain");
            Assert.True(double.IsFinite(worst) && double.IsFinite(w.Position.Z));
            ValidationRecord.Gather("mech.chain-rest", ratio, 5, now, r =>   // [d21-1b] every ratio: the largest opening at rest
                ValidationRecord.Cells("mech.chain-rest", ValidationRecord.Cell.Of("0"),
                    ValidationRecord.Text("her oranda en çok {0} mm", "at most {0} mm at every ratio", ValidationRecord.Num(r.Max() * 1000, "0.0000")),
                    ValidationRecord.Text("+{0} mm", "+{0} mm", ValidationRecord.Num(r.Max() * 1000, "0.0000")), ValidationRecord.Cell.Of("—")));
            Assert.Equal(1, s.JointChains);   // the three hinges, one system
            Assert.True(now < 0.01e-3, "at rest the joints open under 0.01 mm, whatever the weight");
            Assert.True(worst < 0.02e-3, "taking the weight they open under 0.02 mm");
            Assert.InRange((1 - w.Position.Z) * 1000, 124.98, 125.02);
            _out.WriteLine($"  the weight moves at {w.Velocity.Length * 1000:F3} mm/s");
            Assert.InRange(w.Velocity.Length, 0, 0.01);   // it hangs still
        }

        /// <summary>
        /// [d2-1] A closed loop: a 10 kg bar carried on two 10 g cranks as a parallelogram (a lifting linkage, a delta robot's
        /// arm). Its hinges hold some directions twice, so its system is singular; the factor leaves out each row the others
        /// already hold. It swings as one system: the hinges open micrometres, the bar stays level (a parallelogram's coupler
        /// does not turn) and the energy keeps. One by one, the light cranks gave millimetres.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AHeavyBarOnTwoLightCranksSwingsAsAParallelogram(bool chained)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            if (!chained) s.JointChainsFrom = int.MaxValue;
            double l = 0.1, gap = 0.2;
            var crank = new Vec3(0.01, 0.01, l);
            var turn = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 4);   // let go 45° out
            Vec3 Out(Vec3 top, double down) => top + turn.Rotate(new Vec3(0, 0, -down));
            var a = new Vec3(0, 0, 1);
            var b = new Vec3(gap, 0, 1);
            var c1 = s.AddBody(SceneBody.Box("c1", crank, 0.01, Out(a, l / 2), "steel"));
            var c2 = s.AddBody(SceneBody.Box("c2", crank, 0.01, Out(b, l / 2), "steel"));
            c1.Orientation = c2.Orientation = turn;
            var bar = s.AddBody(SceneBody.Box("bar", new Vec3(gap, 0.02, 0.02), 10, (Out(a, l) + Out(b, l)) / 2, "steel"));
            var joints = new[]
            {
                s.AddJoint(JointKind.Hinge, c1, null, a, Vec3.UnitY, "a"),
                s.AddJoint(JointKind.Hinge, c2, null, b, Vec3.UnitY, "b"),
                s.AddJoint(JointKind.Hinge, bar, c1, Out(a, l), Vec3.UnitY, "c"),
                s.AddJoint(JointKind.Hinge, bar, c2, Out(b, l), Vec3.UnitY, "d")
            };
            double Energy() => s.Bodies.Sum(x => 0.5 * x.Mass * x.Velocity.LengthSquared + x.Mass * 9.81 * x.Position.Z);
            double start = Energy(), worst = 0, tilt = 0;
            for (int i = 0; i < 2000; i++)
            {
                s.Step(1e-3);
                worst = Math.Max(worst, Opening(joints));
                tilt = Math.Max(tilt, Math.Abs(bar.Orientation.Rotate(Vec3.UnitX).Z));
            }

            double drift = (Energy() - start) / (bar.Mass * 9.81 * l * (1 - Math.Cos(Math.PI / 4)));
            _out.WriteLine($"parallelogram {(chained ? "as one system" : "one by one")}: {s.JointChains} chain, hinges open at most {worst * 1000:F4} mm, the bar tilts {Math.Asin(Math.Min(1, tilt)) * 180 / Math.PI:F4}°, energy {drift * 100:F3} %");
            double tiltDeg = Math.Asin(Math.Min(1, tilt)) * 180 / Math.PI;
            ValidationRecord.Gather("mech.parallelogram", chained ? 0 : 1, 2, (W: worst, T: tiltDeg, D: drift), r =>   // [d21-1b] as one system, then one by one
                ValidationRecord.Cells("mech.parallelogram", ValidationRecord.Cell.Of("0 / 0 / 0"),
                    ValidationRecord.Text("{0} mm / {1}° / {2} (tek tek: {3} mm / {4})", "{0} mm / {1}° / {2} (one by one: {3} mm / {4})",
                        ValidationRecord.Num(r[0].W * 1000, "0.0000"), ValidationRecord.Num(r[0].T, "0.0000"), ValidationRecord.Pct(r[0].D * 100, "+0.00"),
                        ValidationRecord.Num(r[1].W * 1000, "0.0"), ValidationRecord.Pct(r[1].D * 100, "+0")),
                    ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell(r[0].D * 100, "+0.00", "", percentFirst: true)));
            Assert.True(double.IsFinite(worst));
            if (!chained)
            {
                Assert.True(worst > 0.5e-3, "one by one, the light cranks gave under the bar");
                return;
            }

            Assert.Equal(1, s.JointChains);
            Assert.True(worst < 0.05e-3);
            Assert.True(tilt < Math.Sin(0.01 * Math.PI / 180), "the coupler stays level");
            Assert.InRange(drift, -0.01, 0.001);
        }

        /// <summary>
        /// [d2-1] Swinging, the chain keeps its links' lengths and its energy: the 1000:1 weight let go 60° out swings as a
        /// pendulum of its links' length, its hinges holding to 0.03 mm while they carry its swing, and after two seconds it
        /// has lost 0.26 % of its swing's energy (the soft step's own damping). Solved one joint after the other, the light
        /// links gave 18 mm and the swing lost 82 % of its energy.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ASwingingHeavyWeightKeepsItsLinksAndItsEnergy(bool chained)
        {
            var (s, w, joints) = Hang(1000);
            if (!chained) s.JointChainsFrom = int.MaxValue;
            // turned 60° about the top pivot, every link with it
            var pivot = new Vec3(0, 0, 1);
            var turn = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 3);
            foreach (var b in s.Bodies)
            {
                b.Position = pivot + turn.Rotate(b.Position - pivot);
                b.Orientation = turn * b.Orientation;
            }

            double Energy()
            {
                double e = 0;
                foreach (var b in s.Bodies)
                    e += 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * b.AngularVelocity.Dot(b.InverseInertiaWorld().Inverse() * b.AngularVelocity) + b.Mass * 9.81 * b.Position.Z;
                return e;
            }

            double start = Energy(), worst = 0;
            for (int i = 0; i < 2000; i++)
            {
                s.Step(1e-3);
                worst = Math.Max(worst, Opening(joints));
            }

            double drift = (Energy() - start) / (w.Mass * 9.81 * 0.125 * (1 - Math.Cos(Math.PI / 3)));
            _out.WriteLine($"swinging 1000:1 {(chained ? "as one system" : "one by one")}: the joints open at most {worst * 1000:F4} mm; energy {drift * 100:F3} % of the swing's");
            ValidationRecord.Gather("mech.chain-swing", chained ? 0 : 1, 2, (W: worst, D: drift), r =>   // [d21-1b] as one system, then one by one
                ValidationRecord.Cells("mech.chain-swing", ValidationRecord.Cell.Of("0 / 0"),
                    ValidationRecord.Text("{0} mm / {1} (tek tek: {2} mm / {3})", "{0} mm / {1} (one by one: {2} mm / {3})",
                        ValidationRecord.Num(r[0].W * 1000, "0.000"), ValidationRecord.Pct(r[0].D * 100, "+0.00"), ValidationRecord.Num(r[1].W * 1000, "0"), ValidationRecord.Pct(r[1].D * 100, "+0")),
                    ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell(r[0].D * 100, "+0.00", "", percentFirst: true)));
            if (!chained)
            {
                Assert.True(worst > 5e-3, "one by one, the light links gave under the swinging weight");   // 18 mm, 82 % of its energy gone
                return;
            }

            Assert.True(worst < 0.05e-3);
            Assert.InRange(drift, -0.005, 0.001);
        }
    }
}
