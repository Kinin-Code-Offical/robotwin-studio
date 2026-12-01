using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[fir-serit] A tape drawn by hand: a shaky straight becomes a straight, a shaky circle a smooth circle.</summary>
    public class FloorTapeStrokeTests
    {
        [Fact]
        public void AShakyStraightIsAStraight()
        {
            var rng = new Random(3);
            var stroke = Enumerable.Range(0, 100).Select(i => new[] { i * 0.006, (rng.NextDouble() - 0.5) * 0.002 }).ToList();
            var tape = FloorTape.FromStroke(stroke, "Bant");
            Assert.Equal(2, tape.Points.Count);
            Assert.Equal(stroke[0], tape.Points[0]);
            Assert.Equal(stroke[^1], tape.Points[^1]);
            Assert.Equal(0.019, tape.Width);
        }

        [Fact]
        public void AShakyCircleIsASmoothCircle()
        {
            var rng = new Random(7);
            var stroke = new List<double[]>();
            for (int i = 0; i <= 400; i++)
            {
                double a = 2 * Math.PI * i / 400, r = 0.4 + (rng.NextDouble() - 0.5) * 0.003;
                stroke.Add(new[] { r * Math.Cos(a), r * Math.Sin(a) });
            }

            var tape = FloorTape.FromStroke(stroke, "Halka", 0.025);
            Assert.InRange(tape.Points.Count, 20, 200);   // thinned
            foreach (var p in tape.Points) Assert.InRange(Math.Sqrt(p[0] * p[0] + p[1] * p[1]), 0.394, 0.404);
            // smooth: no corner sharper than 15° between neighbouring segments
            for (int i = 1; i + 1 < tape.Points.Count; i++)
            {
                double a1 = Math.Atan2(tape.Points[i][1] - tape.Points[i - 1][1], tape.Points[i][0] - tape.Points[i - 1][0]);
                double a2 = Math.Atan2(tape.Points[i + 1][1] - tape.Points[i][1], tape.Points[i + 1][0] - tape.Points[i][0]);
                double turn = Math.Abs(Math.IEEERemainder(a2 - a1, 2 * Math.PI)) * 180 / Math.PI;
                Assert.True(turn < 15, $"corner of {turn:F1}° at {i}");
            }
        }
    }
}
