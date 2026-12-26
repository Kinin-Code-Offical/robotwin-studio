using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[genis-carpan] The factor of a part as wide as it is long: cut across its middle over and over, each piece a dense matrix of its own.</summary>
    public class NestedCholeskyTests
    {
        private readonly ITestOutputHelper _out;

        public NestedCholeskyTests(ITestOutputHelper output) => _out = output;

        private static ElasticModel Ball(double across, double nu = 0.3)
        {
            var material = StructuralMaterial.For("ÇELİK").Clone();
            material.Nu = nu;
            var model = new ElasticModel(TetMesh.FromSolid(new SphereSolid(Vec3.Zero, 0.01), 0.01 / across, 2), material);
            model.Assemble();
            return model;
        }

        private static double[] Any(int n, int seed)
        {
            var rng = new Random(seed);
            return Enumerable.Range(0, n).Select(_ => rng.NextDouble() - 0.5).ToArray();
        }

        private static double Off(double[] a, double[] b) => a.Zip(b, (u, v) => Math.Abs(u - v)).Max() / a.Max(Math.Abs);

        /// <summary>Where the band fits as well, both give one answer, rubber's near-incompressible stiffness included; held unknowns stay at zero.</summary>
        [Theory]
        [InlineData(0.3)]
        [InlineData(0.48)]
        public void ItSolvesWhatTheBandSolves(double nu)
        {
            var model = Ball(2.5, nu);
            var held = model.ThreeTwoOne();
            var band = SkylineCholesky.TryFactor(model.Stiffness!, held)!;
            var cut = NestedCholesky.TryFactor(model.Stiffness!, model.Mesh.Nodes, held)!;
            Assert.Equal(band.Count, cut.Count);
            var b = Any(model.DofCount, 5);
            var (x, y) = (new double[b.Length], new double[b.Length]);
            band.Solve(b, x);
            cut.Solve(b, y);
            _out.WriteLine($"{model.DofCount} unknowns: band {band.Entries / 1e6:0.0} M, cut {cut.Entries / 1e6:0.0} M; apart by {Off(x, y):G3}");
            Assert.InRange(Off(x, y), 0, 1e-8);
            for (int i = 0; i < held.Length; i++)
                if (held[i]) Assert.Equal(0, y[i]);
        }

        /// <summary>A ball the band will not take: K·x is the right side again; on one core or on all, and many together or each alone, the answer is one.</summary>
        [Fact]
        public void AWideBallIsFactoredTheSameOnAnyCores()
        {
            var model = Ball(8);
            var held = model.ThreeTwoOne();
            Assert.Null(SkylineCholesky.TryFactor(model.Stiffness!, held));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var all = DirectFactor.TryFactor(model.Stiffness!, model.Mesh.Nodes, held)!;
            _out.WriteLine($"{model.DofCount} unknowns, {all.Entries / 1e6:0.0} M entries, {watch.Elapsed.TotalSeconds:0.00} s");
            Assert.IsType<NestedCholesky>(all);
            Assert.True(all.Entries < NestedCholesky.MaxEntries);
            var one = DirectFactor.TryFactor(model.Stiffness!, model.Mesh.Nodes, held, cores: 1)!;
            var b = Enumerable.Range(0, 11).Select(i => Any(model.DofCount, i)).ToArray();
            var x = b.Select(v => new double[v.Length]).ToArray();
            all.Solve(b, x);
            for (int r = 0; r < b.Length; r++)
            {
                var (alone, single) = (new double[b[r].Length], new double[b[r].Length]);
                all.Solve(b[r], alone);
                one.Beside().Solve(b[r], single);
                Assert.Equal(alone, single);
                Assert.InRange(Off(alone, x[r]), 0, 1e-9);
                var back = new double[alone.Length];
                model.Stiffness!.Multiply(alone, back);
                double off = 0;
                for (int i = 0; i < back.Length; i++)
                    if (!held[i]) off = Math.Max(off, Math.Abs(back[i] - b[r][i]));
                Assert.InRange(off, 0, 1e-8);
            }
        }

        /// <summary>
        /// [carpan-secimi] A small part and a long bar keep their envelope, a plate as wide as it is long is cut although its envelope would fit; a way
        /// found once factors every matrix of its pattern, each to its own answer.
        /// </summary>
        [Fact]
        public void APartIsFactoredTheWayThatCostsLess()
        {
            ElasticModel Box(double x, double y, double z, int nx, int ny, int nz)
            {
                var model = new ElasticModel(TetMesh.Box(Vec3.Zero, new Vec3(x, y, z), nx, ny, nz), StructuralMaterial.For("ÇELİK").Clone());
                model.FixNodes(p => p.X < 1e-6);
                model.Assemble();
                return model;
            }

            DirectFactor.Way Way(ElasticModel m) => DirectFactor.Way.Of(m.Stiffness!, m.Mesh.Nodes, m.Fixed)!;
            Assert.False(Way(Box(0.02, 0.01, 0.01, 6, 3, 3)).Cuts);
            Assert.False(Way(Box(0.8, 0.01, 0.01, 200, 2, 2)).Cuts);
            var plate = Box(0.06, 0.06, 0.002, 24, 24, 1);
            var way = Way(plate);
            Assert.True(way.Cuts);
            Assert.True(SkylineCholesky.Cost(plate.Stiffness!, plate.Fixed)!.Value.Entries < SkylineCholesky.MaxEntries);
            var b = Any(plate.DofCount, 9);
            for (int i = 0; i < b.Length; i++)
                if (plate.Fixed[i]) b[i] = 0;
            var stiffer = SparseMatrix.Like(plate.Stiffness!);
            for (int i = 0; i < stiffer.Values.Length; i++) stiffer.Values[i] = 4 * plate.Stiffness!.Values[i];   // four times: exact in binary, its root too
            var (x, quarter, band) = (new double[b.Length], new double[b.Length], new double[b.Length]);
            var first = way.Factor(plate.Stiffness!)!;
            way.Factor(stiffer)!.Solve(b, quarter);
            first.Solve(b, x);   // the second did not write over the first
            SkylineCholesky.TryFactor(plate.Stiffness!, plate.Fixed)!.Solve(b, band);
            Assert.InRange(Off(band, x), 0, 1e-8);
            Assert.Equal(x, quarter.Select(v => 4 * v));
        }

        /// <summary>
        /// [carpan-bellek] What the pieces leave one another while a part is factored is no more than its plan says, and less than its factor; one large
        /// piece after another they leave less than side by side. (Kept as whole squares, it was four times the factor of a wide part.)
        /// </summary>
        [Theory]
        [InlineData("ball")]
        [InlineData("block")]
        [InlineData("plate")]
        public void MakingItTakesLessRoomThanItHas(string kind)
        {
            var mesh = kind switch
            {
                "ball" => TetMesh.FromSolid(new SphereSolid(Vec3.Zero, 0.01), 0.01 / 7, 2),
                "block" => TetMesh.Box(Vec3.Zero, new Vec3(0.02, 0.02, 0.04), 12, 12, 20),
                _ => TetMesh.Box(Vec3.Zero, new Vec3(0.1, 0.08, 0.003), 50, 40, 1)
            };
            var model = new ElasticModel(mesh, StructuralMaterial.For("ÇELİK"));
            model.Assemble();
            var held = model.ThreeTwoOne();
            var plan = NestedCholesky.Layout.Of(model.Stiffness!, mesh.Nodes, held)!;
            var (beside, inTurn) = plan.Left;
            long before = GC.GetAllocatedBytesForCurrentThread();
            var factor = NestedCholesky.Factor(model.Stiffness!, plan, cores: 1)!;   // (one core: all of it is this thread's)
            double took = (GC.GetAllocatedBytesForCurrentThread() - before) / 8.0 - factor.Entries;
            _out.WriteLine($"{kind}: {model.DofCount} unknowns, factor {factor.Entries / 1e6:0.0} M, besides {took / 1e6:0.0} M; planned {inTurn / 1e6:0.0} M in turn, {beside / 1e6:0.0} side by side");
            Assert.InRange(took, 0, 1.3 * inTurn + 1e6);
            Assert.True(took < 0.6 * factor.Entries);
            Assert.True(inTurn <= beside);
        }

        /// <summary>What it cannot take it declines: a stiffness that gives way (nothing holds the part), and one past the room it is allowed.</summary>
        [Fact]
        public void ItDeclinesWhatItCannotFactor()
        {
            var model = Ball(2.5);
            var k = model.Stiffness!;
            var held = model.ThreeTwoOne();
            Assert.Null(NestedCholesky.TryFactor(k, model.Mesh.Nodes, held, most: 1000));
            for (int i = 0; i < k.Values.Length; i++) k.Values[i] = -k.Values[i];
            Assert.Null(NestedCholesky.TryFactor(k, model.Mesh.Nodes, held));
        }

        /// <summary>
        /// A single part's stress tells how far it is while its mesh is made and its modes are looked for: it stood at nothing for minutes, and the render
        /// looked as if it had stopped.
        /// </summary>
        [Fact]
        public void AStruckPartTellsHowFarItIsAllTheWay()
        {
            var part = new PartGeometry
            {
                ObjectId = "C", Name = "C", Solid = new BoxSolid(Vec3.Zero, new Vec3(0.03, 0.03, 0.03)), MaterialName = "KAUÇUK", Shape = "box", Size = new Vec3(0.03, 0.03, 0.03), Mass = 0.2
            };
            var blow = new Vec3(0, 0, -400);
            var load = new LoadSample { Time = 0.1, Mass = part.Mass, BlowAt = 1e-3 };
            load.Loads.Add((new Vec3(0, 0, 0.03), blow, LoadSample.KindContact));
            load.Blows.Add(new LoadSample.Blow(blow, 2e-3, 0, 3, part.Mass));
            var told = new List<double>();
            var s = new AnalysisSettings { Stress = true, StressInstants = 1, StressTargetCells = 200 };
            var r = StressJob.Run(part, s, new[] { load }, default, told.Add);
            _out.WriteLine(string.Join(" ", told.Select(p => p.ToString("0.00"))));
            Assert.Single(r.Frames);
            Assert.True(told.Count >= 3);
            Assert.True(told.Zip(told.Skip(1), (a, b) => b > a).All(x => x), "only on");
            Assert.Equal(1, told[^1], 6);
        }
    }
}
