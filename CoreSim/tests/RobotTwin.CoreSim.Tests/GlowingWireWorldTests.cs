using System;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tel-isinma] The glowing-wire world: in one loop at 6 A the thick lead stays cool while the thin one burns its
    /// insulation off, glows and melts through, and an arc flashes across the break.
    /// </summary>
    public class GlowingWireWorldTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public GlowingWireWorldTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheThinLeadGlowsMeltsAndArcsWhileTheThickOneStaysCool()
        {
            var w = WorldCatalog.Build("kizaran-tel", Lib)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var wires = r.Circuit!.CableDevices.Values.OfType<HeatedWire>().OrderBy(c => c.Diameter).ToList();
            HeatedWire thin = wires[0], thick = wires[1];
            double glowAt = double.NaN, meltAt = double.NaN, hottest = 0;
            bool arced = false;
            var codes = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 1500 && double.IsNaN(meltAt); i++)
            {
                r.Step(0.01);
                codes.AddRange(r.DrainEvents().Select(e => e.Code));
                hottest = Math.Max(hottest, thin.TemperatureC);
                if (double.IsNaN(glowAt) && Incandescence.Glow(thin.TemperatureC).Strength > 0) glowAt = r.Time;
                arced |= thin.Arcing;
                if (thin.IsFailed) meltAt = r.Time;
            }

            for (int i = 0; i < 20; i++)
            {
                r.Step(0.001);
                arced |= thin.Arcing;
                codes.AddRange(r.DrainEvents().Select(e => e.Code));
            }

            _out.WriteLine($"thin glows at {glowAt:F2} s, melts at {meltAt:F2} s; thick at {thick.TemperatureC:F0} °C; events {string.Join(", ", codes.Distinct())}");
            Assert.False(double.IsNaN(glowAt), "the thin lead glows");
            Assert.False(double.IsNaN(meltAt), "and melts through");
            Assert.True(meltAt > glowAt);
            Assert.Contains(EventCodes.InsulationBurnt, codes);
            Assert.Contains(EventCodes.ArcStruck, codes);
            Assert.InRange(thick.TemperatureC, 15, 60);
        }
    }
}
