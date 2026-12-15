using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [r-simulasyon] A part's stress instants shared by the cores: the frames are the same bit for bit on one core or many,
    /// for the tetrahedra (blocks of instants, each block's solver started from zero) and for the beam (each instant its own).
    /// </summary>
    public sealed class SharedStressTests
    {
        private readonly ITestOutputHelper _out;

        public SharedStressTests(ITestOutputHelper output) => _out = output;

        private static LoadSample[] Loads(int n)
        {
            var list = new LoadSample[n];
            for (int i = 0; i < n; i++)
            {
                var ls = new LoadSample { Time = i * 0.01, Gravity = new Vec3(0, 0, -9.81) };
                // a tip load that swings and grows: every instant a different problem
                double a = 0.5 + 0.1 * i;
                ls.Loads.Add((new Vec3(0.045, 0, 0), new Vec3(0, a * Math.Sin(i), -a), LoadSample.KindContact));
                list[i] = ls;
            }

            return list;
        }

        private static PartGeometry Part(double length) => new PartGeometry
        {
            ObjectId = "O1", Name = "kiriş", Solid = new BoxSolid(new Vec3(-length / 2, -0.01, -0.005), new Vec3(length / 2, 0.01, 0.005)), MaterialName = "ALÜMİNYUM",
            IsStatic = true, Size = new Vec3(length, 0.02, 0.01), Shape = "box", Mass = 0.054
        };

        /// <summary>
        /// [hf-render] What stands still is solved once and shown at every instant: the frames are the same to a thousandth as those
        /// solved one by one. Two equal parts share a mesh and a factor, and come out bit for bit as each alone.
        /// </summary>
        [Fact]
        public void RepeatedLoadsAndEqualPartsAreSolvedOnce()
        {
            var still = new LoadSample[40];
            for (int i = 0; i < still.Length; i++)
            {
                still[i] = new LoadSample { Time = i * 0.01, Gravity = new Vec3(0, 0, -9.81) };
                double f = 1 + 1e-5 * Math.Sin(i);   // a contact's last digits
                still[i].Loads.Add((new Vec3(0.045, 0, 0), new Vec3(0, 0, f), LoadSample.KindContact));
                if (i > 30) still[i].Loads.Add((new Vec3(0, 0, 0.005), new Vec3(0, 0, -3), LoadSample.KindContact));   // then something is put on it
            }

            PartGeometry Free(string id) => new PartGeometry
            {
                ObjectId = id, Name = id, Solid = new BoxSolid(new Vec3(-0.05, -0.01, -0.005), new Vec3(0.05, 0.01, 0.005)), MaterialName = "ALÜMİNYUM",
                Size = new Vec3(0.1, 0.02, 0.01), Shape = "box", Mass = 0.054
            };
            AnalysisSettings S(int instants) => new AnalysisSettings { StressMethod = "tet", StressElementSize = 0.004, StressInstants = instants };
            var all = StressJob.Run(Free("A"), S(20), still, default);
            Assert.Equal(20, all.Frames.Count);
            Assert.Equal(2, all.Frames.Select(f => f.VonMises).Distinct().Count());   // two solutions, the rest the same arrays
            foreach (var frame in all.Frames)
            {
                var alone = StressJob.Run(Free("A"), S(1), new[] { still[(int)Math.Round(frame.Time * 100)] }, default).Frames[0];
                Assert.InRange(frame.MaxVonMises / alone.MaxVonMises, 0.999, 1.001);
            }

            var loads = Loads(30);
            PartGeometry a = Free("A"), b = Free("B"), longer = Free("C");
            longer.Solid = new BoxSolid(new Vec3(-0.06, -0.01, -0.005), new Vec3(0.06, 0.01, 0.005));
            var models = new StressModels(new[] { a, b, longer });
            foreach (var part in new[] { a, b, longer })
            {
                var shared = StressJob.Run(part, S(8), loads, default, null, models);
                models.Done(part);
                var alone = StressJob.Run(part, S(8), loads, default);
                Assert.Equal(alone.Nodes.Length, shared.Nodes.Length);
                for (int k = 0; k < 8; k++) Assert.True(alone.Frames[k].VonMises.SequenceEqual(shared.Frames[k].VonMises), part.ObjectId + " frame " + k);
            }
        }

        /// <summary>
        /// [koni-ag] A traffic cone: a slab with a cone run through it. A line along the slab's corner was taken for a wall of no
        /// thickness, and the grid was cut to the end of the memory (four of the ready worlds could not be rendered).
        /// </summary>
        [Fact]
        public void ATrafficConeIsMeshed()
        {
            var w = WorldCatalog.Build("arazi-parkuru", PartLibrary.Default)!;
            var cone = w.Objects.First(o => o.Name.StartsWith("Trafik konisi", StringComparison.Ordinal));
            using var runner = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var part = AnalysisRun.PartOf(w, runner.Physics!.Scene, cone.Id, runner.Physics)!;
            AnalysisRun.OwnShape(part, cone, runner.Geometry);
            var size = part.Solid.Bounds.Size;
            var mesh = TetMesh.FromSolid(part.Solid, Math.Pow(size.X * size.Y * size.Z / 700, 1.0 / 3));
            _out.WriteLine($"{size.X * 1000:0}x{size.Y * 1000:0}x{size.Z * 1000:0} mm: {mesh.Elements.Count} elements, {mesh.Filled:0.00} of its volume");
            Assert.InRange(mesh.Elements.Count, 1000, 60000);
            Assert.InRange(mesh.Filled, 0.9, 1.1);
        }

        /// <summary>
        /// [hf-render] The hardest moment is solved wherever it falls: next to the first sample, next to one of the evenly spaced
        /// ones, at the end. It used to be left out beside an even one (a motor's starting twist, two samples into the run).
        /// </summary>
        [Theory]
        [InlineData(12)]
        [InlineData(30)]
        [InlineData(2)]
        [InlineData(1)]
        public void TheHardestMomentIsAlwaysSolved(int count)
        {
            for (int at = 0; at < 402; at++)
            {
                var loads = new LoadSample[402];
                for (int i = 0; i < loads.Length; i++)
                {
                    loads[i] = new LoadSample { Time = i * 0.005 };
                    loads[i].Loads.Add((Vec3.Zero, new Vec3(0, 0, i == at ? 50 : 1 + 0.5 * Math.Sin(i)), LoadSample.KindContact));
                }

                var chosen = StressJob.ChooseInstants(loads, count);
                Assert.Contains(at, chosen);
                Assert.Equal(count, chosen.Count);
                Assert.Equal(chosen.OrderBy(i => i), chosen);
            }
        }

        [Theory]
        [InlineData("tet")]
        [InlineData("beam")]
        public void OneCoreAndManyGiveTheSameFrames(string method)
        {
            var loads = Loads(30);
            var one = StressJob.Run(Part(0.1), new AnalysisSettings { StressMethod = method, StressElementSize = 0.004, StressInstants = 10, Cores = 1 }, loads, default);
            var many = StressJob.Run(Part(0.1), new AnalysisSettings { StressMethod = method, StressElementSize = 0.004, StressInstants = 10, Cores = 6 }, loads, default);
            _out.WriteLine($"{method}: {one.Frames.Count} frames, max σ {one.Frames.Max(f => f.MaxVonMises) / 1e6:0.###} MPa");
            Assert.Equal(10, one.Frames.Count);
            Assert.Equal(one.Frames.Count, many.Frames.Count);
            for (int k = 0; k < one.Frames.Count; k++)
            {
                Assert.Equal(one.Frames[k].Time, many.Frames[k].Time);
                Assert.Equal(one.Frames[k].MaxVonMises, many.Frames[k].MaxVonMises);
                Assert.True(one.Frames[k].VonMises.SequenceEqual(many.Frames[k].VonMises), "frame " + k + " bit for bit");
                Assert.True(one.Frames[k].Displacement.SequenceEqual(many.Frames[k].Displacement));
            }

            // in time order, as the loads were
            Assert.True(one.Frames.Zip(one.Frames.Skip(1), (a, b) => a.Time < b.Time).All(x => x));
        }

        /// <summary>
        /// [hf-render] A chunky part, whose stiffness the cores factor together a panel of rows at a time and then solve with side
        /// by side: the same frames bit for bit as on one core.
        /// </summary>
        [Fact]
        public void AFactorSharedByTheCoresGivesTheSameFrames()
        {
            PartGeometry Cube() => new PartGeometry
            {
                ObjectId = "O1", Name = "küp", Solid = new BoxSolid(new Vec3(-0.045, -0.04, -0.04), new Vec3(0.045, 0.04, 0.04)), MaterialName = "ALÜMİNYUM",
                Size = new Vec3(0.09, 0.08, 0.08), Shape = "box", Mass = 1.5
            };
            var loads = Loads(30);
            StressResult Run(int cores) => StressJob.Run(Cube(), new AnalysisSettings { StressMethod = "tet", StressTargetCells = 500, StressInstants = 9, Cores = cores }, loads, default);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var one = Run(1);
            double alone = watch.Elapsed.TotalSeconds;
            watch.Restart();
            var many = Run(6);
            _out.WriteLine($"{one.Nodes.Length / 3} nodes: one core {alone:0.00} s, six {watch.Elapsed.TotalSeconds:0.00} s");
            Assert.All(one.Frames, f => Assert.Equal(0, f.Iterations));   // solved with the factor, not iterated
            Assert.Equal(one.Frames.Count, many.Frames.Count);
            for (int k = 0; k < one.Frames.Count; k++)
            {
                Assert.True(one.Frames[k].VonMises.SequenceEqual(many.Frames[k].VonMises), "frame " + k + " bit for bit");
                Assert.True(one.Frames[k].Displacement.SequenceEqual(many.Frames[k].Displacement));
            }
        }
    }
}
