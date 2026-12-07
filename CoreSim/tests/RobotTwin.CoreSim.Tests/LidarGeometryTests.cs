using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [r-sensor] A 2D LiDAR against the world's own shapes: its beams lie in one plane at the head's height, so a box lower
    /// than the plane is not seen (the beams pass over it to what stands behind) and a taller one is, at its face's distance
    /// and at its bearing (clockwise from the front, as an RPLIDAR counts), the points on the face.
    /// </summary>
    public class LidarGeometryTests
    {
        private readonly ITestOutputHelper _out;

        public LidarGeometryTests(ITestOutputHelper output) => _out = output;

        private static LidarScan Scan(WorldRunner r, double height)
        {
            var sc = new LidarScanner(LidarSpec.A1, 5.5, 0, 7);
            var scene = r.Physics!.Scene;
            for (double t = 0; sc.Latest == null && t < 1; t += 1e-3)
                sc.Advance(t, 1e-3, new Vec3(0, 0, height), Quat.Identity, (o, d, max) =>
                    scene.Raycast(o, d, max, out var hit, null, false) ? (hit.Distance, 0.8) : (double.PositiveInfinity, 0));
            return sc.Latest!;
        }

        [Fact]
        public void TheBeamsPassOverALowBoxAndHitATallOneWhereItIs()
        {
            var w = new WorldDocument();
            var low = w.AddBody("box", 0.12, 0.12, 0.12, new WorldPose { X = 0.75, Y = 0 }, "PLA");    // 12 cm, ahead
            var tall = w.AddBody("box", 0.2, 0.2, 0.3, new WorldPose { X = 0, Y = 0.6 }, "PLA");      // 30 cm, to the left
            low.IsStatic = tall.IsStatic = true;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });

            // the head at 12.4 cm, as on the sensor rover: nothing ahead within a metre, the tall box to the left at 0.5 m
            var high = Scan(r, 0.124);
            bool Ahead(int k) => high.AnglesDeg[k] < 3 || high.AnglesDeg[k] > 357;
            var ahead = Enumerable.Range(0, high.Ranges.Length).Where(Ahead).ToList();
            Assert.All(ahead, k => Assert.True(float.IsNaN(high.Ranges[k]) || high.Ranges[k] > 1.0, "a beam ahead hit at " + high.Ranges[k]));

            // the face of the tall box (y = 0.5): left of the front, which a clockwise scanner counts as 270°
            var face = Enumerable.Range(0, high.Ranges.Length).Where(k => !float.IsNaN(high.Ranges[k]) && high.Ranges[k] < 0.8).ToList();
            Assert.NotEmpty(face);
            double bearing = face.Select(k => (double)high.AnglesDeg[k]).OrderBy(a => Math.Abs(a - 270)).First();
            // the beams square to the face (within a degree of 270°) read its distance, 0.5 m, within the 1 % noise
            var square = face.Where(k => Math.Abs(high.AnglesDeg[k] - 270) < 1).Select(k => (double)high.Ranges[k]).ToList();
            double across = square.Average();
            _out.WriteLine($"tall box: {across:F4} m at {bearing:F1}° ({square.Count} beams square to it, {face.Count} on it)");
            Assert.InRange(bearing, 268, 272);
            Assert.InRange(across, 0.495, 0.505);
            Assert.All(face, k => Assert.InRange(high.Points[k].Y, 0.48, 0.52));   // the points lie on the face, in the world

            // lowered under the box's top (10 cm), the head sees the low box ahead at its face, 0.69 m
            var under = Scan(r, 0.10);
            var front = Enumerable.Range(0, under.Ranges.Length).Where(k => (under.AnglesDeg[k] < 2 || under.AnglesDeg[k] > 358) && !float.IsNaN(under.Ranges[k])).ToList();
            Assert.NotEmpty(front);
            Assert.InRange(front.Average(k => (double)under.Ranges[k]), 0.67, 0.71);
        }

        /// <summary>
        /// [per-gpu] A 3D scanner's step cast all at once (a GPU's batch, here the CPU's own answers in a batch) takes the same
        /// samples in the same order: the same ranges, intensities and noise as one ray after another.
        /// </summary>
        [Fact]
        public void AStepsRaysCastAtOnceGiveTheSameScan()
        {
            var w = new WorldDocument();
            w.AddBody("box", 0.4, 0.4, 0.6, new WorldPose { X = 1.5, Y = 0.3 }, "PLA");
            w.AddBody("box", 0.3, 0.8, 0.3, new WorldPose { X = -1.0, Y = -0.5 }, "PLA");
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var scene = r.Physics!.Scene;
            (double, double) Cast(Vec3 o, Vec3 d, double max) =>
                scene.Raycast(o, d, max, out var hit, null, false) ? (hit.Distance, 0.6) : (double.PositiveInfinity, 0);
            LidarScan Run(bool batch)
            {
                var sc = new LidarScanner(LidarSpec.Vlp16, 10, 0.5, 11);
                int batches = 0;
                for (double t = 0; sc.Latest == null && t < 1; t += 1e-3)
                    sc.Advance(t, 1e-3, new Vec3(0, 0, 0.5), Quat.FromYaw(0.2), Cast,
                        batch ? rays => { batches++; return rays.Select(x => Cast(x.Origin, x.Direction, x.MaxDistance)).ToArray(); } : null);
                if (batch) Assert.True(batches > 0);
                return sc.Latest!;
            }

            var one = Run(false);
            var many = Run(true);
            Assert.Equal(one.Ranges, many.Ranges);
            Assert.Equal(one.Intensities, many.Intensities);
            Assert.Equal(one.AnglesDeg, many.AnglesDeg);
        }
    }
}
