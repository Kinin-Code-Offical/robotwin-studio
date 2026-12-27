using System;
using System.Globalization;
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
    /// [regulator-siniri] A regulator limits, and shuts down, where its own sheet says. Every one shut down at 150 °C, and those of the boards
    /// limited at the current they are only rated for. One on a board held what no chip does: into a short an Uno's went dark after 6 and 50 s for the
    /// 0.3 and 0.2 s of its package's curve.
    /// </summary>
    public class RegulatorLimitTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public RegulatorLimitTests(ITestOutputHelper output) => _out = output;

        private static (AnalogSimulator Sim, CompiledCircuit Compiled, Schematic Sch, LinearRegulator Reg) Loaded(string part, string input, double volts, string output, string regulator, double load)
        {
            var sch = new Schematic();
            var u = sch.AddPart(Lib, part, new GridPoint(0, 0));
            string ground = Lib.Get(u.PartId).Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal)).Name;
            var v = sch.AddPart(Lib, "dc-source", new GridPoint(60, 0));
            v.Parameters["voltage"] = volts.ToString(CultureInfo.InvariantCulture);
            v.Parameters["rs"] = "0.001";
            var r = sch.AddPart(Lib, "resistor", new GridPoint(30, 0));
            r.Parameters["resistance"] = load.ToString("R", CultureInfo.InvariantCulture);
            r.Parameters["power"] = "50";
            foreach (var (p, pin, net) in new[] { (u, input, "IN"), (u, output, "OUT"), (u, ground, "GND"), (v, "+", "IN"), (v, "-", "GND"), (r, "A", "OUT"), (r, "B", "GND") })
                ToleranceAndSourceTests.Tie(sch, p, pin, net);
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            var regs = compiled.DevicesOf(u.RefDes).OfType<LinearRegulator>().ToList();
            return (sim, compiled, sch, regs.Count == 1 ? regs[0] : regs.Single(d => d.Id.EndsWith(regulator, StringComparison.Ordinal)));
        }

        [Theory]
        [InlineData("arduino-uno", "VIN", 9, "5V", "REG5V", 1.5, 175, 0.32)]        // onsemi NCP1117
        [InlineData("arduino-uno", "5V", 5, "3V3", "REG3V3", 0.35, 170, 0.21)]      // TI LP2985
        [InlineData("esp32-devkit-v1", "VIN", 5, "3V3", "REG3V3", 1.1, 165, 1.7)]  // AMS1117
        [InlineData("stm32-nucleo-f401re", "5V", 5, "3V3", "U4", 0.8, 160, 12.4)]   // ST LD39050
        [InlineData("ams1117-3v3", "IN", 5, "OUT", "", 1.1, 165, 1.7)]
        [InlineData("mcp1700-3v3", "IN", 5, "OUT", "", 0.41, 140, 0)]
        [InlineData("ld1117v33", "IN", 5, "OUT", "", 0.95, 150, 0)]
        [InlineData("lm7805", "IN", 12, "OUT", "", 2.1, 150, 0)]                 // TI LM340
        public void AShortedOneLimitsAndShutsDownWhereItsSheetSays(string part, string input, double volts, string output, string regulator, double limit, double shutdown, double after)
        {
            var (sim, _, _, reg) = Loaded(part, input, volts, output, regulator, 0.01);
            for (int i = 0; i < 20; i++) sim.Step(1e-3);
            double current = reg.Current;
            while (!reg.InThermalShutdown && sim.Time < 60) sim.Step(1e-3);
            _out.WriteLine(FormattableString.Invariant($"{part} {output}: {current:0.000} A into a short, off after {sim.Time:0.00} s at {reg.Thermal!.TemperatureC:0.0} °C"));
            Assert.InRange(current, 0.98 * limit, 1.02 * limit);
            Assert.True(reg.InThermalShutdown);
            Assert.InRange(reg.Thermal.TemperatureC, shutdown, shutdown + 1.5);
            if (after > 0) Assert.InRange(sim.Time / after, 0.8, 1.25);   // what its package's curve gives for that power and rise
        }

        /// <summary>A watt's rise in each package, on its sheet's own copper, along the sheet's curve.</summary>
        [Theory]
        [InlineData("SOT223", 110, new[] { 0.61, 1.95, 6.2, 19.7, 50.3, 92.0 })]
        [InlineData("DPAK", 96, new[] { 0.99, 5.5, 19.2, 47.2, 70.2, 89.7 })]
        [InlineData("DFN3X3", 60, new[] { 0.40, 1.47, 4.9, 15.0, 32.2, 53.4 })]
        [InlineData("SOT23-5", 180, new[] { 5.0, 12.7, 43.0, 118.0, 170.0, 177.0 })]
        public void ItsPackageWarmsAsItsSheetsCurve(string package, double rth, double[] curve)
        {
            var chip = new LinearRegulator("U1", 1, 0, 2, 5) { ThermalResistance = rth, ChipPackage = package };
            var circuit = new AnalogCircuit();
            circuit.Node("a");
            circuit.Node("b");
            chip.Setup(circuit);
            Design.PartHeat.LayChip(chip);
            chip.Pack();
            double t = 0;
            for (int i = 0; i < curve.Length; i++)
            {
                double to = Math.Pow(10, i - 3);
                for (int k = 0; k < 200; k++) chip.Thermal!.Advance(1, (to - t) / 200, 0);
                t = to;
                _out.WriteLine(FormattableString.Invariant($"{package} {t} s: {chip.Thermal!.TemperatureC:0.00} K, sheet {curve[i]:0.00}"));
                Assert.InRange(chip.Thermal.TemperatureC / curve[i], 0.87, 1.13);
            }
        }

        /// <summary>Between what it is rated for and where it limits a board's regulator holds its voltage, and the diagnosis tells of the load.</summary>
        [Theory]
        [InlineData("arduino-uno", "VIN", 6.5, "5V", "REG5V", 5.0, 1.0)]
        [InlineData("arduino-uno", "5V", 5, "3V3", "REG3V3", 3.3, 0.15)]
        [InlineData("esp32-devkit-v1", "VIN", 5, "3V3", "REG3V3", 3.3, 0.8)]
        [InlineData("stm32-nucleo-f401re", "5V", 5, "3V3", "U4", 3.3, 0.5)]
        [InlineData("lm7805", "IN", 8, "OUT", "", 5.0, 1.5)]
        [InlineData("ams1117-3v3", "IN", 5, "OUT", "", 3.3, 0.8)]
        [InlineData("ld1117v33", "IN", 5, "OUT", "", 3.3, 0.8)]
        [InlineData("mcp1700-3v3", "IN", 5, "OUT", "", 3.3, 0.25)]
        public void ALoadOverItsRatingIsTold(string part, string input, double volts, string output, string regulator, double gives, double rated)
        {
            (bool Told, double Volts, double Amps) At(double share)
            {
                var (sim, compiled, sch, reg) = Loaded(part, input, volts, output, regulator, gives / (share * rated));
                var stress = new StressTracker();
                stress.Look(sim, 25);
                for (int i = 0; i < 1500; i++) sim.Step(1e-3);
                var found = CircuitDiagnostics.Analyze(sch, Lib, compiled, sim, stress, 25);
                foreach (var d in found) _out.WriteLine($"  {d.Code}: {d.TitleEnglish} {d.DetailEnglish}");
                return (found.Any(d => d.Code == "OVER_RATING" && d.DetailEnglish.StartsWith("Output current", StringComparison.Ordinal) && d.Parts.Contains(sch.Parts[0].RefDes)), reg.Vout, reg.Current);
            }

            var (quiet, _, less) = At(0.5);
            var (told, held, more) = At(1.1);
            _out.WriteLine(FormattableString.Invariant($"{part} {output}: {less:0.000} A told {quiet}; {more:0.000} A at {held:0.00} V told {told}"));
            Assert.False(quiet);
            Assert.True(told);
            Assert.InRange(held, 0.95 * gives, 1.05 * gives);
        }

        /// <summary>
        /// A short takes as long to be shut off on the bench, on a design's board and standing in a world, and the world's books hold what the
        /// package does.
        /// </summary>
        [Theory]
        [InlineData("arduino-uno", "5V", 5, "3V3", "REG3V3")]
        [InlineData("esp32-devkit-v1", "VIN", 5, "3V3", "REG3V3")]
        [InlineData("ams1117-3v3", "IN", 5, "OUT", "")]
        [InlineData("lm7805", "IN", 12, "OUT", "")]
        public void AShortIsShutOffAsSoonInAWorld(string part, string input, double volts, string output, string regulator)
        {
            var def = Lib.Get(Lib.FindPreset(part)?.PartId ?? part)!;
            string ground = def.Pins.First(p => p.Name.StartsWith("GND", StringComparison.Ordinal)).Name;
            var nets = string.Join(" ", def.Pins.Select(p => p.Name == input ? "IN" : p.Name == output || p.Name == ground ? "GND" : "-"));
            var sch = SpiceExportTests.Circuit("x", (part, "", nets), ("psu-12v", "rs=0.001;voltage=" + volts.ToString(CultureInfo.InvariantCulture), "IN GND"));
            var options = new RunnerOptions { Clock = 0, Firmware = false, AmbientC = 25 };

            var onBoard = new WorldDocument { Environment = { AmbientC = 25 } };
            onBoard.Designs.Add(new WorldDesign { Id = "d1", Name = "Board", Package = new Formats.ProjectPackage { Schematic = sch } });
            onBoard.Objects.Add(new WorldObject { Id = "O1", Name = "Board", Kind = WorldObjectKind.Board, DesignId = "d1", IsStatic = true, Pose = new WorldPose { Z = 0.3 } });

            var alone = new WorldDocument { Environment = { AmbientC = 25 } };
            var u = alone.AddComponent(Lib, part, new WorldPose { Z = 0.3 });
            var psu = alone.AddComponent(Lib, "psu-12v", new WorldPose { X = 0.4, Z = 0.3 });
            u.IsStatic = psu.IsStatic = true;
            psu.Parameters["voltage"] = volts.ToString(CultureInfo.InvariantCulture);
            psu.Parameters["rs"] = "0.001";
            foreach (var (a, pin, b, to) in new[] { (psu, "+", u, input), (psu, "-", u, ground), (u, output, u, ground) })
                alone.Connect(new CableEnd { ObjectId = a.Id, Pin = pin }, new CableEnd { ObjectId = b.Id, Pin = to }, 8);

            double Off(SimRunner r, string reference)
            {
                using (r)
                {
                    var reg = r.Compiled!.DevicesOf(reference).OfType<LinearRegulator>().Single(d => d.Id.EndsWith(regulator, StringComparison.Ordinal));
                    var world = (r as WorldRunner)?.Physics;
                    world?.Energy.Reset();
                    world?.EnergyBalance();
                    while (!reg.InThermalShutdown && r.Time < 30) r.Step(0.01);
                    double after = r.Time;
                    while (r.Time < after + 5) r.Step(0.05);
                    _out.WriteLine(FormattableString.Invariant($"{part} {r.GetType().Name} {reference}: off after {after:0.00} s"));
                    if (world != null)
                        foreach (var l in world.EnergyBalance().Where(l => l.Account is EnergyAccount.Electrical or EnergyAccount.Thermal))
                        {
                            _out.WriteLine(FormattableString.Invariant($"  {l.Account}: in {l.In:0.000} J, out {l.Out:0.000} J, unaccounted {l.Unaccounted:0.000} J"));
                            Assert.InRange(l.Unaccounted, -0.02 * l.In - 1e-3, 0.02 * l.In + 1e-3);
                        }

                    return after;
                }
            }

            double bench = Off(new CircuitRunner(sch, null, options, 25), sch.Parts[0].RefDes);
            double board = Off(new WorldRunner(onBoard, options), "O1/" + sch.Parts[0].RefDes);
            var standing = new WorldRunner(alone, options);
            double stands = Off(standing, standing.Circuit!.ComponentRef(u.Id)!);
            Assert.InRange(board, 0.85 * bench - 0.02, 1.15 * bench + 0.02);
            Assert.InRange(stands, 0.85 * bench - 0.02, 1.15 * bench + 0.02);
        }
    }
}
