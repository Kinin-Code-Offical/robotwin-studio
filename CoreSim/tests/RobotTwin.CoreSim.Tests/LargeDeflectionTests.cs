using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-buyuk] Large displacements by the total Lagrangian FEM against the elastica (Euler's large-deflection beam,
    /// EI·θ' = M, solved here by shooting): a 200 × 5 × 5 mm steel cantilever under a dead tip load of 2·EI/L² sags to the
    /// elastica's tip; the same bar pushed along its axis to 1.2 times Euler's load bows out to the post-buckled elastica's
    /// deflection; under a small load it is the linear solution.
    /// </summary>
    public class LargeDeflectionTests
    {
        private const double L = 0.2, H = 0.005;
        private readonly ITestOutputHelper _out;

        public LargeDeflectionTests(ITestOutputHelper output) => _out = output;

        private static StructuralMaterial Steel => new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Density = 7850 };

        private static (ElasticModel Model, int[] Tip) Bar()
        {
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, H, H), 40, 2, 2, 2);
            var model = new ElasticModel(mesh, Steel);
            model.FixNodes(p => p.X < 1e-9);
            var tip = Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].X > L - 1e-9).ToArray();
            return (model, tip);
        }

        /// <summary>
        /// The elastica θ'' = −k·trig(θ) on s ∈ [0, 1] (s over L), θ(0) = 0, θ'(1) = 0, by shooting on θ'(0): trig cos for a
        /// cantilever under a dead load across it (θ from the bar's axis), sin for one pushed along its axis. Returns the tip's
        /// displacement across and along the bar's axis over L.
        /// </summary>
        private static (double Across, double Along) Elastica(double k, bool axial)
        {
            (double ThetaEnd, double Across, double Along) Shoot(double k0)
            {
                const int n = 4000;
                double h = 1.0 / n, th = 0, dth = k0, x = 0, y = 0;
                double F(double t) => -k * (axial ? Math.Sin(t) : Math.Cos(t));
                for (int i = 0; i < n; i++)
                {
                    // RK4 on (θ, θ', x, y)
                    double k1t = dth, k1d = F(th), k1x = Math.Cos(th), k1y = Math.Sin(th);
                    double k2t = dth + 0.5 * h * k1d, k2d = F(th + 0.5 * h * k1t), k2x = Math.Cos(th + 0.5 * h * k1t), k2y = Math.Sin(th + 0.5 * h * k1t);
                    double k3t = dth + 0.5 * h * k2d, k3d = F(th + 0.5 * h * k2t), k3x = Math.Cos(th + 0.5 * h * k2t), k3y = Math.Sin(th + 0.5 * h * k2t);
                    double k4t = dth + h * k3d, k4d = F(th + h * k3t), k4x = Math.Cos(th + h * k3t), k4y = Math.Sin(th + h * k3t);
                    th += h / 6 * (k1t + 2 * k2t + 2 * k3t + k4t);
                    dth += h / 6 * (k1d + 2 * k2d + 2 * k3d + k4d);
                    x += h / 6 * (k1x + 2 * k2x + 2 * k3x + k4x);
                    y += h / 6 * (k1y + 2 * k2y + 2 * k3y + k4y);
                }

                return (dth, y, 1 - x);
            }

            // θ'(1) = 0: bisect on θ'(0) between where θ'(1) has opposite signs (the first mode for the column)
            double lo = 1e-6, hi = axial ? 3 * Math.Sqrt(k) : k;
            for (int it = 0; it < 200; it++)
            {
                double mid = (lo + hi) / 2;
                if (Math.Sign(Shoot(mid).ThetaEnd) == Math.Sign(Shoot(lo).ThetaEnd)) lo = mid;
                else hi = mid;
            }

            var s = Shoot((lo + hi) / 2);
            return (s.Across, s.Along);
        }

        /// <summary>The elastica's tip slope (rad) for a dead load across, at θ'(0) found as above (for a beam straight beyond its load).</summary>
        private static double TipSlope(double k)
        {
            double Shoot(double k0, out double th)
            {
                const int n = 4000;
                double h = 1.0 / n, dth = k0;
                th = 0;
                for (int i = 0; i < n; i++)
                {
                    double k1t = dth, k1d = -k * Math.Cos(th);
                    double k2t = dth + 0.5 * h * k1d, k2d = -k * Math.Cos(th + 0.5 * h * k1t);
                    double k3t = dth + 0.5 * h * k2d, k3d = -k * Math.Cos(th + 0.5 * h * k2t);
                    double k4t = dth + h * k3d, k4d = -k * Math.Cos(th + h * k3t);
                    th += h / 6 * (k1t + 2 * k2t + 2 * k3t + k4t);
                    dth += h / 6 * (k1d + 2 * k2d + 2 * k3d + k4d);
                }

                return dth;
            }

            double lo = 1e-6, hi = k;
            for (int it = 0; it < 200; it++)
            {
                double mid = (lo + hi) / 2;
                if (Math.Sign(Shoot(mid, out _)) == Math.Sign(Shoot(lo, out _))) lo = mid;
                else hi = mid;
            }

            Shoot((lo + hi) / 2, out double end);
            return end;
        }

        [Fact]
        public void UnderASmallLoadItIsTheLinearSolution()
        {
            var (model, tip) = Bar();
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.X > L - 1e-9, new Vec3(0, 0, -1e3));   // 0.025 N: a few micrometres
            var linear = model.Solve(f, model.Fixed).Displacement;
            var large = model.SolveLarge(f, model.Fixed, 1);
            double a = tip.Average(i => linear[3 * i + 2]), b = tip.Average(i => large.Displacement[3 * i + 2]);
            _out.WriteLine($"tip {a * 1e6:F4} µm linear, {b * 1e6:F4} µm large; {large.Iterations} iterations");
            Assert.True(large.Converged);
            Assert.InRange(b, a * (1 + 1e-4), a * (1 - 1e-4));
        }

        [Fact]
        public void ACantileverBentFarSagsAsTheElasticaSays()
        {
            var (model, tip) = Bar();
            double ei = Steel.E * Math.Pow(H, 4) / 12, alpha = 2, p = alpha * ei / (L * L);
            var f = new double[model.DofCount];
            model.AddTraction(f, q => q.X > L - 1e-9, new Vec3(0, 0, -p / (H * H)));
            var sol = model.SolveLarge(f, model.Fixed, 10);
            double down = -tip.Average(i => sol.Displacement[3 * i + 2]) / L, back = -tip.Average(i => sol.Displacement[3 * i]) / L;
            var (across, along) = Elastica(alpha, false);
            _out.WriteLine($"PL²/EI {alpha}: tip down {down:F4} L (elastica {across:F4}), back {back:F4} L ({along:F4}); linear theory {alpha / 3:F4}; {sol.Iterations} iterations, converged {sol.Converged}");
            Assert.True(sol.Converged);
            Assert.InRange(down, 0.98 * across, 1.02 * across);
            Assert.InRange(back, 0.95 * along, 1.05 * along);
            ValidationRecord.Row("fem.large-bend", across * L * 1000, down * L * 1000, "mm", 2, 1);
        }

        [Fact]
        public void AColumnPushedPastEulersLoadBowsOutAsThePostBuckledElasticaSays()
        {
            var (model, tip) = Bar();
            double ei = Steel.E * Math.Pow(H, 4) / 12, pcr = Math.PI * Math.PI * ei / (4 * L * L), p = 1.2 * pcr;
            var f = new double[model.DofCount];
            // along the bar, and a thousandth of it across: the imperfection that picks the side it bows to
            model.AddTraction(f, q => q.X > L - 1e-9, new Vec3(-p / (H * H), 0, -1e-3 * p / (H * H)));
            var sol = model.SolveLarge(f, model.Fixed, 24, arcLength: true);
            double across = -tip.Average(i => sol.Displacement[3 * i + 2]) / L, factor = sol.Path.Count > 0 ? sol.Path[^1].Factor : 0;
            var (e, _) = Elastica(p * L * L / ei, true);
            _out.WriteLine($"P {p:F1} N (1.2 × Euler's {pcr:F1} N): tip across {across:F4} L (post-buckled elastica {e:F4}); load factor {factor:F4} at the end, {sol.Path.Count} steps, {sol.Iterations} iterations, converged {sol.Converged}");
            Assert.True(sol.Converged);
            Assert.InRange(factor, 1 - 1e-9, 1 + 1e-9);
            Assert.InRange(across, 0.98 * e, 1.02 * e);
            ValidationRecord.Row("fem.postbuckling", e * L * 1000, across * L * 1000, "mm", 1, 1);
        }

        /// <summary>
        /// [fem-buyuk] The world's flexible body against the same elastica: a 200 × 10 × 1 mm PLA strip in 20 pieces, clamped
        /// at one end, weightless, its tip piece pushed across by a dead force of 2·EI/a² (a the load's distance from the
        /// clamp) put on over a second and held: its tip moves as the elastica to the load and straight beyond it, down and
        /// pulled back toward the clamp (the flexible body reads the tip's whole displacement from where it was).
        /// </summary>
        [Fact]
        public void TheWorldsFlexibleStripBendsAsTheElastica()
        {
            const double length = 0.2, width = 0.01, thick = 0.001;
            var pla = StructuralMaterial.For("PLA");
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var strip = w.AddBody("box", length, width, thick, new WorldPose { Z = 0.5 }, "PLA");
            strip.MassKg = pla.Density * length * width * thick;
            strip.IsStatic = true;
            strip.Parameters[WorldPhysics.FlexKey] = "true";
            strip.Parameters[WorldPhysics.FlexDampingKey] = "0.1";
            strip.Parameters[WorldPhysics.FlexSegmentsKey] = "20";
            var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" }, null);
            var tip = p.Scene.Bodies.Where(b => !b.IsStatic).OrderBy(b => b.Position.X).Last();
            double at = tip.Position.X + length / 2, ei = pla.E * width * thick * thick * thick / 12, force = 2 * ei / (at * at);
            for (int i = 0; i < 3000; i++)
            {
                tip.AddForce(new Vec3(0, 0, -force * Math.Min(1, i / 1000.0)));
                p.Advance(1e-3, null);
            }

            var (across, along) = Elastica(2, false);
            double slope = TipSlope(2), down = across * at + (length - at) * Math.Sin(slope), back = along * at + (length - at) * (1 - Math.Cos(slope));
            double theory = Math.Sqrt(down * down + back * back);   // the tip's whole displacement: down and pulled back toward the clamp
            double sag = p.FlexStateOf(strip.Id)!.Value.TipDeflection;
            _out.WriteLine($"strip: tip sags {sag * 1000:F2} mm under {force * 1000:F1} mN (elastica {theory * 1000:F2} mm: {down * 1000:F2} down, {back * 1000:F2} back; linear theory {force * at * at * (3 * length - at) / (6 * ei) * 1000:F2} mm); σ at the clamp {p.FlexStateOf(strip.Id)!.Value.BendingStress / 1e6:F1} MPa (yield {pla.Yield / 1e6:F0})");
            Assert.InRange(sag, 0.98 * theory, 1.02 * theory);
            ValidationRecord.Row("flex.large-bend", theory * 1000, sag * 1000, "mm", 1, 1);
        }

        /// <summary>
        /// [fem-buyuk] The strength analysis's large displacement: a 60 × 4 × 1 mm PLA strip held at one end and pushed across
        /// at the other by 2·EI/L² drops to the elastica's tip (with the option off, the linear answer, a third too far), and
        /// its stress is the deformed strip's.
        /// </summary>
        [Fact]
        public void AStudyWithLargeDisplacementFollowsTheElastica()
        {
            var strip = PrimitiveBuilder.Box(60, 4, 1);
            int root = Enumerable.Range(0, strip.Faces.Count).First(f => strip.FaceNormal(f).X < -0.9);
            int tip = Enumerable.Range(0, strip.Faces.Count).First(f => strip.FaceNormal(f).X > 0.9);
            var pla = StructuralMaterial.For("PLA");
            double ei = pla.E * 0.004 * 1e-9 / 12, force = 2 * ei / (0.06 * 0.06);
            PartStudyResult Run(bool large)
            {
                var study = new PartStudy { Material = "PLA", ElementSize = 1, LargeDisplacement = large };
                study.Fixtures.Add(new StudyFixture { Faces = { root } });
                study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Force, Magnitude = force, X = 0, Y = 0, Z = -1 });
                return PartStudyRunner.Run(strip, study);
            }

            var small = Run(false);
            var big = Run(true);
            double Down(PartStudyResult r) => -Enumerable.Range(0, r.Nodes.Length).Where(i => r.Nodes[i].X > r.Nodes.Max(n => n.X) - 1e-9).Average(i => r.Displacement[3 * i + 2]);
            var (across, _) = Elastica(2, false);
            _out.WriteLine($"tip down: linear {Down(small) * 1000:F2} mm, large {Down(big) * 1000:F2} mm (elastica {across * 60:F2} mm); σ {small.MaxVonMises / 1e6:F1} / {big.MaxVonMises / 1e6:F1} MPa; {big.Assumptions.First(a => a.Contains("Cauchy"))}");
            Assert.InRange(Down(small), 0.64 * 0.06, 0.70 * 0.06);   // 2/3 L
            Assert.InRange(Down(big), 0.97 * across * 0.06, 1.03 * across * 0.06);
            Assert.DoesNotContain(big.Notes, n => n.Contains("yakınsamadı"));
        }
    }
}
