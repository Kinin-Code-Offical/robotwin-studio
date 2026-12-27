using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cizgi-ornek] The ready line follower with its own program: it took the first bend at 0.8 m/s, slid off the mat 2.3 s after its start and drove away for
    /// good. It holds the matte tape, may lose the faded and the glossy one (that is what the world shows), and then looks for it near the track.
    /// </summary>
    public class LineFollowerTests
    {
        private readonly ITestOutputHelper _out;

        public LineFollowerTests(ITestOutputHelper output) => _out = output;

        /// <summary>How far a place is from the oval's centre line (m).</summary>
        private static double Off(double x, double y)
        {
            const double half = 0.6, radius = 0.45;
            return Math.Abs(x) <= half ? Math.Abs(Math.Abs(y) - radius) : Math.Abs(Math.Sqrt((Math.Abs(x) - half) * (Math.Abs(x) - half) + y * y) - radius);
        }

        [Fact]
        public void TheReadyLineFollowerHoldsTheMatteTapeAndStaysByTheTrack()
        {
            var w = WorldCatalog.Build("line-follower", PartLibrary.Default)!;
            string bar = w.Objects.First(o => o.Name.StartsWith("Çizgi sensörü", StringComparison.Ordinal)).Id;
            var options = new RunnerOptions { Seed = 1 };
            options.FirmwareSearchPath.Add(AvrHeadlessBuildTests.FirmwareFolder());
            using var r = new WorldRunner(w, options);
            Assert.True(Assert.Single(r.Boards).Running, "its program did not load");
            double matte = 0, most = 0;
            bool faded = false;
            for (int i = 0; i < 800; i++)
            {
                r.Step(0.05);
                var p = r.Physics!.PoseOf(bar)!.Value.Position;
                double off = Off(p.X, p.Y);
                faded |= p.X < 0.62 && p.Y > 0.3;   // the bend behind it, the faded stretch before it
                if (!faded) matte = Math.Max(matte, off);
                most = Math.Max(most, off);
            }

            _out.WriteLine($"mat bantta en çok {matte * 1000:0} mm, 40 s içinde en çok {most * 1000:0} mm");
            Assert.True(faded, "it never came round the first bend");
            Assert.InRange(matte, 0, 0.025);
            Assert.InRange(most, 0, 0.9);
        }
    }
}
