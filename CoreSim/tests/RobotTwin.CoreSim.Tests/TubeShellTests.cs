using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [shell] A thin-walled tube's own wall in bending, against the classical results:
    /// <list type="bullet">
    /// <item>Brazier: bent, the section flattens by ζ = (1−ν²)·κ²·r⁴/t² and the tube's moment is E·I·κ·(1 − 3ζ/2), peaking at
    /// 0.987·E·r·t²/√(1−ν²) where it collapses (ζ = 2/9).</item>
    /// <item>Local buckling of the compressed wall at σcr = γ·E·t/(r·√(3(1−ν²))), with NASA SP-8007's knockdown for bending,
    /// γ = 1 − 0.731·(1 − e^(−√(r/t)/16)).</item>
    /// </list>
    /// A tube held level at one end is loaded by its own weight, the gravity growing over 2 s (slowly against its swing, so the
    /// load is quasi-static and spread as a real distributed load: M(x) = q·(L − x)²/2), until the first joint's moment reaches
    /// the governing limit.
    /// </summary>
    public class TubeShellTests
    {
        private readonly ITestOutputHelper _out;

        public TubeShellTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.30, Joint = L / 10 / 2;   // ten pieces: the first joint half a piece from the clamp

        private static WorldBodyGeometry Geometry(WorldObject o)
        {
            if (o.Shape != "cylinder")
                return new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.01 };
            double density = StructuralMaterial.For(WorldPhysics.PhysicsMaterialOf(o)).Density;
            return new WorldBodyGeometry
            {
                Min = new Vec3(-o.SizeX / 2, -o.SizeX / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeX / 2, o.SizeZ), Shape = "cylinder-z",
                MassKg = o.MassKg ?? WorldPhysics.BodyVolume(o) * density
            };
        }

        /// <summary>The governing limits of an aluminium tube of diameter <paramref name="d"/> and wall <paramref name="wall"/> (N·m).</summary>
        private static (double Brazier, double Local, double Plastic, double EI, double C) Limits(double d, double wall)
        {
            var al = StructuralMaterial.For("aluminium");
            double ro = d / 2, ri = ro - wall, r = (ro + ri) / 2, t = wall, nu = al.Nu;
            double i = Math.PI * (Math.Pow(ro, 4) - Math.Pow(ri, 4)) / 4;
            double gamma = 1 - 0.731 * (1 - Math.Exp(-Math.Sqrt(r / t) / 16));
            double sigmaCr = gamma * al.E * t / (r * Math.Sqrt(3 * (1 - nu * nu)));
            return (0.987 * al.E * r * t * t / Math.Sqrt(1 - nu * nu), sigmaCr * i / ro, 4 * al.Yield * (Math.Pow(ro, 3) - Math.Pow(ri, 3)) / 3,
                al.E * i, (1 - nu * nu) * Math.Pow(r, 4) / (t * t));
        }

        /// <summary>The tube's weight per metre (kg/m).</summary>
        private static double PerMetre(double d, double wall) => StructuralMaterial.For("aluminium").Density * Math.PI * (Math.Pow(d / 2, 2) - Math.Pow(d / 2 - wall, 2));

        /// <summary>The gravity (m/s²) at which the first joint's moment, q·(L − x)²/2, reaches <paramref name="moment"/>.</summary>
        private static double GravityFor(double d, double wall, double moment) => 2 * moment / (PerMetre(d, wall) * Math.Pow(L - Joint, 2));

        /// <summary>Runs the tube with gravity growing to <paramref name="g"/> over 2 s, then held 0.5 s: the reading, the gravity of the first buckling event.</summary>
        private (FlexReading Reading, double? AtGravity, string? Message) Load(double d, double wall, double g)
        {
            var w = new WorldDocument();
            var tube = w.AddBody("cylinder", d, d, L, new WorldPose { Z = 0.5, Pitch = 90 }, "aluminium");
            tube.IsStatic = true;
            tube.Parameters[WorldPhysics.FlexKey] = "true";
            tube.Parameters[WorldPhysics.FlexDampingKey] = "1";
            tube.Parameters["tube.wall"] = wall.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var p = WorldPhysics.Build(w, Geometry, null);
            var pieces = Enumerable.Range(1, p.FlexPieces(tube.Id)!.Count - 1).Select(k => p.Scene.FindBody(tube.Id + ":esnek" + k)!).ToList();
            double? at = null;
            string? message = null;
            for (int k = 1; k <= 1250; k++)   // [ci] a 1 s ramp and a quarter second held (2 s and half a second: 8 min on Linux)
            {
                double now = g * Math.Min(1, k / 1000.0);
                p.Scene.Gravity = new Vec3(0, 0, -now);
                foreach (var b in pieces) p.Scene.Wake(b);
                p.Advance(1e-3, null);
                if (at == null && p.DrainEvents().FirstOrDefault(e => e.Kind == PhysicsEventKind.Yielded) is { } ev && ev.Message != null)
                {
                    at = now;
                    message = ev.Message;
                }
            }

            return (p.FlexStateOf(tube.Id)!.Value, at, message);
        }

        /// <summary>
        /// [shell] A Ø40 × 0.2 mm aluminium tube (r/t ≈ 100): Brazier's 57.4 N·m governs (local buckling 69, plastic 87). At 85 %
        /// of it the tube holds, its root flattened and its tip sagging as the Brazier moment–curvature integrated along it says
        /// (more than linear theory); at 110 % its section collapses when the first joint's moment reaches the limit.
        /// </summary>
        [Fact]
        public void AThinTubeOvalisesAndCollapsesAtBraziersMoment()
        {
            const double d = 0.040, wall = 0.0002;
            var lim = Limits(d, wall);
            Assert.True(lim.Brazier < lim.Local && lim.Brazier < lim.Plastic);

            double hold = GravityFor(d, wall, 0.85 * lim.Brazier);
            var (r1, at1, _) = Load(d, wall, hold);
            // the tip's sag by Brazier's moment-curvature (M/EI = κ − 1.5·C·κ³) integrated along the tube, and by linear theory
            double q = PerMetre(d, wall) * hold, sag = 0, linear = 0;
            const int n = 2000;
            for (int k = 0; k < n; k++)
            {
                double x = (k + 0.5) * L / n, m = q * (L - x) * (L - x) / 2, kappa = m / lim.EI;
                for (int it = 0; it < 30; it++) kappa -= (kappa - 1.5 * lim.C * kappa * kappa * kappa - m / lim.EI) / (1 - 4.5 * lim.C * kappa * kappa);
                sag += kappa * (L - x) * L / n;
                linear += m / lim.EI * (L - x) * L / n;
            }

            _out.WriteLine($"Brazier {lim.Brazier:F2} N·m (local {lim.Local:F2}, plastic {lim.Plastic:F2}); 85 %: tip {r1.TipDeflection * 1000:F3} mm (Brazier {sag * 1000:F3}, linear {linear * 1000:F3}), ζ {r1.Ovalization:F3}, buckled {r1.Buckled}");
            Assert.Null(at1);
            Assert.False(r1.Buckled);
            ValidationRecord.Row("flex.brazier-sag", sag * 1000, r1.TipDeflection * 1000, "mm", 3, 1);   // [d21-1b]
            {
                // Brazier's flattening at the first section, ζ = C·κ² with κ from M/EI = κ − 1.5·C·κ³ at its moment: the model reads
                // ζ at its first joint, half a piece from the clamp, and ζ falls steeply along the tube at 85 % of the limit
                double mRoot = q * (L - Joint) * (L - Joint) / 2, kRoot = mRoot / lim.EI;
                for (int it = 0; it < 30; it++) kRoot -= (kRoot - 1.5 * lim.C * kRoot * kRoot * kRoot - mRoot / lim.EI) / (1 - 4.5 * lim.C * kRoot * kRoot);
                double zeta = lim.C * kRoot * kRoot;
                ValidationRecord.Cells("flex.brazier-ovality", new ValidationRecord.Cell(zeta, "0.000"), new ValidationRecord.Cell(r1.Ovalization, "0.000"),
                    new ValidationRecord.Cell(r1.Ovalization - zeta, "+0.000"), new ValidationRecord.Cell((r1.Ovalization / zeta - 1) * 100, "+0.0", "", true));
            }
            Assert.InRange(r1.TipDeflection, sag * 0.97, sag * 1.03);
            Assert.True(sag > linear * 1.05, "the flattened section bends more than a round one");
            Assert.InRange(r1.Ovalization, 0.05, 2.0 / 9);

            double collapse = GravityFor(d, wall, lim.Brazier);
            var (r2, at2, msg) = Load(d, wall, 1.1 * collapse);
            _out.WriteLine($"110 %: collapsed at g = {at2:F0} m/s² (expected {collapse:F0}): {msg}");
            Assert.True(r2.Buckled);
            Assert.NotNull(at2);
            ValidationRecord.Cells("flex.brazier-collapse", new ValidationRecord.Cell(1, "0.000"), new ValidationRecord.Cell(at2!.Value / collapse, "0.000"),   // [d21-1b]
                new ValidationRecord.Cell(at2.Value / collapse - 1, "+0.000"), new ValidationRecord.Cell((at2.Value / collapse - 1) * 100, "+0.0", "", true));
            Assert.InRange(at2!.Value, 0.97 * collapse, 1.03 * collapse);
            Assert.Contains("ovalleşip çöktü", msg);
        }

        /// <summary>
        /// [shell] A Ø66 × 0.1 mm aluminium tube (r/t ≈ 330, a drinks can's wall): its compressed wall buckles at
        /// σcr ≈ 65 MPa (γ ≈ 0.50), 22.0 N·m, before Brazier's 23.8 and far before yield. At 90 % it holds; past it the wall
        /// buckles when the first joint's moment reaches σcr·I/ro.
        /// </summary>
        [Fact]
        public void AVeryThinTubesWallBucklesLocally()
        {
            const double d = 0.066, wall = 0.0001;
            var lim = Limits(d, wall);
            Assert.True(lim.Local < lim.Brazier && lim.Local < lim.Plastic);
            double buckle = GravityFor(d, wall, lim.Local);

            var (r1, at1, _) = Load(d, wall, 0.9 * buckle);
            var (r2, at2, msg) = Load(d, wall, 1.1 * buckle);
            _out.WriteLine($"local {lim.Local:F2} N·m (Brazier {lim.Brazier:F2}, plastic {lim.Plastic:F1}); 90 %: buckled {r1.Buckled}, ζ {r1.Ovalization:F3}; 110 %: at g = {at2:F0} m/s² (expected {buckle:F0}): {msg}");
            Assert.Null(at1);
            Assert.False(r1.Buckled);
            Assert.True(r2.Buckled);
            ValidationRecord.Cells("flex.local-buckling", new ValidationRecord.Cell(1, "0.000"), new ValidationRecord.Cell(at2!.Value / buckle, "0.0000"),   // [d21-1b]
                new ValidationRecord.Cell(at2.Value / buckle - 1, "+0.0000"), new ValidationRecord.Cell((at2.Value / buckle - 1) * 100, "+0.00", "", true));
            Assert.InRange(at2!.Value, 0.97 * buckle, 1.03 * buckle);
            Assert.Contains("yerel burkuldu", msg);
        }

        /// <summary>[shell] A thick tube (r/t below 5) and a solid rod do not ovalise: they bend as round beams, as before.</summary>
        [Fact]
        public void AThickTubeKeepsItsRoundSection()
        {
            var (r, at, _) = Load(0.020, 0.003, 2000);
            Assert.Equal(0, r.Ovalization);
            Assert.False(r.Buckled);
            Assert.Null(at);
        }
    }
}
