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
    /// Bredt says a closed thin wall does, a printed box with rounded edges has half the grid's elements and rings as its mesh does as the cells
    /// halve, boxes of long fillets are meshed so too, the surface made again never turns from the part's, a bowl turned about its axis is
    /// meshed through its walls in a fraction of what its rings took, and a box with a post inside is not taken for a sheet.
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
            _out.WriteLine($"{mesh.Elements.Count} elements, worst aspect {q.WorstAspect:0}: {rate:0.00000} rad/m, Bredt {bredt:0.00000} rad/m, {rate / bredt:0.000} of it");
            Assert.True(mesh.Elements.Count < 40000);
            Assert.True(q.WorstAspect < 30);
            Assert.InRange(rate / bredt, 0.97, 1.03);
        }

        /// <summary>A printed box (mm), every edge rounded to <paramref name="r"/> in <paramref name="facets"/> facets, open at the top, its walls <paramref name="wall"/> thick.</summary>
        private static MeshSolid Box(double x, double y, double z, double r, int facets, double wall, bool post = false)
        {
            var box = PrimitiveBuilder.RoundedBox(x, y, z, r, facets, false).Translate(new Vec3(0, 0, z / 2));
            MeshEdit.DeleteFaces(box, Enumerable.Range(0, box.Faces.Count).Where(f => box.FaceNormal(f).Z > 0.999).ToArray());
            MeshCut.Solidify(box, wall);
            if (post) box = Csg.Union(box, PrimitiveBuilder.Cylinder(4, 20, 24).Translate(new Vec3(30, 0, 11)));
            return new MeshSolid(box.ToMeshModel(0.001), Vec3.Zero);
        }

        private static MeshSolid Box(bool post) => Box(100, 60, 30, 6, 8, 1.5, post);

        /// <summary>
        /// The box (100 × 60 × 30 mm, every edge rounded to 6 mm, 1.5 mm walls) had 44 thousand elements on the grid, some of them flat as paper,
        /// and its solve took a minute and a half and 4.5 gigabytes, and rang first at 296.4 Hz, 2.6 % above what its mesh gives as the cells
        /// halve (289.0 Hz): through its walls it has some twenty thousand of good shape and rings within 1 % of that.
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
            Assert.True(mesh.Elements.Count < 25000);
            Assert.True(q.WorstAspect < 30);
            Assert.InRange(f[0] / 289.0, 0.99, 1.01);
        }

        /// <summary>
        /// Boxes whose fillets run long, brought in as slivers from top to bottom: a fillet's middle asked no shorter edges than its ends, edges
        /// of a cell spanned it and the prisms on them turned inside out, and the boxes went to the grid (32 and 66 thousand elements, some 160
        /// and 420 times longer than high). Through their walls each has some twenty thousand of good shape, as much as the part.
        /// </summary>
        [Theory]
        [InlineData(134, 143, 59, 6.6, 2.6)]
        [InlineData(128, 44, 44, 12.7, 1.1)]
        public void BoxesOfLongFilletsAreMeshedThroughTheirWalls(double x, double y, double z, double r, double wall)
        {
            var box = Box(x, y, z, r, 10, wall);
            Assert.True(TetMesh.IsSheet(box));
            var mesh = TetMesh.FromSolid(box, Cell(box), 2);
            var q = mesh.Quality();
            double volume = 0;
            for (int t = 0; t < box.Model.TriangleCount; t++)
            {
                var (a, b, c) = box.Model.Triangle(t);
                volume += a.Dot(b.Cross(c)) / 6;
            }

            double held = mesh.Volume() / volume;
            _out.WriteLine($"{mesh.Elements.Count} elements, worst aspect {q.WorstAspect:0}, volume {held:0.0000} of the part's");
            Assert.True(mesh.Elements.Count < 30000);
            Assert.True(q.WorstAspect < 30);
            Assert.InRange(held, 0.99, 1.01);
        }

        /// <summary>
        /// A rounded box's surface made again: every triangle looks the way the surface under it does. Where two points meet halfway the one kept
        /// moves too, and its triangles are asked as well as the other's; each step is judged against the surface under it, not the triangle
        /// before it (small turns, each allowed, add up). Without that, fillets given short edges across them came out with thousands turned
        /// inside out, and the prisms on them with them.
        /// </summary>
        [Fact]
        public void ASurfaceMadeAgainLooksTheWayItWas()
        {
            var box = PrimitiveBuilder.RoundedBox(76, 77, 35, 8.6, 9, false).Translate(new Vec3(0, 0, 17.5));
            MeshEdit.DeleteFaces(box, Enumerable.Range(0, box.Faces.Count).Where(f => box.FaceNormal(f).Z > 0.999).ToArray());
            var model = box.ToMeshModel(0.001);
            var triangles = Enumerable.Range(0, model.TriangleCount).Select(t => new[] { model.Indices[3 * t], model.Indices[3 * t + 1], model.Indices[3 * t + 2] }).ToList();
            var remesh = new SurfaceRemesh(model.Vertices, triangles, 0.00667, 0.0024);
            remesh.Run();
            var (points, made) = remesh.Result();
            var under = new MeshBvh(model);
            int away = 0;
            foreach (var t in made)
            {
                var n = (points[t[1]] - points[t[0]]).Cross(points[t[2]] - points[t[0]]);
                Assert.True(under.ClosestPoint((points[t[0]] + points[t[1]] + points[t[2]]) / 3, 0.01, out _, out var normal, out _));
                if (!(n.Normalized().Dot(normal) > 0.5)) away++;
            }

            _out.WriteLine($"{made.Count} triangles, {away} looking away from the surface");
            Assert.Equal(0, away);
        }

        /// <summary>
        /// [kabuk-boy] A bowl, a hemisphere of 60 mm radius with 1.5 mm walls, turned about its axis: on rings its curved section was climbed in
        /// tens of thousands of cells (59 thousand elements, five minutes and 8 gigabytes for its vibration). Through its walls, as one sheet, its
        /// triangles no longer than half the length a curved wall bends over (√(R t)), it rings within 1 % of the 141.4 Hz its mesh gives on a
        /// quarter of the cells.
        /// </summary>
        [Fact]
        public void ABowlIsMeshedThroughItsWalls()
        {
            var shell = Csg.Difference(PrimitiveBuilder.Sphere(60, 48, 24), PrimitiveBuilder.Sphere(58.5, 48, 24));
            var bowl = new MeshSolid(Csg.Intersection(shell, PrimitiveBuilder.Box(130, 130, 65).Translate(new Vec3(0, 0, -32.5))).ToMeshModel(0.001), Vec3.Zero);
            Assert.True(TetMesh.IsSheet(bowl));
            var mesh = TetMesh.FromSolid(bowl, Cell(bowl), 2);
            var q = mesh.Quality();
            var model = new ElasticModel(mesh, Pla.Clone());
            model.Assemble(default);
            var f = model.NaturalFrequencies(8, null, true).Frequencies.Where(x => x > 1).ToArray();
            _out.WriteLine($"{mesh.Elements.Count} elements, worst aspect {q.WorstAspect:0}, first {f[0]:0.0} Hz");
            Assert.True(mesh.Elements.Count < 25000);
            Assert.True(q.WorstAspect < 30);
            Assert.InRange(f[0] / 141.4, 0.99, 1.01);
        }

        /// <summary>A post standing inside the box makes it more than one sheet made thick: it is meshed on the grid as before.</summary>
        [Fact]
        public void ABoxWithAPostIsNotASheet()
        {
            Assert.False(TetMesh.IsSheet(Box(true)));
        }
    }
}
