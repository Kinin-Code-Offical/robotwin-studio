using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Cfd;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cift-adim] A settled flow carries the same through every slice of its duct, what goes in through the open faces comes out of
    /// them, and the run sees that it has settled. With few cells across and little viscosity the lattice flickers from one step to
    /// the next beside a held pressure: read at one step alone, always the even one, such a flow never balanced and ran on to its last
    /// allowed step. Beside an inlet an outlet lost a tenth to a quarter of the flow, the part that passes the corner between them.
    /// </summary>
    public class DuctSettleTests
    {
        private readonly ITestOutputHelper _out;

        public DuctSettleTests(ITestOutputHelper output) => _out = output;

        private static WorldCfd Duct(double lengthM, double speed, double cellMm, params string[] outlets)
        {
            var c = new WorldCfd { Min = new[] { 0.0, 0, 0 }, Max = new[] { lengthM, 0.01, 0.01 }, CellMm = cellMm };
            c.Faces.Add(new WorldCfdFace { Face = "x_min", Kind = FlowFace.Velocity, VelocityMs = new[] { speed, 0, 0 } });
            foreach (string f in outlets) c.Faces.Add(new WorldCfdFace { Face = f, Kind = FlowFace.Pressure });
            return c;
        }

        [Theory]
        [InlineData(0.05, 1.25)]   // eight cells across; Reynolds number 100
        [InlineData(0.05, 1.0)]
        public void ASettledFlowIsTheSameThroughEverySlice(double speed, double cellMm)
        {
            var r = Duct(0.03, speed, cellMm, "x_max").Run();
            double worst = r.SliceFlowX.Select(q => Math.Abs(q / r.Faces[0].FlowM3s - 1)).Max();
            _out.WriteLine($"{speed} m/s, {cellMm} mm: {r.Steps} steps, in {r.Faces[0].FlowM3s:E4}, out {r.Faces[1].FlowM3s:E4}, the slices within {worst:P3}, drop {r.PressureDropPa:G5} Pa");
            Assert.True(r.Converged);
            Assert.True(r.Steps < 60000, $"{r.Steps} steps");   // 200 000, the most it may take, before
            Assert.InRange(r.Faces[0].FlowM3s / (speed * 1e-4), 0.998, 1.002);
            Assert.InRange(worst, 0, 2e-3);
        }

        [Theory]
        [InlineData("y_max")]
        [InlineData("z_min")]
        [InlineData("y_min", "y_max")]
        [InlineData("y_min", "x_max")]
        [InlineData("y_max", "z_max")]                     // [basinc-kosesi] two pressures that meet: diverged at any speed before
        [InlineData("y_min", "y_max", "z_max")]
        [InlineData("x_max", "y_min", "y_max", "z_min", "z_max")]
        public void WhatGoesInComesOutBesideACorner(params string[] outlets)
        {
            var r = Duct(0.015, 0.02, 1.25, outlets).Run();
            double q = r.Faces[0].FlowM3s, sum = r.Faces.Where(f => double.IsFinite(f.FlowM3s)).Sum(f => f.FlowM3s);
            _out.WriteLine(string.Join("+", outlets) + $": {r.Steps} steps, in {q:E4}, " + string.Join(", ", r.Faces.Where(f => outlets.Contains(f.Face)).Select(f => $"{f.Face} {f.FlowM3s:E4}")) + $", left over {sum / q:P3}");
            Assert.True(r.Converged);
            Assert.InRange(q / (0.02 * 1e-4), 0.998, 1.002);
            Assert.InRange(sum / q, -2e-3, 2e-3);   // 0.1 … 0.25 before
            Assert.All(r.Faces.Where(f => outlets.Contains(f.Face)), f => Assert.True(f.FlowM3s < 0, f.Face));

            // the duct is as wide as it is high: what lies opposite, or across the corner's middle, takes as much
            var sides = r.Faces.Where(f => outlets.Contains(f.Face) && f.Face[0] != 'x').Select(f => -f.FlowM3s / q).ToList();
            if (sides.Count % 2 == 0) Assert.All(sides, s => Assert.InRange(s / sides.Average(), 0.999, 1.001));
        }

        /// <summary>[hiz-kosesi] No axis is another's better: the same box, x laid along y, y along z and z along x, has the same flows and pressures.</summary>
        [Fact]
        public void ABoxLaidAlongAnotherAxisHasTheSameFlow()
        {
            CfdAnswer Flow(bool turned)
            {
                double[] At(double x, double y, double z) => turned ? new[] { z, x, y } : new[] { x, y, z };
                string Face(string f) => !turned ? f : (f[0] == 'x' ? "y" : f[0] == 'y' ? "z" : "x") + f.Substring(1);
                var c = new WorldCfd { Min = At(0, 0, 0), Max = At(0.009, 0.008, 0.007), CellMm = 1 };
                c.Faces.Add(new WorldCfdFace { Face = Face("x_min"), Kind = FlowFace.Velocity, VelocityMs = At(0.01, 0, 0) });
                c.Faces.Add(new WorldCfdFace { Face = Face("z_max"), Kind = FlowFace.Velocity, VelocityMs = At(0, 0, -0.005) });
                c.Faces.Add(new WorldCfdFace { Face = Face("y_max"), Kind = FlowFace.Pressure });
                c.Regions.Add(new WorldCfdRegion { Min = At(0.003, 0.002, 0.002), Max = At(0.005, 0.004, 0.004) });
                return c.Run();
            }

            CfdAnswer a = Flow(false), b = Flow(true);
            Assert.True(a.Converged && b.Converged);
            foreach (var (was, now) in new[] { (0, 2), (3, 5), (5, 1) })
            {
                Assert.InRange(b.Faces[now].FlowM3s / a.Faces[was].FlowM3s, 0.9999, 1.0001);
                Assert.InRange((b.Faces[now].PressurePa - a.Faces[was].PressurePa) / a.PressureDropPa, -1e-4, 1e-4);
            }
        }
    }
}
