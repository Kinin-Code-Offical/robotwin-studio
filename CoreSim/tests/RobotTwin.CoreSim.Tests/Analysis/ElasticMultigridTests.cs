using System;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[cok-izgara] The multigrid preconditioner: the same answer as without it, in a fraction of the iterations, on a block, a thin tube and a held plate.</summary>
    public class ElasticMultigridTests
    {
        private readonly ITestOutputHelper _out;

        public ElasticMultigridTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("block")]
        [InlineData("tube")]
        [InlineData("plate")]
        public void TheSameAnswerInFarFewerIterations(string part)
        {
            var mesh = part switch
            {
                "block" => TetMesh.Box(Vec3.Zero, new Vec3(0.06, 0.04, 0.04), 12, 8, 8),
                "tube" => TetMesh.FromSolid(new MeshSolid(PrimitiveBuilder.Tube(20, 18.5, 8, 48).ToMeshModel(0.001), Vec3.Zero), 0.0045, 2),
                _ => TetMesh.Box(Vec3.Zero, new Vec3(0.1, 0.05, 0.002), 25, 13, 1)
            };
            var model = new ElasticModel(mesh, StructuralMaterial.For("ÇELİK"));
            model.Assemble();
            double low = mesh.Nodes.Min(n => n.X);
            model.FixNodes(n => n.X < low + 0.002);
            var f = new double[3 * mesh.Nodes.Count];
            model.AddBodyAcceleration(f, new Vec3(1, 2, -9.81));
            double[] u = new double[f.Length], v = new double[f.Length];
            var watch = Stopwatch.StartNew();
            var grid = ElasticMultigrid.TryBuild(model.Stiffness!, mesh.Nodes, model.Fixed);
            Assert.NotNull(grid);
            double built = watch.Elapsed.TotalSeconds;
            watch.Restart();
            var fast = ConjugateGradient.Solve(model.Stiffness!, f, u, model.Fixed, 1e-9, 1000, default, grid);
            double with = watch.Elapsed.TotalSeconds;
            watch.Restart();
            var plain = ConjugateGradient.Solve(model.Stiffness!, f, v, model.Fixed, 1e-9);
            double top = v.Max(Math.Abs), off = Enumerable.Range(0, u.Length).Max(i => Math.Abs(u[i] - v[i])) / top;
            _out.WriteLine($"{part}: {f.Length} unknowns, {grid!.Levels} levels (complexity {grid.Complexity:F2}), built in {built:F2} s; {fast.Iterations} iterations {with:F2} s, without it {plain.Iterations} in {watch.Elapsed.TotalSeconds:F2} s; answers apart {off:E1}");
            Assert.True(fast.Converged);
            Assert.True(off < 1e-5);
            Assert.True(fast.Iterations < plain.Iterations / 5);
        }
    }
}
