using System;
using System.Collections.Generic;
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
            {
                double gapEnd = disc.Position.Z - Thick / 2, stefan = 1 / Math.Sqrt(1 / (H0 * H0) + 1 / k);   // [d21-1b] at 1 s
                ValidationRecord.Gather("film.disc", substep == 5e-4 ? 0 : 1, 2, (Gap: gapEnd, Worst: worst, Tilt: tilt, Lost: lost, Heat: heat), r =>
                    ValidationRecord.Cells("film.disc", ValidationRecord.Text("1 s'de {0} µm; 0; eşit", "{0} µm at 1 s; 0; equal", ValidationRecord.Num(stefan * 1e6, "0.00")),
                        ValidationRecord.Text("{0} / {1} µm, 20 ms'den sonra en çok {2} / {3}; {4} µrad; {5} / {6} µJ", "{0} / {1} µm, at most {2} / {3} off after 20 ms; {4} µrad; {5} / {6} µJ",
                            ValidationRecord.Num(r[0].Gap * 1e6, "0.00"), ValidationRecord.Num(r[1].Gap * 1e6, "0.00"), ValidationRecord.Pct(r[0].Worst * 100, "0.00"), ValidationRecord.Pct(r[1].Worst * 100, "0.00"),
                            ValidationRecord.Num(Math.Max(r[0].Tilt, r[1].Tilt) * 1e6, "0.00"), ValidationRecord.Num(r[1].Heat * 1e6, "0.000"), ValidationRecord.Num(r[1].Lost * 1e6, "0.000")),
                        ValidationRecord.Text("{0} µm", "{0} µm", ValidationRecord.Num((r[0].Gap - stefan) * 1e6, "+0.00")),
                        ValidationRecord.Text("≤ {0}", "≤ {0}", ValidationRecord.Pct(Math.Max(r[0].Worst, r[1].Worst) * 100, "0.00"))));
            }

            Assert.True(worst < 0.01, $"{worst * 100:F2} % off Stefan's law");
            Assert.True(tilt < 1e-6, "it settles level");
            Assert.InRange(heat, 0.98 * lost, 1.02 * lost);
        }

        /// <summary>
        /// [emen-film] The liquid is told of the film's push where the film gives it, over the face, not at the corner that keeps its number: what holds the disc in the liquid's
        /// eyes pushes and turns it as it goes in the scene, level and set down tilted.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(0.3)]
        public void TheLiquidIsToldOfTheFilmWhereItHolds(double tiltDegrees)
        {
            const double R = 0.02, Thick = 0.005, H = 1e-3;
            double lean = tiltDegrees * Math.PI / 180;
            var s = new PhysicsScene { AirDensity = 0, MaxSubstep = H, Wetting = (_, _, _, _) => (1.0e-3, 1.0) };
            var disc = s.AddBody(SceneBody.Cylinder("disc", R, Thick, 7850 * Math.PI * R * R * Thick, new Vec3(0, 0, Thick / 2 + 0.15e-3 + R * Math.Sin(lean)), "steel"));
            disc.Orientation = Quat.FromAxisAngle(Vec3.UnitY, lean);
            double weight = disc.Mass * 9.81, apart = 0, corner = 0, most = 0;
            Vec3 Turns() => disc.InverseInertiaWorld().Inverse() * disc.AngularVelocity;
            for (int i = 1; i <= 300; i++)
            {
                Vec3 went = disc.Velocity, turned = Turns();
                s.Step(H);
                var holds = new List<LiquidBody.Support>();
                s.HoldingUp(new Dictionary<SceneBody, int> { [disc] = 0 }, holds);
                Vec3 push = Vec3.Zero, atCorner = Vec3.Zero, twist = Vec3.Zero;
                foreach (var c in holds)
                {
                    double side = c.A == 0 ? 1 : -1;
                    push += c.Force * side;
                    atCorner += (c.At - disc.Position).Cross(c.Force) * side;
                    twist += c.Twist * side;
                }

                Vec3 due = (disc.Velocity - went) * (disc.Mass / H) + Vec3.UnitZ * weight, dueTurn = (Turns() - turned) / H;   // (nothing else but its weight acts on it)
                apart = Math.Max(apart, (push - due).Length / weight + (atCorner + twist - dueTurn).Length / (weight * R));
                corner = Math.Max(corner, (atCorner - dueTurn).Length / (weight * R));
                most = Math.Max(most, push.Length / weight);
            }

            _out.WriteLine($"{tiltDegrees}°: held with up to {most:F2} of its weight; {apart:E1} from how it goes (taken at the corner {corner:F2} of its weight on its radius)");
            Assert.True(most > 0.9 && corner > 0.5, "there is a film to tell of");
            Assert.True(apart < 1e-2, $"{apart} of its weight on its radius off");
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

            {
                double gapEnd = ball.Position.Z - R, theoryEnd = H0 * Math.Exp(-rate * 0.3);   // [d21-1b]
                ValidationRecord.Cells("film.honey", new ValidationRecord.Cell(theoryEnd * 1e6, "0.00", "µm"),
                    ValidationRecord.Text("{0} µm, en çok {1}", "{0} µm, at most {1} off", ValidationRecord.Num(gapEnd * 1e6, "0.00"), ValidationRecord.Pct(worst * 100, "0.0")),
                    new ValidationRecord.Cell((gapEnd - theoryEnd) * 1e6, "+0.00", "µm"), ValidationRecord.Text("{0}", "{0}", ValidationRecord.Pct((gapEnd / theoryEnd - 1) * 100, "+0.0")));
            }

            Assert.True(worst < 0.01, $"{worst * 100:F2} % off h₀·e^(−Wt/6πμR²)");
        }
    }
}
