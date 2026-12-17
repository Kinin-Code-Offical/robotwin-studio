using System;
using System.Collections.Generic;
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
    /// [tabaka-ag] A part brought in as triangles that is one sheet made thick is meshed through its walls: a tube of rounded corners twists as
    /// Bredt says a closed thin wall does, a printed box with rounded edges has a few thousand elements where the grid had tens of thousands and
    /// rings as that grid did, and a box with a post inside is not taken for a sheet.
    /// </summary>
    public class SheetMeshTests
    {
        private readonly ITestOutputHelper _out;

        public SheetMeshTests(ITestOutputHelper output) => _out = output;

        private static readonly StructuralMaterial Pla = StructuralMaterial.For("PLA");

        /// <summary>The cells the render gives a part left to the program (StressJob: 700 of them over its bounds).</summary>
        private static double Cell(Solid s)
        {
            var b = s.Bounds.Size;
            return TetMesh.CellFor(s, Math.Pow(b.X * b.Y * b.Z / 700, 1.0 / 3));
        }

        /// <summary>A square of side <paramref name="side"/> with corners rounded to <paramref name="r"/>, twelve facets a corner, round from the x axis.</summary>
        private static List<(double X, double Y)> Square(double side, double r)
        {
            var loop = new List<(double, double)>();
            double c = side / 2 - r;
            for (int corner = 0; corner < 4; corner++)
            {
                double cx = corner == 0 || corner == 3 ? c : -c, cy = corner < 2 ? c : -c;
                for (int k = 0; k <= 12; k++)
                {
                    double a = Math.PI / 2 * (corner + k / 12.0);
                    loop.Add((cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
                }
            }

            return loop;
        }

        /// <summary>A tube of that section, <paramref name="side"/> outside, its wall <paramref name="wall"/> thick, <paramref name="length"/> long along z, open at both ends (m).</summary>
        private static MeshSolid Tube(double side, double r, double wall, double length)
        {
            var outer = Square(side, r);
            var inner = Square(side - 2 * wall, r - wall);
            var m = new MeshModel();
            int n = outer.Count;
            int V(double x, double y, double z)
            {
                m.Vertices.Add(new Vec3(x, y, z));
                return m.Vertices.Count - 1;
            }

            var o0 = outer.Select(p => V(p.X, p.Y, 0)).ToArray();
            var o1 = outer.Select(p => V(p.X, p.Y, length)).ToArray();
            var i0 = inner.Select(p => V(p.X, p.Y, 0)).ToArray();
            var i1 = inner.Select(p => V(p.X, p.Y, length)).ToArray();
            void Quad(int a, int b, int c, int d)
            {
                m.AddTriangle(a, b, c);
                m.AddTriangle(a, c, d);
            }

            for (int k = 0; k < n; k++)
            {
                int q = (k + 1) % n;
                Quad(o0[k], o0[q], o1[q], o1[k]);   // outside, looking out
                Quad(i0[q], i0[k], i1[k], i1[q]);   // inside, looking in
                Quad(o1[k], o1[q], i1[q], i1[k]);   // the top rim
                Quad(o0[q], o0[k], i0[k], i0[q]);   // the bottom rim
            }

            return new MeshSolid(m, Vec3.Zero);
        }

        /// <summary>
        /// A tube of rounded corners, held at one end and twisted at the other: in its middle it turns as Bredt's closed thin wall does, θ' =
        /// T / (G J), J = 4 A² t / S with A the area its wall's middle encloses and S that middle's length. On the grid its corners were climbed in
        /// steps of a third of the wall along every axis.
        /// </summary>
        [Fact]
        public void ATubeOfRoundedCornersTwistsAsBredtSays()
        {
            double side = 0.03, r = 0.006, wall = 0.0012, length = 0.2, torque = 0.1;
            var tube = Tube(side, r, wall, length);
            Assert.True(TetMesh.IsSheet(tube));
            var mesh = TetMesh.FromSolid(tube, Cell(tube), 2);
            var q = mesh.Quality();
            var model = new ElasticModel(mesh, Pla.Clone());
            model.FixNodes(p => p.Z < 1e-7);
            var lc = new FemLoadCase { InertiaRelief = false };   // held at its foot: nothing of the torque goes into turning it as a whole
            var end = Enumerable.Range(0, mesh.Nodes.Count).Where(i => mesh.Nodes[i].Z > length - 1e-7).ToList();
            double sum = end.Sum(i => mesh.Nodes[i].X * mesh.Nodes[i].X + mesh.Nodes[i].Y * mesh.Nodes[i].Y);
            foreach (int i in end) lc.NodeLoads.Add((i, new Vec3(-mesh.Nodes[i].Y, mesh.Nodes[i].X, 0) * (torque / sum)));
            model.Assemble(default);
            var u = model.Solve(lc).Displacement;

            double Turn(double z)
            {
                double s = 0;
                int count = 0;
                for (int i = 0; i < mesh.Nodes.Count; i++)
                {
                    var p = mesh.Nodes[i];
                    if (Math.Abs(p.Z - z) > 0.08 * length) continue;
                    s += (p.X * u[3 * i + 1] - p.Y * u[3 * i]) / (p.X * p.X + p.Y * p.Y);
                    count++;
                }

                return s / count;
            }

            double rate = (Turn(0.75 * length) - Turn(0.45 * length)) / (0.3 * length);
            double mid = side - wall, rm = r - wall / 2, area = mid * mid - (4 - Math.PI) * rm * rm, round = 4 * (mid - 2 * rm) + 2 * Math.PI * rm;
            double g = Pla.E / (2 * (1 + Pla.Nu)), bredt = torque / (g * 4 * area * area * wall / round);
            _out.WriteLine($"{mesh.Elements.Count} elements, worst aspect {q.WorstAspect:0}: {rate:0.0000} rad/m, Bredt {bredt:0.0000} rad/m");
            Assert.True(mesh.Elements.Count < 40000);
            Assert.True(q.WorstAspect < 30);
            Assert.InRange(rate / bredt, 0.97, 1.03);
        }

        /// <summary>A printed box (100 × 60 × 30 mm, every edge rounded to 6 mm, open at the top, 1.5 mm walls).</summary>
        private static MeshSolid Box(bool post)
        {
            var box = PrimitiveBuilder.RoundedBox(100, 60, 30, 6, 8, false).Translate(new Vec3(0, 0, 15));
            MeshEdit.DeleteFaces(box, Enumerable.Range(0, box.Faces.Count).Where(f => box.FaceNormal(f).Z > 0.999).ToArray());
            MeshCut.Solidify(box, 1.5);
            if (post) box = Csg.Union(box, PrimitiveBuilder.Cylinder(4, 20, 24).Translate(new Vec3(30, 0, 11)));
            return new MeshSolid(box.ToMeshModel(0.001), Vec3.Zero);
        }

        /// <summary>
        /// The box had 44 thousand elements on the grid, some of them flat as paper, and its solve took a minute and a half and 4.5 gigabytes:
        /// through its walls it has a few thousand of good shape, and rings first within 2 % of that grid's 296.4 Hz on the same cells.
        /// </summary>
        [Fact]
        public void APrintedBoxOfRoundedEdgesIsMeshedThroughItsWalls()
        {
            var box = Box(false);
            Assert.True(TetMesh.IsSheet(box));
            var mesh = TetMesh.FromSolid(box, Cell(box), 2);
            var q = mesh.Quality();
            var model = new ElasticModel(mesh, Pla.Clone());
            model.Assemble(default);
            var f = model.NaturalFrequencies(8, null, true).Frequencies.Where(x => x > 1).ToArray();
            _out.WriteLine($"{mesh.Elements.Count} elements, worst aspect {q.WorstAspect:0}, first {f[0]:0.0} Hz");
            Assert.True(mesh.Elements.Count < 15000);
            Assert.True(q.WorstAspect < 30);
            Assert.InRange(f[0] / 296.4, 0.98, 1.02);
        }

        /// <summary>A post standing inside the box makes it more than one sheet made thick: it is meshed on the grid as before.</summary>
        [Fact]
        public void ABoxWithAPostIsNotASheet()
        {
            Assert.False(TetMesh.IsSheet(Box(true)));
        }
    }
}
