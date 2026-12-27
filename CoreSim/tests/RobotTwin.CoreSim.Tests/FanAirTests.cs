using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fan-havasi] What a fan's blades give the air is no heat of its motor, in a bare circuit as in a world: outside a world all it drew was booked as heat
    /// (an 80 mm fan 1.80 W for the 0.53 W a world gives its body).
    /// </summary>
    public class FanAirTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public FanAirTests(ITestOutputHelper output) => _out = output;

        private static (double Air, double Heat, double Drawn, double Speed) Of(Fan fan) => (fan.AirPower, fan.Heat, fan.Voltage * fan.Current, fan.Speed / fan.RatedSpeed);

        [Theory]
        [InlineData("fan-4010-5v", 5)]
        [InlineData("fan-4010-12v", 12)]
        [InlineData("fan-8025-12v", 12)]
        [InlineData("fan-12025-12v", 12)]
        [InlineData("fan-8025-12v", 7)]
        public void TheAirTakesItsShareInACircuitAsInAWorld(string preset, double volts)
        {
            string v = volts.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var sch = SpiceExportTests.Circuit("fan", ("dc-source", $"voltage={v};rs=0.01", "SUP 0"), (preset, "", "SUP 0"), ("gnd", "", "0"));
            using var bench = new CircuitRunner(sch, null, new RunnerOptions { Library = Lib });
            for (int i = 0; i < 200; i++) bench.Step(0.05);
            var b = Of(bench.Compiled!.Circuit.Devices.OfType<Fan>().Single());

            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var supply = w.AddComponent(Lib, "psu-12v", new WorldPose { X = 0.5, Z = 0.02 });
            supply.Parameters["voltage"] = v;
            supply.IsStatic = true;
            var fan = w.AddComponent(Lib, preset, new WorldPose { Z = 0.5 });   // (off the floor: nothing in its jet)
            fan.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "+" }, new CableEnd { ObjectId = fan.Id, Pin = "+" }, 8);
            w.Connect(new CableEnd { ObjectId = supply.Id, Pin = "-" }, new CableEnd { ObjectId = fan.Id, Pin = "-" }, 8);
            using var world = new WorldRunner(w, new RunnerOptions { Library = Lib, Firmware = false });
            for (int i = 0; i < 200; i++) world.Step(0.05);
            var d = Of(world.Compiled!.Circuit.Devices.OfType<Fan>().Single());

            _out.WriteLine(FormattableString.Invariant($"{preset} at {volts} V: circuit {b.Drawn:0.000} W = {b.Air:0.000} air + {b.Heat:0.000} heat, world {d.Drawn:0.000} = {d.Air:0.000} + {d.Heat:0.000}; speed {b.Speed:0.000}/{d.Speed:0.000}"));
            Assert.InRange(b.Air / b.Drawn, 0.1, 0.8);
            Assert.InRange(b.Air / d.Air, 0.99, 1.01);
            Assert.InRange(b.Heat / d.Heat, 0.99, 1.01);
        }

        /// <summary>Its books close, on a steady supply and on a pulsed one: what it is given is its heat and the air's work.</summary>
        [Theory]
        [InlineData("dc-source", "voltage=12;rs=0.01")]
        [InlineData("siggen-square", "amplitude=6;offset=6;frequency=200")]
        public void WhatItIsGivenIsHeatAndAir(string source, string values)
        {
            var sch = SpiceExportTests.Circuit("fan", (source, values, "SUP 0"), ("fan-8025-12v", "", "SUP 0"), ("gnd", "", "0"));
            using var r = new CircuitRunner(sch, null, new RunnerOptions { Library = Lib });
            r.Step(6);
            r.RestartEnergy();
            r.Step(2);
            string part = r.Schematic.Parts.Single(p => p.PresetId == "fan-8025-12v").RefDes;
            var rows = r.CircuitEnergy();
            var mine = rows.Single(p => p.Part == part);
            double given = rows.Sum(p => p.Given), used = rows.Sum(p => p.Heat + (double.IsNaN(p.Work) ? 0 : p.Work));
            _out.WriteLine(FormattableString.Invariant($"{source}: given {given:0.0000} J, heat {mine.Heat:0.0000}, air {mine.Work:0.0000}"));
            Assert.True(mine.Work > 0.1 * given, "no work on the air");
            Assert.InRange(used / given, 0.98, 1.02);
        }
    }
}
