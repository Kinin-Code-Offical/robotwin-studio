using System;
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
    /// [burst] A vessel whose wall gives way empties through the tear, not through its nozzle: the water rocket's 2 L bottle
    /// pumped to 10 bar (its wall holds 9.2) bursts on its pad. The tear, in its side, vents across the axis and kicks the
    /// bottle sideways (it hops 3 cm and falls over); its nozzle, still held by the launcher, lets nothing out, so the bottle
    /// does not fly (at 4 bar it is 2.4 m up in 0.6 s on 300 N). The burst was taken for a nozzle grown to 30 % of the bore and pointing the nozzle's way: the bottle
    /// left the pad on 6.5 kN, 1285 times its weight.
    /// </summary>
    public class BurstVesselTests
    {
        private readonly ITestOutputHelper _out;

        public BurstVesselTests(ITestOutputHelper output) => _out = output;

        private static readonly PartLibrary Lib = PartLibrary.Default;

        private static (double Peak, double Height, bool Burst, bool LiftOff, string Events) Fly(double gaugeBar, double seconds)
        {
            var w = WorldExamples.WaterRocket(Lib, 0.6, gaugeBar);
            var bottle = w.Objects.First(o => o.Name.Contains("PET"));
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
            double z0 = p.PoseOf(bottle.Id)!.Value.Position.Z, peak = 0, top = z0;
            var events = new System.Text.StringBuilder();
            bool liftOff = false;
            for (int i = 0; i < (int)(seconds * 1000); i++)
            {
                p.Advance(1e-3, null);
                var g = p.GasOf(bottle.Id)!;
                peak = Math.Max(peak, g.Thrust);
                top = Math.Max(top, p.PoseOf(bottle.Id)!.Value.Position.Z);
                foreach (var e in p.DrainEvents())
                {
                    events.Append($" [{e.Time:0.000}] {e.Message}");
                    liftOff |= e.Message.Contains("rampadan kalktı");
                }
            }

            return (peak, top - z0, p.GasOf(bottle.Id)!.Burst, liftOff, events.ToString());
        }

        [Fact]
        public void ABottleThatBurstsOnItsPadVentsThroughTheTearAndDoesNotFly()
        {
            var normal = Fly(4, 0.6);
            var burst = Fly(10, 0.6);
            _out.WriteLine($"4 bar: peak thrust {normal.Peak:F0} N, {normal.Height:F2} m up in 0.6 s, lift-off {normal.LiftOff}");
            _out.WriteLine($"10 bar: burst {burst.Burst}, peak thrust along the axis {burst.Peak:F0} N, {burst.Height:F3} m up in 0.6 s, lift-off {burst.LiftOff}");
            _out.WriteLine("events:" + burst.Events);
            Assert.True(normal.LiftOff && normal.Height > 1.5, "at 4 bar it flies");
            Assert.True(burst.Burst, "10 bar bursts a wall that holds 9.2");
            Assert.False(burst.LiftOff, "a burst bottle does not take off");
            Assert.True(burst.Peak < 2.5 * normal.Peak, "through its nozzle no more than its size lets out at the burst pressure");
            Assert.True(burst.Height < 0.5, "it does not fly");
        }
    }
}
