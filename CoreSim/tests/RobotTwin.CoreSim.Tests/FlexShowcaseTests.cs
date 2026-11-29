using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[flex] The flexible bodies template: each body does what its own test says it does.</summary>
    public class FlexShowcaseTests
    {
        private readonly ITestOutputHelper _out;

        public FlexShowcaseTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// [flex] The ruler bends under its tip weight (its own weight 4.7 mm and 20 g at its tip about 9 more), the plate's
        /// loaded corner drops, the arch stands, and the hot bimetal strip is curled down toward its Invar.
        /// </summary>
        [Fact]
        public void TheFlexibleBodiesTemplateBendsTwistsAndCurls()
        {
            var w = WorldExamples.FlexShowcase(PartLibrary.Default);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            WorldObject Named(string start) => w.Objects.First(o => o.Name.StartsWith(start, StringComparison.Ordinal));
            var ruler = Named("Çelik cetvel");
            var plate = Named("Alüminyum plaka");
            var arch = Named("Çelik kemer");
            var bimetal = Named("Bimetal şerit");
            double Drop(WorldObject o) => o.Pose.Z + o.SizeZ / 2 - p.FlexTip(o.Id)!.Value.Z;
            double rulerDrop = 0, plateDrop = 0, bimetalDrop = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 2000; i++)
            {
                p.Advance(1e-3, null);
                if (i < 1500) continue;
                // the last half second's mean (the ruler with its tip weight still swings, ~4 Hz)
                rulerDrop += Drop(ruler) / 500;
                plateDrop += Drop(plate) / 500;
                bimetalDrop += Drop(bimetal) / 500;
            }

            _out.WriteLine($"2 s took {clock.Elapsed.TotalSeconds:F1} s");
            var archTip = p.FlexTip(arch.Id)!.Value;
            _out.WriteLine($"2 s: ruler tip down {rulerDrop * 1000:F2} mm, plate {plateDrop * 1000:F2} mm, bimetal {bimetalDrop * 1000:F2} mm at {p.TemperatureOf(bimetal.Id):F1} °C; arch tip at z {archTip.Z * 1000:F1} mm");
            Assert.InRange(rulerDrop, 0.008, 0.020);
            Assert.True(plateDrop > 0.001, "the plate's loaded corner drops");
            Assert.True(bimetalDrop > 0.008, "the hot bimetal strip is curled toward its Invar");
            Assert.True(archTip.Z > 0.012 + 0.08, "the arch stands");
        }
    }
}
