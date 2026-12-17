using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [donel-ag] A part turned about an axis is meshed on rings: a rod a few cells across bends as theory says, both ways alike; a tube and a cup
    /// brought in as triangles are meshed whole; a cup with a window in its wall is not taken for a turned part.
    /// </summary>
    public class TurnedMeshTests
    {
        private readonly ITestOutputHelper _out;

        public TurnedMeshTests(ITestOutputHelper output) => _out = output;

        private static readonly StructuralMaterial Pla = StructuralMaterial.For("PLA");

        /// <summary>The cells the render gives a part left to the program (StressJob: 700 of them over its bounds).</summary>
        private static double Cell(Solid s)
        {
            var b = s.Bounds.Size;
            return TetMesh.CellFor(s, Math.Pow(b.X * b.Y * b.Z / 700, 1.0 / 3));
        }

        /// <summary>The lowest frequencies of the free part (Hz), its rigid ones left out.</summary>
        private static double[] Modes(TetMesh mesh)
        {
            var model = new ElasticModel(mesh, Pla.Clone());
            model.Assemble(default);
            return model.NaturalFrequencies(8, null, true).Frequencies.Where(f => f > 1).ToArray();
        }

        /// <summary>
        /// Timoshenko's first bending frequency of a free round bar or tube: Euler–Bernoulli's (4.730² / 2πL² · √(EI/ρA)), less the shear and the
        /// turning of its sections, ½ (4.730 r/L)² (1 + E/κG) with r its sections' radius of gyration and κ Cowper's.
        /// </summary>
        private static double Bending(double ro, double ri, double l)
        {
            double a = Math.PI * (ro * ro - ri * ri), i = Math.PI * (Math.Pow(ro, 4) - Math.Pow(ri, 4)) / 4, lambda = 4.7300408, nu = Pla.Nu;
            double m = ri / ro, kappa = 6 * (1 + nu) * (1 + m * m) * (1 + m * m) / ((7 + 6 * nu) * (1 + m * m) * (1 + m * m) + (20 + 12 * nu) * m * m);
            double euler = lambda * lambda / (2 * Math.PI * l * l) * Math.Sqrt(Pla.E * i / (Pla.Density * a));
            double r = Math.Sqrt(i / a) * lambda / l;
            return euler * (1 - 0.5 * r * r * (1 + 2 * (1 + nu) / kappa));
        }

        /// <summary>A cup of 48 facets: <paramref name="ro"/> outside, its wall and floor <paramref name="wall"/> thick, open at the top (mm).</summary>
        private static PolyMesh Cup(double ro, double tall, double wall) =>
            Csg.Difference(PrimitiveBuilder.Cylinder(ro, tall, 48), PrimitiveBuilder.Cylinder(ro - wall, tall, 48).Translate(new Vec3(0, 0, wall)));

        /// <summary>
        /// A rod one to four cells across, as the glider's push rod (Ø2 × 430 mm), its tail boom and the trainer's legs of wire are: on the grid it was
        /// a square of a fifth less than the rod, its first bending 11 % low and its two ways apart by 2 %.
        /// </summary>
        [Theory]
        [InlineData(2, 430)]
        [InlineData(3, 84.5)]
        [InlineData(8, 500)]
        [InlineData(12, 300)]
        public void ARodAFewCellsAcrossBendsAsTheorySays(double mm, double longMm)
        {
            double d = mm / 1000, l = longMm / 1000;
            var rod = Solid.Cylinder(d / 2, l);
            double h = Cell(rod);
            var mesh = TetMesh.FromSolid(rod, h, 2);
            var f = Modes(mesh);
            double theory = Bending(d / 2, 0, l);
            _out.WriteLine($"Ø{mm}×{longMm} mm on {h * 1000:0.00} mm cells: {mesh.Elements.Count} elements, {f[0]:0.0} and {f[1]:0.0} Hz, theory {theory:0.0} Hz");
            Assert.True(d < TetMesh.RodCells * h);
            Assert.InRange(f[0] / theory, 0.99, 1.01);
            Assert.InRange(f[1] / f[0], 1, 1.005);
        }

        /// <summary>A tube brought in as 48 facets, 2 mm walls on cells six times as long: whole, it bends as theory says.</summary>
        [Fact]
        public void ATubeBroughtInAsTrianglesBendsAsTheorySays()
        {
            var tube = new MeshSolid(PrimitiveBuilder.Tube(20, 18, 1000, 48).ToMeshModel(0.001), Vec3.Zero);
            double h = Cell(tube);
            var mesh = TetMesh.FromSolid(tube, h, 2);
            var f = Modes(mesh);
            double theory = Bending(0.02, 0.018, 1.0);
            _out.WriteLine($"tube on {h * 1000:0.00} mm cells: {mesh.Elements.Count} elements, filled {mesh.Filled:0.000}, {f[0]:0.00} and {f[1]:0.00} Hz, theory {theory:0.00} Hz");
            Assert.InRange(f[0] / theory, 0.985, 1.015);
            Assert.InRange(f[1] / f[0], 1, 1.005);
        }

        /// <summary>
        /// A cup of 1 mm walls brought in as triangles had no mesh on the render's cells: whole now, and its two ways of going oval (the lowest it
        /// rings at) alike.
        /// </summary>
        [Theory]
        [InlineData(40, 120, 1.0)]
        [InlineData(50, 200, 0.6)]
        [InlineData(35, 100, 2.5)]
        public void ACupBroughtInAsTrianglesIsMeshedWhole(double ro, double tall, double wall)
        {
            var cup = new MeshSolid(Cup(ro, tall, wall).ToMeshModel(0.001), Vec3.Zero);
            double h = Cell(cup);
            var mesh = TetMesh.FromSolid(cup, h, 2);
            double share = Math.Sin(2 * Math.PI / 48) * 48 / (2 * Math.PI), volume = share * Math.PI * (ro * ro * tall - (ro - wall) * (ro - wall) * (tall - wall)) * 1e-9;
            var f = Modes(mesh);
            var q = mesh.Quality();
            _out.WriteLine($"Ø{2 * ro}×{tall}/{wall} mm on {h * 1000:0.00} mm cells: {mesh.Elements.Count} elements, volume {mesh.Volume() / volume:0.000} of the cup's, worst aspect {q.WorstAspect:0}, {f[0]:0.0} and {f[1]:0.0} Hz");
            Assert.InRange(mesh.Volume() / volume, 0.98, 1.02);
            Assert.InRange(f[1] / f[0], 1, 1.015);
            Assert.True(q.WorstAspect < 30);
        }

        /// <summary>A cup with a window in its wall, between the turns its distance is compared at, is no turned part: no element stands in the window.</summary>
        [Fact]
        public void ACupWithAWindowIsNotTurned()
        {
            var window = PrimitiveBuilder.Box(10, 10, 20).Translate(new Vec3(40 * Math.Cos(Math.PI / 9), 40 * Math.Sin(Math.PI / 9), 0));
            var cup = new MeshSolid(Csg.Difference(Cup(40, 120, 1.0), window).ToMeshModel(0.001), Vec3.Zero);
            var mesh = TetMesh.FromSolid(cup, Cell(cup), 2);
            double far = 0;
            foreach (var e in mesh.Elements) far = Math.Max(far, cup.Distance((mesh.Nodes[e[0]] + mesh.Nodes[e[1]] + mesh.Nodes[e[2]] + mesh.Nodes[e[3]]) / 4));
            _out.WriteLine($"{mesh.Elements.Count} elements, the farthest one's middle {far * 1000:0.00} mm out of the cup");
            Assert.True(far < 0.0005);
        }
    }
}
