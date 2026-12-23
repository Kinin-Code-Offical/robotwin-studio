using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-ince-tabaka] Water in a layer one particle thick, or thinner. The pull's energy gives such a layer 0.74 of the two surfaces it has, and took even
    /// that from it as it was drawn apart, and its floor dragged it as if it were a particle thick however thin it was: spilt water ran on for as long as it had speed.
    /// </summary>
    public class LiquidFilmTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidFilmTests(ITestOutputHelper output) => _out = output;

        private static PhysicsScene Floor(string material)
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.3, 0.3, 0.01)), Position = new Vec3(0, 0, -0.005), IsStatic = true, Material = material });
            return scene;
        }

        private static void Step(PhysicsScene scene, LiquidBody water)
        {
            scene.Step(1e-3);
            water.Step(scene, 1e-3);
            water.ApplyForces();
        }

        /// <summary>
        /// 2.5 mL of water in particles of 1 mm let go on PTFE as a cube runs out to some 40 mm, two particles thick, and draws together again into a drop as high as
        /// one of its volume stands there (4.8 mm by Young and Laplace). It broke up into drops over 66 mm.
        /// </summary>
        [Fact]
        public void WaterLetGoOnPtfeRunsOutAndDrawsTogetherAgain()
        {
            const double s = 1e-3, side = 0.014;
            var scene = Floor("ptfe");
            var water = new LiquidBody("w", LiquidKind.Water, s);
            water.Add(LiquidBody.Lattice(new Vec3(-side / 2, -side / 2, s / 2), new Vec3(side / 2, side / 2, side), s, _ => true));
            double Across()
            {
                var ps = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                double x = ps.Average(p => p.X), y = ps.Average(p => p.Y);
                return 2 * ps.Select(p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y))).OrderBy(r => r).ElementAt((int)(0.9 * water.Count));
            }

            double widest = 0;
            for (int i = 1; i <= 1000; i++)
            {
                Step(scene, water);
                if (i % 20 == 0) widest = Math.Max(widest, Across());
            }

            double across = Across(), high = Enumerable.Range(0, water.Count).Max(i => water.Position(i).Z) + s / 2;
            _out.WriteLine($"{water.Count} particles: {widest * 1000:0.0} mm across at its widest, {across * 1000:0.0} mm after 1 s and {high * 1000:0.00} mm high");
            Assert.InRange(widest, 0.030, 0.050);
            Assert.InRange(across, 0.020, 0.032);
            Assert.InRange(high, 0.9 * 4.76e-3, 1.12 * 4.76e-3);
        }

        /// <summary>A film of water sliding over a floor loses 3ν/h² of its speed a second, h its thickness, thinner than its particles too: 13 a second at 0.5 mm in particles of 2 mm, for 12 (0.9 before).</summary>
        [Theory]
        [InlineData(1.0)]
        [InlineData(1.4)]
        [InlineData(2.0)]
        public void AFilmThinnerThanItsParticlesIsDraggedByItsThickness(double apart)
        {
            const double s = 2e-3;
            const int side = 20;
            var scene = Floor("pla");
            var water = new LiquidBody("w", LiquidKind.Water, s) { ContactHoldFactor = 0 };   // the middle of a wide film: no edge holds it
            var places = new List<Vec3>();
            for (int i = 0; i < side; i++)
            for (int j = 0; j < side; j++) places.Add(new Vec3((i - side / 2.0) * apart * s, (j - side / 2.0) * apart * s, s / 2));
            water.Add(places);
            for (int i = 0; i < water.Count; i++) water.SetVelocity(i, new Vec3(0.02, 0, 0));
            double Speed() => Enumerable.Range(0, water.Count).Average(i => water.Velocity(i).X);
            double before = Speed();
            for (int i = 0; i < 20; i++) Step(scene, water);   // before it draws together
            double loses = Math.Log(before / Speed()) / 0.02, h = s / (apart * apart), law = 3 * LiquidKind.Water.KinematicViscosity / (h * h);
            _out.WriteLine($"{h * 1000:0.00} mm thick: loses {loses:0.00} of its speed a second (3ν/h² {law:0.00})");
            Assert.InRange(loses / law, 0.7, 1.9);
        }
    }
}
