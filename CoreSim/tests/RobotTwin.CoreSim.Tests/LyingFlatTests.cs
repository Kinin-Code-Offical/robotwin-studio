using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [duz-yatan] A glass pane flat on a hard face carries what stands on it, and lands flat whole; the same pane on two stands, or landing on its
    /// edge, breaks.
    /// </summary>
    public class LyingFlatTests
    {
        private readonly ITestOutputHelper _out;

        public LyingFlatTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("floor", 0, false)]
        [InlineData("slab", 0, false)]
        [InlineData("slab", 0.09, false)]
        [InlineData("stands", 0, true)]
        public void APaneUnderAWeightBreaksOnlyOverAGap(string on, double off, bool breaks)
        {
            // 63 kg on a 20 mm wide post
            var w = World(on, out double z);
            w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = z }, "CAM");
            w.AddBody("box", 0.02, 0.06, 0.16, new WorldPose { X = off, Z = z + 0.0061 }, "ÇELİK");
            w.AddBody("box", 0.2, 0.2, 0.2, new WorldPose { X = off, Z = z + 0.1662 }, "ÇELİK");
            Check(w, breaks, 0.4);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(25, true)]
        public void APaneThatLandsFlatHolds(double tilt, bool breaks)
        {
            var w = World("floor", out _);
            w.AddBody("box", 0.28, 0.06, 0.006, new WorldPose { Z = 0.5, Pitch = tilt }, "CAM");
            Check(w, breaks, 0.8);
        }

        private static WorldDocument World(string on, out double z)
        {
            var w = new WorldDocument();
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            z = on == "floor" ? 0 : 0.05;
            if (on == "slab") w.AddBody("box", 0.5, 0.2, 0.05, new WorldPose(), "ÇELİK").IsStatic = true;
            if (on == "stands")
                foreach (double x in new[] { -0.13, 0.13 }) w.AddBody("box", 0.02, 0.08, 0.05, new WorldPose { X = x }, "ÇELİK").IsStatic = true;
            return w;
        }

        private void Check(WorldDocument w, bool breaks, double until)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            while (p.Scene.Time < until) p.Advance(p.Step, null);
            _out.WriteLine(p.Breaks.Count == 0 ? "whole" : $"{p.Breaks.Count} breaks, the first at {p.Breaks[0].Time * 1000:F0} ms with {p.Breaks[0].Stress / 1e6:F0} MPa");
            Assert.Equal(breaks, p.Breaks.Any());
        }
    }
}
