using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using Xunit;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[render] The replay's colour modes read the recorded physics: which modes a run has, each one's range and value.</summary>
    public class RenderColourModesTests
    {
        private static AnalysisResult Recorded()
        {
            var r = new AnalysisResult();
            var s = r.Channels;
            var stress = s.Get("flexs/ruler/0", "ruler · parça 0 gerilmesi", "MPa", "Sahne/Gerilme (oynatma)");
            var tip = s.Get("flexs/ruler/1", "ruler · parça 1 gerilmesi", "MPa", "Sahne/Gerilme (oynatma)");
            var temp = s.Get("pose/block/temp", "block · sıcaklık", "°C", "Isı/Parça sıcaklıkları");
            var water = s.Get("liquid/glass/temp", "glass · sıvı sıcaklığı", "°C", "Sıvılar/glass");
            double[] times = { 0, 0.5, 1.0 };
            for (int i = 0; i < times.Length; i++)
            {
                s.BeginSample(times[i]);
                s.Set(stress, 10 * i);
                s.Set(tip, i);
                s.Set(temp, 20 + 5 * i);
                s.Set(water, 99 - i);
            }

            return r;
        }

        [Fact]
        public void ARunsModesAndRangesComeFromItsRecording()
        {
            var r = Recorded();
            Assert.Equal(new[] { RenderColourMode.None, RenderColourMode.Stress, RenderColourMode.Temperature }, RenderColourModes.Available(r));

            var stress = RenderColourModes.ScaleFor(RenderColourMode.Stress, r);
            Assert.Equal(0, stress.Low);
            Assert.Equal(20, stress.High);
            Assert.Equal("MPa", stress.Unit);
            var heat = RenderColourModes.ScaleFor(RenderColourMode.Temperature, r);
            Assert.Equal(20, heat.Low);
            Assert.Equal(99, heat.High);

            // the value at a time is the last sample at or before it
            Assert.Equal(10, RenderColourModes.PieceStress(r, "ruler", 0, 0.7));
            Assert.Equal(97, RenderColourModes.Temperature(r, "glass", 1.0));
            Assert.Equal(25, RenderColourModes.Temperature(r, "block", 0.5));
            Assert.Null(RenderColourModes.PieceStress(r, "ruler", 5, 0.5));

            // where values fall, and round ticks over the range
            Assert.Equal(0, stress.Fraction(-3));
            Assert.Equal(0.5, stress.Fraction(10));
            Assert.Equal(1, stress.Fraction(25));
            var ticks = stress.Ticks(4, CultureInfo.InvariantCulture);
            Assert.Equal(new[] { 0.0, 5, 10, 15, 20 }, ticks.Select(t => t.Value));
            Assert.Equal("15", ticks[3].Text);
        }

        [Fact]
        public void ALiquidsSpeedIsItsParticlesMoveBetweenFrames()
        {
            var l = new LiquidTrack();
            l.Add(0, new float[] { 0, 0, 0, 1, 0, 0 });
            l.Add(0.1, new float[] { 0.1f, 0, 0, 1, 0, 0.2f });
            var v = RenderColourModes.LiquidSpeeds(l, 1)!;
            Assert.Equal(1.0, v[0], 3);   // 0.1 m in 0.1 s
            Assert.Equal(2.0, v[1], 2);   // 0.2 m in 0.1 s (quantised to its frame's box)
            Assert.Null(RenderColourModes.LiquidSpeeds(l, 0));
        }
    }
}
