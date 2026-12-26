using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cift-kopru] The L298N and TB6612FNG boards against their sheets (ST DS0218, Toshiba TB6612FNG): every row of both truth tables, the
    /// L298N's saturation, what the enable, PWM and standby inputs do, the boards' own regulator, jumpers and lockout, and vehicles on them.
    /// </summary>
    public class DualBridgeTests
    {
        private readonly ITestOutputHelper _out;

        public DualBridgeTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private static void Tie(Schematic sch, SchematicPart part, params (string Pin, string Net)[] ties)
        {
            foreach (var (pin, net) in ties) ToleranceAndSourceTests.Tie(sch, part, pin, net);
        }

        private static void Source(Schematic sch, double volts, string net, double x)
        {
            var s = sch.AddPart(Lib, "psu-5v", new GridPoint(x, 60));
            s.Parameters["voltage"] = volts.ToString(CultureInfo.InvariantCulture);
            Tie(sch, s, ("+", net), ("-", "GND"));
        }

        /// <summary>One of the boards with a TT motor on its first bridge; its inputs are held by the sources of <see cref="In"/>.</summary>
        private sealed class Bench
        {
            public AnalogSimulator Sim = null!;
            public DcMotor Motor = null!;
            public Dictionary<string, VoltageSource> In = new Dictionary<string, VoltageSource>();
            public AveragedPwmDriver One = null!, Two = null!;

            public double Rpm => Motor.OutputRpm;

            public void Set(params (string Input, double Volts)[] levels)
            {
                foreach (var (input, volts) in levels) In[input].Waveform = new DcWaveform(volts);
            }

            public void Run(double seconds)
            {
                double end = Sim.Time + seconds;
                while (Sim.Time < end - 1e-9) Sim.Step(1e-3);
            }
        }

        private static Bench On(string part, string[] inputs, double vm = 9, double vcc = 3.3, Action<SchematicPart>? change = null, Action<Schematic>? more = null)
        {
            var sch = new Schematic();
            bool st = part == BridgeParts.L298nId;
            Source(sch, vm, "VM", 0);
            if (!st) Source(sch, vcc, "VCC", 20);
            var drv = sch.AddPart(Lib, part, new GridPoint(60, 0));
            change?.Invoke(drv);
            Tie(sch, drv, st ? new[] { ("12V", "VM"), ("GND", "GND"), ("OUT1", "M1"), ("OUT2", "M2") } : new[] { ("VM", "VM"), ("VCC", "VCC"), ("GND", "GND"), ("AO1", "M1"), ("AO2", "M2") });
            foreach (var input in inputs) Tie(sch, drv, (input, input));
            Tie(sch, sch.AddPart(Lib, "motor-tt", new GridPoint(100, 0)), ("A", "M1"), ("B", "M2"));
            more?.Invoke(sch);
            var c = CircuitCompiler.Compile(sch, Lib).Circuit;
            var b = new Bench();
            foreach (var input in inputs) b.In[input] = c.Add(new VoltageSource("V" + input, c.Node(input), c.Node("GND"), 0));
            b.Motor = c.Devices.OfType<DcMotor>().Single();
            b.One = c.Devices.OfType<AveragedPwmDriver>().Single(d => d.Output == b.Motor.A);
            b.Two = c.Devices.OfType<AveragedPwmDriver>().Single(d => d.Output == b.Motor.B);
            b.Sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            b.Sim.Initialize();
            return b;
        }

        [Theory]
        [InlineData(1, 1, 0, "forward")]
        [InlineData(1, 0, 1, "backward")]
        [InlineData(1, 1, 1, "brake")]
        [InlineData(1, 0, 0, "brake")]
        [InlineData(0, 1, 0, "off")]
        [InlineData(0, 0, 0, "off")]
        public void TheL298nFollowsItsTable(int en, int in1, int in2, string mode)
        {
            var b = On("l298n", new[] { "ENA", "IN1", "IN2" });
            Follows(b, mode, ("ENA", en), ("IN1", in1), ("IN2", in2));
        }

        [Theory]
        [InlineData(1, 1, 1, 1, "brake")]
        [InlineData(1, 1, 0, 1, "brake")]
        [InlineData(0, 1, 1, 1, "backward")]
        [InlineData(0, 1, 0, 1, "brake")]
        [InlineData(1, 0, 1, 1, "forward")]
        [InlineData(1, 0, 0, 1, "brake")]
        [InlineData(0, 0, 1, 1, "off")]
        [InlineData(1, 0, 1, 0, "off")]
        [InlineData(1, 1, 1, 0, "off")]
        public void TheTb6612FollowsItsTable(int in1, int in2, int pwm, int stby, string mode)
        {
            var b = On("tb6612fng", new[] { "AIN1", "AIN2", "PWMA", "STBY" });
            Follows(b, mode, ("AIN1", in1), ("AIN2", in2), ("PWMA", pwm), ("STBY", stby));
        }

        /// <summary>From a motor running forwards: it goes on, turns round, is stopped in a moment or rolls out.</summary>
        private void Follows(Bench b, string mode, params (string Input, int Level)[] row)
        {
            bool st = b.In.ContainsKey("ENA");
            b.Set(st ? new[] { ("ENA", 3.3), ("IN1", 3.3), ("IN2", 0.0) } : new[] { ("STBY", 3.3), ("PWMA", 3.3), ("AIN1", 3.3), ("AIN2", 0.0) });
            b.Run(0.6);
            double full = b.Rpm;
            Assert.True(full > 150, $"runs at {full:F0} rpm");
            b.Set(row.Select(x => (x.Input, 3.3 * x.Level)).ToArray());
            b.Run(0.05);
            double soon = b.Rpm, one = b.One.OutputVoltage, two = b.Two.OutputVoltage;
            bool open = b.One.Conduction < 1e-3 && b.Two.Conduction < 1e-3;
            b.Run(0.6);
            _out.WriteLine($"{string.Join(" ", row.Select(x => x.Input + "=" + x.Level))}: {mode}; {full:F0} rpm, after 50 ms {soon:F0}, after 650 ms {b.Rpm:F0}; outputs {one:F2} and {two:F2} V, {(open ? "open" : "conducting")}");
            Assert.Equal(mode == "off", open);
            switch (mode)
            {
                case "forward":
                    Assert.InRange(b.Rpm, full - 1, full + 5);
                    break;
                case "backward":
                    Assert.InRange(b.Rpm, -full - 8, -full + 8);
                    break;
                case "brake":
                    Assert.InRange(b.Rpm, -1, 1);
                    Assert.True(soon < 0.5 * full, "a braked motor is slowed within 50 ms");
                    break;
                default:
                    Assert.True(soon > 0.6 * full, "a coasting motor rolls on");
                    break;
            }
        }

        /// <summary>At 1 and 2 A a bridge drops what the sheet's typical figures of its two transistors come to, whichever way it drives.</summary>
        [Theory]
        [InlineData(1.0, 2.55, false)]
        [InlineData(1.0, 2.55, true)]
        [InlineData(2.0, 3.70, false)]
        [InlineData(2.0, 3.70, true)]
        public void TheL298nDropsItsDatasheetSaturation(double amperes, double sheet, bool backwards)
        {
            var sch = new Schematic();
            Source(sch, 12, "VM", 0);
            Source(sch, 3.3, "H", 20);
            var drv = sch.AddPart(Lib, "l298n", new GridPoint(60, 0));
            Tie(sch, drv, ("12V", "VM"), ("GND", "GND"), ("OUT1", "M1"), ("OUT2", "M2"), (backwards ? "IN2" : "IN1", "H"), (backwards ? "IN1" : "IN2", "GND"));
            var c = CircuitCompiler.Compile(sch, Lib).Circuit;
            var load = c.Add(new Resistor("RL", c.Node("M1"), c.Node("M2"), (12 - sheet) / amperes) { PowerRating = 100 });
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            for (int k = 0; k < 50; k++) sim.Step(1e-3);
            double across = Math.Abs(sim.NodeVoltage("M1") - sim.NodeVoltage("M2")), drop = sim.NodeVoltage("VM") - across;
            double high = sim.NodeVoltage("VM") - Math.Max(sim.NodeVoltage("M1"), sim.NodeVoltage("M2")), low = Math.Min(sim.NodeVoltage("M1"), sim.NodeVoltage("M2"));
            double heat = c.Devices.OfType<AveragedPwmDriver>().Sum(d => d.Power);
            _out.WriteLine($"{(backwards ? "backwards" : "forwards")}: {load.Current:F3} A, drop {drop:F3} V (typical {sheet:F2}): high side {high:F3}, low side {low:F3} V; heat {heat:F2} W");
            Assert.InRange(Math.Abs(load.Current), amperes - 0.02, amperes + 0.02);
            Assert.InRange(drop, sheet - 0.05, sheet + 0.05);
            Assert.InRange(low, 0.3 * drop, 0.7 * drop);
            Assert.Equal(drop * Math.Abs(load.Current), heat, 0.02);
        }

        /// <summary>PWM where each board's sketches put it (ENA, PWMA) sets the speed, both ways alike; an L298N coasts between the pulses, a TB6612FNG brakes.</summary>
        [Theory]
        [InlineData("l298n", 3.3)]
        [InlineData("l298n", 5.0)]
        [InlineData("tb6612fng", 3.3)]
        [InlineData("tb6612fng", 5.0)]
        public void PwmSetsTheSpeedBothWaysAlike(string part, double logic)
        {
            bool st = part == "l298n";
            string pwm = st ? "ENA" : "PWMA", one = st ? "IN1" : "AIN1", two = st ? "IN2" : "AIN2";
            double Speed(double duty, bool backwards, bool averaged) => Drive(part, pwm, one, two, duty, backwards, averaged, logic);
            foreach (double duty in new[] { 0.3, 0.6, 1.0 })
            {
                double ahead = Speed(duty, false, false), back = Speed(duty, true, false), fast = Speed(duty, false, true);
                _out.WriteLine($"{part} at {logic} V logic, duty {duty}: {ahead:F1} and {back:F1} rpm, the fast mode {fast:F1}");
                Assert.InRange(back, -ahead - 0.5, -ahead + 0.5);
                Assert.InRange(fast, ahead - 1, ahead + 1);
            }

            double little = Speed(0.3, false, false), full = Speed(1, false, false);
            if (st) Assert.True(little > 0.45 * full, "off between the pulses the motor's current stops: a small duty turns it fast");
            else Assert.InRange(little / full, 0.2, 0.32);   // braked between them it follows the duty, less its friction's share
        }

        private static double Drive(string part, string pwm, string one, string two, double duty, bool backwards, bool averaged, double logic)
        {
            bool st = part == "l298n";
            var sch = new Schematic();
            Source(sch, 9, "VM", 0);
            Source(sch, logic, "LOGIC", 20);
            var drv = sch.AddPart(Lib, part, new GridPoint(60, 0));
            Tie(sch, drv, st ? new[] { ("12V", "VM"), ("GND", "GND"), ("OUT1", "M1"), ("OUT2", "M2") }
                : new[] { ("VM", "VM"), ("VCC", "LOGIC"), ("GND", "GND"), ("AO1", "M1"), ("AO2", "M2"), ("STBY", "LOGIC") });
            Tie(sch, drv, (one, backwards ? "GND" : "LOGIC"), (two, backwards ? "LOGIC" : "GND"), (pwm, "PWM"));
            Tie(sch, sch.AddPart(Lib, "motor-tt", new GridPoint(100, 0)), ("A", "M1"), ("B", "M2"));
            var c = CircuitCompiler.Compile(sch, Lib).Circuit;
            var pin = c.Add(new DigitalPin("D9", c.Node("PWM"), c.Node("LOGIC"), c.Node("GND")));
            pin.Mode = duty < 1 ? PinMode.OutputLow : PinMode.OutputHigh;
            if (duty < 1) pin.SetPwm(977, duty, 0);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, AveragePwm = averaged });
            sim.Initialize();
            for (int k = 0; k < 600; k++) sim.Step(1e-3);
            return c.Devices.OfType<DcMotor>().Single().OutputRpm;
        }

        /// <summary>The L298N board's regulator feeds its logic and its 5V pin; without its jumper 5V has to come from outside, or the bridge is off.</summary>
        [Fact]
        public void TheL298nsRegulatorAndItsJumpers()
        {
            var b = On("l298n", new[] { "IN1", "IN2" });
            b.Set(("IN1", 5.0));
            b.Run(0.5);
            double five = b.Sim.NodeVoltage(b.One.LogicNode), with = b.Rpm;
            var off = On("l298n", new[] { "IN1", "IN2" }, change: p => p.Parameters["reg5v"] = "false");
            off.Set(("IN1", 5.0));
            off.Run(0.5);
            var fed = On("l298n", new[] { "IN1", "IN2" }, change: p => p.Parameters["reg5v"] = "false",
                more: sch => { Source(sch, 5, "V5", 40); Tie(sch, sch.Parts.Single(p => p.PartId == "l298n"), ("5V", "V5")); });
            fed.Set(("IN1", 5.0));
            fed.Run(0.5);
            _out.WriteLine($"5V pin {five:F2} V, {with:F0} rpm with nothing on ENA; jumper off {off.Rpm:F0} rpm; 5 V from outside {fed.Rpm:F0} rpm");
            Assert.InRange(five, 4.9, 5.1);
            Assert.True(with > 150);
            Assert.Equal(0, off.Rpm, 0.5);
            Assert.Equal(with, fed.Rpm, 1.0);
        }

        /// <summary>A TB6612FNG whose STBY nobody holds sleeps; its lockout lets go at 2.2 V of logic supply and takes hold under 1.9 V.</summary>
        [Fact]
        public void TheTb6612SleepsWithoutStandbyAndLocksOut()
        {
            var b = On("tb6612fng", new[] { "AIN1", "AIN2", "PWMA" });
            b.Set(("AIN1", 3.3), ("PWMA", 3.3));
            b.Run(0.3);
            Assert.Equal(0, b.Rpm, 0.5);

            foreach (var (first, then, runs) in new[] { (2.05, 2.05, false), (3.3, 2.05, true), (3.3, 1.8, false) })
            {
                b = On("tb6612fng", new[] { "AIN1", "AIN2", "PWMA", "STBY" }, vcc: first);
                b.Set(("AIN1", 3.3), ("PWMA", 3.3), ("STBY", 3.3));
                b.Run(0.3);
                b.Sim.Circuit.Devices.OfType<VoltageSource>().Single(v => v.Plus == b.One.LogicNode).Waveform = new DcWaveform(then);
                b.Run(0.6);
                _out.WriteLine($"VCC {first} then {then} V: {b.Rpm:F0} rpm, {(b.One.Conduction > 0.5 ? "on" : "off")}");
                Assert.Equal(runs, b.One.Conduction > 0.5);
                Assert.Equal(runs, b.Rpm > 150);
            }
        }

        /// <summary>A real sketch drives a vehicle by its motors' encoders on either board: a turn of the wheels ahead, a stop and a turn back.</summary>
        [Theory]
        [InlineData("l298n")]
        [InlineData("tb6612fng")]
        public void ASketchDrivesItByItsEncoders(string part)
        {
            var sch = new Schematic();
            Tie(sch, sch.AddPart(Lib, "bat-2s-lipo", new GridPoint(-30, 0)), ("+", "VBAT"), ("-", "GND"));
            var uno = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            uno.Parameters["usb"] = "false";
            Tie(sch, uno, ("VIN", "VBAT"), ("GND1", "GND"), ("5V", "5V"), ("D5", "SL"), ("D6", "SR"), ("D7", "L1"), ("D8", "L2"), ("D9", "R1"), ("D10", "R2"), ("D2", "LA"), ("D4", "LB"), ("D3", "RA"), ("D11", "RB"));
            var drv = sch.AddPart(Lib, part, new GridPoint(40, 0));
            if (part == "l298n") Tie(sch, drv, ("12V", "VBAT"), ("GND", "GND"), ("ENA", "SL"), ("IN1", "L1"), ("IN2", "L2"), ("ENB", "SR"), ("IN3", "R1"), ("IN4", "R2"), ("OUT1", "OL1"), ("OUT2", "OL2"), ("OUT3", "OR1"), ("OUT4", "OR2"));
            else Tie(sch, drv, ("VM", "VBAT"), ("VCC", "5V"), ("STBY", "5V"), ("GND", "GND"), ("PWMA", "SL"), ("AIN1", "L1"), ("AIN2", "L2"), ("PWMB", "SR"), ("BIN1", "R1"), ("BIN2", "R2"), ("AO1", "OL1"), ("AO2", "OL2"), ("BO1", "OR1"), ("BO2", "OR2"));
            foreach (string h in new[] { "L", "R" })
                Tie(sch, sch.AddPart(Lib, "motor-n20-encoder", new GridPoint(70, h == "L" ? 0 : 20)), ("M1", "O" + h + "1"), ("M2", "O" + h + "2"), ("VCC", "5V"), ("GND", "GND"), ("C1", h + "A"), ("C2", h + "B"));
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
            var project = new ProjectPackage { Schematic = sch };
            project.Firmware.Add(new FirmwareSource { BoardRefDes = uno.RefDes, FileName = "encoder-drive.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "encoder-drive.hex")) });
            using var r = new VehicleRunner(sch, project, new RunnerOptions());
            var body = r.Mechanics!.Body;
            double from = body.Position.X, farthest = from, turned = 0;
            for (int k = 0; k < 500; k++)
            {
                r.Step(0.01);
                farthest = Math.Max(farthest, body.Position.X);
                turned = Math.Max(turned, Math.Abs(body.Orientation.ToEuler().Yaw));
            }

            string said = string.Concat(r.ReadSerial(null, false).Values);
            double round = 2 * Math.PI * r.Mechanics.Wheels[0].Wheel.Radius;
            _out.WriteLine($"{part}: {said.Replace("\r\n", "; ")} went {farthest - from:F4} m ahead (a turn is {round:F4}), ended at {body.Position.X - from:F4}, turned {turned:F4} rad at most");
            foreach (var e in r.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            long[] Counts(string what) => said.Split('\n').Single(l => l.StartsWith(what, StringComparison.Ordinal)).Trim().Split(' ').Skip(1).Select(long.Parse).ToArray();
            // it brakes from 0.22 m/s; there the motor's 1.3 V do not reach over an L298N's saturation, which hardly brakes it
            int least = part == "l298n" ? 100 : 40, most = part == "l298n" ? 220 : 120;
            Assert.All(Counts("ahead"), n => Assert.InRange(n, 1400 + least, 1400 + most));
            Assert.All(Counts("back"), n => Assert.InRange(n, -most, -least));
            Assert.Equal(Counts("ahead").Average() / 1400 * round, farthest - from, 0.0015);   // the wheels' way by their encoders is the vehicle's
            Assert.Equal(Counts("back").Average() / 1400 * round, body.Position.X - from, 0.0015);
            Assert.True(turned < 0.05);
        }

        /// <summary>The circuit says why the motors stand: a TB6612FNG's STBY left open, a logic supply that is not there, a motor its driver cannot hold.</summary>
        [Fact]
        public void TheCircuitSaysWhyTheMotorsStand()
        {
            List<string> Codes(string part, bool standby, bool logic, string motor = "motor-n20")
            {
                var sch = new Schematic();
                Source(sch, 9, "VM", 0);
                Source(sch, 3.3, "H", 20);
                var drv = sch.AddPart(Lib, part, new GridPoint(60, 0));
                bool st = part == "l298n";
                if (st) Tie(sch, drv, ("12V", "VM"), ("GND", "GND"), ("IN1", "H"), ("IN2", "GND"), ("OUT1", "M1"), ("OUT2", "M2"));
                else Tie(sch, drv, ("VM", "VM"), ("GND", "GND"), ("AIN1", "H"), ("PWMA", "H"), ("AIN2", "GND"), ("AO1", "M1"), ("AO2", "M2"));
                if (standby && !st) Tie(sch, drv, ("STBY", "H"));
                if (st) drv.Parameters["reg5v"] = logic ? "true" : "false";
                else if (logic) Tie(sch, drv, ("VCC", "H"));
                Tie(sch, sch.AddPart(Lib, motor, new GridPoint(100, 0)), ("A", "M1"), ("B", "M2"));
                var compiled = CircuitCompiler.Compile(sch, Lib);
                var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
                sim.Initialize();
                for (int k = 0; k < 100; k++) sim.Step(1e-3);
                var said = CircuitDiagnostics.Analyze(sch, Lib, compiled, sim).Where(x => x.Code.StartsWith("DRIVER", StringComparison.Ordinal)).ToList();
                foreach (var x in said) _out.WriteLine($"{part}{(standby ? "" : ", STBY open")}{(logic ? "" : ", no logic supply")}, {motor}: {x.Code} {x.Title}; {x.Detail}");
                return said.Select(x => x.Code).ToList();
            }

            Assert.Empty(Codes("tb6612fng", true, true));
            Assert.Empty(Codes("l298n", true, true));
            Assert.Equal(new[] { "DRIVER_ASLEEP" }, Codes("tb6612fng", false, true));
            Assert.Equal(new[] { "DRIVER_NO_LOGIC" }, Codes("tb6612fng", true, false));
            Assert.Equal(new[] { "DRIVER_NO_LOGIC" }, Codes("l298n", true, false));
            Assert.Equal(new[] { "DRIVER_STALL" }, Codes("tb6612fng", true, true, "motor-tt"));
        }

        /// <summary>A vehicle on either board keeps a speed asked for, both ways and on the spot.</summary>
        [Theory]
        [InlineData("l298n")]
        [InlineData("tb6612fng")]
        public void AVehicleDrivesOnEither(string part)
        {
            var sch = new Schematic();
            Tie(sch, sch.AddPart(Lib, "bat-2s-lipo", new GridPoint(0, 0)), ("+", "VBAT"), ("-", "GND"));
            var drv = sch.AddPart(Lib, part, new GridPoint(30, 0));
            if (part == "l298n") Tie(sch, drv, ("12V", "VBAT"), ("GND", "GND"), ("IN1", "A1"), ("IN2", "A2"), ("IN3", "B1"), ("IN4", "B2"), ("OUT1", "OA1"), ("OUT2", "OA2"), ("OUT3", "OB1"), ("OUT4", "OB2"));
            else Tie(sch, drv, ("VM", "VBAT"), ("GND", "GND"), ("AIN1", "A1"), ("AIN2", "A2"), ("BIN1", "B1"), ("BIN2", "B2"), ("AO1", "OA1"), ("AO2", "OA2"), ("BO1", "OB1"), ("BO2", "OB2"));
            foreach (var h in new[] { "OA", "OB" }) Tie(sch, sch.AddPart(Lib, "motor-tt", new GridPoint(60, h == "OA" ? 0 : 20)), ("A", h + "1"), ("B", h + "2"));
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
            foreach (var (v, w) in new[] { (0.2, 0.0), (-0.2, 0.0), (0.0, 1.0) })
            {
                using var r = new VehicleRunner(sch, null, new RunnerOptions());
                r.Step(0.3);
                Assert.Null(r.DriveDifferential(v, w, new JsonObject())["note"]);
                r.Step(1);
                var body = r.Mechanics!.Body;
                var (from, yaw) = (body.Position, body.Orientation.ToEuler().Yaw);
                r.Step(1);
                var way = body.Position - from;
                double ahead = way.X * Math.Cos(yaw) + way.Y * Math.Sin(yaw), turned = Math.IEEERemainder(body.Orientation.ToEuler().Yaw - yaw, 2 * Math.PI);
                _out.WriteLine($"{part}, asked for {v} m/s and {w} rad/s: {ahead:F3} m, {turned:F3} rad");
                if (w == 0) Assert.InRange(ahead, v - 0.006, v + 0.006);
                Assert.InRange(turned, w - 0.03, w + 0.03);
            }
        }

        /// <summary>
        /// [koprunun-payi] A vehicle's motor is listed with the share of the supply its bridge gives it, whichever pin the board's PWM is on. A bridge
        /// that lets its motor coast in the pauses (a DRV8833's inputs, an L298N's ENA) was listed at full duty at any, and the speed loop
        /// that takes over from a sketch began there.
        /// </summary>
        [Theory]
        [InlineData("drv8833", "AIN1", "AIN2", null)]
        [InlineData("drv8833", null, "AIN2", "AIN1")]
        [InlineData("l298n", "ENA", "IN2", "IN1")]
        [InlineData("tb6612fng", "PWMA", "AIN2", "AIN1")]
        public void AMotorsDutyIsWhatItsBridgeGivesIt(string part, string? pwm, string low, string? high)
        {
            foreach (bool back in new[] { false, true })
            {
                var sch = new Schematic();
                Tie(sch, sch.AddPart(Lib, "bat-2s-lipo", new GridPoint(-30, 0)), ("+", "VBAT"), ("-", "GND"));
                var uno = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
                uno.Parameters["usb"] = "false";
                Tie(sch, uno, ("VIN", "VBAT"), ("GND1", "GND"), ("5V", "5V"), ("D5", "P"), ("D7", "I1"), ("D8", "I2"));
                var drv = sch.AddPart(Lib, part, new GridPoint(40, 0));
                string[] ins = part == "l298n" ? new[] { "IN1", "IN2", "IN3", "IN4" } : new[] { "AIN1", "AIN2", "BIN1", "BIN2" };
                Tie(sch, drv, ("GND", "GND"), (ins[0], "I1"), (ins[1], "I2"), (ins[2], "I1"), (ins[3], "I2"));
                if (part == "l298n") Tie(sch, drv, ("12V", "VBAT"), ("ENA", "P"), ("ENB", "P"), ("OUT1", "OA1"), ("OUT2", "OA2"), ("OUT3", "OB1"), ("OUT4", "OB2"));
                else if (part == "drv8833") Tie(sch, drv, ("VM", "VBAT"), ("AOUT1", "OA1"), ("AOUT2", "OA2"), ("BOUT1", "OB1"), ("BOUT2", "OB2"));
                else Tie(sch, drv, ("VM", "VBAT"), ("VCC", "5V"), ("STBY", "5V"), ("PWMA", "P"), ("PWMB", "P"), ("AO1", "OA1"), ("AO2", "OA2"), ("BO1", "OB1"), ("BO2", "OB2"));
                foreach (var h in new[] { "OA", "OB" }) Tie(sch, sch.AddPart(Lib, "motor-n20", new GridPoint(60, h == "OA" ? 0 : 20)), ("A", h + "1"), ("B", h + "2"));
                sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
                using var r = new VehicleRunner(sch, null, new RunnerOptions());
                void Pin(string input, string mode, double duty = 0)
                {
                    bool first = input == ins[0];
                    string to = input is "ENA" or "PWMA" ? "D5" : first != back ? "D7" : "D8";
                    r.WritePin(null, to, mode, duty, 490, 90);
                }

                // a DRV8833 has no speed pin: either input pulsed and the other low (it coasts between), or pulsed low from high (it brakes)
                if (pwm != null) Pin(pwm, "pwm", 0.6);
                if (high != null) Pin(high, "high");
                Pin(low, pwm == null ? "pwm" : "low", 0.4);
                r.Step(1);
                var motor = r.ListActuators().First(a => (string)a!["type"]! == "wheel_motor" || a["duty"] != null && a["speed_rpm"] != null)!;
                double duty = (double)motor["duty"]!, rpm = (double)motor["speed_rpm"]!;
                double speed = r.Mechanics!.Body.Velocity.Length;
                r.DriveDifferential(back ? -speed : speed, 0, new System.Text.Json.Nodes.JsonObject());
                double least = speed, most = speed;
                for (int k = 0; k < 30; k++)
                {
                    r.Step(0.01);
                    double now = r.Mechanics.Body.Velocity.Length;
                    (least, most) = (Math.Min(least, now), Math.Max(most, now));
                }

                _out.WriteLine($"{part} {pwm ?? low}{(back ? " back" : "")}: duty {duty:F3}, {rpm:F0} rpm, {speed:F3} m/s; held there {least:F3} … {most:F3}");
                Assert.Equal(back ? -0.6 : 0.6, duty, 0.03);
                Assert.InRange(least, 0.97 * speed, speed);
                Assert.InRange(most, speed, 1.02 * speed);
            }
        }

        /// <summary>Each board's holes lie on its own footprint, one for every pin, and its model ends in them.</summary>
        [Theory]
        [InlineData("l298n", 43.4, 13)]
        [InlineData("tb6612fng", 20.6, 16)]
        public void EachBoardHasItsOwnHoles(string part, double side, int pads)
        {
            var def = Lib.Find(part)!;
            var fp = FootprintLibrary.Get(def.Footprint)!;
            Assert.Equal(pads, fp.Pads.Count);
            Assert.Equal(pads, def.Pins.Count);
            Assert.Equal(def.Pins.Select(p => p.Pad).OrderBy(x => x), fp.Pads.Select(p => p.Name).OrderBy(x => x));
            Assert.True(FootprintLibrary.IsModule(def.Footprint) && FootprintLibrary.IsBuiltIn(def.Footprint));
            var (x0, y0, x1, y1) = (fp.Pads.Min(p => p.X), fp.Pads.Min(p => p.Y), fp.Pads.Max(p => p.X), fp.Pads.Max(p => p.Y));
            Assert.True(x1 - x0 < side && y1 - y0 < side);
            for (int i = 0; i < fp.Pads.Count; i++)
                for (int k = 0; k < i; k++)
                    Assert.True(Math.Sqrt(Math.Pow(fp.Pads[i].X - fp.Pads[k].X, 2) + Math.Pow(fp.Pads[i].Y - fp.Pads[k].Y, 2)) > 2.5, $"{fp.Pads[i].Name} and {fp.Pads[k].Name}");
        }
    }
}
