using System;
using System.Collections.Generic;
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
    /// [kanat-govde] A wing weighs where its material is and is met as its panels. The app handed the physics the hull round a
    /// wing's model, and a pair of panels with dihedral has its weight in no such place: the glider's wing rolled as if a third
    /// of it were gone.
    /// </summary>
    public class WingBodyTests
    {
        private readonly ITestOutputHelper _out;

        public WingBodyTests(ITestOutputHelper output) => _out = output;

        private static WorldObject Wing(WorldDocument w, double chord, double span, double thick, double dihedral, string airfoil = "naca0012", bool pair = true)
        {
            var o = w.AddBody("wing", chord, span, thick, new WorldPose { Z = 0.5 }, "BALSA");
            o.Parameters["airfoil"] = airfoil;
            o.Parameters["dihedral"] = dihedral.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!pair) o.Parameters["symmetric"] = "false";
            return o;
        }

        /// <summary>What the app gives: the corners of the wing's model, its hull to be taken.</summary>
        private sealed class FromTheModel : IWorldGeometry
        {
            private readonly IWorldGeometry _rest;

            public FromTheModel(IWorldGeometry rest) => _rest = rest;

            public WorldBodyGeometry GeometryOf(WorldObject o)
            {
                var g = _rest.GeometryOf(o);
                if (WorldPhysics.IsWing(o)) (g.Shape, g.Hull) = ("hull", WingShape.Mesh(o).Vertices.ToList());
                return g;
            }

            public double CableLength(WorldCable cable) => _rest.CableLength(cable);
        }

        [Fact]
        public void AWingsSolidIsItsSectionAlongItsSpan()
        {
            const double c = 0.15, b = 1.0, t = 0.018;
            var o = Wing(new WorldDocument(), c, b, t, 0);
            var solid = MassProperties.FromMesh(WingShape.Mesh(o), 100);
            Assert.True(solid.IsClosed);
            Assert.False(solid.WindingInverted);
            // the four-digit section's area and centroid, its thickness integrated: 0.6809·t·c, 41.79 % of the chord behind the nose
            Assert.InRange(solid.Volume / (0.68088 * t * c * b), 0.99, 1.001);
            Assert.InRange((c / 2 - solid.CenterOfMass.X) / c, 0.4159, 0.4199);
            Assert.InRange(solid.CenterOfMass.Z, t / 2 - 1e-6, t / 2 + 1e-6);
            Assert.InRange(WingShape.Volume(o), 0.999 * solid.Volume, 1.001 * solid.Volume);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(6)]
        [InlineData(20)]
        public void APairOfPanelsRollsAsTwoPanels(double degrees)
        {
            const double c = 0.15, b = 1.0, t = 0.012, m = 0.060;
            double d = degrees * Math.PI / 180, half = b / 2;
            var w = new WorldDocument();
            var o = Wing(w, c, b, t, degrees);
            o.MassKg = m;
            foreach (bool app in new[] { false, true })
            {
                IWorldGeometry g = new ApproximateGeometry(w, PartLibrary.Default);
                if (app) g = new FromTheModel(g);
                using var run = new WorldRunner(w, new RunnerOptions { Firmware = false }, g);
                var body = run.Physics!.Scene.Bodies.Single(x => x.Id == o.Id);
                Assert.InRange(body.Mass, 0.999 * m, 1.001 * m);
                // two uniform rods at the angle, about their common centre: along the span ½b·cos, up the panel ½b·sin
                double roll = m * (half * half * Math.Cos(d) * Math.Cos(d) / 3 + half * half * Math.Sin(d) * Math.Sin(d) / 12);
                double got = body.Inertia.X;   // the principal axes keep the order x, y, z here (roll, pitch, yaw)
                double height = (o.Pose.Orientation.Conjugate.Rotate(body.Position - o.Pose.Position)).Z;
                _out.WriteLine($"{degrees}° {(app ? "app" : "headless")}: roll {got * 1e6:F0} g·mm·m, two panels {roll * 1e6:F0}; centre {height * 1e3:F1} mm, two panels {(t / 2 + half / 2 * Math.Sin(d)) * 1e3:F1}");
                Assert.InRange(got / roll, 0.98, 1.02);
                Assert.InRange(height - (t / 2 + half / 2 * Math.Sin(d)), -5e-4, 5e-4);
            }
        }

        [Fact]
        public void NothingStandsOnTheAirBetweenTheTips()
        {
            // a ball let go over the root of a wing with 20° of dihedral, held from below: it comes to rest on the root, not
            // at the height of a line from tip to tip
            const double r = 0.01, t = 0.012;
            var w = new WorldDocument();
            var wing = Wing(w, 0.15, 0.5, t, 20);
            wing.IsStatic = true;
            var ball = w.AddBody("sphere", 2 * r, 2 * r, 2 * r, new WorldPose { X = 0.02, Z = 0.5 + 0.10 }, "ABS");
            using var run = new WorldRunner(w, new RunnerOptions { Firmware = false }, new ApproximateGeometry(w, PartLibrary.Default));
            var body = run.Physics!.Scene.Bodies.Single(x => x.Id == ball.Id);
            double lowest = double.MaxValue;
            for (int k = 0; k < 400; k++)
            {
                run.Step(0.001);
                lowest = Math.Min(lowest, body.Position.Z);
            }

            _out.WriteLine($"the ball's lowest centre: {(lowest - 0.5) * 1e3:F1} mm over the wing's base (tips at {0.25 * Math.Sin(20 * Math.PI / 180) * 1e3:F0} mm)");
            Assert.InRange(lowest - 0.5, t / 2, t + 1.3 * r);
        }

        [Fact]
        public void AFinStandsOnItsRootAndGoesBackWithItsSweep()
        {
            var w = new WorldDocument();
            var fin = Wing(w, 0.09, 0.065, 0.003, 0, pair: false);
            fin.Parameters["sweep"] = "30";
            fin.Parameters["tipchord"] = "0.05";
            var g = new ApproximateGeometry(w, PartLibrary.Default).GeometryOf(fin);
            double tail = 0.09 / 4 - 0.065 * Math.Tan(Math.PI / 6) - 0.05 * 0.75;
            Assert.InRange(g.Min.X - Math.Min(-0.045, tail), -1e-4, 1e-4);
            Assert.InRange(g.Max.X - 0.045, -1e-4, 1e-4);
            Assert.InRange(g.Max.Z - 0.065, -1e-6, 1e-6);
            Assert.InRange(g.Max.Y - g.Min.Y, 0.0028, 0.0031);
            var solid = MassProperties.FromMesh(WingShape.Mesh(fin), 100);
            Assert.True(solid.IsClosed && !solid.WindingInverted);
        }
    }
}
