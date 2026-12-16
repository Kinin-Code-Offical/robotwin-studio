using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [boru-gerilme] Tubes and cups in a render's stress: meshed as their walls and their floor on true circles, as stiff and as hard worked as theory
    /// has a thin wall. They were solved as the full cylinders round them.
    /// </summary>
    public class HollowPartStressTests
    {
        private readonly ITestOutputHelper _out;

        public HollowPartStressTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.035, 0.0325, 0.10, 0.006)]   // a glass
        [InlineData(0.075, 0.072, 0.04, 0.004)]    // a bowl
        [InlineData(0.020, 0.0192, 0.30, 0)]       // a rocket's paper tube
        [InlineData(0.010, 0.005, 0.02, 0)]        // a bush
        public void ItsMeshIsItsWallsAndItsFloor(double ro, double ri, double tall, double floor)
        {
            var tube = new TubeSolid(ro, ri, tall / 2, floor);
            double h = Math.Pow(4 * ro * ro * tall / 700, 1.0 / 3), exact = Math.PI * ((ro * ro - ri * ri) * tall + ri * ri * floor);
            var mesh = TetMesh.FromSolid(tube, h, 2);
            double off = mesh.SurfaceNodes.Max(n => Math.Abs(tube.Distance(mesh.Nodes[n])));
            // the volume of the curved elements, by the surface's own triangles in four
            double volume = 0;
            foreach (var s in mesh.Surface)
            {
                Vec3 N(int k) => mesh.Nodes[s[k]];
                foreach (var (a, b, c) in new[] { (0, 3, 5), (3, 1, 4), (5, 4, 2), (3, 4, 5) }) volume += N(a).Dot(N(b).Cross(N(c))) / 6;
            }

            var quality = mesh.Quality();
            _out.WriteLine($"{mesh.Elements.Count} elements, {mesh.Nodes.Count} nodes of {mesh.ElementSize * 1000:F1} mm (a full one's cells {h * 1000:F1}); volume {volume / exact:P2} of its own; nodes at most {off * 1e6:F2} µm off it; {quality.Summary}");
            Assert.InRange(volume / exact, 0.99, 1.01);
            Assert.True(off < 1e-6 + 0.02 * (ro - ri), $"{off * 1e6:F1} µm");
            Assert.InRange(mesh.Elements.Count, 500, 20000);

            // and finer where it is asked: half as long round a place on its rim
            var at = new Vec3(ro, 0, tall / 2);
            var fine = TetMesh.FromSolidLocal(tube, h, new[] { new RefineRegion(at - new Vec3(1, 1, 1) * mesh.ElementSize, at + new Vec3(1, 1, 1) * mesh.ElementSize, mesh.ElementSize / 2) });
            Assert.True(fine.Elements.Count > mesh.Elements.Count);
        }

        /// <summary>A free ring of the glass's wall rings oval at ω² = E·I/(ρ·A·R⁴)·n²(n²−1)²/(n²+1), n = 2: its wall's bending alone, so a third too thick or thin is three fold off.</summary>
        [Fact]
        public void ARingOfItsWallRingsAsTheoryHasIt()
        {
            const double ro = 0.035, ri = 0.0325, r = (ro + ri) / 2, t = ro - ri;
            var mesh = TetMesh.FromSolid(new TubeSolid(ro, ri, 0.005), 0.006, 2);
            var model = new ElasticModel(mesh, StructuralMaterial.For("CAM"));
            var modes = model.NaturalFrequencies(4, free: true, settle: 1e-5);
            double f = t / (r * r) * Math.Sqrt(model.Material.E / (12 * model.Material.Density)) * 6 / Math.Sqrt(5) / (2 * Math.PI);
            _out.WriteLine($"{string.Join(", ", modes.Frequencies.Select(x => x.ToString("F0")))} Hz, the ring's oval {f:F0} Hz");
            double near = modes.Frequencies.OrderBy(x => Math.Abs(x - f)).First();
            ValidationRecord.Row("fem.ring-oval", f, near, "Hz", 0);
            Assert.InRange(near / f, 0.97, 1.03);
        }

        [Fact]
        public void ATubePulledAtItsEndsBearsThePullOverItsWall()
        {
            const double ro = 0.035, ri = 0.0325, half = 0.05, pull = 1000;
            var loads = new LoadSample { Time = 0 };
            for (int k = 0; k < 24; k++)
            {
                double a = 2 * Math.PI * k / 24, r = (ro + ri) / 2;
                loads.Loads.Add((new Vec3(r * Math.Cos(a), r * Math.Sin(a), half), new Vec3(0, 0, pull / 24), LoadSample.KindContact));
                loads.Loads.Add((new Vec3(r * Math.Cos(a), r * Math.Sin(a), -half), new Vec3(0, 0, -pull / 24), LoadSample.KindContact));
            }

            var part = new PartGeometry { ObjectId = "T", Name = "boru", Solid = new TubeSolid(ro, ri, half), MaterialName = "CAM", Size = new Vec3(ro, ro, half), Shape = "tube", Mass = 0.13 };
            var result = StressJob.Run(part, new AnalysisSettings { StressTargetCells = 700 }, new[] { loads }, default);
            double exact = pull / (Math.PI * (ro * ro - ri * ri));
            var middle = Enumerable.Range(0, result.Nodes.Length / 3).Where(i => Math.Abs(result.Nodes[3 * i + 2]) < 0.01).Select(i => (double)result.Frames[0].VonMises[i]).ToArray();
            _out.WriteLine($"{result.Method}: {middle.Average() / 1e6:F3} MPa round its middle (F/A {exact / 1e6:F3}; as a full cylinder {pull / (Math.PI * ro * ro) / 1e6:F3})");
            Assert.Equal("tet", result.Method);
            Assert.InRange(middle.Average() / exact, 0.98, 1.02);
        }

        /// <summary>A glass of a world, as the render takes it: hollow, and the walls it is drawn with open at the top.</summary>
        [Fact]
        public void AGlassInAWorldIsSolvedAsAGlass()
        {
            var w = new WorldDocument { Title = "glass" };
            var glass = w.AddBody("cylinder", 0.07, 0.07, 0.10, new WorldPose { Z = 0.002 }, "CAM");
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            glass.MassKg = 0.21;
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.05, OutputRate = 100, Accuracy = AccuracyPreset.Fast, Firmware = false, Stress = true, StressInstants = 2, StressTargetCells = 700 };
            s.StressObjects.Add(glass.Id);
            var stress = Assert.Single(AnalysisRun.Run(w, s).Stress);
            double volume = 0;
            Vec3 N(int i) => new Vec3(stress.Nodes[3 * i], stress.Nodes[3 * i + 1], stress.Nodes[3 * i + 2]);
            for (int e = 0; e < stress.Elements.Length; e += 10)
                volume += Math.Abs((N(stress.Elements[e + 1]) - N(stress.Elements[e])).Dot((N(stress.Elements[e + 2]) - N(stress.Elements[e])).Cross(N(stress.Elements[e + 3]) - N(stress.Elements[e])))) / 6;
            double own = Math.PI * ((0.035 * 0.035 - 0.0325 * 0.0325) * 0.1 + 0.0325 * 0.0325 * 0.006);
            _out.WriteLine($"{stress.Elements.Length / 10} elements, {volume * 1e6:F1} cm³ of glass (its own {own * 1e6:F1}, the cylinder round it {Math.PI * 0.035 * 0.035 * 0.1 * 1e6:F1}); at most {stress.Frames.Max(f => f.MaxVonMises) / 1e6:F4} MPa");
            Assert.InRange(volume / own, 0.96, 1.01);
        }

        /// <summary>[kayit-yer] A saved render has its parts' meshes where they stood: a cup's is about its middle, 5 cm over its object's foot, a wheel's is turned onto its edge.</summary>
        [Fact]
        public void ASavedRenderKeepsWhereItsMeshesStand()
        {
            var w = new WorldDocument { Title = "places" };
            var cup = w.AddBody("cylinder", 0.07, 0.07, 0.10, new WorldPose { Z = 0.001 }, "CAM");
            cup.Parameters["tube.wall"] = "0.0025";
            var wheel = w.AddBody("wheel", 0.06, 0.06, 0.02, new WorldPose { X = 0.3, Z = 0.001 }, "PLA");
            var s = new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.03, OutputRate = 100, Accuracy = AccuracyPreset.Fast, Firmware = false, Stress = true, StressInstants = 2, StressTargetCells = 200, Thermal = true, ThermalFrames = 2 };
            s.StressObjects.Add(cup.Id);
            s.StressObjects.Add(wheel.Id);
            var r = AnalysisRun.Run(w, s);
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "yer-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(file);
                var back = AnalysisResult.Load(file);
                Assert.Equal(2, back.Stress.Count);
                foreach (var (a, b) in r.Stress.Zip(back.Stress, (a, b) => (a, b)))
                {
                    _out.WriteLine($"{a.ObjectId}: {a.Method}, {a.BodyOffset}, {a.BodyTurn.W:F3} {a.BodyTurn.X:F3} {a.BodyTurn.Y:F3} {a.BodyTurn.Z:F3}");
                    Assert.Equal((a.BodyOffset, a.BodyTurn, a.BeamUp), (b.BodyOffset, b.BodyTurn, b.BeamUp));
                }

                Assert.True(r.Stress[0].BodyOffset.Length > 0.04);
                Assert.Contains(r.Stress, x => Math.Abs(x.BodyTurn.W) < 0.99);
                Assert.Equal(r.Thermal.Select(x => (x.BodyOffset, x.BodyTurn)), back.Thermal.Select(x => (x.BodyOffset, x.BodyTurn)));
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }
    }
}
