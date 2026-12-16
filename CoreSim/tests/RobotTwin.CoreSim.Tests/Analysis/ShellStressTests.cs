using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [kabuk-gerilme] A box shell in a render's stress is its floor, its walls and the holes in them, under all that is on any of them. Its floor alone was solved.
    /// </summary>
    public class ShellStressTests
    {
        private readonly ITestOutputHelper _out;

        public ShellStressTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.12, W = 0.08, H = 0.04, T = 0.002;

        /// <summary>
        /// Boxes from 3 to 40 cm with walls of 0.8 to 6 mm, with and without holes, at three sizes of cell: the mesh is all of the box and no more, in one piece,
        /// and not larger for it. Even cells did not see a wall thinner than a seventh of a cell: a third of these came out short of plastic, many of them empty.
        /// </summary>
        [Fact]
        public void EveryBoxIsMeshedWhole()
        {
            var rnd = new Random(17);
            int most = 0, finest = 0, least = int.MaxValue;
            double worst = 0, flat = 0, long_ = 0;
            for (int k = 0; k < 120; k++)
            {
                double U(double lo, double hi) => lo * Math.Pow(hi / lo, rnd.NextDouble());
                double x = U(0.03, 0.4), y = U(0.03, 0.4), z = U(0.015, 0.3), t = U(0.0008, 0.006);
                var holes = Enumerable.Range(0, 4).Where(_ => rnd.NextDouble() < 0.5).Select(i =>
                {
                    double along = i < 2 ? y : x - 2 * t, side = Math.Min(U(0.004, 0.03), 0.8 * Math.Min(along, z - t)), room = (along - side) / 2, rise = (z - t - side) / 2;
                    return (i, side, room * (2 * rnd.NextDouble() - 1), t + (z - t) / 2 + rise * (2 * rnd.NextDouble() - 1));
                }).ToList();
                var shell = new BoxShellSolid(new Aabb(new Vec3(-x / 2, -y / 2, 0), new Vec3(x / 2, y / 2, z)), t, holes);
                double own = x * y * z - (x - 2 * t) * (y - 2 * t) * (z - t) - holes.Sum(h => h.side * h.side * t);
                foreach (int cells in new[] { 300, 700, 2000 })
                {
                    double even = Math.Pow(x * y * z / cells, 1.0 / 3);
                    worst = Math.Max(worst, Math.Abs(TetMesh.FromSolid(shell, even, 2).Volume() / own - 1));
                    var mesh = TetMesh.FromSolid(shell, TetMesh.CellFor(shell, even), 2);   // as a render and a study take it
                    worst = Math.Max(worst, Math.Abs(mesh.Volume() / own - 1));
                    if (cells == 2000) finest = Math.Max(finest, mesh.Elements.Count);
                    else most = Math.Max(most, mesh.Elements.Count);
                    least = Math.Min(least, mesh.Elements.Count);
                    flat = Math.Max(flat, mesh.Quality().WorstAspect);
                    long_ = Math.Max(long_, mesh.ElementSize / t);
                }
            }

            _out.WriteLine($"720 meshes, on the cells chosen {least} to {most} elements, {finest} where finer ones are asked for; volume off by {worst:E1} at most; cells up to {long_:F1} walls long, aspect {flat:F1}");
            Assert.True(worst < 1e-9, $"{worst:P2} of a box is not in its mesh");
            Assert.InRange(most, 1000, 40000);
            Assert.InRange(finest, most, 60000);
        }

        /// <summary>A thin box swings as fast on the cells it is given as on cells half as long: no closed form has a box, so its own finer mesh judges it. (Three minutes each, so not here: 224 × 149 × 98 mm of 1.1 mm walls within 2.8 %, 400 × 400 × 300 of 0.8 mm within 5 %.)</summary>
        [Theory]
        [InlineData(0.12, 0.08, 0.04, 0.002)]
        [InlineData(0.26, 0.045, 0.05, 0.002)]
        public void AThinBoxSwingsAsItsFinerMeshHasIt(double x, double y, double z, double t)
        {
            var shell = new BoxShellSolid(new Aabb(new Vec3(-x / 2, -y / 2, 0), new Vec3(x / 2, y / 2, z)), t, Array.Empty<(int, double, double, double)>());
            (double Cell, double[] Hz) At(double h, double? cut = null)
            {
                var mesh = TetMesh.FromSolid(shell, h, 2, 400000, cut is { } to ? new[] { new RefineRegion(shell.Bounds.Min, shell.Bounds.Max, to) } : null);
                var f = new ElasticModel(mesh, StructuralMaterial.For("ABS")).NaturalFrequencies(4, free: true, settle: 1e-5).Frequencies.ToArray();
                _out.WriteLine($"cells of {(cut ?? mesh.ElementSize) * 1000:F1} mm ({(cut ?? mesh.ElementSize) / t:F1} walls), {mesh.Elements.Count} elements: {string.Join(", ", f.Select(v => v.ToString("F2")))} Hz");
                return (mesh.ElementSize, f);
            }

            double own = TetMesh.CellFor(shell, Math.Pow(x * y * z / 700, 1.0 / 3));
            var given = At(own);
            var finer = At(own, given.Cell / 2);
            for (int i = 0; i < 4; i++) Assert.InRange(given.Hz[i] / finer.Hz[i], 0.99, 1.04);
        }

        private static WorldObject Box(WorldDocument w, double z)
        {
            var box = w.AddBody("box", L, W, H, new WorldPose { Z = z }, "ABS");
            box.Parameters["shell"] = "true";
            box.Parameters["wall"] = "0.002";
            box.MassKg = 0.05;
            return box;
        }

        private static AnalysisResult Run(WorldDocument w, WorldObject of, double seconds)
        {
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = 200, Accuracy = AccuracyPreset.Standard, Firmware = false, Stress = true, StressInstants = 4, StressTargetCells = 700 };
            s.StressObjects.Add(of.Id);
            return AnalysisRun.Run(w, s);
        }

        private static double Volume(StressResult x)
        {
            Vec3 N(int i) => new Vec3(x.Nodes[3 * i], x.Nodes[3 * i + 1], x.Nodes[3 * i + 2]);
            double v = 0;
            for (int e = 0; e < x.Elements.Length; e += 10)
                v += Math.Abs((N(x.Elements[e + 1]) - N(x.Elements[e])).Dot((N(x.Elements[e + 2]) - N(x.Elements[e])).Cross(N(x.Elements[e + 3]) - N(x.Elements[e])))) / 6;
            return v;
        }

        /// <summary>A box that stands fixed with a plate on its rim: its walls are as much shorter under the plate's weight as F/(E·A) has it, over their own section.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APlateOnItsRimIsCarriedByItsWalls(bool holed)
        {
            var w = new WorldDocument { Title = "box" };
            var box = Box(w, 0);
            box.IsStatic = true;
            if (holed) (box.Parameters["hole"], box.Parameters["holes"]) = ("0.010", "+x,-y");
            var plate = w.AddBody("box", 0.13, 0.09, 0.01, new WorldPose { Z = H + 0.0001 }, "ÇELİK");
            plate.MassKg = 2;
            var r = Run(w, box, 0.6);
            var x = Assert.Single(r.Stress);
            double own = L * W * H - (L - 2 * T) * (W - 2 * T) * (H - T) - (holed ? 2 * 0.010 * 0.010 * T : 0);
            double down = r.Loads[box.Id][^1].Loads.Where(l => l.Force.Z < 0).Sum(l => -l.Force.Z), weight = 2 * 9.80665;
            var f = x.Frames[^1];
            double Down(double z)   // how far the walls have gone down at a height over the floor's middle, over their whole round
            {
                var at = Enumerable.Range(0, x.Nodes.Length / 3).Where(i => Math.Abs(x.Nodes[3 * i + 2] - z) < 0.0025).ToArray();
                return -at.Average(i => (double)f.Displacement[3 * i + 2]);
            }

            const double low = 0.010, high = 0.028;
            double shorter = Down(high) - Down(low), exact = weight * (high - low) / (StructuralMaterial.For("ABS").E * 2 * T * (L + W - 2 * T));
            _out.WriteLine($"{x.Elements.Length / 10} elements, {Volume(x) * 1e6:F2} cm³ (its own {own * 1e6:F2}, its floor's {L * W * T * 1e6:F2}); {down:F2} N on it of a plate of {weight:F2}; " +
                           $"18 mm of its walls {shorter * 1e9:F1} nm shorter (F·l/(E·A) {exact * 1e9:F1}), at most {f.MaxVonMises / 1e6:F3} MPa");
            foreach (var n in x.Notes) _out.WriteLine("  " + n);
            Assert.InRange(Volume(x) / own, 0.97, 1.01);
            Assert.InRange(WorldPhysics.MaterialVolume(box) / own, 0.999999, 1.000001);
            Assert.InRange(down / weight, 0.97, 1.03);
            Assert.InRange(shorter / exact, 0.85, holed ? 1.4 : 1.15);
        }

        /// <summary>A box let fall lands on its floor with its walls: one part of 50 g, whose loads stop all of it, and no force left over that its own corners pass.</summary>
        [Fact]
        public void ABoxThatLandsIsOnePartWithItsWalls()
        {
            var w = new WorldDocument { Title = "fall" };
            var box = Box(w, 0.02);
            var r = Run(w, box, 0.4);
            var x = Assert.Single(r.Stress);
            var loads = r.Loads[box.Id];
            Assert.InRange(loads.Min(l => l.Mass), 0.049999, 0.050001);
            Assert.InRange(loads.Max(l => l.Mass), 0.049999, 0.050001);
            Assert.Contains(loads, l => l.Struck);
            var rest = loads[^1];
            double up = rest.Loads.Sum(l => l.Force.Z);
            _out.WriteLine($"at rest {up:F4} N under 50 g ({0.05 * 9.80665:F4}), {rest.Loads.Count(l => l.Kind == LoadSample.KindJoint)} joints in it; struck {loads.Count(l => l.Struck)} times, at most {x.Frames.Max(f => f.MaxVonMises) / 1e6:F2} MPa; {string.Join(" | ", x.Notes.Where(n => n.StartsWith("Darbe")))}");
            Assert.DoesNotContain(rest.Loads, l => l.Kind == LoadSample.KindJoint);
            Assert.InRange(up / (0.05 * 9.80665), 0.9, 1.1);
            Assert.True(x.Frames.Max(f => f.ReactionRatio) < 0.05, $"{x.Frames.Max(f => f.ReactionRatio):P1} of the loads are not in balance");
            // its walls are in the mesh
            Assert.True(x.Nodes.Where((_, i) => i % 3 == 2).Max() > 0.9 * (H - T / 2));
        }

        /// <summary>
        /// A lid screwed down holds on to the box by the rims of its four walls: what it weighs, and what a weight on one side of it turns, go in there, and come
        /// out of the lid there.
        /// </summary>
        [Fact]
        public void ALidScrewedDownHoldsByTheRims()
        {
            var w = new WorldDocument { Title = "lid" };
            var box = Box(w, 0);
            var lid = w.AddBody("box", L, W, 0.003, new WorldPose { Z = H }, "ABS");
            lid.MassKg = 0.03;
            lid.Parameters["lid.of"] = box.Id;
            lid.Parameters["screwed"] = "true";
            var on = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.045, Z = H + 0.0031 }, "ÇELİK");
            on.MassKg = 0.5;
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.5, OutputRate = 200, Accuracy = AccuracyPreset.Standard, Firmware = false, Stress = true, StressInstants = 2, StressTargetCells = 700 };
            s.StressObjects.Add(box.Id);
            s.StressObjects.Add(lid.Id);
            var r = AnalysisRun.Run(w, s);
            const double g = 9.80665;
            foreach (var (id, rim, sign) in new[] { (box.Id, H - T / 2, -1.0), (lid.Id, -0.0015, 1.0) })
            {
                var held = r.Loads[id][^1].Loads.Where(l => l.Kind == LoadSample.KindJoint).ToArray();
                var force = held.Aggregate(Vec3.Zero, (sum, l) => sum + l.Force);
                var turn = held.Aggregate(Vec3.Zero, (sum, l) => sum + new Vec3(l.Point.X, l.Point.Y, 0).Cross(l.Force));
                _out.WriteLine($"{id}: {string.Join(", ", held.Select(l => $"{l.Force.Z:F3} N at ({l.Point.X * 1000:F1}; {l.Point.Y * 1000:F1}; {l.Point.Z * 1000:F1})"))}; {force.Z:F4} N together ({sign * 0.53 * g:F4}), turning {turn.Y * 1000:F2} N·mm ({-sign * 0.5 * g * 45:F2})");
                Assert.Equal(4, held.Length);
                Assert.All(held, l => Assert.InRange(l.Point.Z, rim - 1e-4, rim + 1e-4));
                Assert.InRange(force.Z / (sign * 0.53 * g), 0.98, 1.02);
                Assert.InRange(turn.Y / (-sign * 0.5 * g * 0.045), 0.95, 1.05);
            }

            foreach (var x in r.Stress) _out.WriteLine($"{x.Name}: at most {x.Frames[^1].MaxVonMises / 1e6:F3} MPa, {x.Frames[^1].MaxDisplacement * 1e6:F2} µm");
        }
    }
}
