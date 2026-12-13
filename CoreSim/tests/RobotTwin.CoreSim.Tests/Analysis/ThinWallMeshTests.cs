using System;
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
