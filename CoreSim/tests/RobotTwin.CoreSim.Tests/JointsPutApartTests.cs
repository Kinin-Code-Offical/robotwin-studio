using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ayrik-mentese] Two parts on a joint, put down away from each other: they are moved together as they are, and held once they have met. They were pulled in at hundreds of metres a second
    /// on arms as long as the gap: three hinges out of five blew up at 3 m, and every chain of four.
    /// </summary>
    public class JointsPutApartTests
    {
        private readonly ITestOutputHelper _out;

        public JointsPutApartTests(ITestOutputHelper output) => _out = output;

        private static Quat Any(Random r)
        {
            double U(double a, double b) => a + (b - a) * r.NextDouble();
            return Quat.FromAxisAngle(new Vec3(U(-1, 1), U(-1, 1), 1).Normalized(), U(0, 3));
        }

        private static SceneBody Part(PhysicsScene s, Random r, int i)
        {
            double U(double a, double b) => a + (b - a) * r.NextDouble();
            var b = s.AddBody(SceneBody.Box("part" + i, new Vec3(U(0.02, 0.05), U(0.02, 0.05), U(0.02, 0.05)), U(0.05, 0.5), new Vec3(0, 0, 0.5 + 0.065 * i), i % 2 == 0 ? "steel" : "pla"));
            b.Orientation = Any(r);
            return b;
        }

        /// <summary>How far a joint's two anchors are from where it holds them.</summary>
        private static double Open(SceneJoint j)
        {
            var (c, p) = (j.ChildBody, j.ParentBody!);
            var d = c.Position + c.Orientation.Rotate(j.AnchorC) - p.Position - p.Orientation.Rotate(j.AnchorP);
            if (j.Kind != JointKind.Slider) return d.Length;
            var axis = p.Orientation.Rotate(j.AxisP);
            return (d - axis * d.Dot(axis)).Length;
        }

        private static Vec3 Spin(SceneBody b)
        {
            var w = b.Orientation.InverseRotate(b.AngularVelocity);
            return b.Orientation.Rotate(new Vec3(b.Inertia.X * w.X, b.Inertia.Y * w.Y, b.Inertia.Z * w.Z));
        }

        [Theory]
        [InlineData(JointKind.Hinge)]
        [InlineData(JointKind.Fixed)]
        [InlineData(JointKind.Ball)]
        [InlineData(JointKind.Slider)]
        public void TheyComeTogetherAndGainNothing(JointKind kind)
        {
            foreach (double away in new[] { 0.1, 1, 3 })
            {
                double most = 0, turn = 0, open = 0;
                for (int seed = 0; seed < 20; seed++)
                {
                    var r = new Random(seed);
                    var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
                    var (a, b) = (Part(s, r, 0), Part(s, r, 1));
                    var j = s.AddJoint(kind, b, a, new Vec3(0, 0, 0.5325), Vec3.UnitX);
                    b.Position += kind == JointKind.Slider ? new Vec3(0, away, 0) : new Vec3(away, 0, 0);
                    for (int i = 0; i < 100 + 300 * away; i++)
                    {
                        s.Step(1e-3);
                        most = Math.Max(most, new[] { a, b }.Sum(x => 0.5 * x.Mass * x.Velocity.LengthSquared + 0.5 * x.AngularVelocity.Dot(Spin(x))));
                    }

                    var middle = (a.Position * a.Mass + b.Position * b.Mass) * (1 / (a.Mass + b.Mass));
                    turn = Math.Max(turn, (Spin(a) + Spin(b) + (a.Position - middle).Cross(a.Velocity * a.Mass) + (b.Position - middle).Cross(b.Velocity * b.Mass)).Length);
                    open = Math.Max(open, Open(j));
                }

                _out.WriteLine($"{kind} {away} m apart: {most * 1e3:G3} mJ at most, {turn:G3} J·s, {open * 1e6:G3} µm open at the end");
                Assert.InRange(open, 0, 1e-5);
                Assert.InRange(most, 0, 1e-3);
                Assert.InRange(turn, 0, 1e-10);
            }
        }

        [Theory]
        [InlineData(JointKind.Hinge)]
        [InlineData(JointKind.Ball)]
        public void AChainPutDownScatteredComesTogetherOnTheGround(JointKind kind)
        {
            double fastest = 0, open = 0;
            for (int seed = 0; seed < 15; seed++)
            {
                var r = new Random(seed * 31 + 7);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                var s = new PhysicsScene { AirDensity = 0 };
                var parts = new List<SceneBody>();
                for (int i = 0; i < 4; i++) parts.Add(Part(s, r, i));
                var joints = Enumerable.Range(0, 3).Select(i => s.AddJoint(kind, parts[i + 1], parts[i], new Vec3(0, 0, 0.5325 + 0.065 * i), Vec3.UnitX)).ToArray();
                foreach (var j in joints) j.CollideConnected = false;
                for (int i = 1; i < 4; i++) parts[i].Position += new Vec3(U(-1, 1), U(-1, 1), U(0, 1));
                for (int i = 0; i < 1500; i++)
                {
                    s.Step(1e-3);
                    fastest = Math.Max(fastest, parts.Max(b => b.Velocity.Length));
                }

                open = Math.Max(open, joints.Max(Open));
            }

            _out.WriteLine($"{kind}: {fastest:F1} m/s at most, {open * 1e6:G3} µm open at the end");
            Assert.InRange(open, 0, 1e-5);
            Assert.InRange(fastest, 0, 15);   // (a fall of 1.6 m: 5.6 m/s, and the pull's 5)
        }

        /// <summary>A wall between the two holds them apart: it bears what sets them going, and no more.</summary>
        [Fact]
        public void AWallBetweenThemHoldsThemApart()
        {
            double fastest = 0, load = 0;
            for (int seed = 0; seed < 15; seed++)
            {
                var r = new Random(seed * 31 + 7);
                var s = new PhysicsScene { AirDensity = 0 };
                var (a, b) = (Part(s, r, 0), Part(s, r, 1));
                s.AddJoint(JointKind.Hinge, b, a, new Vec3(0, 0, 0.5325), Vec3.UnitX).CollideConnected = false;
                b.Position += new Vec3(0, 1, 0);
                s.AddBody(SceneBody.Box("wall", new Vec3(3, 0.1, 3), 1, new Vec3(0, 0.5, 1.5), "steel")).IsStatic = true;
                for (int i = 0; i < 1000; i++)
                {
                    s.Step(1e-3);
                    fastest = Math.Max(fastest, Math.Max(a.Velocity.Length, b.Velocity.Length));
                    load = Math.Max(load, s.PeakContactForce);
                }

                Assert.InRange(a.Position.Y, 0, 0.45);
                Assert.InRange(b.Position.Y, 0.55, 1.1);
            }

            _out.WriteLine($"{fastest:F1} m/s and {load:F0} N at most");
            Assert.InRange(fastest, 0, 10);
            Assert.InRange(load, 0, 1e4);
        }
    }
}
