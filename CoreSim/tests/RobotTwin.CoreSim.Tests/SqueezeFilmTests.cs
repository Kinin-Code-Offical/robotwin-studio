using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [f-sikisma-filmi] The squeeze film between two surfaces closing through a liquid (Mechanics/PhysicsScene.Films.cs),
    /// against Reynolds' lubrication: a steel disc settling flat onto the floor through water closes its gap as Stefan's law
    /// says, 1/h² − 1/h₀² = 4·W·t / (3π·μ·R⁴), level; a steel ball settling through honey as h = h₀·e^(−W·t / (6π·μ·R²));
    /// and what the film takes from the motion is its heat. The scene is told the liquid's viscosity directly (a world
    /// tells it where its liquids are), with particles far coarser than the gap so the film is all of it.
    /// </summary>
    public class SqueezeFilmTests
    {
        private readonly ITestOutputHelper _out;

        public SqueezeFilmTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(5e-4)]
        [InlineData(1e-4)]
        public void ADiscSettlingThroughWaterClosesItsGapAsStefanSays(double substep)
        {
            const double R = 0.02, Thick = 0.005, Mu = 1.0e-3, H0 = 0.3e-3;
            var s = new PhysicsScene { AirDensity = 0, MaxSubstep = substep, Wetting = (_, _, _, _) => (Mu, 1.0), ContactHeatShare = (_, _) => 1 };
            var disc = s.AddBody(SceneBody.Cylinder("disc", R, Thick, 7850 * Math.PI * R * R * Thick, new Vec3(0, 0, Thick / 2 + H0), "steel"));
            double w = disc.Mass * 9.81, k = 3 * Math.PI * Mu * Math.Pow(R, 4) / (4 * w), z0 = disc.Position.Z;
            double worst = 0, tilt = 0;
            for (int i = 1; i <= 1000; i++)
            {
                s.Step(1e-3);
                double gap = disc.Position.Z - Thick / 2, t = i * 1e-3;
                double theory = 1 / Math.Sqrt(1 / (H0 * H0) + t / k);
                if (t >= 0.02) worst = Math.Max(worst, Math.Abs(gap / theory - 1));   // once it has reached the film's pace
                tilt = Math.Max(tilt, Math.Acos(Math.Min(1, disc.Orientation.Rotate(Vec3.UnitZ).Z)));
                if (i is 20 or 100 or 1000) _out.WriteLine($"{substep * 1e3} ms, t {t:F2} s: gap {gap * 1e6:F2} µm, Stefan {theory * 1e6:F2} µm");
            }

            double lost = w * (z0 - disc.Position.Z) - 0.5 * disc.Mass * disc.Velocity.LengthSquared, heat = s.ContactHeatTotal;
            _out.WriteLine($"worst after 20 ms {worst * 100:F2} %, tilt {tilt * 1e6:F2} µrad; the fall's energy {lost * 1e6:F3} µJ, the film's heat {heat * 1e6:F3} µJ");
            Assert.True(worst < 0.01, $"{worst * 100:F2} % off Stefan's law");
            Assert.True(tilt < 1e-6, "it settles level");
            Assert.InRange(heat, 0.98 * lost, 1.02 * lost);
        }

        [Fact]
        public void ABallSettlingThroughHoneyClosesItsGapAsLubricationSays()
        {
            const double R = 0.005, Mu = 10, H0 = 0.5e-3;
            var s = new PhysicsScene { AirDensity = 0, Wetting = (_, _, _, _) => (Mu, 1.0) };
            var ball = s.AddBody(SceneBody.Sphere("ball", R, 7850 * 4.0 / 3 * Math.PI * R * R * R, new Vec3(0, 0, R + H0), "steel"));
            double rate = ball.Mass * 9.81 / (6 * Math.PI * Mu * R * R), worst = 0;
            for (int i = 1; i <= 300; i++)
            {
                s.Step(1e-3);
                double gap = ball.Position.Z - R, theory = H0 * Math.Exp(-rate * i * 1e-3);
                if (i >= 20) worst = Math.Max(worst, Math.Abs(gap / theory - 1));
                if (i % 100 == 0) _out.WriteLine($"t {i * 1e-3:F2} s: gap {gap * 1e6:F2} µm, 6πμR²: {theory * 1e6:F2} µm");
            }

            Assert.True(worst < 0.01, $"{worst * 100:F2} % off h₀·e^(−Wt/6πμR²)");
        }
    }
}
