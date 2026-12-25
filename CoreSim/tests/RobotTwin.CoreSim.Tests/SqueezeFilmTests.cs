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
        /// eyes pushes and turns it as it goes in the scene, level and set down tilted. [film-kayma] And gliding, turning on the floor.
        /// </summary>
        [Theory]
        [InlineData(0, 0)]
        [InlineData(0.3, 0)]
        [InlineData(0, 0.5)]
        public void TheLiquidIsToldOfTheFilmWhereItHolds(double tiltDegrees, double glides)
        {
            const double R = 0.02, Thick = 0.005, H = 1e-3;
            double lean = tiltDegrees * Math.PI / 180;
            var s = new PhysicsScene { AirDensity = 0, MaxSubstep = H, Wetting = (_, _, _, _) => (1.0e-3, 1.0) };
            var disc = s.AddBody(SceneBody.Cylinder("disc", R, Thick, 7850 * Math.PI * R * R * Thick, new Vec3(0, 0, Thick / 2 + 0.15e-3 + R * Math.Sin(lean)), "steel"));
            disc.Orientation = Quat.FromAxisAngle(Vec3.UnitY, lean);
            (disc.Velocity, disc.AngularVelocity) = (new Vec3(glides, 0, 0), new Vec3(0, 0, 40 * glides));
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

            _out.WriteLine($"{tiltDegrees}°, {glides} m/s: held with up to {most:F2} of its weight; {apart:E1} from how it goes (taken at the corner {corner:F2} of its weight on its radius)");
            Assert.True(most > 0.9 && corner > 0.5, "there is a film to tell of");
            Assert.True(apart < 1e-2, $"{apart} of its weight on its radius off");
        }

        /// <summary>
        /// [dik-disk] A film holds a disc that glides over it as it holds one that stands: Stefan's law asks nothing of the way it goes. At 0.5 m/s the margin contacts are looked for in
        /// reached the middle of a 5 mm disc's side, the disc was taken for a wheel on its tread, its film was gone within three steps, and it struck the floor with five times its weight.
        /// </summary>
        [Theory]
        [InlineData(0.5, 0.005)]
        [InlineData(0.5, 0.012)]
        [InlineData(2.0, 0.005)]
        public void AFilmHoldsADiscThatGlidesAsOneThatStands(double glides, double thick)
        {
            const double R = 0.02, H = 1e-3;
            double[] Sinks(double speed)
            {
                var s = new PhysicsScene { AirDensity = 0, MaxSubstep = H, Wetting = (_, _, _, _) => (1.0e-3, 1.0) };
                var disc = s.AddBody(SceneBody.Cylinder("disc", R, thick, 7850 * Math.PI * R * R * thick, new Vec3(0, 0, thick / 2 + 0.15e-3), "steel"));
                disc.Velocity = new Vec3(speed, 0, 0);
                var gaps = new double[300];
                for (int i = 0; i < gaps.Length; i++)
                {
                    s.Step(H);
                    gaps[i] = disc.Position.Z - thick / 2;
                }

                return gaps;
            }

            double[] stands = Sinks(0), goes = Sinks(glides);
            double worst = 0;
            for (int i = 0; i < stands.Length; i++) worst = Math.Max(worst, Math.Abs(goes[i] / stands[i] - 1));
            _out.WriteLine($"{glides} m/s, {thick * 1e3:F0} mm: {stands[^1] * 1e6:F2} µm over the floor standing, {goes[^1] * 1e6:F2} µm gliding, at most {worst * 100:F3} % apart");
            Assert.True(stands[^1] > 1e-5, "still on its film");
            Assert.True(worst < 0.01, $"{worst * 100:F2} % off how it sinks standing");
        }

        /// <summary>
        /// [film-kayma] A film between two faces that slide on each other is sheared: F = μ·A·v / h, and μ·(π/2)·R⁴·ω / h against a turn, so a disc gliding half a millimetre over glycerol
        /// loses its way in milliseconds, v = v₀·e^(−μ·A·t / (h·m)). It held against nothing but closing and tilting, and a box slid on it for seconds. What it takes is its heat.
        /// </summary>
        [Theory]
        [InlineData(5e-4, 1.41, 0.5e-3)]
        [InlineData(1e-4, 1.41, 0.5e-3)]
        [InlineData(5e-4, 1.0e-3, 0.1e-3)]
        [InlineData(5e-4, 1.41, 0.05e-3)]
        public void ADiscGlidingOnAFilmIsHeldBackAsItsShearSays(double substep, double mu, double gap)
        {
            const double R = 0.02, Thick = 0.005, V0 = 0.1, W0 = 5;
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, MaxSubstep = substep, Wetting = (_, _, _, _) => (mu, 1.0), ContactHeatShare = (_, _) => 1 };
            var disc = s.AddBody(SceneBody.Cylinder("disc", R, Thick, 7850 * Math.PI * R * R * Thick, new Vec3(0, 0, Thick / 2 + gap), "steel"));
            (disc.Velocity, disc.AngularVelocity) = (new Vec3(V0, 0, 0), new Vec3(0, 0, W0));
            double area = Math.PI * R * R, inertia = disc.Mass * R * R / 2;
            double rate = mu * area / (gap * disc.Mass), turning = mu * area * R * R / 2 / (gap * inertia);   // (the same for a disc)
            double had = disc.Mass * V0 * V0 / 2 + inertia * W0 * W0 / 2;
            for (int i = 0; i < 4000 && s.Time < 3 / rate - 1e-9; i++) s.Step(1e-3);
            double way = disc.Position.X / (V0 / rate * (1 - Math.Exp(-rate * s.Time))), left = disc.Velocity.X / V0, due = Math.Exp(-rate * s.Time), spin = disc.AngularVelocity.Z / W0;
            double lost = had - disc.Mass * disc.Velocity.LengthSquared / 2 - inertia * disc.AngularVelocity.LengthSquared / 2;
            _out.WriteLine($"{mu} Pa·s, {gap * 1e6:F0} µm, {substep * 1e3} ms: held {1000 / rate:G3} ms; after {s.Time * 1000:F0} ms {left:P2} of its speed and {spin:P2} of its turning left (e^(−t/τ): {due:P2}), "
                + $"its way {way:F4} of μ·A·v/h's; gap {(disc.Position.Z - Thick / 2) * 1e6:F1} µm; {lost * 1e6:F2} µJ lost, {s.ContactHeatTotal * 1e6:F2} µJ of heat");
            Assert.InRange(way, 0.97, 1.03);
            Assert.InRange(left, due - 0.02, due + 0.02);
            Assert.InRange(spin, due - 0.02, due + 0.02);
            Assert.InRange(s.ContactHeatTotal, 0.98 * lost, 1.02 * lost);
        }

        /// <summary>
        /// [film-atalet] A disc coming at the floor through a liquid without viscosity: the liquid it has to get out of the way slows it, u / u₀ = [h·(m·h₀ + a) / (h₀·(m·h + a))]^(25/14) with
        /// a = (3π/20)·ρ·R⁴, and it never strikes the floor. The film stopped it by viscosity alone, a fraction of a hair above.
        /// </summary>
        [Theory]
        [InlineData(1e-4)]
        [InlineData(2.5e-5)]
        public void ADiscComingAtTheFloorIsStoppedByTheWaterItHasToMove(double substep)
        {
            const double R = 0.02, Thick = 0.005, V0 = 0.5, H0 = 1e-3;
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, MaxSubstep = substep, Wetting = (_, _, _, _) => new WetFilm(1e-9, 1e3, 1000) };
            var disc = s.AddBody(SceneBody.Cylinder("disc", R, Thick, 7850 * Math.PI * R * R * Thick, new Vec3(0, 0, Thick / 2 + H0), "steel"));
            disc.Velocity = new Vec3(0, 0, -V0);
            double a = 3 * Math.PI / 20 * 1000 * Math.Pow(R, 4), worst = 0;
            double Law(double h) => Math.Pow(h * (disc.Mass * H0 + a) / (H0 * (disc.Mass * h + a)), 25.0 / 14);
            for (int i = 1; i <= 400; i++)
            {
                s.Step(1e-4);
                double gap = disc.Position.Z - Thick / 2, left = -disc.Velocity.Z / V0;
                worst = Math.Max(worst, Math.Abs(left - Law(gap)));
                if (i is 10 or 20 or 40 or 100 or 400) _out.WriteLine($"{substep * 1e3} ms, t {i * 0.1:F1} ms: gap {gap * 1e6:F1} µm, {left:P2} of its speed left, by the law {Law(gap):P2}");
            }

            _out.WriteLine($"at most {worst:P2} of its speed off");
            Assert.True(disc.Velocity.Z < 0 && disc.Position.Z > Thick / 2, "it does not turn back");
            Assert.InRange(worst, 0, 0.03);
        }

        /// <summary>[film-kayma] The film is no wider than the smaller of its two faces: a lid gliding over a post is held by the post's face, and one half over a table's edge by the half on it.</summary>
        [Theory]
        [InlineData(0.02, 0, 4e-4)]
        [InlineData(0.2, 0.1, 1.4137e-3)]
        public void AFilmIsAsWideAsTheSmallerFace(double wide, double beside, double area)
        {
            const double R = 0.03, Thick = 0.005, Mu = 1.41, Gap = 0.5e-3, V0 = 1e-3;
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, GroundEnabled = false, MaxSubstep = 1e-4, Wetting = (_, _, _, _) => (Mu, 1.0) };
            s.AddBody(SceneBody.StaticBox("post", new Vec3(wide, wide, 0.02), new Vec3(beside, 0, -0.01), Quat.Identity));
            var lid = s.AddBody(SceneBody.Cylinder("lid", R, Thick, 0.1, new Vec3(0, 0, Thick / 2 + Gap), "steel"));
            lid.Velocity = new Vec3(0, V0, 0);
            s.Step(1e-4);
            double drag = (V0 - lid.Velocity.Y) * lid.Mass / 1e-4, due = Mu * area * V0 / Gap;
            _out.WriteLine($"a lid of 60 mm on {wide * 1000:F0} mm: held with {drag * 1e6:F1} µN, μ·A·v/h {due * 1e6:F1} µN");
            Assert.InRange(drag / due, 0.8, 1.02);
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
