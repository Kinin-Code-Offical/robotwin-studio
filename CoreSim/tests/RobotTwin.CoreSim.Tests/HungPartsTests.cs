using System;
using System.Globalization;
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
    /// [kart-isi] What hangs on wires from a design's board warms its own body in a world, as it does on the bench, and gives the board none
    /// of its heat. All of it warmed the board; of several motors, cells or Peltier modules the first one's alone, and the others' was in no book.
    /// </summary>
    public class HungPartsTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public HungPartsTests(ITestOutputHelper output) => _out = output;

        /// <summary>So many of a part side by side on a supply.</summary>
        private static Schematic Circuit(string preset, int count, double volts)
        {
            var pins = Lib.Get(Lib.FindPreset(preset)!.PartId)!.Pins.Select(p => p.Name).ToList();
            string plus = pins.Contains("+") ? "+" : "A", minus = pins.Contains("-") ? "-" : "B";
            string nets = string.Join(" ", pins.Select(p => p == plus ? "P" : p == minus ? "GND" : "-"));
            return SpiceExportTests.Circuit("x", Enumerable.Repeat((preset, "", nets), count)
                .Append(("psu-12v", "rs=0.2;voltage=" + volts.ToString(CultureInfo.InvariantCulture), "P GND")).ToArray());
        }

        private static WorldRunner OnABoard(Schematic sch)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            w.Designs.Add(new WorldDesign { Id = "d1", Name = "Board", Package = new Formats.ProjectPackage { Schematic = sch } });
            w.Objects.Add(new WorldObject { Id = "O1", Name = "Board", Kind = WorldObjectKind.Board, DesignId = "d1", IsStatic = true, Pose = new WorldPose { Z = 0.3 } });
            return new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
        }

        private static CircuitRunner OnTheBench(Schematic sch) => new CircuitRunner(sch, null, new RunnerOptions { Clock = 0, Firmware = false }, 25);

        private static double Hottest(CompiledCircuit compiled, string part) => compiled.DevicesOf(part).Max(d => ThermalState.Of(d)?.TemperatureC ?? 25);

        /// <summary>Each of two is as warm as on the bench, and the heat of both is in the books.</summary>
        [Theory]
        [InlineData("motor-tt", 9)]
        [InlineData("motor-n20", 6)]
        [InlineData("bat-aa", 2.5)]
        [InlineData("bat-18650", 4.3)]
        [InlineData("tec1-12703", 6)]
        [InlineData("heater-pad-12v-10w", 12)]
        public void EachOfTwoWarmsItselfAsOnTheBench(string preset, double volts)
        {
            var sch = Circuit(preset, 2, volts);
            using var bench = OnTheBench(sch);
            using var world = OnABoard(sch);
            world.Physics!.Energy.Reset();
            world.Physics.EnergyBalance();
            for (int i = 0; i < 40; i++)
            {
                bench.Step(0.5);
                world.Step(0.5);
            }

            foreach (var part in sch.Parts.Take(2))
            {
                double here = Hottest(bench.Compiled!, part.RefDes) - 25, there = Hottest(world.Compiled!, "O1/" + part.RefDes) - 25;
                _out.WriteLine(FormattableString.Invariant($"{preset} {part.RefDes}: {here:0.00} K on the bench, {there:0.00} K on the board"));
                Assert.InRange(there, 0.95 * here - 0.1, 1.05 * here + 0.1);
            }

            foreach (var l in world.Physics.EnergyBalance().Where(l => l.Account is EnergyAccount.Electrical or EnergyAccount.Thermal))
            {
                Assert.True(l.In > 1, $"{l.Account} {l.In} J");
                Assert.True(Math.Abs(l.Unaccounted) < 2e-3 * l.In, $"{l.Account}: {l.Unaccounted} of {l.In} J");
            }

            Assert.InRange(world.Physics.TemperatureOf("O1"), 24.9, 25.1);
            var listed = world.Physics.PartTemperatures("O1").Select(p => p.Label).ToList();
            foreach (var part in sch.Parts.Take(2)) Assert.Contains(part.RefDes, listed);
        }

        /// <summary>A button cell across 12 V catches fire in both places: on a board it had the board's 30 g to warm, and stayed at 41 °C.</summary>
        [Fact]
        public void ACellBurnsOnABoardAsOnTheBench()
        {
            var sch = Circuit("bat-cr2032", 1, 12);
            string cell = sch.Parts[0].RefDes;
            using var bench = OnTheBench(sch);
            using var world = OnABoard(sch);
            for (int i = 0; i < 60; i++)
            {
                bench.Step(0.5);
                world.Step(0.5);
            }

            var here = bench.Compiled!.DevicesOf(cell).Single(d => d is Analog.Devices.Battery);
            var there = world.Compiled!.DevicesOf("O1/" + cell).Single(d => d is Analog.Devices.Battery);
            Assert.True(here.IsFailed && there.IsFailed);
            Assert.Equal(here.FailureCode, there.FailureCode);
        }

        /// <summary>What is soldered to the board warms it still.</summary>
        [Fact]
        public void ASolderedResistorWarmsItsBoard()
        {
            using var world = OnABoard(Circuit("res-1R-1W", 2, 1));
            for (int i = 0; i < 40; i++) world.Step(0.5);
            Assert.InRange(world.Physics!.TemperatureOf("O1"), 25.5, 28);
            Assert.Single(world.Physics.PartTemperatures("O1"));
        }
    }
}
