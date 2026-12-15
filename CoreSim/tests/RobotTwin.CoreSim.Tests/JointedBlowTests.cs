using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [birlikte-sekme] A part on a hinge takes a blow with its hinge: it leaves as fast as its material lets it, e times the speed it
    /// met at, the hinge stays closed, and the energy gone is in the faces that met. It was thrown back as a free part first and
    /// held by its hinge a substep later, which left a steel bar 0.64 of its speed where e is 0.92.
    /// </summary>
    public class JointedBlowTests
    {
        private readonly ITestOutputHelper _out;

        public JointedBlowTests(ITestOutputHelper output) => _out = output;

        private static SceneBody Free(PhysicsScene s, SceneBody b)
        {
            b.LinearDrag = b.AngularDrag = 0;
            b.DragArea = Vec3.Zero;
            return s.AddBody(b);
        }

        private static PhysicsScene Space() => new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero, ContactHeatShare = (_, _) => 0.5 };

        [Theory]
        [InlineData("steel", 2)]
        [InlineData("steel", 10)]
        [InlineData("wood", 10)]
        [InlineData("rubber", 10)]
        public void AHingedBarBouncesByItsMaterial(string material, double speed)
        {
            var s = Space();
            var bar = Free(s, SceneBody.Box("bar", new Vec3(0.1, 0.01, 0.01), 0.05, new Vec3(0.05, 0, 0), material));
            var hinge = s.AddJoint(JointKind.Hinge, bar, null, Vec3.Zero, Vec3.UnitY, "axle");
            bar.AngularVelocity = new Vec3(0, speed, 0);   // its far end goes down, onto the block
            bar.Velocity = new Vec3(0, 0, -speed * 0.05);
            var block = SceneBody.Box("block", new Vec3(0.02, 0.02, 0.02), 0.5, new Vec3(0.09, 0, -0.018), material);
            block.IsStatic = true;
            Free(s, block);
            double e = Materials.Pair(bar.MaterialIndex, block.MaterialIndex).Restitution, start = s.KineticEnergy(), open = 0;
            for (int i = 0; i < 60; i++)
            {
                s.Step(1e-3);
                open = Math.Max(open, PhysicsScene.JointDrift(hinge));
            }

            double left = -bar.AngularVelocity.Y / speed, lost = start - s.KineticEnergy();
            _out.WriteLine($"{material} at {speed} rad/s: leaves at {left:F3} of it (e {e:F2}), the hinge open by {open * 1e6:F2} µm; {lost * 1e6:F1} µJ gone, {s.ContactHeatTotal * 1e6:F1} µJ in the faces");
            Assert.InRange(left, e - 0.01, e + 0.01);
            Assert.True(open < 2e-5, $"{open * 1e6:F1} µm");   // (what it turns in the substep it meets the block in)
            Assert.InRange(s.ContactHeatTotal, 0.99 * lost, 1.01 * lost);
        }

        /// <summary>
        /// A wheel's pin meeting a fixed wedge whose face it presses almost into the axle: nine tenths of the push are the axle's, and the
        /// wheel still stops in the substep it meets it, not over the next ten.
        /// </summary>
        [Fact]
        public void AWheelMeetsASlantedFaceAtOnce()
        {
            var s = Space();
            var wheel = Free(s, SceneBody.Cylinder("wheel", 0.03, 0.004, 0.01, Vec3.Zero, "steel"));
            wheel.Orientation = wheel.PrincipalAxes = Quat.Identity;
            wheel.Inertia = new Vec3(0.25, 0.5, 0.25) * (0.01 * 0.03 * 0.03);
            wheel.Shape = CollisionShape.ConvexHull(Enumerable.Range(0, 16).SelectMany(j => new[] { -0.003, 0.003 }.Select(y => new Vec3(0.0006 * Math.Cos(j * Math.PI / 8), y, 0.03 + 0.0006 * Math.Sin(j * Math.PI / 8)))).ToList(), 64);
            var axle = s.AddJoint(JointKind.Hinge, wheel, null, Vec3.Zero, Vec3.UnitY, "axle");
            // a face whose normal is 78° from the way the pin goes (+x), 0.2 mm ahead of it
            double lean = 78 * Math.PI / 180;
            var normal = new Vec3(-Math.Cos(lean), 0, Math.Sin(lean));
            var wedge = SceneBody.StaticBox("wedge", new Vec3(0.02, 0.02, 0.004), new Vec3(0.001, 0, 0.03) - normal * 0.0028, Quat.FromAxisAngle(Vec3.UnitY, lean - Math.PI / 2), "ptfe");
            s.Bodies.Add(wedge);
            wheel.AngularVelocity = new Vec3(0, 0.09 / 0.03, 0);   // 90 mm/s: 19 mm/s into the face, too slow to bounce
            int met = -1, stopped = -1;
            for (int i = 0; i < 80; i++)
            {
                s.Step(5e-4);
                double v = axle.Speed * 0.03;
                if (met < 0 && v < 0.0899) met = i;
                if (met >= 0 && stopped < 0 && Math.Abs(v) < 0.001) stopped = i;
            }

            _out.WriteLine($"met at step {met}, stopped at step {stopped}; {axle.Speed * 0.03 * 1000:F3} mm/s left");
            Assert.True(met >= 0, "it never met the face");
            Assert.InRange(stopped - met, 0, 1);
        }
    }
}
