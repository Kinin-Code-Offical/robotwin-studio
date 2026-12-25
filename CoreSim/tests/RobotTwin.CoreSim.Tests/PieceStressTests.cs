using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [parca-gerilme] A render goes on with the stress once a part has bent or broken: each piece solved on its own shape under its own loads, a bent
    /// bar's free side as the beam it is under what still pushes it, a fallen piece's under little more than its weight.
    /// </summary>
    public class PieceStressTests
    {
        private readonly ITestOutputHelper _out;

        public PieceStressTests(ITestOutputHelper output) => _out = output;

        private static AnalysisResult Render(WorldDocument w, string part, double seconds) =>
            AnalysisRun.Run(w, new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = seconds, OutputRate = 100, Accuracy = AccuracyPreset.Standard, Firmware = false, Stress = true, StressObjects = new List<string> { part }, StressInstants = 4
            });

        [Fact]
        public void ABentBarsFreeSideIsTheBeamItIs()
        {
            const double l = 0.2, b = 0.01, h = 0.012;
            var m = StructuralMaterial.For("ÇELİK");
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", l, b, h, new WorldPose { X = l / 2, Z = 1 - h / 2 }, "ÇELİK");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            double force = 1.65 * m.Yield * b * h * h / 6 / l;
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -force, Start = 0, Duration = 2, Rise = 0.8, At = new[] { l / 2, 0, h } } };
            var r = Render(w, bar.Id, 1.2);

            double bent = r.Breaks!.ChangedAt(bar.Id)!.Value;
            Assert.True(r.Stress.Single().Frames.All(f => f.Time <= bent + 0.011), "the whole bar's stress goes on past its bend");
            var free = Assert.Single(r.PieceStress);   // one bent solid, not two that lean on each other
            Assert.Equal(2, free.Numbers.Length);
            var last = free.Stress.Frames.OrderBy(f => f.Time).Last();
            double angle = 7 * Math.PI / 180, far = free.Stress.Frames.Max(f => f.Time);

            // half way along, its top and its bottom: M/S of what is left of the arm
            int long1 = Enumerable.Range(0, 2).OrderByDescending(k => Enumerable.Range(0, free.Stress.NodeCount).Where(i => free.NodeOf[i] == k).Max(i => Math.Abs(free.Stress.Node(i).X))).First();
            var nodes = Enumerable.Range(0, free.Stress.NodeCount).Where(i => free.NodeOf[i] == long1).Select(i => (P: free.Stress.Node(i), S: (double)last.VonMises[i])).ToList();
            double reach = nodes.Max(n => n.P.X), middle = reach - 0.1;
            double top = nodes.Where(n => Math.Abs(n.P.X - middle) < 0.008 && Math.Abs(Math.Abs(n.P.Z) - h / 2) < 1e-4).Average(n => n.S), expected = force * Math.Cos(angle) * 0.1 / (b * h * h / 6);
            _out.WriteLine($"bent at {bent:F2} s; {r.PieceStress.Count} pieces, the free one at {far:F2} s: {top / 1e6:F1} MPa half way of {expected / 1e6:F1}, {last.MaxVonMises / 1e6:F0} MPa at most");
            ValidationRecord.Row("fracture.bent-stress", expected / 1e6, top / 1e6, "MPa", 1, 1);
            Assert.InRange(top / expected, 0.93, 1.07);
            Assert.InRange(last.MaxVonMises / (force * l / (b * h * h / 6)), 0.8, 1.8);   // no more at its root than a clamp's edge makes of it

            // drawn round the bend: where its tip is, the straight side's tip is
            var pieces = PieceStress.At(r, bar.Id, 1.1)!;
            var at = pieces.Single(x => x.Stress == free.Stress);
            int some = Array.IndexOf(free.NodeOf, (byte)long1);
            var body = r.Breaks.At(bar.Id, 1.1)!;
            var tip = at.Place(some, new Vec3(reach, 0, 0));
            double least = body.Select(x => x.Mesh.Vertices.Min(v => (x.Position + x.Orientation.Rotate(v) - tip).Length)).Min();
            _out.WriteLine($"its tip at {tip}, {least * 1000:F2} mm from the nearest corner drawn");
            Assert.InRange(least, 0, 0.5 * Math.Sqrt(b * b + h * h) + 1e-4);

            string path = Path.Combine(Path.GetTempPath(), "rw-piece-" + Guid.NewGuid().ToString("N") + AnalysisResult.Extension);
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path);
                Assert.Equal(r.PieceStress.Select(x => (x.ObjectId, string.Join("+", x.Numbers), x.Stress.Frames.Count)), back.PieceStress.Select(x => (x.ObjectId, string.Join("+", x.Numbers), x.Stress.Frames.Count)));
                Assert.InRange((PieceStress.At(back, bar.Id, 1.1)!.Single(x => x.Numbers.Length == 2).Place(some, new Vec3(reach, 0, 0)) - tip).Length, 0, 1e-5);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>The default render of a world where a part breaks or bends: its heat kept too, its step chosen for it. It stopped with an error at the break.</summary>
        [Theory]
        [InlineData("CAM")]
        [InlineData("ALÜMİNYUM")]
        public void AnAutomaticRenderWithHeatGoesPastABreakAndABend(string material)
        {
            var w = new WorldDocument();
            w.Environment.Fracture = true;
            foreach (double x in new[] { -0.155, 0.155 }) w.AddBody("box", 0.01, 0.08, 0.1, new WorldPose { X = x }, "ÇELİK").IsStatic = true;
            var strip = w.AddBody("box", 0.4, 0.04, 0.003, new WorldPose { Z = 0.1 }, material);
            w.AddBody("cylinder", 0.08, 0.08, 0.1, new WorldPose { X = 0.004, Y = 0.05, Z = 0.4, Roll = 90 }, "ÇELİK");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var r = AnalysisRun.Run(w, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.5, Accuracy = AccuracyPreset.Auto, Firmware = false, Stress = true, Thermal = true, StressObjects = new List<string> { strip.Id } });
            _out.WriteLine($"{material}: {watch.Elapsed.TotalSeconds:F1} s, changed at {r.Breaks?.ChangedAt(strip.Id):F3} s, broke at {r.Breaks?.BrokeAt(strip.Id):F3}; {string.Join("; ", r.PieceStress.Select(x => $"{x.Stress.Name} [{string.Join("+", x.Numbers)}] {x.Stress.Frames.Count} frames, {x.Stress.Frames.Max(f => f.MaxVonMises) / 1e6:F0} MPa"))}");
            Assert.NotNull(r.Breaks?.ChangedAt(strip.Id));
            Assert.NotEmpty(r.PieceStress);
            Assert.Equal(material == "CAM", r.Breaks!.BrokeAt(strip.Id) != null);
            // under what rests on them, not under the blow that made them: a glass piece under what glass bears; a strip as it bends past it, for the solve knows no flow
            var m = StructuralMaterial.For(material);
            Assert.All(r.PieceStress, x => Assert.All(x.Stress.Frames, f => Assert.InRange(AwayFromLoads(r, x, f, 0.004) / m.Ultimate, 0, material == "CAM" ? 1 : 3)));
        }

        /// <summary>
        /// The most a piece is stressed further than <paramref name="away"/> from where it is pressed. The cylinder may come to lie on the very corner of a piece, and what one point
        /// under 30 N shows there is the mesh's size (180 MPa in the corner's node, 6 in the hundredth from it).
        /// </summary>
        private static double AwayFromLoads(AnalysisResult r, PieceStress piece, StressFrame frame, double away)
        {
            var at = r.PieceLoads.Values.Where(p => p.Pieces.Select(q => q.Number).OrderBy(n => n).SequenceEqual(piece.Numbers.OrderBy(n => n)))
                .SelectMany(p => p.Loads.OrderBy(l => Math.Abs(l[0].Time - frame.Time)).First()).SelectMany(l => l.Loads.Select(x => x.Point)).ToArray();
            double most = 0;
            for (int i = 0; i < frame.VonMises.Length; i++)
            {
                var p = new Vec3(piece.Stress.Nodes[3 * i], piece.Stress.Nodes[3 * i + 1], piece.Stress.Nodes[3 * i + 2]);
                if (at.All(q => (q - p).Length > away)) most = Math.Max(most, frame.VonMises[i]);
            }

            return most;
        }

        /// <summary>
        /// [cam-kiymik-yuku] A steel block breaks a glass strip and lies on the pieces; then a ball falls on the block. What the block passes them of that blow is no load they carry: they are read
        /// under the block's weight, not under the ball's knock.
        /// </summary>
        [Fact]
        public void ABlowPassedOnToAPieceIsNoLoadItCarries()
        {
            var w = new WorldDocument();
            w.Environment.Fracture = true;
            foreach (double x in new[] { -0.095, 0.095 }) w.AddBody("box", 0.01, 0.06, 0.02, new WorldPose { X = x }, "ÇELİK").IsStatic = true;
            var strip = w.AddBody("box", 0.2, 0.04, 0.003, new WorldPose { Z = 0.02 }, "CAM");
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.08 }, "ÇELİK");
            w.AddBody("sphere", 0.03, 0.03, 0.03, new WorldPose { Z = 1.0 }, "ÇELİK");
            var r = Render(w, strip.Id, 0.6);
            double weight = StructuralMaterial.For("ÇELİK").Density * Math.Pow(0.05, 3) * 9.81, most = 0;
            foreach (var p in r.PieceLoads.Values)
            {
                var hard = p.Loads.Where(l => l[0].Time > 0.3).OrderByDescending(l => l[0].Magnitude).FirstOrDefault();
                if (hard == null) continue;
                _out.WriteLine($"#{p.Pieces[0].Number} {p.Mass * 1e3:F2} g: at most {hard[0].Magnitude / weight:F2} of the block's weight, at {hard[0].Time:F3} s ({p.Loads.Count} moments)");
                most = Math.Max(most, hard[0].Magnitude / weight);
            }

            _out.WriteLine($"broke at {r.Breaks!.BrokeAt(strip.Id):F3} s");
            // pressed from above and from below, and a little harder where the block comes to rest on it: 0.8 to 4.9 in sixteen runs nudged by a nanometre. 11 while the end of
            // a blow that went over into the next step was read as a load
            Assert.InRange(most, 0.2, 6);
        }

        [Fact]
        public void ABrokenStripsPiecesEachHaveTheirOwn()
        {
            var w = new WorldDocument();
            w.Environment.Fracture = true;
            foreach (double x in new[] { -0.12, 0.12 }) w.AddBody("box", 0.02, 0.08, 0.12, new WorldPose { X = x }, "AHŞAP").IsStatic = true;
            var strip = w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = 0.12 }, "CAM");
            w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = 0.004, Z = 0.326 }, "ÇELİK");
            var r = Render(w, strip.Id, 1.5);
            double broke = r.Breaks!.BrokeAt(strip.Id)!.Value;
            var m = StructuralMaterial.For("CAM");
            foreach (var p in r.PieceStress)
                _out.WriteLine($"{p.Stress.Name}: {p.Stress.NodeCount} nodes, " + string.Join(", ", p.Stress.Frames.Select(f => $"{f.Time:F2} s {f.MaxVonMises / 1e6:F2} MPa")));
            Assert.True(r.PieceStress.Count >= 2);
            Assert.All(r.PieceStress, p => Assert.All(p.Stress.Frames, f => Assert.True(f.Time >= broke - 1e-9 && double.IsFinite(f.MaxVonMises))));
            // lying still at the end a piece is far under what it bears
            Assert.All(r.PieceStress.Where(p => p.Stress.Frames.Max(f => f.Time) > 1.4), p => Assert.True(p.Stress.Frames.OrderBy(f => f.Time).Last().MaxVonMises < 0.2 * m.Ultimate));
            Assert.Null(PieceStress.At(r, strip.Id, broke - 0.02));
            Assert.Equal(r.Breaks.Stages[^1].Meshes.Count, PieceStress.At(r, strip.Id, 1.4)!.Sum(x => x.Numbers.Length));
        }
    }
}
