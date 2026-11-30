using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[render] A recorded liquid's flow as a field: its velocity anywhere in it, streamlines, sections and paths.</summary>
    public class LiquidFlowTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidFlowTests(ITestOutputHelper output) => _out = output;

        private const double Spacing = 0.0025, R = 0.03, Depth = 0.02, Omega = 5;

        /// <summary>A 60 mm round pool of water 20 mm deep turning as a solid body at 5 rad/s about its axis.</summary>
        private static LiquidFlow Turning()
        {
            var x = new List<float>();
            var v = new List<double>();
            for (double px = -R; px <= R; px += Spacing)
                for (double py = -R; py <= R; py += Spacing)
                    for (double pz = Spacing / 2; pz < Depth; pz += Spacing)
                    {
                        if (px * px + py * py > R * R) continue;
                        x.AddRange(new[] { (float)px, (float)py, (float)pz });
                        v.AddRange(new[] { -Omega * py, Omega * px, 0 });
                    }

            return LiquidFlow.Of(x.ToArray(), v.ToArray(), Spacing);
        }

        [Fact]
        public void TheFlowInsideALiquidTurningAsASolidIsItsTurn()
        {
            var flow = Turning();
            var at = new Vec3(0.015, 0, Depth / 2);
            Assert.True(flow.TrySample(at, out var u, out double fraction));
            _out.WriteLine($"{flow.Count} particles; at 15 mm: velocity ({u.X:F4}, {u.Y:F4}, {u.Z:F4}) m/s (ω·r {Omega * 0.015:F4}), liquid {fraction:F2}");
            Assert.InRange(u.Y, 0.97 * Omega * 0.015, 1.03 * Omega * 0.015);
            Assert.InRange(Math.Abs(u.X) + Math.Abs(u.Z), 0, 0.01 * Omega * 0.015);
            Assert.InRange(fraction, 0.9, 1.1);
            Assert.False(flow.TrySample(new Vec3(0.1, 0, Depth / 2), out _, out _), "no liquid out there");
        }

        [Fact]
        public void AStreamlineInATurningLiquidIsACircle()
        {
            var flow = Turning();
            var line = flow.Streamline(new Vec3(0.015, 0, Depth / 2), maxSteps: 2000);
            var radii = line.Select(p => Math.Sqrt(p.Position.X * p.Position.X + p.Position.Y * p.Position.Y)).ToList();
            double length = 0;
            for (int i = 1; i < line.Count; i++) length += (line[i].Position - line[i - 1].Position).Length;
            _out.WriteLine($"{line.Count} points, radius {radii.Min() * 1000:F2}–{radii.Max() * 1000:F2} mm, length {length * 1000:F1} mm (2πr {2 * Math.PI * 15:F1}), speed {line.Min(p => p.Speed):F3}–{line.Max(p => p.Speed):F3} m/s");
            Assert.InRange(radii.Min(), 0.0145, 0.0155);
            Assert.InRange(radii.Max(), 0.0145, 0.0155);
            Assert.InRange(length, 0.9 * 2 * Math.PI * 0.015, 1.1 * 2 * Math.PI * 0.015);   // round once and closed
            Assert.All(line, p => Assert.InRange(p.Speed, 0.95 * Omega * 0.015, 1.05 * Omega * 0.015));
        }

        [Fact]
        public void ASectionShowsTheSpeedWhereTheLiquidIs()
        {
            var flow = Turning();
            // a horizontal plane through the pool's middle, 80 × 80 mm, 16 × 16 points
            var s = flow.Section(new Vec3(-0.04, -0.04, Depth / 2), new Vec3(0.08, 0, 0), new Vec3(0, 0.08, 0), 16, 16);
            int inside = s.Count(x => !double.IsNaN(x));
            double centreRow = s[8 * 16 + 11];   // x = +17.5 mm, y = +2.5 mm
            _out.WriteLine($"{inside} of 256 points in the liquid; at (17.5, 2.5) mm {centreRow:F4} m/s");
            Assert.InRange(inside, 100, 130);   // the pool's disc: π·30²/80² of the plane, 44 % (113 points)
            Assert.True(double.IsNaN(s[0]), "a corner of the plane is out of the pool");
            Assert.InRange(centreRow, 0.95 * Omega * Math.Sqrt(0.0175 * 0.0175 + 0.0025 * 0.0025), 1.05 * Omega * Math.Sqrt(0.0175 * 0.0175 + 0.0025 * 0.0025));
        }

        [Fact]
        public void ARecordedLiquidsFlowIsItsParticlesMoveAndItsPathTheirs()
        {
            var track = new LiquidTrack { Spacing = Spacing };
            var a = new List<float>();
            for (double px = 0; px < 0.02; px += Spacing)
                for (double py = 0; py < 0.02; py += Spacing)
                    for (double pz = 0; pz < 0.02; pz += Spacing)
                        a.AddRange(new[] { (float)px, (float)py, (float)pz });
            var first = a.ToArray();
            for (int f = 0; f < 3; f++)
            {
                var x = (float[])first.Clone();
                for (int i = 0; i < x.Length; i += 3) x[i] += 0.002f * f;   // 2 mm along x each 0.01 s: 0.2 m/s
                track.Add(0.01 * f, x);
            }

            var flow = LiquidFlow.At(track, 2)!;
            Assert.True(flow.TrySample(new Vec3(0.014, 0.01, 0.01), out var u, out _));
            _out.WriteLine($"recorded flow at the block's middle ({u.X:F4}, {u.Y:F4}, {u.Z:F4}) m/s");
            Assert.InRange(u.X, 0.198, 0.202);
            Assert.InRange(Math.Abs(u.Y) + Math.Abs(u.Z), 0, 0.002);
            Assert.Null(LiquidFlow.At(track, 0));
            var path = LiquidFlow.Path(track, 5, 0, 2);
            Assert.Equal(3, path.Count);
            Assert.InRange(path[2].X - path[0].X, 0.0039, 0.0041);
            Assert.NotEmpty(flow.Seeds(10));
        }
    }
}
