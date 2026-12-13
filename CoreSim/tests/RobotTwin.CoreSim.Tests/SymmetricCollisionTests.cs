using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [simetri] Two like bodies sent at each other, one the mirror image of the other, stay it: in space, and on a floor whose
    /// friction sets balls rolling on the way. Two balls parted at 0.258 and 0.247 m/s: the contact, met a substep ahead, was
    /// put on one ball's surface, and the gap between them made their alike-moving surfaces rub. Two boxes meeting corner edge
    /// on corner edge went off askew, spinning: one's face gave the normal, though the other's was as good.
    /// </summary>
    public class SymmetricCollisionTests
    {
        private readonly ITestOutputHelper _out;

        public SymmetricCollisionTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("sphere", 0, false)]
        [InlineData("sphere", 0, true)]
        [InlineData("box", 0, true)]
        [InlineData("box", 10, false)]
        [InlineData("box", 30, false)]
        [InlineData("box", 45, false)]
        [InlineData("box", 30, true)]
        [InlineData("cylinder", 30, true)]
        public void TwoLikeBodiesMeetingHeadOnStayMirrorImages(string shape, double yaw, bool floor)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            if (!floor) s.Gravity = Vec3.Zero;
            SceneBody Make(string id, double side)
            {
                var at = new Vec3(side * 0.2, 0, floor ? 0.0251 : 1);
                var b = shape == "box" ? SceneBody.Box(id, new Vec3(0.05, 0.05, 0.05), 1, at, "steel")
                    : shape == "cylinder" ? SceneBody.Cylinder(id, 0.025, 0.05, 1, at, "steel") : SceneBody.Sphere(id, 0.025, 1, at, "steel");
                s.AddBody(b);
                b.DragArea = Vec3.Zero;
                b.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, side * yaw * Math.PI / 180);   // the mirror x → −x turns a spin about z over
                b.Velocity = new Vec3(-side, 0, 0);
                return b;
            }

            var a = Make("a", 1);
            var c = Make("c", -1);
            double apart = 0, closest = double.PositiveInfinity;
            for (int i = 0; i < 1000; i++)
            {
                s.Step(1e-3);
                var p = a.Position;
                apart = Math.Max(apart, (new Vec3(-p.X, p.Y, p.Z) - c.Position).Length);
                closest = Math.Min(closest, p.X - c.Position.X);
            }

            _out.WriteLine($"{shape} turned {yaw}°, floor {floor}: {apart * 1e6:F4} µm from the mirror image; part at {a.Velocity.X:F5} and {c.Velocity.X:F5} m/s; closest {closest * 1000:F2} mm");
            Assert.True(apart < 2e-6, $"{apart * 1000:F5} mm from the mirror image");
            if (shape == "sphere" || !floor) Assert.True(a.Velocity.X > 0.1, "they met and parted");
        }
    }
}
