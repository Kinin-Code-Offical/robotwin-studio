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
            foreach (string name in new[] { "AHŞAP", "BALSA", "KARBON", "MDF", "KONTRPLAK" })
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

        /// <summary>
        /// [katman-esnekligi] MDF and plywood are their board's modulus in its plane and a fraction of it through the layers: a block of it pulled along,
        /// through and askew, and how it narrows.
        /// </summary>
        [Theory]
        [InlineData("MDF", 0)]
        [InlineData("MDF", 90)]
        [InlineData("MDF", 40)]
        [InlineData("KONTRPLAK", 0)]
        [InlineData("KONTRPLAK", 90)]
        [InlineData("KONTRPLAK", 40)]
        public void ALayeredBlockIsSoftThroughItsLayers(string material, double degrees)
        {
            double a = degrees * Math.PI / 180, l = 0.04, b = 0.02, pull = 1e5, c = Math.Cos(a);   // (the stack's angle to the pull)
            var m = StructuralMaterial.For(material);
            var model = Bar(l, b, b, 4, 2, 2, m, new Vec3(c, 0, Math.Sin(a)));
            var f = new double[model.DofCount];
            model.AddTraction(f, q => q.X > l - 1e-9, new Vec3(pull, 0, 0));
            model.AddTraction(f, q => q.X < 1e-9, new Vec3(-pull, 0, 0));
            var u = model.Solve(f, model.ThreeTwoOne()).Displacement;
            double work = 0;
            for (int i = 0; i < f.Length; i++) work += f[i] * u[i];
            double e = pull * pull * l * b * b / work;
            double hand = 1 / (Math.Pow(c, 4) / (m.E * m.AcrossShare) + Math.Pow(1 - c * c, 2) / m.E + c * c * (1 - c * c) * (1 / (m.E * m.SlideStiffness) - 2 * m.NuAcross / m.E));
            double Narrows(Func<Vec3, double> of, int way)
            {
                var nodes = model.Mesh.Nodes;
                double most = Enumerable.Range(0, nodes.Count).Where(i => of(nodes[i]) > b / 2 - 1e-9).Average(i => u[3 * i + way]), least = Enumerable.Range(0, nodes.Count).Where(i => of(nodes[i]) < -b / 2 + 1e-9).Average(i => u[3 * i + way]);
                return (least - most) / b / (pull / e);
            }

            double y = Narrows(q => q.Y, 1), z = Narrows(q => q.Z, 2);
            _out.WriteLine($"{material} {degrees}°: E {e / 1e6:F2} MPa (by hand {hand / 1e6:F2}, lengthwise {m.Lengthwise(c).E / 1e6:F2}); it narrows {y:F4} in the plane of its layers, {z:F4}");
            if (material == "MDF" && degrees == 0) ValidationRecord.Row("fem.mdf-through", hand / 1e6, e / 1e6, "MPa", 2, 2);
            Assert.InRange(e / hand, 1 - 1e-6, 1 + 1e-6);
            Assert.InRange(m.Lengthwise(c).E / hand, 1 - 1e-9, 1 + 1e-9);
            if (degrees == 0) Assert.InRange(y / (m.NuAcross * m.AcrossShare), 0.999, 1.001);
            if (degrees == 90)
            {
                Assert.InRange(y / m.Nu, 0.999, 1.001);
                Assert.InRange(z / m.NuAcross, 0.999, 1.001);
            }
        }

        /// <summary>
        /// [kontrplak-kayma] Plywood pulled in its own plane, askew to its plies by this much: as stiff along either way of them, softest between the two, where only
        /// their sliding holds: 1/E(θ) = (c⁴ + s⁴)/E + c²s²·(1/G − 2ν/E). And a square of it slid along its plies gives G.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(22.5)]
        [InlineData(45)]
        [InlineData(90)]
        public void PlywoodIsSoftestBetweenItsPliesWays(double degrees)
        {
            double t = degrees * Math.PI / 180, l = 0.04, b = 0.02, pull = 1e6, c = Math.Cos(t), s = Math.Sin(t);
            var m = StructuralMaterial.For("KONTRPLAK");
            double g = m.E * m.PlaneSlide!.Value;
            // the block's length lies along a way of the plies: it is the stress that is turned, pull·q⊗q, held by tractions on all its sides
            var model = Bar(l, b, b, 4, 2, 2, m, Vec3.UnitZ);
            var f = new double[model.DofCount];
            Vec3 q = new Vec3(c, s, 0);
            void Side(Func<Vec3, bool> at, Vec3 n) => model.AddTraction(f, at, q * (pull * q.Dot(n)));
            Side(p => p.X > l - 1e-9, Vec3.UnitX);
            Side(p => p.X < 1e-9, -Vec3.UnitX);
            Side(p => p.Y > b / 2 - 1e-9, Vec3.UnitY);
            Side(p => p.Y < -b / 2 + 1e-9, -Vec3.UnitY);
            var u = model.Solve(f, model.ThreeTwoOne()).Displacement;
            double work = 0;
            for (int i = 0; i < f.Length; i++) work += f[i] * u[i];
            double e = pull * pull * l * b * b / work, hand = 1 / ((c * c * c * c + s * s * s * s) / m.E + c * c * s * s * (1 / g - 2 * m.Nu / m.E));
            _out.WriteLine($"{degrees}°: E {e / 1e9:F4} GPa (by hand {hand / 1e9:F4}; alike all round {m.E / 1e9:F1})");
            if (degrees == 45) ValidationRecord.Row("fem.plywood-askew", hand / 1e9, e / 1e9, "GPa", 4, 2);
            Assert.InRange(e / hand, 1 - 1e-6, 1 + 1e-6);

            f = new double[model.DofCount];
            model.AddTraction(f, p => p.X > l - 1e-9, new Vec3(0, pull, 0));
            model.AddTraction(f, p => p.X < 1e-9, new Vec3(0, -pull, 0));
            model.AddTraction(f, p => p.Y > b / 2 - 1e-9, new Vec3(pull, 0, 0));
            model.AddTraction(f, p => p.Y < -b / 2 + 1e-9, new Vec3(-pull, 0, 0));
            u = model.Solve(f, model.ThreeTwoOne()).Displacement;
            work = 0;
            for (int i = 0; i < f.Length; i++) work += f[i] * u[i];
            Assert.InRange(pull * pull * l * b * b / work / g, 1 - 1e-6, 1 + 1e-6);
        }

        /// <summary>A short thick plywood shelf held at one end: it hangs by its bending and by its plies sliding over each other, PL³/3EI + 1.2·PL/GA.</summary>
        [Fact]
        public void AThickPlywoodStubSlidesInItsPlies()
        {
            const double l = 0.09, b = 0.03, h = 0.018, force = 100;
            var m = StructuralMaterial.For("KONTRPLAK");
            var model = Bar(l, b, h, 24, 6, 6, m, Vec3.UnitZ);
            model.FixNodes(q => q.X < 1e-9);
            var f = new double[model.DofCount];
            model.AddTraction(f, q => q.X > l - 1e-9, new Vec3(0, 0, -force / (b * h)));
            var u = model.Solve(f, model.Fixed).Displacement;
            double tip = -Enumerable.Range(0, model.Mesh.Nodes.Count).Where(i => model.Mesh.Nodes[i].X > l - 1e-9).Average(i => u[3 * i + 2]);
            double bends = force * l * l * l / (3 * m.E * b * h * h * h / 12), slides = 1.2 * force * l / (m.E * m.SlideStiffness * b * h);
            _out.WriteLine($"tip {tip * 1000:F4} mm; by hand {(bends + slides) * 1000:F4}, {slides / (bends + slides):P0} of it sliding (alike every way {(bends + slides * m.SlideStiffness * 2 * (1 + m.Nu)) * 1000:F4})");
            ValidationRecord.Row("fem.plywood-slides", (bends + slides) * 1000, tip * 1000, "mm", 4, 2);
            Assert.InRange(tip / (bends + slides), 0.97, 1.03);
        }

        /// <summary>[katman-esnekligi] What a crack lets go: G = K²/E in a material alike every way; along MDF's layers by its four compliances there.</summary>
        [Fact]
        public void ACrackBetweenLayersLetsGoWhatItsSoftSideStores()
        {
            var m = StructuralMaterial.For("MDF");
            double a11 = 1, a22 = 1 / m.AcrossShare, a66 = 1 / m.SlideStiffness, a12 = -m.NuAcross;
            double hand = m.E / (Math.Sqrt(a11 * a22 / 2) * Math.Sqrt(Math.Sqrt(a22 / a11) + (2 * a12 + a66) / (2 * a11)));
            double found = FibreStiffness.Of(m, Vec3.UnitZ)!.BesideCrack(Vec3.UnitX, Vec3.UnitZ);
            _out.WriteLine($"E' {found / 1e6:F2} MPa, by hand {hand / 1e6:F2}; K_c {Math.Sqrt(m.SplitEnergy * found) / 1e6:F4} MPa·√m");
            Assert.InRange(found / hand, 1 - 1e-9, 1 + 1e-9);
            var alike = m.Clone();
            (alike.AcrossShare, alike.SlideStiffness, alike.NuAcross) = (0.999999999, 1 / (2 * (1 + m.Nu)), m.Nu);
            Assert.InRange(FibreStiffness.Of(alike, new Vec3(1, 2, 3))!.BesideCrack(new Vec3(2, -1, 0), new Vec3(1, 2, -4)) / m.E, 1 - 1e-6, 1 + 1e-6);
        }

        /// <summary>A yielding study is worked out alike every way: it says so of a part that is not, of what lies in layers and of what has a grain, and of no other.</summary>
        [Theory]
        [InlineData("KONTRPLAK", "Akma hesabı kalınlığı katmanların düzlemi kadar sert sayar.")]
        [InlineData("AHŞAP", "Akma hesabı lifin yanını boyu kadar sert sayar.")]
        [InlineData("PLA", null)]
        public void AYieldingStudySaysItCountsThePartAlikeEveryWay(string material, string? says)
        {
            var part = CoreSim.Modeling.PrimitiveBuilder.Box(50, 20, 10);
            var study = new CoreSim.Analysis.Studies.PartStudy { Material = material, Kind = CoreSim.Analysis.Studies.PartStudy.Plastic, Weak = WeakPlanes.Of(StructuralMaterial.For(material), Vec3.UnitZ) };
            Assert.NotNull(study.Weak);
            var warnings = CoreSim.Analysis.Studies.PartStudyRunner.Check(part, study).Warnings;
            _out.WriteLine(string.Join(" | ", warnings));
            Assert.Equal(says == null ? 0 : 1, warnings.Count(w => w.StartsWith("Akma hesabı", StringComparison.Ordinal)));
            if (says != null) Assert.Contains(says, warnings);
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
        [Theory]
        [InlineData("AHŞAP")]
        [InlineData("KONTRPLAK")]
        public void BentFarItIsTheSameMaterial(string material)
        {
            const double l = 0.06, b = 0.01;
            var m = StructuralMaterial.For(material);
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
