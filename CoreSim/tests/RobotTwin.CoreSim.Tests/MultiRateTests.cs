using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cok-oranli] Islands at their own substeps (Mechanics/PhysicsScene.MultiRate.cs): the flexible bodies' template run
    /// with them and without, its bodies where they end up and the time it took; with them the same world twice is the
    /// same to the bit.
    /// </summary>
    [Collection("Alone")]
    public class MultiRateTests
    {
        private readonly ITestOutputHelper _out;

        public MultiRateTests(ITestOutputHelper output) => _out = output;

        private (Dictionary<string, Vec3> Where, double Seconds, int Factor, int Fine) Run(bool multiRate, double seconds)
        {
            bool was = WorldPhysics.MultiRateDefault;
            WorldPhysics.MultiRateDefault = multiRate;
            try
            {
                var w = WorldCatalog.Build("esnek-govdeler", PartLibrary.Default)!;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                var clock = Stopwatch.StartNew();
                int factor = 1, fine = 0;
                for (double t = 0; t < seconds - 1e-9; t += 0.05)
                {
                    r.Step(0.05);
                    factor = Math.Max(factor, r.Physics!.Scene.MultiRateFactor);
                    fine = Math.Max(fine, r.Physics.Scene.MultiRateFineBodies);
                }

                var where = new Dictionary<string, Vec3>();
                foreach (var o in w.Objects)
                    if (r.TryGetBody(o.Id, out var s)) where[o.Id] = s.Position;
                return (where, clock.Elapsed.TotalSeconds, factor, fine);
            }
            finally
            {
                WorldPhysics.MultiRateDefault = was;
            }
        }

        [Fact]
        public void TheFlexibleBodiesTemplateRunsFasterAtItsIslandsRatesAndEndsWhereItDid()
        {
            var one = Run(false, 2);
            var multi = Run(true, 2);
            var again = Run(true, 2);
            double worst = 0;
            string worstId = "";
            foreach (var kv in one.Where)
            {
                double d = (multi.Where[kv.Key] - kv.Value).Length;
                if (d > worst)
                {
                    worst = d;
                    worstId = kv.Key;
                }
            }

            _out.WriteLine($"2 s of the flexible bodies: one rate {one.Seconds:F2} s, its islands' rates {multi.Seconds:F2} s ({multi.Fine} bodies on the fine substep, {multi.Factor} of them a coarse one); farthest apart {worst * 1000:F2} mm ({worstId})");
            Assert.True(multi.Factor > 1, "the flexible bodies' islands took the fine substep alone");
            foreach (var kv in multi.Where) Assert.Equal(kv.Value, again.Where[kv.Key]);   // the same world twice: the same to the bit
            Assert.True(worst < 0.005, "the bodies end within 5 mm of where one rate leaves them");
            Assert.True(multi.Seconds < one.Seconds, "it is faster");
        }
    }
}
