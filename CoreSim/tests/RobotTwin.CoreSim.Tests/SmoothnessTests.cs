using System.Linq;
using RobotTwin.CoreSim.Analysis;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[akicilik-olcum] What a run's frames say about it: a steady run, one that stands still and jumps, one that answers late.</summary>
    public class SmoothnessTests
    {
        [Fact]
        public void ASteadyRunIsSmooth()
        {
            var s = new Smoothness();
            for (int i = 0; i <= 600; i++) s.Frame(i / 60.0, 1 + i / 60.0, 1 + i / 60.0 + 0.004);
            var r = s.Read();
            Assert.Equal(600, r.Frames);
            Assert.Equal(1000 / 60.0, r.MeanMs, 6);
            Assert.Equal(1, r.RealTime, 9);
            Assert.Equal(0, r.Unevenness, 9);
            Assert.Equal(0, r.StillShare);
            Assert.Equal(0, r.HitchesPerMinute);
            Assert.Equal(4, r.BehindMs, 6);
        }

        /// <summary>The same 60 frames a second, one in ten standing still and the next making up for it: the mean hides it, the rest tell.</summary>
        [Fact]
        public void AFrameThatStandsStillShows()
        {
            var s = new Smoothness();
            for (int i = 0; i <= 600; i++) s.Frame(i / 60.0, (i % 10 == 5 ? i - 1 : i) / 60.0, i / 60.0);
            var r = s.Read();
            Assert.Equal(1, r.RealTime, 9);
            Assert.Equal(0.1, r.StillShare, 9);
            Assert.Equal(1000 / 60.0, r.JumpMs, 6);
            Assert.Equal(System.Math.Sqrt(0.2), r.Unevenness, 6);   // one step short and one long in ten
        }

        /// <summary>One frame in a hundred of 100 ms among 10 ms ones: the slowest hundredth is that one, ten times the rest.</summary>
        [Fact]
        public void TheSlowestHundredthIsToldApart()
        {
            var s = new Smoothness();
            double wall = 0;
            s.Frame(wall);
            for (int i = 1; i <= 1000; i++) s.Frame(wall += i % 100 == 0 ? 0.1 : 0.01);
            var r = s.Read();
            Assert.Equal(10.9, r.MeanMs, 6);
            Assert.Equal(100, r.Slowest1Ms, 6);
            Assert.Equal(100, r.Slowest01Ms, 6);
            Assert.Equal(10 * 60 / wall, r.HitchesPerMinute, 6);
            Assert.True(double.IsNaN(r.RealTime));   // no run was drawn
        }

        [Fact]
        public void AControlsDelayIsItsMiddleAndItsWorst()
        {
            var s = new Smoothness();
            foreach (double d in new[] { 0.010, 0.012, 0.011, 0.4 }) s.Control(d);
            s.Published(0.004);
            s.Published(0.006);
            s.Frame(0, 0, 0);
            s.Frame(0.01, 0.01, 0.01);
            var r = s.Read();
            Assert.Equal(11.5, r.ControlMs, 6);
            Assert.Equal(400, r.ControlWorstMs, 6);
            Assert.Equal(5, r.PublishedMs, 6);
            Assert.Equal(3, s.ToCsv().Split('\n').Count(l => l.Length > 0));
        }
    }
}
