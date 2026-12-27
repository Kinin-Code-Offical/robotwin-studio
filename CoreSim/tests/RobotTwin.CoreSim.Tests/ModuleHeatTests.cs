using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [modul-isi] A module's board holds the heat of its parts and sheds it from its faces: a line sensor taking 0.14 W read 75 °C in a world, all of it
    /// through one resistor's 340 K/W. A small board of 0.14 W is ten kelvin or so over its room.
    /// </summary>
    public class ModuleHeatTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public ModuleHeatTests(ITestOutputHelper output) => _out = output;

        private static (WorldRunner Runner, string Id) World(string preset)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var supply = w.AddComponent(Lib, "psu-5v", new WorldPose { X = 0.5, Z = 0.02 });
            supply.IsStatic = true;
            var module = w.AddComponent(Lib, preset, new WorldPose { Z = 0.2 });
            module.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "+" }, new CableEnd { ObjectId = module.Id, Pin = "VCC" });
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "-" }, new CableEnd { ObjectId = module.Id, Pin = "GND" });
            return (new WorldRunner(w, new RunnerOptions { Firmware = false }), module.Id);
        }

        /// <summary>Its rise is its power over what its faces shed: 9 to 16 W/m²K, still air and radiation of a body so small and so little warm.</summary>
        [Theory]
        [InlineData("tcrt5000-module")]
        [InlineData("hc-05")]
        [InlineData("line-5ch-module")]
        [InlineData("oled-128x64")]
        public void AModuleIsAsWarmAsItsBoardsFacesLetIt(string preset)
        {
            var (r, id) = World(preset);
            using (r)
            {
                r.Step(0.5);
                r.RestartEnergy();
                for (int i = 0; i < 1800; i++) r.Step(0.5);
                double rise = r.Physics!.TemperatureOf(id) - 25;
                string part = r.Circuit!.ComponentRef(id)!;
                double watts = r.CircuitEnergy().Where(p => p.Part == part).Sum(p => p.Heat) / 900;
                var body = new ApproximateGeometry(r.World, Lib).GeometryOf(r.World.Objects.Single(o => o.Id == id));
                var s = body.HeatSize ?? body.Max - body.Min;
                double faces = 2 * (s.X * s.Y + s.Y * s.Z + s.Z * s.X), sheds = watts / rise / faces;
                _out.WriteLine(FormattableString.Invariant($"{preset}: {watts:0.000} W, {faces * 1e4:0.0} cm², {rise:0.0} K over the room: {sheds:0.0} W/m²K"));
                Assert.InRange(sheds, 9, 16);
            }
        }

        /// <summary>What it holds is its board's weight: four grams of 900 J/kgK, soon after it is switched on.</summary>
        [Fact]
        public void ItHoldsWhatItsBoardWeighs()
        {
            var (r, id) = World("tcrt5000-module");
            using (r)
            {
                r.Step(0.5);
                r.RestartEnergy();
                double from = r.Physics!.TemperatureOf(id);
                for (int i = 0; i < 20; i++) r.Step(0.5);
                double heat = r.CircuitEnergy().Where(p => p.Part == r.Circuit!.ComponentRef(id)!).Sum(p => p.Heat);
                double warmed = r.Physics.TemperatureOf(id) - from;
                _out.WriteLine(FormattableString.Invariant($"{heat:0.000} J warm it by {warmed:0.000} K"));
                Assert.InRange(heat / warmed, 0.95 * 0.004 * 900, 1.15 * 0.004 * 900);
            }
        }
    }
}
