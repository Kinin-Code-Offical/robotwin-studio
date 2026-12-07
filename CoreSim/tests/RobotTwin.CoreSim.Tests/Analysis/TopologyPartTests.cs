using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [topoloji] Topology optimisation on a part's own mesh (Analysis/Fem/ElasticModel.Topology.cs, a study of kind
    /// "topology"): a 60 × 7.5 × 20 mm cantilever held at one end, its other end pushed down, against the grid SIMP (top3d)
    /// on the same box; the part its densities leave, and that part studied again under the same load.
    /// </summary>
    [Collection("Alone")]
    public class TopologyPartTests
    {
        private readonly ITestOutputHelper _out;

        public TopologyPartTests(ITestOutputHelper output) => _out = output;

        private const double Length = 60, Depth = 7.5, Height = 20, Size = 2.5, Share = 0.4;

        private static (PolyMesh Box, PartStudy Study) Cantilever(PolyMesh box)
        {
            // every face on each end (an optimised part's ends are many pieces)
            var b = box.Bounds;
            var root = Enumerable.Range(0, box.Faces.Count).Where(f => box.FaceNormal(f).X < -0.99 && box.FaceCenter(f).X < b.Min.X + 0.01).ToList();
            var tip = Enumerable.Range(0, box.Faces.Count).Where(f => box.FaceNormal(f).X > 0.99 && box.FaceCenter(f).X > b.Max.X - 0.01).ToList();
            var study = new PartStudy { Material = "ÇELİK", ElementSize = Size, Kind = PartStudy.Topology, VolumeFraction = Share };
            study.Fixtures.Add(new StudyFixture { Faces = root });
            study.Loads.Add(new StudyLoad { Faces = tip, Kind = StudyLoad.Force, Magnitude = 100, Z = -1 });
            return (box, study);
        }

        /// <summary>The grid SIMP's compliance on the same box, as a share of the whole box's.</summary>
        private double GridRatio(double size)
        {
            int nx = (int)Math.Round(Length / size), ny = (int)Math.Round(Height / size), nz = (int)Math.Round(Depth / size);
            var simp = new Simp3D(nx, ny, nz, Share, 3, 1.5 * Size / size, true) { Emin = 1e-3 };
            for (int y = 0; y <= ny; y++)
                for (int z = 0; z <= nz; z++)
                {
                    for (int d = 0; d < 3; d++) simp.Fixed[simp.Dof(0, y, z, d)] = true;   // the wall
                    double w = (y == 0 || y == ny ? 0.5 : 1) * (z == 0 || z == nz ? 0.5 : 1);   // a traction spread evenly over the end
                    simp.Force[simp.Dof(nx, y, z, 1)] = -w;
                }

            for (int e = 0; e < simp.Physical.Length; e++) simp.Physical[e] = 1;
            var u = simp.Solve();
            double full = 0;
            for (int i = 0; i < u.Length; i++) full += simp.Force[i] * u[i];
            simp.Optimise(0.01, 80);
            _out.WriteLine($"grid {nx}×{ny}×{nz}: whole {full:F1}, optimised {simp.Compliance:F1} ({simp.Iterations} iterations): {simp.Compliance / full:F3}");
            return simp.Compliance / full;
        }

        [Fact]
        public void ACantileverOnItsOwnMeshMatchesTheGridSimp()
        {
            var (box, study) = Cantilever(PrimitiveBuilder.Box(Length, Depth, Height));
            var whole = study.Clone();
            whole.Kind = PartStudy.Static;
            var (model, loads, mesh) = PartStudyRunner.PrepareWith(box, whole, (s, h) => TetMesh.FromSolid(s, h, 2), Size * 0.001);
            var f = model.LoadVector(loads, out _, out _);
            var u = model.Solve(loads).Displacement;
            double full = 0;
            for (int i = 0; i < f.Length; i++) full += f[i] * u[i];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var top = model.OptimiseTopology(loads, new TopologyOptions { VolumeFraction = Share, Projection = false, MaxIterations = 80 });
            double ratio = top.Compliance[^1] / full, grid = GridRatio(Size), fine = GridRatio(Size / 2);
            _out.WriteLine($"own mesh: {mesh.Elements.Count} elements, {top.Iterations} iterations in {clock.Elapsed.TotalSeconds:F1} s ({(top.Converged ? "converged" : "at the limit")}), compliance {ratio:F3} of the whole box's (grid {grid:F3}, twice as fine {fine:F3}), densities {top.VolumeFraction:P1}");
            Assert.InRange(top.VolumeFraction, Share - 0.005, Share + 0.005);
            // the grid's hexahedra are stiffer the coarser they are (bending three elements thick): its answer, extrapolated
            // from the two grids (first order), within 5 %
            double extrapolated = 2 * fine - grid;
            _out.WriteLine($"grid extrapolated {extrapolated:F3}: own mesh {ratio / extrapolated - 1:P1}");
            Assert.InRange(ratio / extrapolated, 0.95, 1.05);
        }

        [Fact]
        public void ATopologyStudyLeavesAClosedPartOfItsVolumeThatCarriesTheLoad()
        {
            var (box, study) = Cantilever(PrimitiveBuilder.Box(Length, Depth, Height));
            Assert.True(PartStudyRunner.Check(box, study).Ready);
            var r = PartStudyRunner.Run(box, study);
            foreach (string n in r.Notes) _out.WriteLine(n);
            var part = r.TopologyPart!;
            double kept = part.Volume() / box.Volume();
            _out.WriteLine($"densities {r.TopologyVolume:P1}, the part {kept:P1} of the box, {part.Faces.Count} faces");
            Assert.True(r.Compliance[^1] < r.Compliance[0], "the compliance fell");
            // it settles: over its last ten iterations it swings by under 1 % (a 0.2 move at β 16 chattered ±3 %)
            var last = r.Compliance.Skip(r.Compliance.Length - 10).ToArray();
            double swing = (last.Max() - last.Min()) / last.Average();
            _out.WriteLine($"{r.Compliance.Length} iterations; the last ten swing {swing:P2}");
            Assert.True(swing < 0.01, "the compliance settles");
            Assert.Equal(r.Nodes.Length, r.Density.Length);
            Assert.InRange(kept, r.TopologyVolume - 0.03, r.TopologyVolume + 0.03);   // the part's volume within 3 points of what the densities fill
            Assert.True(Closed(part), "the part is closed and faces out");

            // the part it leaves, studied again under the same load
            var again = Cantilever(part).Study;
            again.Kind = PartStudy.Static;
            Assert.True(PartStudyRunner.Check(part, again).Ready);
            var s = PartStudyRunner.Run(part, again);
            // the densities' compliance against the whole box's says how much further its end goes
            double said = r.Compliance[^1] / FullCompliance(box, study), went = s.MaxDisplacement / r.MaxDisplacement;
            _out.WriteLine($"the part under the same load: its end {s.MaxDisplacement * 1e3:F4} mm against the whole box's {r.MaxDisplacement * 1e3:F4} mm, {went:F2} times (the densities said {said:F2})");
            Assert.InRange(went / said, 0.85, 1.2);
        }

        private static double FullCompliance(PolyMesh box, PartStudy study)
        {
            var whole = study.Clone();
            whole.Kind = PartStudy.Static;
            var (model, loads, _) = PartStudyRunner.PrepareWith(box, whole, (s, h) => TetMesh.FromSolid(s, h, 2), Size * 0.001);
            var f = model.LoadVector(loads, out _, out _);
            var u = model.Solve(loads).Displacement;
            double c = 0;
            for (int i = 0; i < f.Length; i++) c += f[i] * u[i];
            return c;
        }

        /// <summary>Closed and facing one way: each edge is crossed as often one way as the other (two kept elements touching along an edge give it four faces).</summary>
        private static bool Closed(PolyMesh m)
        {
            var count = new System.Collections.Generic.Dictionary<(int, int), int>();
            foreach (var f in m.Faces)
                for (int k = 0; k < f.Length; k++)
                {
                    var key = (f[k], f[(k + 1) % f.Length]);
                    count[key] = count.TryGetValue(key, out int c) ? c + 1 : 1;
                }

            return count.All(kv => count.TryGetValue((kv.Key.Item2, kv.Key.Item1), out int back) && back == kv.Value);
        }
    }
}
