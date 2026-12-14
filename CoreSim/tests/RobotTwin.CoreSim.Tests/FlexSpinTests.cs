using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [esnek-birlikte] Flexible bodies let go in empty space, spinning: they keep their energy and their angular momentum. The springs'
    /// axes turn with the body; taken as if they stood still, a ruler at 100 rad/s fed its own twist until it flew apart.
    /// </summary>
    public class FlexSpinTests
    {
        private readonly ITestOutputHelper _out;

        public FlexSpinTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.3, 0.025, 0.001, 100)]
        [InlineData(0.3, 0.025, 0.001, 300)]
        [InlineData(0.2, 0.2, 0.002, 100)]
        [InlineData(0.2, 0.2, 0.002, 300)]
        public void AFlexibleBodySpinningInSpaceKeepsItsEnergyAndMomentum(double length, double width, double thick, double spin)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            var o = w.AddBody("box", length, width, thick, new WorldPose { Z = 0.5 }, "ÇELİK");
            o.Parameters[WorldPhysics.FlexKey] = "true";
            o.Parameters[WorldPhysics.FlexDampingKey] = "0";
            o.MassKg = 7850 * length * width * thick;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            var pieces = p.Scene.Bodies.Where(b => !b.IsStatic).ToList();
            double mass = pieces.Sum(b => b.Mass);

            Vec3 Centre() => pieces.Aggregate(Vec3.Zero, (c, b) => c + b.Position * (b.Mass / mass));
            Vec3 Momentum()
            {
                var c = Centre();
                var l = Vec3.Zero;
                foreach (var b in pieces)
                {
                    var own = b.Orientation.Conjugate.Rotate(b.AngularVelocity);
                    l += (b.Position - c).Cross(b.Velocity) * b.Mass
                        + b.Orientation.Rotate(new Vec3(b.Inertia.X * own.X, b.Inertia.Y * own.Y, b.Inertia.Z * own.Z));
                }

                return l;
            }

            var centre = Centre();
            var turn = new Vec3(0.2, 0, 1) * spin;   // not about a principal axis: it tumbles
            foreach (var b in pieces)
            {
                b.LinearDamping = b.AngularDamping = 0;
                b.AngularVelocity = turn;
                b.Velocity = turn.Cross(b.Position - centre);
            }

            var l0 = Momentum();
            double e0 = pieces.Sum(b => b.KineticEnergy), worst = 0;
            for (int i = 1; i <= 1000; i++)
            {
                p.Advance(1e-3, null);
                worst = Math.Max(worst, Math.Abs(pieces.Sum(b => b.KineticEnergy) / e0 - 1));
            }

            double off = (Momentum() - l0).Length / l0.Length;
            _out.WriteLine($"{length * 1000:0} × {width * 1000:0} × {thick * 1000:0.#} mm at {spin} rad/s, 1 s: energy off by {worst * 100:0.00} % at most, angular momentum by {off * 100:0.00} %");
            Assert.InRange(worst, 0, 0.005);
            Assert.InRange(off, 0, 0.002);
        }

        /// <summary>A body faster than its own thickness a step in a scene of more than sixteen: its first step asked for welds nobody had looked up yet.</summary>
        [Fact]
        public void AFastBodyAmongManyTakesItsFirstStep()
        {
            var s = new PhysicsScene { GroundEnabled = false };
            for (int i = 0; i < 24; i++)
                s.AddBody(SceneBody.Box("b" + i, new Vec3(0.02, 0.02, 0.002), 0.01, new Vec3(0.03 * i, 0, 1), "steel"));
            s.Bodies[20].Velocity = new Vec3(40, 0, 0);
            s.Step(1e-3);
            Assert.Equal(1e-3, s.Time, 9);
        }
    }
}
