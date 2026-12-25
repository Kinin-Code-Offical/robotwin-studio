using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [temasla-kapanan-dongu] A crank, a rod and a block that slides without friction between two plates: contacts close the loop a
    /// slider joint would, so its energy stays as it does there.
    /// </summary>
    public class LoopClosedByContactTests
    {
        private readonly ITestOutputHelper _out;

        public LoopClosedByContactTests(ITestOutputHelper output) => _out = output;

        private static readonly Vec3 Up = -Vec3.UnitY;   // the axis they turn about, in the plane of x and z

        private static SceneBody Bar(PhysicsScene s, string id, Vec3 from, Vec3 to)
        {
            var d = to - from;
            var b = SceneBody.Box(id, new Vec3(0.01, 0.01, d.Length), 7850 * 1e-4 * d.Length, (from + to) / 2, "steel");
            b.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.Atan2(d.X, d.Z));
            b.Collides = false;
            b.LinearDamping = b.AngularDamping = 0;
            return s.AddBody(b);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(10)]
        [InlineData(60)]
        [InlineData(200)]
        [InlineData(400)]
        public void ABlockBetweenPlatesKeepsTheCranksEnergy(double speed)
        {
            const double r = 0.05, l = 0.15, gap = 2e-5, dt = 1e-3;
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, MultiRate = true, Gravity = Vec3.Zero };
            s.SetPair("steel", "steel", new FrictionPair { A = "steel", B = "steel", StaticFriction = 0, KineticFriction = 0, Viscous = 0 }.Over(Materials.Pair("steel", "steel")));
            foreach (int side in new[] { -1, 1 })
                s.AddBody(SceneBody.StaticBox("plate" + side, new Vec3(0.6, 0.2, 0.02), new Vec3(0.15, 0, side * (0.03 + (side > 0 ? gap : 0))), Quat.Identity, "steel"));
            var a = new Vec3(r * Math.Cos(1), 0, r * Math.Sin(1));
            var e = new Vec3(a.X + Math.Sqrt(l * l - a.Z * a.Z), 0, 0);
            var crank = Bar(s, "crank", Vec3.Zero, a);
            var rod = Bar(s, "rod", a, e);
            var block = SceneBody.Box("block", new Vec3(0.06, 0.04, 0.04), 0.5, e, "steel");
            block.LinearDamping = block.AngularDamping = 0;
            s.AddBody(block);
            s.AddJoint(JointKind.Hinge, crank, null, Vec3.Zero, Up, "main");
            s.AddJoint(JointKind.Hinge, rod, crank, a, Vec3.UnitY, "pin");
            s.AddJoint(JointKind.Hinge, rod, block, e, Vec3.UnitY, "wrist");
            var va = (Up * speed).Cross(a);
            var turn = Up.Cross(e - a);
            double w = -va.Z / turn.Z;
            crank.AngularVelocity = Up * speed;
            crank.Velocity = (Up * speed).Cross(crank.Position);
            rod.AngularVelocity = Up * w;
            rod.Velocity = va + (Up * w).Cross(rod.Position - a);
            block.Velocity = va + turn * w;

            double Motion() => s.Bodies.Where(b => !b.IsStatic).Sum(b => b.KineticEnergy);
            double given = Motion();
            for (int n = 0; n * dt < 10 * 2 * Math.PI / speed; n++) s.Step(dt);
            double lost = 1 - Motion() / given;
            _out.WriteLine($"{speed} rad/s: {100 * lost:F2} % lost in ten turns");
            // what its knocks between the plates take: 2.1 % at 400 rad/s, at this step as at one of a sixteenth, over 41 places it starts from
            Assert.InRange(lost, -0.001, 0.024);
        }
    }
}
