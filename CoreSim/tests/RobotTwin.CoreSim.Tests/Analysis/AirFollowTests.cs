using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [air-follow] The render's real air goes with an assembly that travels far for its size: a box around it moves with it
    /// by whole cells while the air stays where it is in the world, so its cells can be fine where a box over its whole path
    /// was coarse.
    /// </summary>
    public class AirFollowTests
    {
        private readonly ITestOutputHelper _out;

        public AirFollowTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// The lattice moved by whole cells: every cell takes the air that was that many cells on (it keeps its place in the
        /// world), and the cells the box enters are the undisturbed ambient air.
        /// </summary>
        [Fact]
        public void TheLatticeShiftsItsAirByWholeCells()
        {
            var lbm = new Lbm3D(8, 6, 5, 0.6, 0) { AmbientX = 0.01 };
            lbm.SetCell(5, 3, 2, 0.05, 0, 0);
            lbm.Step();
            lbm.Step();
            double before = lbm.Ux[lbm.Index(5, 3, 2)];
            lbm.Solid[lbm.Index(6, 1, 1)] = true;
            lbm.Shift(2, 1, 0);
            Assert.Equal(before, lbm.Ux[lbm.Index(3, 2, 2)], 6);   // the air's place in the world kept
            Assert.True(lbm.Solid[lbm.Index(4, 0, 1)]);
            Assert.False(lbm.Solid[lbm.Index(6, 1, 1)]);
            Assert.Equal(0.01, lbm.Ux[lbm.Index(7, 3, 2)], 6);    // entered: the ambient air
            Assert.Equal(1.0, lbm.Rho[lbm.Index(6, 5, 4)], 6);
            lbm.Step();
            Assert.True(lbm.Rho.All(r => float.IsFinite(r)));
        }

        private static (CfdResult Last, CfdResult First, string Note) Fall(double size, int resolution, bool follow)
        {
            var world = new WorldDocument();
            world.AddBody("box", size, 0.75 * size, 0.5 * size, new WorldPose { Z = 0.25 }, "PLA");
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.2, OutputRate = 200, Accuracy = AccuracyPreset.Fast, Firmware = false,
                Aero = true, Aero3D = true, AeroResolution = resolution, AeroFollow = follow
            };
            var r = AnalysisRun.Run(world, s);
            Assert.DoesNotContain(r.Log, l => l.Contains("kararsız"));
            Assert.NotEmpty(r.AeroFrames);
            return (r.AeroFrames[^1], r.AeroFrames[0], r.AeroFrames[0].Notes[0]);
        }

        /// <summary>
        /// A 40 × 30 × 20 mm block falling 0.2 m (five times its size): its box goes with it, the box's corner following it
        /// down, on under half the cells of a box over its whole fall, and the air's drag on it is a box's ½ρv²·Cd·A
        /// (Cd ≈ 1.05 face-on). (Cells a part had filled kept no speed when the box moved on: still air there kicked the block
        /// at every shift and its drag came out 2.3 times.)
        /// </summary>
        [Fact]
        public void TheAirGoesWithAFallingBlock()
        {
            var moving = Fall(0.04, 12, true);
            var fixedBox = Fall(0.04, 12, false);
            double v = 9.81 * moving.Last.Time, drag = 0.5 * 1.2 * v * v * 1.05 * 0.04 * 0.03;
            _out.WriteLine($"followed: cell {moving.Last.Dx * 1000:F2} mm, {moving.Last.Nx}×{moving.Last.Ny}×{moving.Last.Nz}, drag {moving.Last.Force.Z * 1000:F2} mN; corner z {moving.First.Origin.Z:F3} → {moving.Last.Origin.Z:F3} m");
            _out.WriteLine($"fixed: cell {fixedBox.Last.Dx * 1000:F2} mm, {fixedBox.Last.Nx}×{fixedBox.Last.Ny}×{fixedBox.Last.Nz}, drag {fixedBox.Last.Force.Z * 1000:F2} mN; expected {drag * 1000:F2} mN at {v:F2} m/s");
            _out.WriteLine(moving.Note);
            Assert.StartsWith("Gerçek hava, zamanla: uçanla giden", moving.Note);
            Assert.StartsWith("Gerçek hava, zamanla: dünyaya sabit", fixedBox.Note);
            Assert.True(moving.Last.Nx * moving.Last.Ny * moving.Last.Nz < 0.6 * fixedBox.Last.Nx * fixedBox.Last.Ny * fixedBox.Last.Nz);
            double fell = 0.5 * 9.81 * moving.Last.Time * moving.Last.Time;
            Assert.InRange(moving.First.Origin.Z - moving.Last.Origin.Z, fell - 2 * moving.Last.Dx, fell + 2 * moving.Last.Dx);
            Assert.Equal(fixedBox.First.Origin.Z, fixedBox.Last.Origin.Z, 9);
            Assert.InRange(moving.Last.Force.Z, 0.75 * drag, 1.25 * drag);
        }

        /// <summary>
        /// A 10 mm block falling 0.2 m, twenty times its size, asked for at 40 cells across: the render's budget coarsens a box
        /// over its whole fall, while the box that goes with it keeps finer cells.
        /// </summary>
        [Fact]
        public void AFarFallKeepsFinerCellsInTheFollowedBox()
        {
            var moving = Fall(0.01, 40, true);
            var fixedBox = Fall(0.01, 40, false);
            _out.WriteLine($"followed: cell {moving.Last.Dx * 1000:F2} mm, {moving.Last.Nx}×{moving.Last.Ny}×{moving.Last.Nz}, drag {moving.Last.Force.Z * 1000:F3} mN");
            _out.WriteLine($"fixed: cell {fixedBox.Last.Dx * 1000:F2} mm, {fixedBox.Last.Nx}×{fixedBox.Last.Ny}×{fixedBox.Last.Nz}, drag {fixedBox.Last.Force.Z * 1000:F3} mN");
            Assert.True(moving.Last.Dx < 0.8 * fixedBox.Last.Dx, "finer cells in the box that goes with it");
            Assert.True(moving.Last.Force.Z > 0, "the air pushes up against the fall");
        }
    }
}
