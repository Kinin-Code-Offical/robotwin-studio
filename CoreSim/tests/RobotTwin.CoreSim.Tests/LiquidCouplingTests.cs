using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-baglasim] The liquid's push on a body acts in the step it is made in. Stepped after the bodies, it acted a step
    /// late: the steam template's 900 °C steel stone, landing on the floor of its glass under the water, was pushed by the
    /// water it squeezed against the floor while it was already springing back, and left the floor at 0.59 m/s at a
    /// 0.125 ms substep (off the dry glass it bounces at 0.47 m/s; at 0.5 ms the water damped it to 0.09 m/s). A film of
    /// water under a landing block damps it; it does not throw it back. Thinner than a particle, the film is the squeeze
    /// film's ([f-sikisma-filmi]): the stone settles, leaving the floor at 0.04 m/s at most (a fourteenth of the dry).
    /// </summary>
    public class LiquidCouplingTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidCouplingTests(ITestOutputHelper output) => _out = output;

        /// <summary>The fastest the stone rises after it first reaches the floor of its glass (m/s), at <paramref name="substep"/>.</summary>
        private static double Rebound(double substep, bool water)
        {
            var w = WorldExamples.SteamLid(PartLibrary.Default);
            if (!water) w.Objects.RemoveAll(o => WorldPhysics.IsLiquid(o));
            var stone = w.Objects.First(o => o.Name.StartsWith("Kızgın", StringComparison.Ordinal));
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.MaxSubstep = substep;
            var body = p.Scene.Bodies.First(b => b.Tag == stone);
            bool landed = false;
            double fastest = 0;
            for (int i = 0; i < 400; i++)
            {
                p.Advance(1e-3, null);
                if (body.Position.Z < 0.0285) landed = true;   // the 20 mm stone's centre 0.5 mm over the floor at 18 mm
                if (landed) fastest = Math.Max(fastest, body.Velocity.Z);
            }

            return fastest;
        }

        [Fact]
        public void AStoneLandingUnderWaterIsDampedNotThrownBack()
        {
            double dry = Rebound(5e-4, false), coarse = Rebound(5e-4, true), fine = Rebound(1.25e-4, true);
            _out.WriteLine($"the stone's fastest rise off the floor: dry {dry:F3} m/s; under water at a 0.5 ms substep {coarse:F3} m/s, at 0.125 ms {fine:F3} m/s");
            ValidationRecord.Cells("vap.stone", ValidationRecord.Cell.Of("kurunun onda birinden az", "under a tenth of the dry"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} m/s (kuru {2})", "{0} / {1} m/s (dry {2})", ValidationRecord.Num(coarse, "0.000"), ValidationRecord.Num(fine, "0.000"), ValidationRecord.Num(dry, "0.000")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(dry > 0.3, "off the dry glass it bounces");
            Assert.True(coarse < 0.1 * dry, "the water's film takes the landing");
            Assert.True(fine < 0.1 * dry, "at a finer substep too: the water does not throw it back");
        }
    }
}
