using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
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
    /// [devre-enerjisi] circuit.energy: where a circuit's energy goes, part by part, judged by closed forms and by the books
    /// closing in a circuit, a vehicle and a world.
    /// </summary>
    public class CircuitEnergyTests
    {
        private readonly ITestOutputHelper _out;

        public CircuitEnergyTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, string p = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p.Replace('\'', '"') + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Part(JsonNode energy, string of) => energy["parts"]!.AsArray().Single(x => (string)x!["ref"]! == of)!;

        private static double N(JsonNode? n) => (double)n!;

        private static ApiSession Circuit(string ops)
        {
            var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[" + ops + "]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            return s;
        }

        private const string Ground = "{'op':'add_part','part':'ground','ref':'G1'},";

        [Fact]
        public void ACellsEnergyIsSharedByItsOwnResistanceAndTheLoad()
        {
            using var s = Circuit(Ground + "{'op':'add_part','part':'bat-9v','ref':'BT1'},{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':100,'power':5}},"
                + "{'op':'connect','a':'BT1.+','b':'R1.A'},{'op':'connect','a':'R1.B','b':'G1.GND'},{'op':'connect','a':'BT1.-','b':'G1.GND'}");
            for (int i = 0; i < 20; i++) Ok(s, "sim.step", "{'dt':0.1,'steps':1}");
            var e = Ok(s, "circuit.energy");
            var cell = (Battery)s.Runner!.Compiled!.DevicesOf("BT1").Single(d => d is Battery);
            var load = Part(e, "R1");
            double volts = cell.Voltage, seconds = N(e["seconds"]);
            _out.WriteLine(e.ToJsonString());
            Assert.Equal(2, seconds, 6);
            Assert.InRange(N(load["heat_j"]) / (volts * volts / 100 * seconds), 0.99, 1.01);   // V²/R over the two seconds
            Assert.InRange(N(load["average_w"]) * seconds / N(load["heat_j"]), 0.9999, 1.0001);
            double given = N(Part(e, "BT1")["given_j"]), own = N(Part(e, "BT1")["heat_j"]);
            Assert.InRange(own / given / (1 - volts / cell.OpenCircuitVoltage), 0.9, 1.1);
            Assert.InRange(Math.Abs(N(e["unaccounted_j"])) / given, 0, 1e-4);
            Assert.InRange(N(load["share"]) + own / given, 0.999, 1.001);

            // what is left at that pace: the charge's energy over the mean power it gave
            double hours = N(Part(e, "BT1")["left_hours"]);
            Assert.InRange(hours * 3600 * given / seconds / cell.EnergyLeft, 0.999, 1.001);
            Assert.Null(load["left_hours"]);
            Assert.True(cell.EnergyLeft > 1e4 && cell.EnergyLeft < 3e4, cell.EnergyLeft + " J in a 9 V block");   // half an ampere hour
        }

        /// <summary>Half of what fills a capacitor through a resistor heats it, however large it is: C·V² given, half of it held.</summary>
        [Theory]
        [InlineData(100)]
        [InlineData(2000)]
        public void HalfOfWhatFillsACapacitorIsHeat(double ohms)
        {
            double tau = ohms * 1e-4;
            var c = new AnalogCircuit();
            int top = c.Node("t"), mid = c.Node("m");
            var source = c.Add(new VoltageSource("V", top, AnalogCircuit.Ground, new DcWaveform(12)));
            var load = c.Add(new Resistor("R", top, mid, ohms) { PowerRating = 100 });
            var cap = c.Add(new Capacitor("C", mid, AnalogCircuit.Ground, 1e-4));
            var sim = new AnalogSimulator(c);
            sim.Initialize(InitialState.Zero);
            var books = new CircuitBooks();
            books.Follow(sim);
            sim.Step(20 * tau);
            var all = books.All().ToDictionary(x => x.Device.Id);
            double whole = 1e-4 * 144;
            _out.WriteLine(string.Join("\n", all.Values.Select(x => $"{x.Device.Id} {x.Given / whole:F4} {x.Heat / whole:F4} {x.Held / whole:F4}")));
            Assert.InRange(all["V"].Given / whole, 0.98, 1.02);
            Assert.InRange(all["R"].Heat / whole, 0.49, 0.51);
            Assert.InRange(all["C"].Held / whole, 0.499, 0.501);
            Assert.Equal(12, cap.Voltage, 3);
            Assert.True(source.Current < 1e-6 && load.Resistance > 0);
        }

        /// <summary>
        /// [darbe-isi] A resistor that fills a capacitor from a square wave: its heat in the periodic state is
        /// V²·R·C/(1 + e^(−T/2τ))²·(1 − e^(−T/τ))/R per half period. Counted by the steps' ends it was a sixth short.
        /// </summary>
        [Fact]
        public void ThePulsesOfASquareWaveHeatAsMuchAsTheyShould()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'rc-filter','world':false}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':1}");
            Assert.True(N(Ok(s, "circuit.energy", "{'reset':true}")["seconds"]) > 0.049);
            Ok(s, "sim.step", "{'dt':0.05,'steps':4}");
            var e = Ok(s, "circuit.energy");
            double r = 1000, all = 1050, tau = all * 1e-6, period = 1 / 200.0;   // the generator has 50 Ω of its own
            double first = 5 / (1 + Math.Exp(-period / 2 / tau)) / all;
            double power = 2 * first * first * r * tau / 2 * (1 - Math.Exp(-period / tau)) / period;
            _out.WriteLine(N(Part(e, "R1")["average_w"]) + " of " + power);
            Assert.Equal(0.2, N(e["seconds"]), 6);
            Assert.InRange(N(Part(e, "R1")["average_w"]) / power, 0.98, 1.02);
            Assert.InRange(Math.Abs(N(e["unaccounted_j"])) / N(e["given_j"]), 0, 0.015);
        }

        /// <summary>A motor's work is what its load took at the shaft: torque × angle. Running free it does none; locked it turns all it takes into heat.</summary>
        [Theory]
        [InlineData(0.0, false)]
        [InlineData(0.02, false)]
        [InlineData(0.05, false)]
        [InlineData(0.0, true)]
        public void AMotorsWorkIsItsLoadsTorqueTimesItsTurn(double torque, bool locked)
        {
            var c = new AnalogCircuit();
            int top = c.Node("t");
            c.Add(new VoltageSource("V", top, AnalogCircuit.Ground, new DcWaveform(6)));
            var m = c.Add(new DcMotor("M", top, AnalogCircuit.Ground) { GearEfficiency = 0.7 });
            m.SetFromDatasheet(6, 200, 0.15, 1.2, 48);
            (m.LoadTorque, m.Jammed) = (torque, locked);
            var sim = new AnalogSimulator(c);
            sim.Initialize(InitialState.Zero);
            var books = new CircuitBooks();
            books.Follow(sim);
            sim.Step(1.0);
            books.Restart();
            double from = m.OutputAngle, held = m.Stored;
            sim.Step(2.0);
            var motor = books.All().Single(x => x.Device == m);
            double given = books.All().Single(x => x.Device.Id == "V").Given, work = torque * (m.OutputAngle - from);
            _out.WriteLine($"given {given:F4} J, heat {motor.Heat:F4}, work {motor.Work:F4} of {work:F4}, held {motor.Held:F5}, {m.OutputRpm:F1} rpm");
            Assert.InRange(Math.Abs(motor.Work - work), 0, 2e-3 * given);
            Assert.InRange(Math.Abs(motor.Held - (m.Stored - held)), 0, 1e-9);
            if (torque > 0) Assert.True(motor.Work > 0.1 * given);
        }

        /// <summary>The books close in a circuit, a vehicle and a world: all that was given is heat, work or held.</summary>
        [Theory]
        [InlineData("relay-lamp", false)]
        [InlineData("motor-driver", false)]
        [InlineData("arduino-blink", false)]
        [InlineData("line-follower", false)]
        [InlineData("obstacle-avoider", false)]
        [InlineData("line-follower", true)]
        [InlineData("servo-arm", true)]
        [InlineData("car", true)]
        [InlineData("z-axis", true)]
        public void WhatIsGivenIsHeatWorkOrHeld(string example, bool world)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':" + (world ? "true" : "false") + "}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':6}");
            var e = Ok(s, "circuit.energy");
            double given = N(e["given_j"]);
            _out.WriteLine(e.ToJsonString());
            Assert.True(given > 0);
            Assert.InRange(Math.Abs(N(e["unaccounted_j"])) / given, 0, 0.01);
            var parts = e["parts"]!.AsArray();
            foreach (var x in parts) Assert.True(N(x!["heat_j"]) >= -1e-9 * given, x.ToJsonString());
            Assert.InRange(parts.Sum(x => N(x!["heat_j"])) / N(e["heat_j"]), 0.9999, 1.0001);
            Assert.InRange(parts.Sum(x => N(x!["share"])) - (N(e["heat_j"]) + N(e["work_j"])) / given, -1e-6, 1e-6);
            Assert.Equal(parts.Select(x => Math.Abs(N(x!["heat_j"]) + N(x["work_j"]))).OrderByDescending(x => x), parts.Select(x => Math.Abs(N(x!["heat_j"]) + N(x["work_j"]))));

            // one part alone, and a count begun anew
            string first = (string)parts[0]!["ref"]!;
            var alone = Ok(s, "circuit.energy", "{'ref':'" + first + "','reset':true}");
            Assert.Equal(parts[0]!.ToJsonString(), alone["parts"]!.AsArray().Single()!.ToJsonString());
            Assert.Equal(given, N(alone["given_j"]), 12);
            var fresh = Ok(s, "circuit.energy");
            Assert.Equal(0, N(fresh["seconds"]), 12);
            Assert.InRange(Math.Abs(N(fresh["heat_j"])) + Math.Abs(N(fresh["given_j"])) + Math.Abs(N(fresh["work_j"])), 0, 1e-12);
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            var later = Ok(s, "circuit.energy");
            Assert.Equal(0.1, N(later["seconds"]), 6);
            Assert.InRange(Math.Abs(N(later["unaccounted_j"])) / N(later["given_j"]), 0, 0.01);
        }

        private static (double Given, double Unaccounted, Func<string, double> Heat, AnalogSimulator Sim, CompiledCircuit Circuit) Switched(double step, double seconds, int calls, (string, string, string)[] parts)
        {
            var c = CircuitCompiler.Compile(SpiceExportTests.Circuit("switched", parts), SpiceExportTests.Library);
            var sim = new AnalogSimulator(c.Circuit, new AnalogOptions { MaxStep = step });
            sim.Initialize(InitialState.OperatingPoint);
            var books = new CircuitBooks();
            books.Follow(sim);
            for (int i = 0; i < calls; i++) sim.Step(seconds / calls);
            var own = books.All().Where(x => !x.Device.Id.Contains('#')).ToList();   // what a part made for itself inside tells its heat through it
            double given = own.Sum(x => x.Given), rest = given - own.Sum(x => x.Heat + (double.IsNaN(x.Work) ? 0 : x.Work)) - books.All().Sum(x => x.Held);
            return (given, rest, id => own.Single(x => x.Device.Id == id).Heat, sim, c);
        }

        private static (double Given, double Unaccounted, Func<string, double> Heat, AnalogSimulator Sim, CompiledCircuit Circuit) Switched(double step, double seconds, params (string, string, string)[] parts) =>
            Switched(step, seconds, 100, parts);

        /// <summary>
        /// [sonen-enerji] A supply behind a large capacitor, a capacitor beside a switch: the first gave a fifth less than it did
        /// (the solver's step after an edge moves its charge at the current it ends with), and of what the second took from its
        /// supply three quarters went nowhere (the switch empties the capacitor within that step).
        /// </summary>
        [Theory]
        [InlineData("ecap-470u", "1n5819", 12.0, "solenoid-valve-12v", 1854.0)]
        [InlineData("ecap-470u", "cap-100n", 5.0, "solenoid-valve-24v", 531.0)]
        [InlineData("ecap-470u", "", 12.0, "solenoid-valve-12v", 700.0)]
        [InlineData("cap-1u", "cap-10n", 24.0, "relay-srd-12", 800.0)]
        public void ASwitchedLoadsEnergyIsAllTold(string beside, string guard, double volts, string load, double hertz)
        {
            var parts = new List<(string, string, string)>
            {
                ("dc-source", FormattableString.Invariant($"voltage={volts};rs=0.3"), "V GND"), ("gnd", "", "GND"), (beside, "", "V GND"),
                ("siggen-square", FormattableString.Invariant($"frequency={hertz};amplitude=10;duty=0.33"), "S GND"), ("resistor", "resistance=60;power=5", "S G"),
                (load, "", load.StartsWith("relay", StringComparison.Ordinal) ? "V Y - - -" : "V Y"), ("irlz44n", "", "G Y GND")
            };
            if (guard.Length > 0) parts.Add((guard, "", guard == "1n5819" ? "Y V" : "Y GND"));
            var told = Switched(2e-4, 0.1, parts.ToArray());
            var fine = Switched(1e-6, 0.1, parts.ToArray());
            _out.WriteLine(FormattableString.Invariant($"{beside} {guard}: given {1e3 * told.Given:0.0000} mJ, unaccounted {told.Unaccounted / told.Given:P3}; in steps of 1 us {1e3 * fine.Given:0.0000} mJ, {fine.Unaccounted / fine.Given:P3}"));
            Assert.InRange(Math.Abs(fine.Unaccounted) / fine.Given, 0, 0.003);
            Assert.InRange(Math.Abs(told.Unaccounted) / told.Given, 0, 0.01);
            Assert.InRange(told.Given / fine.Given, 0.97, 1.03);
        }

        /// <summary>
        /// [rampa] A valve's rising current after each edge, while a transistor's junctions settle beside it: the step that lets them
        /// settle was as long as the pace, and moved its charge at the current it ended with. The supply gave a twentieth too much.
        /// </summary>
        [Theory]
        [InlineData("tip31c", "G Y GND", 930.9, 5.0, 0.201)]
        [InlineData("tip31c", "G Y GND", 1267.0, 10.0, 0.165)]
        [InlineData("2n7000", "G Y GND", 639.0, 10.0, 0.279)]
        public void ACurrentThatRisesInOneStepIsNotTakenAtItsEnd(string transistor, string pins, double hertz, double gate, double duty)
        {
            var parts = new[]
            {
                ("dc-source", "voltage=24;rs=0.2454", "V GND"), ("gnd", "", "GND"), ("siggen-square", FormattableString.Invariant($"frequency={hertz};amplitude={gate};duty={duty}"), "S GND"),
                ("resistor", "resistance=26.68;power=5", "S G"), ("solenoid-valve-12v", "", "V Y"), ("1n4007", "", "Y V"), (transistor, "", pins)
            };
            var told = Switched(2e-4, 0.1, 10, parts);
            var fine = Switched(1e-6, 0.1, 10, parts);
            _out.WriteLine(FormattableString.Invariant($"{transistor} at {hertz} Hz: given {1e3 * told.Given:0.000} mJ, in steps of 1 us {1e3 * fine.Given:0.000} ({told.Given / fine.Given - 1:P2}); unaccounted {told.Unaccounted / told.Given:P3}"));
            Assert.InRange(told.Given / fine.Given, 0.985, 1.015);
            Assert.InRange(Math.Abs(told.Unaccounted) / told.Given, 0, 0.01);
        }

        /// <summary>[sonen-enerji] A switch that empties a capacitor turns its ½·C·V² into heat each time, in a few nanoseconds, and its die warms by it.</summary>
        [Theory]
        [InlineData(1e-7, 5000.0)]
        [InlineData(1e-8, 20000.0)]
        [InlineData(1e-6, 1000.0)]
        public void ASwitchIsWarmedByTheCapacitorItEmpties(double farads, double hertz)
        {
            const double volts = 24, seconds = 0.05;
            double ohms = 0.05 / (hertz * farads);   // full again ten times over before the next edge
            var run = Switched(2e-5, seconds, ("dc-source", "voltage=24;rs=0", "V GND"), ("gnd", "", "GND"), ("resistor", FormattableString.Invariant($"resistance={ohms:R};power=1000"), "V Y"),
                ("cap-100n", FormattableString.Invariant($"capacitance={farads:R};voltage=50"), "Y GND"), ("siggen-square", FormattableString.Invariant($"frequency={hertz};amplitude=10;duty=0.5"), "G GND"), ("irlz44n", "", "G Y GND"));
            double each = 0.5 * farads * volts * volts, on = volts / ohms, expected = seconds * (hertz * each + 0.5 * on * on * 0.022);
            var mosfet = run.Circuit.Circuit.Devices.OfType<Mosfet>().Single();
            double heat = run.Heat("Q1"), rise = mosfet.Thermal!.TemperatureC - 25, warmed = heat * Pulsed(mosfet.Thermal, hertz, seconds);
            _out.WriteLine(FormattableString.Invariant($"{farads:G3} F at {hertz} Hz through {ohms:G4} ohm: {1e3 * heat:0.0000} mJ, by hand {1e3 * expected:0.0000}; its die {rise:0.000} K warmer, by its heat {warmed:0.000}; unaccounted {run.Unaccounted / run.Given:P3}"));
            Assert.InRange(heat / expected, 0.95, 1.1);
            Assert.InRange(rise / warmed, 0.9, 1.1);
            Assert.InRange(Math.Abs(run.Unaccounted) / run.Given, 0, 0.005);
        }

        /// <summary>
        /// [paket-isi] What pulses of a watt-second in all, <paramref name="hertz"/> of them a second, leave of heat in a package: the last a period ago, each stretch
        /// inside letting go of it in its own time, its body of nothing yet.
        /// </summary>
        private static double Pulsed(ThermalState heat, double hertz, double seconds)
        {
            var package = heat.Package!;
            double left = 1 / package.BodyCapacity, inside = heat.InnerResistance / package.InnerResistance;
            foreach (var (resistance, tau) in package.Inner)
            {
                double x = Math.Exp(-1 / (hertz * tau));
                left += inside * resistance / tau * x * (1 - Math.Exp(-seconds / tau)) / (1 - x) / (hertz * seconds);
            }

            return left;
        }

        /// <summary>[ortak-enerji] The field two windings share holds energy too: up to a seventh of what a period gives was missing while it stood.</summary>
        [Theory]
        [InlineData(0.5, false, false)]
        [InlineData(0.95, false, true)]
        [InlineData(-0.95, true, false)]
        [InlineData(0.95, true, true)]
        public void TwoWindingsShareWhatTheirFieldHolds(double coupling, bool square, bool coils)
        {
            const double l1 = 1e-3, l2 = 4e-3;
            var c = new AnalogCircuit();
            int a = c.Node("a"), b = c.Node("b"), s = c.Node("s");
            c.Add(new VoltageSource("V1", a, 0, square ? (Waveform)new PulseWaveform(-5, 5, 1e-3, 0.5e-3, 0, 1e-8, 1e-8) : new SineWaveform(0, 5, 1000)));
            c.Add(new Resistor("R1", a, b, 5));
            c.Add(new Resistor("R2", s, 0, 20));
            IWinding first = coils ? c.Add(new Coil("L1", b, 0, 0.5, l1)) : c.Add(new Inductor("L1", b, 0, l1) { SeriesResistance = 0.5 });
            IWinding second = coils ? c.Add(new Coil("L2", s, 0, 1, l2)) : c.Add(new Inductor("L2", s, 0, l2) { SeriesResistance = 1 });
            Winding.Couple(first, second, coupling * Math.Sqrt(l1 * l2));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-6 });
            sim.Initialize();
            var books = new CircuitBooks();
            books.Follow(sim);
            double worst = 0, most = 0, given = 0;
            for (int i = 0; i < 500; i++)
            {
                sim.Step(2.3e-5);
                var all = books.All().ToList();
                given = all.Sum(x => x.Given);
                worst = Math.Max(worst, Math.Abs(given - all.Sum(x => x.Heat + x.Held)));
                most = Math.Max(most, Math.Abs(all.Sum(x => x.Held)));
            }

            double period = given / 11.5;
            _out.WriteLine(FormattableString.Invariant($"coupling {coupling}, square {square}: {1e6 * period:0.0} uJ a period, held at most {1e6 * most:0.0} uJ, unaccounted at most {1e6 * worst:0.00} uJ"));
            Assert.InRange(worst / period, 0, 0.003);
            Assert.InRange(most / period, 0.02, 1);
        }

        /// <summary>A motor's gears and bearings are its heat wherever it turns: a driving car's motors give a few hundredths of what they take on as work on a vehicle, and in a world, whose bodies solve that friction themselves.</summary>
        [Fact]
        public void AVehiclesMotorsAndAWorldsLoseAlike()
        {
            double Share(bool world)
            {
                using var s = new ApiSession();
                Ok(s, "world.load", world ? "{'example':'car','world':true}" : "{'example':'line-follower','world':false}");
                Ok(s, "sim.step", "{'dt':0.1,'steps':10}");
                Ok(s, "circuit.energy", "{'reset':true}");
                Ok(s, "sim.step", "{'dt':0.1,'steps':10}");
                var motors = Ok(s, "circuit.energy")["parts"]!.AsArray().Where(x => Math.Abs(N(x!["work_j"])) > 0).ToList();
                Assert.True(motors.Count == 2, string.Join(" ", motors.Select(x => x!.ToJsonString())));
                double heat = motors.Sum(x => N(x!["heat_j"])), work = motors.Sum(x => N(x!["work_j"]));
                _out.WriteLine($"{(world ? "world" : "vehicle")}: heat {heat:F3} J, work {work:F3} J");
                return work / (heat + work);
            }

            Assert.InRange(Share(false), 0.02, 0.2);
            Assert.InRange(Share(true), 0.002, 0.1);
        }

        /// <summary>
        /// What a motor's or a servo's row says it gave on is what the bodies got: the drive's work the mechanics' own books count, less
        /// the friction in its shaft.
        /// </summary>
        [Theory]
        [InlineData("car")]
        [InlineData("servo-arm")]
        [InlineData("sensor-rover")]
        [InlineData("mecanum")]
        [InlineData("z-axis")]
        public void TheWorkGivenOnIsWhatTheBodiesGot(string example)
        {
            var host = new ApiHostOptions();
            host.FirmwareSearchPath.Add(AvrHeadlessBuildTests.FirmwareFolder());
            using var s = new ApiSession(host);
            bool arm = example == "servo-arm";
            Ok(s, "world.load", "{'example':'" + example + "','world':true" + (arm ? ",'firmware':false}" : "}"));
            if (arm)
                foreach (var (pin, angle) in new[] { ("D9", 40), ("D10", 140) })
                    Ok(s, "pin.write", "{'pin':'" + pin + "','mode':'servo','angle':" + angle + "}");
            Ok(s, "sim.step", "{'dt':0.1,'steps':10}");
            var runner = (WorldRunner)s.Runner!;
            var parts = runner.CircuitEnergy().ToDictionary(x => x.Part);
            double given = parts.Values.Sum(x => x.Given);
            int shafts = 0;
            foreach (var part in runner.Physics!.Shafts().GroupBy(x => runner.Compiled!.PartOf(x.Device)!))
            {
                shafts++;
                double got = part.Sum(x => x.Shaft.DriveWork - x.Shaft.FrictionHeat);
                var told = parts[part.Key];
                _out.WriteLine($"{part.Key}: told {told.Work:F6} J, bodies got {got:F6} (drive {part.Sum(x => x.Shaft.DriveWork):F6}, friction {part.Sum(x => x.Shaft.FrictionHeat):F6}), heat {told.Heat:F6}, held {told.Held:F6}; {(told.Work - got) / given:P3} of all given");
                Assert.InRange(Math.Abs(told.Work - got) / given, 0, 0.01);
                Assert.True(told.Heat > 0 && Math.Abs(got) > 1e-4, "it turned nothing");
            }

            Assert.True(shafts > 0);
        }

        /// <summary>
        /// [surulen-motor] An actuator driven through actuator.set is on a supply of its own: it takes nothing from the world's circuit, and
        /// the energy it gives the bodies is told as coming from outside. It had stayed in its circuit as well, turned against what
        /// that gave it: the ready car driven at 6 V lost a battery's energy into a motor, which burnt within 20 s.
        /// </summary>
        [Theory]
        [InlineData("car", "voltage", 6, "O2", "O3")]
        [InlineData("car", "speed", 10, "O2", "O3")]
        [InlineData("car", "torque", 0.01, "O2", "O3")]
        [InlineData("servo-arm", "angle", 40, "O3", "O5")]
        [InlineData("z-axis", "torque", 0.05, "O4")]
        [InlineData("z-axis", "speed", 3, "O4")]
        public void AnActuatorDrivenFromOutsideTakesNothingFromItsCircuit(string example, string mode, double value, params string[] actuators)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':true}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':4}");
            foreach (string a in actuators) Ok(s, "actuator.set", "{'name':'" + a + "','mode':'" + mode + "','value':" + J.N(value)!.ToJsonString() + "}");
            Ok(s, "sim.step", "{'dt':0.05}");   // (heat is booked every 50 ms)
            Ok(s, "circuit.energy", "{'reset':true}");
            var shafts = ((WorldRunner)s.Runner!).Physics!.Shafts().ToList();
            double open0 = Open(s), turned0 = Turned(), got0 = Got();
            Ok(s, "sim.step", "{'dt':0.1,'steps':20}");
            var parts = Ok(s, "circuit.energy")["parts"]!.AsArray();
            double given = 0, worked = 0;
            foreach (string a in actuators)
            {
                var row = parts.Single(x => (string)x!["ref"]! == a)!;
                double own = (double)row["given_j"]!, heat = (double)row["heat_j"]!, work = (double)row["work_j"]!;
                given += own;
                worked += work;
                _out.WriteLine($"{a}: given {own:F4} J, heat {heat:F4}, work {work:F4}");
                Assert.True(heat > -1e-6);
                if (mode == "voltage") Assert.True(own > 0.1);   // its own supply's
                else Assert.InRange(Math.Abs(work), 0, 1e-6);
            }

            double open = Open(s) - open0;
            _out.WriteLine($"electrical account open by {open:F5} J, turned {Turned() - turned0:F3} rad");
            Assert.InRange(Math.Abs(open), 0, 0.005 + 0.002 * given);
            Assert.InRange(Math.Abs(worked - (Got() - got0)), 0, 0.01 * given + 1e-6);
            Assert.True(Math.Abs(Turned() - turned0) > 0.3, "nothing turned");

            // let go, it is its circuit's again
            foreach (string a in actuators) Ok(s, "actuator.set", "{'name':'" + a + "','mode':'release'}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':4}");
            Ok(s, "circuit.energy", "{'reset':true}");
            Ok(s, "sim.step", "{'dt':0.1,'steps':10}");
            foreach (string a in actuators)
            {
                var row = Ok(s, "circuit.energy", "{'ref':'" + a + "'}")["parts"]!.AsArray().Single()!;
                Assert.Equal(0, (double)row["given_j"]!);
                Assert.True((double)row["heat_j"]! > 0.01, a + " takes nothing");
            }

            double Turned() => shafts.Sum(x => Math.Abs(x.Shaft.Angle));
            double Got() => shafts.Sum(x => x.Shaft.DriveWork - x.Shaft.FrictionHeat);
        }

        private static double Open(ApiSession s) =>
            (double)Ok(s, "energy.balance")["accounts"]!.AsArray().Single(x => (string)x!["account"]! == "electrical")!["unaccounted_j"]!;

        /// <summary>[surulen-motor] A motor given a voltage through the API does what the same one wired to a supply of that voltage does: speed, current and warmth.</summary>
        [Theory]
        [InlineData(5)]
        [InlineData(12)]
        public void AMotorOnASupplyOfItsOwnIsAsOneWiredToIt(double volts)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','firmware':false}");
            var ids = Ok(s, "world.edit", "{'ops':[{'op':'add_part','part':'motor-tt','position':[0,0,0.05],'fixed':true},{'op':'add_part','part':'motor-tt','position':[0.3,0,0.05],'fixed':true}," +
                "{'op':'add_part','part':'dc-source','position':[0.3,0.3,0.05],'fixed':true,'params':{'voltage':'" + J.N(volts)!.ToJsonString() + "'}}]}")["ids"]!.AsArray().Select(x => (string)x!).ToArray();
            Ok(s, "world.edit", "{'ops':[{'op':'connect','a':'" + ids[2] + ":+','b':'" + ids[1] + ":A','awg':18},{'op':'connect','a':'" + ids[2] + ":-','b':'" + ids[1] + ":B','awg':18}]}");
            Ok(s, "actuator.set", "{'name':'" + ids[0] + "','mode':'voltage','value':" + J.N(volts)!.ToJsonString() + "}");
            Ok(s, "sim.step", "{'dt':1,'steps':40}");
            var told = Ok(s, "actuator.list").AsArray();
            var (own, wired) = (told.Single(x => (string)x!["name"]! == ids[0])!, told.Single(x => (string)x!["name"]! == ids[1])!);
            _out.WriteLine(own.ToJsonString());
            _out.WriteLine(wired.ToJsonString());
            foreach (var (field, part) in new[] { ("speed_rpm", 0.005), ("current_a", 0.01) })
                Assert.InRange(Math.Abs((double)own[field]! / (double)wired[field]!), 1 - part, 1 + part);
            Assert.InRange((double)own["winding_c"]!, (double)wired["winding_c"]! - 1.5, (double)wired["winding_c"]! + 1.5);
        }

        [Fact]
        public void AWorldsCablesAreToldByTheirIds()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'servo-arm','world':true}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':4}");
            var cable = Ok(s, "circuit.energy")["parts"]!.AsArray().First(x => (bool?)x!["cable"] == true)!;
            string id = (string)cable["ref"]!;
            Assert.Contains(Ok(s, "cable.list").AsArray(), c => (string)c!["id"]! == id);
            Assert.Equal(cable.ToJsonString(), Ok(s, "circuit.energy", "{'ref':'" + id + "'}")["parts"]!.AsArray().Single()!.ToJsonString());
            var wrong = Call(s, "circuit.energy", "{'ref':'yok'}")["error"]!;
            Assert.Contains("yok", (string)wrong["message"]!);
        }

        /// <summary>The count is the run's: brought back, it goes on from where it was, and asking is no part of the state.</summary>
        [Theory]
        [InlineData("servo-arm", true)]
        [InlineData("obstacle-avoider", false)]
        public void ARunBroughtBackKeepsItsCount(string example, bool world)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':" + (world ? "true" : "false") + "}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            Ok(s, "circuit.energy", "{'reset':true}");
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            Ok(s, "sim.checkpoint", "{'name':'here'}");
            string was = Ok(s, "circuit.energy").ToJsonString();
            Assert.True((bool)Ok(s, "sim.checkpoint_diff", "{'a':'here','b':'now'}")["equal"]!);
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            string later = Ok(s, "circuit.energy").ToJsonString();
            Assert.NotEqual(was, later);
            Ok(s, "sim.checkpoint_restore", "{'id':'here'}");
            Assert.Equal(was, Ok(s, "circuit.energy").ToJsonString());
            Ok(s, "sim.step", "{'dt':0.05,'steps':2}");
            Assert.Equal(later, Ok(s, "circuit.energy").ToJsonString());
        }
    }
}
