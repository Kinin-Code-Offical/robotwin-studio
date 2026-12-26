using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [lif-esnekligi] Wood is a dozen times softer across its fibres than along them: a block pulled askew to them stretches as the closed form says, a
    /// strip across them hangs as much deeper, and a clamp opens a board along its grain by the little its side is really held.
    /// </summary>
    public class FibreStiffnessTests
    {
        private readonly ITestOutputHelper _out;

        public FibreStiffnessTests(ITestOutputHelper output) => _out = output;

        private static StructuralMaterial Pine => StructuralMaterial.For("AHŞAP");

        private static ElasticModel Bar(double l, double b, double h, int nl, int nb, int nh, StructuralMaterial m, Vec3 grain) =>
            new ElasticModel(TetMesh.Box(new Vec3(0, -b / 2, -h / 2), new Vec3(l, b / 2, h / 2), nl, nb, nh, 2), m) { Weak = WeakPlanes.Of(m, grain) };

        /// <summary>A block pulled at both ends, its sides free: the stress is the pull everywhere, whatever the fibres' way, and it stretches by 1/E(θ).</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(20)]
        [InlineData(45)]
        [InlineData(70)]
        [InlineData(90)]
        public void ABlockPulledAskewToItsFibresStretchesAsTheClosedFormSays(double degrees)
        {
            double a = degrees * Math.PI / 180, l = 0.04, b = 0.02, pull = 1e6;
            var m = Pine;
            var model = Bar(l, b, b, 4, 2, 2, m, new Vec3(Math.Cos(a), 0.6 * Math.Sin(a), 0.8 * Math.Sin(a)));
            var f = new double[model.DofCount];
            model.AddTraction(f, q => q.X > l - 1e-9, new Vec3(pull, 0, 0));
            model.AddTraction(f, q => q.X < 1e-9, new Vec3(-pull, 0, 0));
            var u = model.Solve(f, model.ThreeTwoOne()).Displacement;
            var s = model.StressOf(u).Stress;
            double worst = 0;
            for (int i = 0; i < s.Length; i++) worst = Math.Max(worst, Math.Abs(s[i] - (i % 6 == 0 ? pull : 0)));
            // the strain along it, from the work its ends' pull has done
            double work = 0;
            for (int i = 0; i < f.Length; i++) work += f[i] * u[i];
            double e = pull * pull * l * b * b / work, c = Math.Cos(a), hand = 1 / (Math.Pow(c, 4) / m.E + Math.Pow(1 - c * c, 2) / (m.E * m.AcrossShare) + c * c * (1 - c * c) * (1 / (m.E * m.SlideStiffness) - 2 * m.Nu / m.E));
            _out.WriteLine($"{degrees}°: E {e / 1e9:F4} GPa (by hand {hand / 1e9:F4}, lengthwise {m.Lengthwise(c).E / 1e9:F4}); the stress at most {worst / pull:E1} of the pull away");
            if (degrees == 45) ValidationRecord.Row("fem.fibres-askew", hand / 1e9, e / 1e9, "GPa", 4, 2);
            Assert.InRange(e / hand, 1 - 1e-6, 1 + 1e-6);
            Assert.InRange(m.Lengthwise(c).E / hand, 1 - 1e-9, 1 + 1e-9);
            Assert.True(worst < 1e-5 * pull, $"{worst / pull:E1}");
        }

        [Fact]
        public void AStrainsStressGivesTheStrainBack()
        {
            var random = new Random(3);
            double worst = 0;
            foreach (string name in new[] { "AHŞAP", "BALSA", "KARBON" })
                for (int i = 0; i < 50; i++)
                {
                    var m = StructuralMaterial.For(name);
                    var way = FibreStiffness.Of(m, new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5))!;
                    var e = Enumerable.Range(0, 6).Select(_ => 1e-3 * (random.NextDouble() - 0.5)).ToArray();
                    double tr = way.Lame * (e[0] + e[1] + e[2]);
                    var s = new[] { tr + 2 * way.Shear * e[0], tr + 2 * way.Shear * e[1], tr + 2 * way.Shear * e[2], way.Shear * e[3], way.Shear * e[4], way.Shear * e[5] };
                    way.AddStress(e[0], e[1], e[2], e[3], e[4], e[5], s, 0);
                    var back = new double[6];
                    way.Strain(s, 0, back, 0);
                    for (int k = 0; k < 6; k++) worst = Math.Max(worst, Math.Abs(back[k] - e[k]) / 1e-3);
                    double work = Enumerable.Range(0, 6).Sum(k => s[k] * e[k]);
                    Assert.True(work > 0);
                    Assert.InRange(way.Compliance(s[0], s[1], s[2], s[3], s[4], s[5]) / work, 1 - 1e-9, 1 + 1e-9);
                }

            Assert.True(worst < 1e-9, $"{worst:E1}");
        }

        /// <summary>
        /// A pine lath held at one end and pressed at the other: along its grain it is what breaks its fibres that counts, across it what splits it. The
        /// clamp stops its side from narrowing: with the stiffness it has along them that way too, it was opened six times as much as it bears.
        /// </summary>
        [Fact]
        public void ALathHeldAtItsEndIsNotSplitByTheClamp()
        {
            const double l = 0.12, b = 0.016, h = 0.008, force = 5;
            var m = Pine;
            double bending = 6 * force * l / (b * h * h);
            FemSolution Held(Vec3 grain, double p, out double tip, StructuralMaterial? other = null)
            {
                var model = Bar(l, b, h, 30, 4, 4, other ?? m, grain);
                model.FixNodes(q => q.X < 1e-9);
                var f = new double[model.DofCount];
                model.AddTraction(f, q => q.X > l - 1e-9, new Vec3(0, 0, -p / (b * h)));
                var sol = model.StressOf(model.Solve(f, model.Fixed).Displacement);
                tip = -Enumerable.Range(0, model.Mesh.Nodes.Count).Where(i => model.Mesh.Nodes[i].X > l - 1e-9).Average(i => sol.Displacement[3 * i + 2]);
                return sol;
            }

            double Hand(double cosine, double p)
            {
                var lengthwise = m.Lengthwise(cosine);
                double i = b * h * h * h / 12;
                return p * l * l * l / (3 * lengthwise.E * i) + 1.2 * p * l / (lengthwise.ShearModulus * b * h);
            }

            var along = Held(Vec3.UnitX, force, out double sag);
            var across = Held(Vec3.UnitY, force, out double deep);
            var alike = m.Clone();
            alike.AcrossShare = 1;
            var before = Held(Vec3.UnitX, force, out _, alike);
            double used = bending / m.Ultimate;
            _out.WriteLine($"σ {bending / 1e6:F1} MPa, {used:F3} of its strength. Along the grain: tip {sag * 1000:F3} mm (by hand {Hand(1, force) * 1000:F3}), it splits at {along.Split:F3} (as stiff every way {before.Split:F3}); " +
                           $"across it: tip {deep * 1000:F3} mm (by hand {Hand(0, force) * 1000:F3}), {across.Split:F3} (by hand {bending / m.Ultimate / m.OpensShare:F3})");
            ValidationRecord.Row("fem.wood-across", Hand(0, force) * 1000, deep * 1000, "mm", 3, 2);
            Assert.InRange(sag / Hand(1, force), 0.97, 1.03);
            Assert.InRange(deep / Hand(0, force), 0.95, 1.05);
            Assert.InRange(across.Split / (used / m.OpensShare), 0.95, 1.25);   // the clamp's corner over the beam's
            Assert.True(along.Split < 3 * used, $"{along.Split / used:F1} times its use");
            Assert.True(before.Split > 6 * used);
        }

        /// <summary>A sheet of it: bent freely one way it is as stiff as its length, 1/Q⁻¹; a sheet as stiff every way gives E/(1 − ν²), ν·E/(1 − ν²) and G.</summary>
        [Fact]
        public void ASheetsStiffnessIsThatOfItsPlaneStress()
        {
            var m = Pine;
            var (first, second, both, shear) = FibreStiffness.Of(m, Vec3.UnitX)!.InPlane();
            double d = 1 - m.Nu * m.Nu * m.AcrossShare;
            Assert.Equal(m.E / d, first, m.E * 1e-9);
            Assert.Equal(m.E * m.AcrossShare / d, second, m.E * 1e-9);
            Assert.Equal(m.Nu * m.E * m.AcrossShare / d, both, m.E * 1e-9);
            Assert.Equal(m.E * m.SlideStiffness, shear, m.E * 1e-9);
            var end = FibreStiffness.Of(m, Vec3.UnitZ)!.InPlane();   // end grain
            Assert.Equal(end.First, end.Second, m.E * 1e-9);
            Assert.Equal(m.E * m.AcrossShare, end.First - end.Both * end.Both / end.Second, m.E * 1e-9);
        }

        /// <summary>Bent far, its tangent is the slope of its own forces, and a small load gives the linear answer; turned as a whole it bears nothing.</summary>
        [Fact]
        public void BentFarItIsTheSameMaterial()
        {
            const double l = 0.06, b = 0.01;
            var m = Pine;
            var model = Bar(l, b, b, 8, 2, 2, m, new Vec3(0.8, 0, 0.6));
            model.FixNodes(q => q.X < 1e-9);
            var f = new double[model.DofCount];
            model.AddTraction(f, q => q.X > l - 1e-9, new Vec3(0, 0, -100));
            var linear = model.Solve(f, model.Fixed).Displacement;
            var small = model.SolveLarge(f, model.Fixed, 1);
            double worst = 0, most = linear.Max(Math.Abs);
            for (int i = 0; i < linear.Length; i++) worst = Math.Max(worst, Math.Abs(small.Displacement[i] - linear[i]));
            var big = f.Select(x => x * 20000).ToArray();
            var far = model.SolveLarge(big, model.Fixed, 8);
            _out.WriteLine($"small: {worst / most:E1} apart, {small.Iterations} iterations; far: {far.Displacement.Max(Math.Abs) * 1000:F1} mm in {far.Iterations} iterations");
            Assert.True(small.Converged && far.Converged);
            Assert.True(worst < 1e-3 * most);
            Assert.True(far.Displacement.Max(Math.Abs) > 0.1 * l);
            Assert.True(far.Iterations <= 64, $"{far.Iterations}");

            var turned = new double[model.DofCount];
            double c = Math.Cos(0.7), s = Math.Sin(0.7);
            for (int i = 0; i < model.Mesh.Nodes.Count; i++)
            {
                var q = model.Mesh.Nodes[i];
                (turned[3 * i], turned[3 * i + 2]) = (c * q.X - s * q.Z - q.X, s * q.X + c * q.Z - q.Z);
            }

            Assert.True(model.LargeStress(turned).Max(Math.Abs) < 1);
        }
    }
}
