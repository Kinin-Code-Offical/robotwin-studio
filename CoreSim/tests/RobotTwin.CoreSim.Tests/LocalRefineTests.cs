using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-ag-iyilestirme] Local refinement by longest-edge bisection: a 20 mm cube meshed at 4 mm and refined to 0.5 mm in
    /// one corner reaches the size there, stays conforming (each face shared by at most two elements, its boundary the
    /// cube's whole surface), keeps its volume and its elements sound, and passes the patch test (a pull gives a uniform
    /// stress through the graded mesh); a sphere refined under its bottom keeps its new boundary nodes on the sphere.
    /// </summary>
    public class LocalRefineTests
    {
        private const double S = 0.02;
        private readonly ITestOutputHelper _out;

        public LocalRefineTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ACornerRefinedByBisectionIsFineThereAndSoundEverywhere()
        {
            var cube = new BoxSolid(Vec3.Zero, new Vec3(S, S, S));
            var region = new RefineRegion(Vec3.Zero, new Vec3(0.004, 0.004, 0.004), 0.0005);
            var mesh = TetMesh.FromSolidLocal(cube, 0.004, new[] { region }, order: 1);

            double longest = 0;
            foreach (var el in mesh.Elements)
            {
                var c = (mesh.Nodes[el[0]] + mesh.Nodes[el[1]] + mesh.Nodes[el[2]] + mesh.Nodes[el[3]]) * 0.25;
                if (c.X > region.Max.X || c.Y > region.Max.Y || c.Z > region.Max.Z) continue;
                for (int k = 0; k < 6; k++) longest = Math.Max(longest, (mesh.Nodes[el[TetMesh.Edges[k, 0]]] - mesh.Nodes[el[TetMesh.Edges[k, 1]]]).Length);
            }

            // conforming: no face of three nodes in more than two elements; the boundary is the cube's surface
            var faces = new Dictionary<(int, int, int), int>();
            int[][] fx = { new[] { 1, 2, 3 }, new[] { 0, 3, 2 }, new[] { 0, 1, 3 }, new[] { 0, 2, 1 } };
            foreach (var el in mesh.Elements)
                foreach (var f in fx)
                {
                    var k = new[] { el[f[0]], el[f[1]], el[f[2]] }.OrderBy(x => x).ToArray();
                    var key = (k[0], k[1], k[2]);
                    faces[key] = faces.TryGetValue(key, out int n) ? n + 1 : 1;
                }

            double boundary = faces.Where(kv => kv.Value == 1).Sum(kv => 0.5 * (mesh.Nodes[kv.Key.Item2] - mesh.Nodes[kv.Key.Item1]).Cross(mesh.Nodes[kv.Key.Item3] - mesh.Nodes[kv.Key.Item1]).Length);
            var q = mesh.Quality();
            _out.WriteLine($"{mesh.Elements.Count} elements; longest edge in the corner {longest * 1000:F3} mm; volume {mesh.Volume() * 1e9:F3} mm³; boundary {boundary * 1e6:F3} mm²; {q.Summary}");
            Assert.True(longest <= region.Size * (1 + 1e-9), $"{longest * 1000:F3} mm");
            Assert.True(faces.Values.All(n => n <= 2), "conforming");
            Assert.InRange(boundary, 6 * S * S * (1 - 1e-9), 6 * S * S * (1 + 1e-9));
            Assert.InRange(mesh.Volume(), S * S * S * (1 - 1e-9), S * S * S * (1 + 1e-9));
            Assert.True(q.WorstScaledJacobian > 0.05, $"worst scaled Jacobian {q.WorstScaledJacobian:F3}");
        }

        [Fact]
        public void TheGradedMeshPassesThePatchTest()
        {
            var cube = new BoxSolid(Vec3.Zero, new Vec3(S, S, S));
            var mesh = TetMesh.FromSolidLocal(cube, 0.005, new[] { new RefineRegion(new Vec3(0.006, 0.006, 0.006), new Vec3(0.012, 0.012, 0.012), 0.0012) });
            var model = new ElasticModel(mesh, new StructuralMaterial { Name = "steel", E = 200e9, Nu = 0.3, Yield = 250e6, Density = 7850 });
            model.FixNodes(p => p.X < 1e-9, x: true, y: false, z: false);
            model.FixNodes(p => p.Y < 1e-9, x: false, y: true, z: false);
            model.FixNodes(p => p.Z < 1e-9, x: false, y: false, z: true);
            var f = new double[model.DofCount];
            model.AddTraction(f, p => p.X > S - 1e-9, new Vec3(1e8, 0, 0));
            var sol = model.Solve(f, model.Fixed);
            double worst = 0;
            var gu = new double[9];
            var e = new double[6];
            var s = new double[6];
            for (int el = 0; el < mesh.Elements.Count; el++)
                foreach (var (l, _) in ElasticModel.ElementRule.Take(4))
                {
                    model.ElementFields(el, l, sol.Displacement, gu, e, s);
                    worst = Math.Max(worst, Math.Abs(s[0] - 1e8) / 1e8);
                }

            _out.WriteLine($"{mesh.Elements.Count} quadratic elements, finest {mesh.MinElementSize * 1000:F2} mm: σxx within {worst * 100:E2} % of the pull");
            Assert.True(worst < 1e-6, $"off by {worst}");
        }

        [Fact]
        public void ASphereRefinedUnderItsBottomKeepsItsSurface()
        {
            const double r = 0.01;
            var sphere = new SphereSolid(Vec3.Zero, r);
            var mesh = TetMesh.FromSolidLocal(sphere, 0.002, new[] { new RefineRegion(new Vec3(-0.003, -0.003, -r - 0.001), new Vec3(0.003, 0.003, -r + 0.0015), 0.0003) });
            var low = mesh.SurfaceNodes.Where(n => mesh.Nodes[n].Z < -r + 0.001 && Math.Abs(mesh.Nodes[n].X) < 0.002 && Math.Abs(mesh.Nodes[n].Y) < 0.002).ToList();
            double off = low.Max(n => Math.Abs(mesh.Nodes[n].Length - r));
            var q = mesh.Quality();
            _out.WriteLine($"{mesh.Elements.Count} elements, {low.Count} surface nodes under the bottom, farthest {off * 1e6:F2} µm off the sphere; finest {mesh.MinElementSize * 1000:F3} mm; {q.Summary}");
            Assert.True(low.Count > 50, "fine there");
            Assert.True(off < 0.01 * 0.0003, $"{off * 1e6:F2} µm off");
            Assert.True(q.WorstScaledJacobian > 0.02, $"worst scaled Jacobian {q.WorstScaledJacobian:F3}");
        }
    }
}
