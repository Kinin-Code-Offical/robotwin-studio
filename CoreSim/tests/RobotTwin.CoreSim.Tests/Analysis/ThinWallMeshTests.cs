using System;
using RobotTwin.CoreSim.Analysis.Jobs;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [ince-cidar] A wall about as thin as an element, or thinner, stays in the mesh: rings, boxes' shells and a leaning plate
    /// keep their volume whatever the element size asked, carry what theory says they carry, and a part whose walls the grid
    /// holds keeps the mesh it had.
    /// </summary>
    public class ThinWallMeshTests
    {
        private readonly ITestOutputHelper _out;

        public ThinWallMeshTests(ITestOutputHelper output) => _out = output;

        private static Solid Of(PolyMesh part) => new MeshSolid(part.ToMeshModel(0.001), Vec3.Zero);

        private static Solid Shell(double x, double y, double z, double wall) =>
            Solid.Box(new Vec3(x, y, z)).Minus(Solid.Box(new Vec3(-x / 2 + wall, -y / 2 + wall, -z / 2 + wall), new Vec3(x / 2 - wall, y / 2 - wall, z / 2 + wall)));

        [Theory]
        [InlineData("ring", 2)]
        [InlineData("ring", 3)]
        [InlineData("ring", 6)]
        [InlineData("shell", 3)]
        [InlineData("shell", 6)]
        [InlineData("shell", 10)]
        [InlineData("leaning", 3)]
        [InlineData("leaning", 6)]
        public void AThinWallStaysInTheMesh(string part, double mm)
        {
            var (solid, volume) = part switch
            {
                "ring" => (Of(PrimitiveBuilder.Tube(50, 48, 5, 96)), Math.Abs(PrimitiveBuilder.Tube(50, 48, 5, 96).Volume()) * 1e-9),
                "shell" => (Shell(0.1, 0.06, 0.03, 0.0015), 0.1 * 0.06 * 0.03 - 0.097 * 0.057 * 0.0285),
                _ => (Solid.Box(new Vec3(0.1, 0.02, 0.002)).Transformed(Vec3.Zero, Quat.FromAxisAngle(Vec3.UnitY, 0.5)), 0.1 * 0.02 * 0.002)
            };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var mesh = TetMesh.FromSolid(solid, mm * 1e-3, 2);
            double share = mesh.Volume() / volume;
            var q = mesh.Quality();
            _out.WriteLine($"{part} {mm} mm: {mesh.Elements.Count} elements, {share:P1} of the volume, filled {mesh.Filled:P1}, dropped {mesh.DroppedCells}, unsnapped {mesh.UnsnappedNodes}, {watch.ElapsedMilliseconds} ms; {q.Summary}");
            Assert.InRange(share, 0.9, 1.05);
        }

        /// <summary>[ag-kenar] Tubes about a cell to a cell and a half thick, however they are turned about their axis: whole all round, their walls met. They came out cut half through where the wall leans at 45°, down to a third of themselves.</summary>
        [Theory]
        [InlineData(10.648, 5.641, 37.23, 3.479, 5.625)]
        [InlineData(18.661, 10.193, 32.32, 7.638, 5.625)]
        [InlineData(12, 9.409, 10, 2.4344, 0)]
        [InlineData(22.8, 18.062, 27.471, 5.1728, 5.625)]
        [InlineData(16, 10.9, 31, 4.8, 5.625)]
        [InlineData(10.762, 4.127, 19.98, 6.039, 5.625)]
        public void ATubeOnCoarseCellsIsWholeHoweverItIsTurned(double outer, double inner, double height, double mm, double degrees)
        {
            var part = PrimitiveBuilder.Tube(outer, inner, height, 32).Transformed(Affine.Rotate(Vec3.UnitZ, degrees));
            var mesh = TetMesh.FromSolid(Of(part), mm * 1e-3, 2);
            double share = mesh.Volume() * 1e9 / part.Volume();
            _out.WriteLine($"{mesh.Elements.Count} elements, {share:P1} of the volume, deepest {mesh.Deepest * 1000:F2} mm, dropped {mesh.DroppedCells}");
            Assert.InRange(share, 0.96, 1.05);
            Assert.Equal(0, mesh.DroppedCells);
        }

        /// <summary>[kama-ucu] A tail 6 mm thick whose rear half runs out to a sharp edge: the cells follow it as far as it is a wall, and do not chase its edge.</summary>
        [Theory]
        [InlineData(5.9)]
        [InlineData(4)]
        [InlineData(2.5)]
        public void ASharpEdgeIsNotChasedToNothing(double mm)
        {
            const double back = 0.04, front = 0.04, half = 0.003, wide = 0.15;
            double length = Math.Sqrt(half * half + back * back);
            var slope = new Vec3(-half / length, 0, back / length);
            var planes = new[]
            {
                new HullPlane(Vec3.UnitX, front), new HullPlane(Vec3.UnitY, wide), new HullPlane(-Vec3.UnitY, wide), new HullPlane(Vec3.UnitZ, half), new HullPlane(-Vec3.UnitZ, half),
                new HullPlane(slope, half * slope.Z), new HullPlane(new Vec3(slope.X, 0, -slope.Z), half * slope.Z)
            };
            var corners = new[] { -wide, wide }.SelectMany(y => new[] { new Vec3(front, y, half), new Vec3(front, y, -half), new Vec3(0, y, half), new Vec3(0, y, -half), new Vec3(-back, y, 0) }).ToArray();
            var mesh = TetMesh.FromSolid(new HullSolid(planes, corners), mm * 1e-3, 2);
            double share = mesh.Volume() / (2 * wide * 2 * half * (front + back / 2));
            _out.WriteLine($"{mm} mm: {mesh.Elements.Count} elements of {mesh.ElementSize * 1000:0.00} mm, finest {mesh.MinElementSize * 1000:0.00}, {share:P1} of the volume; {mesh.Quality().Summary}");
            Assert.InRange(share, 0.98, 1.02);
            Assert.True(mesh.MinElementSize > 0.2e-3);   // (it came to 0.03 mm, and twice the elements)
        }

        /// <summary>
        /// [ince-gorus] A printed box as it comes in, a surface of triangles, open at its top: whole in its mesh whatever its walls and however it lies. On the cells
        /// its size gives it, walls under a seventh of one were not seen and it had no mesh. Bent as a plate is, half as thick gives eight times as much.
        /// </summary>
        [Fact]
        public void APrintedBoxOfThinWallsIsMeshedWhole()
        {
            static MeshSolid Box(double x, double y, double z, double t, Quat turn)
            {
                var m = new MeshModel();
                int V(Vec3 p)
                {
                    m.Vertices.Add(turn.Rotate(p));
                    return m.Vertices.Count - 1;
                }

                void Face(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
                {
                    int i = V(a), j = V(b), k = V(c), l = V(d);
                    m.Indices.AddRange(new[] { i, j, k, i, k, l });
                }

                static Vec3[] Ring(double w, double h, double at) => new[] { new Vec3(-w, -h, at), new Vec3(w, -h, at), new Vec3(w, h, at), new Vec3(-w, h, at) };
                Vec3[] low = Ring(x / 2, y / 2, 0), high = Ring(x / 2, y / 2, z), floor = Ring(x / 2 - t, y / 2 - t, t), rim = Ring(x / 2 - t, y / 2 - t, z);
                for (int k = 0; k < 4; k++)
                {
                    int n = (k + 1) % 4;
                    Face(low[k], low[n], high[n], high[k]);
                    Face(floor[n], floor[k], rim[k], rim[n]);
                    Face(high[k], high[n], rim[n], rim[k]);
                }

                Face(low[3], low[2], low[1], low[0]);
                Face(floor[0], floor[1], floor[2], floor[3]);
                return new MeshSolid(m, Vec3.Zero);
            }

            var lying = Quat.FromAxisAngle(new Vec3(0.3, 0.5, 0.8).Normalized(), 0.6);
            var gives = new System.Collections.Generic.List<double>();
            foreach (var (x, y, z, t, turn) in new[]
                     {
                         (0.12, 0.08, 0.04, 0.002, Quat.Identity), (0.12, 0.08, 0.04, 0.001, Quat.Identity), (0.12, 0.08, 0.04, 0.001, lying), (0.224, 0.149, 0.098, 0.0011, Quat.Identity),
                         (0.3, 0.2, 0.15, 0.0008, Quat.Identity)
                     })
            {
                var solid = Box(x, y, z, t, turn);
                var b = solid.Bounds.Size;
                double own = x * y * z - (x - 2 * t) * (y - 2 * t) * (z - t), even = Math.Pow(b.X * b.Y * b.Z / 700, 1.0 / 3), given = TetMesh.CellFor(solid, even);
                TetMesh mesh = TetMesh.FromSolid(solid, given, 2), coarse = TetMesh.FromSolid(solid, even, 2);
                _out.WriteLine($"{x * 1e3:F0}x{y * 1e3:F0}x{z * 1e3:F0} of {t * 1e3:F1} mm: {mesh.Elements.Count} elements on {given * 1e3:F1} mm, {mesh.Volume() / own:P2} of it; on even ones of {even * 1e3:F1} {coarse.Elements.Count}, {coarse.Volume() / own:P2}");
                Assert.InRange(mesh.Volume() / own, 0.999, 1.001);
                Assert.InRange(coarse.Volume() / own, 0.999, 1.001);
                Assert.InRange(mesh.Elements.Count, 3000, 25000);
                if (x > 0.12 || turn.W < 0.999) continue;
                var pinched = new LoadSample { Time = 0 };
                foreach (int side in new[] { 1, -1 }) pinched.Loads.Add((new Vec3(side * x / 2, 0, 0.95 * z), new Vec3(-2 * side, 0, 0), LoadSample.KindContact));
                var part = new PartGeometry { ObjectId = "box", Name = "box", Solid = solid, MaterialName = "PLA", Size = b * 0.5, Shape = "mesh", Mass = own * 1240 };
                gives.Add(StressJob.Run(part, new AnalysisSettings { StressTargetCells = 700, Accuracy = AccuracyPreset.Standard }, new[] { pinched }, default).Frames[0].MaxDisplacement);
            }

            _out.WriteLine($"pinched at its rim it gives {gives[0] * 1e6:F0} µm with walls of 2 mm, {gives[1] * 1e6:F0} of 1");
            Assert.InRange(gives[1] / gives[0], 7, 9);

            // a full block and a round cup are left as they were asked for
            Assert.Equal(0.008, TetMesh.CellFor(Solid.Box(new Vec3(-0.06, -0.04, 0), new Vec3(0.06, 0.04, 0.04)), 0.008));
            Assert.Equal(0.008, TetMesh.CellFor(new CylinderSolid(Vec3.Zero, 0.04, 0.06).Minus(new CylinderSolid(new Vec3(0, 0, 0.01), 0.039, 0.06)), 0.008));
        }

        [Fact]
        public void APartTheGridHoldsKeepsItsMesh()
        {
            Assert.Equal(40 * 4 * 4 * 6, TetMesh.FromSolid(Solid.Box(new Vec3(0.1, 0.01, 0.01)), 0.0025, 2).Elements.Count);
            Assert.Equal(10 * 2 * 1 * 6, TetMesh.FromSolid(Solid.Box(new Vec3(0.1, 0.02, 0.002)), 0.01, 2).Elements.Count);   // a plate a cell thick
            var rod = TetMesh.FromSolid(Solid.Cylinder(0.01, 0.04), 0.0025, 2);
            _out.WriteLine($"rod {rod.Elements.Count} elements, filled {rod.Filled:P2}");
            Assert.Equal(1, rod.Filled, 1);
        }

        /// <summary>A render's stress of an imported box with 1.5 mm walls, a block on its floor: solved on its walls, not on the solid block its hull is.</summary>
        [Fact]
        public void ARenderSolvesAnImportedShellOnItsOwnWalls()
        {
            const double wall = 1.5;
            var part = PrimitiveBuilder.Tube(30, 30 - wall, 40, 64);
            var w = new WorldDocument();
            var tube = w.AddModel(part.ToMeshModel(0.001), "tube", new WorldPose(), "steel");   // a world's model stands on its place, its middle over it
            w.AddBody("box", 0.08, 0.08, 0.01, new WorldPose { Z = 0.04 }, "steel").MassKg = 2;
            var r = AnalysisRun.Run(w, new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = 0.3, OutputRate = 200, Firmware = false, Stress = true, StressObjects = { tube.Id }, StressInstants = 2 });
            var s = r.Stress.Single();
            foreach (string n in s.Notes) _out.WriteLine("  " + n);
            var nodes = Enumerable.Range(0, s.Nodes.Length / 3).Select(i => new Vec3(s.Nodes[3 * i], s.Nodes[3 * i + 1], s.Nodes[3 * i + 2])).ToArray();
            double volume = Enumerable.Range(0, s.Elements.Length / 10).Sum(e => TetMesh.TetVolume(nodes[s.Elements[10 * e]], nodes[s.Elements[10 * e + 1]], nodes[s.Elements[10 * e + 2]], nodes[s.Elements[10 * e + 3]]));
            _out.WriteLine($"{volume * 1e9:F0} mm³ of {part.Volume():F0}; {s.Elements.Length / 10} elements, highest {s.Frames.Max(f => f.MaxVonMises) / 1e6:F3} MPa");
            _out.WriteLine($"steps and recording {r.Costs!.Recording:F1} s, stress {r.Costs.Stress:F1} s for {r.Costs.StressSolves} instants");
            Assert.InRange(s.Frames.Last().MaxVonMises, 0.07e6, 50e6);   // at least the plate's weight over the wall's section, far from yield
            Assert.InRange(volume * 1e9 / part.Volume(), 0.9, 1.05);
        }

        /// <summary>A ring of a 2 mm wall on 5 mm cells, spun: the hoop stress ρ·ω²·r² all round.</summary>
        [Fact]
        public void AThinRingSpunOnCoarseCellsCarriesItsHoopStress()
        {
            var steel = StructuralMaterial.For("ÇELİK");
            var ring = Of(PrimitiveBuilder.Tube(50, 48, 5, 96));
            var mesh = TetMesh.FromSolid(ring, 0.005, 2);
            var model = new ElasticModel(mesh, steel);
            double w = 10000 * 2 * Math.PI / 60, hoop = steel.Density * w * w * 0.049 * 0.049;
            var lc = new FemLoadCase { InertiaRelief = true };
            model.Assemble();
            lc.Spins.Add(new SpinLoad(Vec3.UnitZ * w, model.CenterOfMass));
            var r = model.Solve(lc);
            double mean = r.VonMises.Average();
            _out.WriteLine($"mean stress {mean / 1e6:F2} MPa, ρω²r² {hoop / 1e6:F2}; {mesh.Elements.Count} elements, filled {mesh.Filled:P1}");
            Assert.InRange(mean / hoop, 0.93, 1.05);
        }
    }
}
