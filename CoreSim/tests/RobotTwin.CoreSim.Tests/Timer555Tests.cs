using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[zamanlayici-555] The NE555 and the TLC555 against Texas Instruments' sheets: their outputs and supply, and the circuits they are built for against their closed forms.</summary>
    public class Timer555Tests
    {
        private static readonly PartLibrary Lib = SpiceExportTests.Library;
        private readonly ITestOutputHelper _out;

        public Timer555Tests(ITestOutputHelper output) => _out = output;

        private sealed class Bench
        {
            public Schematic Sheet = null!;
            public CompiledCircuit Compiled = null!;
            public AnalogSimulator Sim = null!;
            public Timer555 Timer = null!;

            public double V(int node) => Sim.NodeVoltage(node) - Sim.NodeVoltage(Timer.Ground);
        }

        /// <summary>The timer on a supply of <paramref name="vcc"/>, its pins on the nets named in the order DISCH THRES TRIG CONT VCC RESET OUT GND.</summary>
        private static Bench Wire(string part, double vcc, string nets, params (string, string, string)[] more)
        {
            var sheet = SpiceExportTests.Circuit("t", new[] { ("dc-source", Invariant($"rs=0.001;voltage={vcc}"), "VCC GND"), (part, "", nets) }.Concat(more).ToArray());
            var b = new Bench { Sheet = sheet, Compiled = CircuitCompiler.Compile(sheet, Lib) };
            b.Sim = new AnalogSimulator(b.Compiled.Circuit);
            b.Timer = b.Compiled.Circuit.Devices.OfType<Timer555>().Single();
            b.Sim.Initialize();
            return b;
        }

        private static (string, string, string) R(double ohms, string nets) => ("resistor", Invariant($"resistance={ohms};tolerance=0;power=1000"), nets);

        private static (string, string, string) C(double farads, string nets) => ("capacitor", Invariant($"capacitance={farads}"), nets);

        /// <summary>Each time the output turned, and to what.</summary>
        private static List<(double At, bool High)> Turns(Bench b, double seconds, int steps)
        {
            var turns = new List<(double, bool)>();
            bool last = b.Timer.OutputState;
            b.Sim.Observe(new[] { b.Timer.Output }, t =>
            {
                if (b.Timer.OutputState == last) return;
                last = b.Timer.OutputState;
                turns.Add((t, last));
            });
            for (int i = 0; i < steps; i++) b.Sim.Step(seconds / steps);
            return turns;
        }

        /// <summary>
        /// The sheet's oscillator: high while the capacitor charges through both resistors, 0.693 (RA + RB) C; low while it discharges through the second,
        /// 0.693 RB C. With small resistors the discharge pin's own drop and the chip's delay count: they are in the closed form here.
        /// </summary>
        [Theory]
        [InlineData("ne555", 5, 10e3, 100e3, 1e-6)]
        [InlineData("ne555", 5, 4.7e3, 10e3, 100e-9)]
        [InlineData("ne555", 15, 1e3, 47e3, 10e-9)]
        [InlineData("ne555", 9, 1e3, 1e3, 100e-9)]
        [InlineData("tlc555", 5, 10e3, 100e3, 1e-6)]
        [InlineData("tlc555", 3, 47e3, 22e3, 10e-9)]
        [InlineData("tlc555", 12, 4.7e3, 4.7e3, 1e-9)]
        public void ItOscillatesAtItsClosedForm(string part, double vcc, double ra, double rb, double farads)
        {
            var b = Wire(part, vcc, "D T T CV VCC VCC OUT GND", R(ra, "VCC D"), R(rb, "D T"), C(farads, "T GND"));
            double high = Math.Log(2) * (ra + rb) * farads, low = Math.Log(2) * rb * farads;
            var turns = Turns(b, 12 * (high + low), 60);
            var up = turns.Where(t => t.High).Select(t => t.At).ToList();
            var down = turns.Where(t => !t.High).Select(t => t.At).ToList();
            Assert.InRange(up.Count, 10, 13);
            double period = (up[^1] - up[1]) / (up.Count - 2);
            double on = down.First(t => t > up[2]) - up[2];

            // through its discharge transistor to what that one stands at while it carries what comes down RA and RB
            double at = 0;
            for (int i = 0; i < 60; i++)
            {
                double carried = (vcc - at) / ra + (vcc / 2 - at) / rb, lo = 0, hi = vcc;
                for (int k = 0; k < 60; k++)
                {
                    double mid = 0.5 * (lo + hi);
                    if (b.Timer.Drain(mid, vcc, out _) < carried) lo = mid;
                    else hi = mid;
                }

                at = lo;
            }

            double delay = b.Timer.Delay, d = 2.0 / 3, t = 1.0 / 3;
            double top = 1 - (1 - d) * Math.Exp(-delay / ((ra + rb) * farads)), bottom = at / vcc + (t - at / vcc) * Math.Exp(-delay / (rb * farads));
            double highToo = (ra + rb) * farads * Math.Log((1 - bottom) / (1 - d)) + delay, lowToo = rb * farads * Math.Log((top - at / vcc) / (t - at / vcc)) + delay;
            _out.WriteLine($"{part} {vcc} V: {period * 1e6:0.000} us, high {on * 1e6:0.000}; sheet {(high + low) * 1e6:0.000}, high {high * 1e6:0.000}; with its own parts {(highToo + lowToo) * 1e6:0.000}, high {highToo * 1e6:0.000}; {turns.Count} turns");
            Assert.InRange(period / (highToo + lowToo), 0.99, 1.01);
            Assert.InRange(on / highToo, 0.99, 1.01);
            if (ra + rb > 5e3 && (high + low) > 100e-6) Assert.InRange(period / (high + low), 0.97, 1.03);
        }

        /// <summary>The sheet's one-shot: a short pulse at TRIG gives one of 1.1 R C, and another pulse meanwhile changes nothing.</summary>
        [Theory]
        [InlineData("ne555", 5, 9.1e3, 1e-6)]
        [InlineData("ne555", 15, 100e3, 100e-9)]
        [InlineData("tlc555", 5, 47e3, 100e-9)]
        public void ATriggerGivesOnePulse(string part, double vcc, double ohms, double farads)
        {
            var b = Wire(part, vcc, "T T TR CV VCC VCC OUT GND", R(ohms, "VCC T"), C(farads, "T GND"), ("dc-source", Invariant($"rs=50;voltage={vcc}"), "TR GND"));
            var button = b.Compiled.Circuit.Devices.OfType<VoltageSource>().Last();
            double pulse = Math.Log(3) * ohms * farads;
            Assert.Empty(Turns(b, pulse, 5));
            double from = b.Sim.Time;
            var turns = new List<(double At, bool High)>();
            bool last = false;
            b.Sim.Observe(new[] { b.Timer.Output }, t =>
            {
                if (b.Timer.OutputState != last) turns.Add((t, last = b.Timer.OutputState));
            });
            foreach (double part2 in new[] { 0.05, 0.4, 0.05, 2.0 })
            {
                button.Waveform = new DcWaveform(part2 == 0.05 ? 0 : vcc);
                for (int i = 0; i < 20; i++) b.Sim.Step(part2 * pulse / 20);
            }

            _out.WriteLine($"{part}: {string.Join(", ", turns.Select(t => $"{(t.At - from) * 1e6:0.0} us {t.High}"))}; 1.1 R C = {pulse * 1e6:0.0} us");
            Assert.Equal(new[] { true, false }, turns.Select(t => t.High));
            Assert.InRange((turns[1].At - turns[0].At) / pulse, 0.99, 1.02);
        }

        /// <summary>The sheet's function table: RESET overrides TRIG, TRIG overrides THRES, and between their levels it holds.</summary>
        [Theory]
        [InlineData("ne555")]
        [InlineData("tlc555")]
        public void ItFollowsItsFunctionTable(string part)
        {
            var b = Wire(part, 6, "D TH TR CV VCC RS OUT GND", R(10e3, "VCC D"), ("dc-source", "rs=1;voltage=0", "TH GND"), ("dc-source", "rs=1;voltage=6", "TR GND"), ("dc-source", "rs=1;voltage=6", "RS GND"));
            var sources = b.Compiled.Circuit.Devices.OfType<VoltageSource>().ToList();
            VoltageSource threshold = sources[^3], trigger = sources[^2], reset = sources[^1];
            foreach (var (th, tr, rs, high) in new[]
                     {
                         (0.0, 6.0, 6.0, false), (0, 1.9, 6, true), (0, 2.1, 6, true), (3.9, 2.1, 6, true), (4.1, 2.1, 6, false), (3.9, 2.1, 6, false),
                         (4.1, 1.9, 6, true), (4.1, 1.9, 0.5, false), (4.1, 1.9, 1.3, true), (0, 6, 1.3, true), (0, 6, 0.5, false), (0, 6, 6, false)
                     })
            {
                (threshold.Waveform, trigger.Waveform, reset.Waveform) = (new DcWaveform(th), new DcWaveform(tr), new DcWaveform(rs));
                for (int i = 0; i < 5; i++) b.Sim.Step(1e-6);
                Assert.True(high == b.Timer.OutputState, $"THRES {th} TRIG {tr} RESET {rs}: {b.Timer.OutputState}");
                Assert.True(high ? b.V(b.Timer.Discharge) > 5.9 : b.V(b.Timer.Discharge) < 0.1, $"DISCH at {b.V(b.Timer.Discharge)} V");
            }
        }

        /// <summary>What its output stands at while it gives or takes a current: the typical column of the sheets' tables, and the NE555's figure 5-4.</summary>
        [Theory]
        [InlineData("ne555", 5, -8e-3, 0.15, 0.02)]
        [InlineData("ne555", 5, -5e-3, 0.10, 0.02)]
        [InlineData("ne555", 15, -10e-3, 0.10, 0.03)]
        [InlineData("ne555", 15, -50e-3, 0.40, 0.05)]
        [InlineData("ne555", 15, -100e-3, 2.0, 0.1)]
        [InlineData("ne555", 15, -200e-3, 2.5, 0.1)]
        [InlineData("ne555", 15, 1e-3, 13.7, 0.05)]
        [InlineData("ne555", 15, 10e-3, 13.6, 0.05)]
        [InlineData("ne555", 15, 100e-3, 13.3, 0.05)]
        [InlineData("ne555", 15, 200e-3, 12.5, 0.1)]
        [InlineData("ne555", 5, 100e-3, 3.3, 0.05)]
        [InlineData("tlc555", 2, -1e-3, 0.07, 0.01)]
        [InlineData("tlc555", 5, -3.2e-3, 0.08, 0.01)]
        [InlineData("tlc555", 5, -8e-3, 0.21, 0.01)]
        [InlineData("tlc555", 15, -10e-3, 0.12, 0.01)]
        [InlineData("tlc555", 15, -50e-3, 0.63, 0.02)]
        [InlineData("tlc555", 15, -100e-3, 1.28, 0.03)]
        [InlineData("tlc555", 2, 0.3e-3, 1.9, 0.01)]
        [InlineData("tlc555", 5, 1e-3, 4.8, 0.01)]
        [InlineData("tlc555", 15, 1e-3, 14.9, 0.03)]
        [InlineData("tlc555", 15, 5e-3, 14.6, 0.02)]
        [InlineData("tlc555", 15, 10e-3, 14.2, 0.02)]
        public void ItsOutputStandsWhereItsSheetSays(string part, double vcc, double gives, double volts, double within)
        {
            // a load that carries that current at that voltage: a resistor to the other rail
            bool high = gives > 0;
            double ohms = (high ? volts : vcc - volts) / Math.Abs(gives);
            var b = Wire(part, vcc, $"D TH {(high ? "GND" : "VCC")} CV VCC VCC OUT GND", R(10e3, "VCC D"), R(1, high ? "TH GND" : "TH VCC"), R(ohms, high ? "OUT GND" : "OUT VCC"));
            for (int i = 0; i < 10; i++) b.Sim.Step(1e-5);
            _out.WriteLine($"{part} {vcc} V, {gives * 1e3:0.0} mA: {b.V(b.Timer.Output):0.000} V, {b.Timer.OutputCurrent * 1e3:0.00} mA; sheet {volts}");
            Assert.Equal(high, b.Timer.OutputState);
            Assert.InRange(b.V(b.Timer.Output), volts - within, volts + within);
        }

        /// <summary>What it draws with nothing on its output, and its CONT pin at two thirds.</summary>
        [Theory]
        [InlineData("ne555", 5, false, 3e-3)]
        [InlineData("ne555", 15, false, 10e-3)]
        [InlineData("ne555", 5, true, 2e-3)]
        [InlineData("ne555", 15, true, 9e-3)]
        [InlineData("tlc555", 5, false, 180e-6)]
        [InlineData("tlc555", 15, false, 235e-6)]
        [InlineData("tlc555", 15, true, 235e-6)]
        public void ItsSupplyCurrentIsItsSheets(string part, double vcc, bool high, double amperes)
        {
            var b = Wire(part, vcc, $"D TH {(high ? "GND" : "VCC")} CV VCC VCC OUT GND", R(1, high ? "TH GND" : "TH VCC"), R(1e9, "D GND"));
            for (int i = 0; i < 10; i++) b.Sim.Step(1e-5);
            double drawn = b.Timer.HeatNow / vcc;   // with nothing outside, all it takes becomes heat
            _out.WriteLine($"{part} {vcc} V {high}: {drawn * 1e3:0.000} mA, sheet {amperes * 1e3:0.000}; CONT {b.V(b.Timer.Control):0.000} V");
            Assert.InRange(drawn / amperes, 0.97, 1.05);
            Assert.InRange(b.V(b.Timer.Control) / vcc, 0.666, 0.6675);
        }

        /// <summary>The CMOS one's highest frequency, with the parts its sheet measures it with: 1.2 MHz at the least, 2.1 MHz typically. With the delays of its figure 5-2 it is 1.7.</summary>
        [Fact]
        public void TheCmosOnesHighestFrequencyIsItsSheets()
        {
            var b = Wire("tlc555", 5, "D T T CV VCC VCC OUT GND", R(470, "VCC D"), R(200, "D T"), C(200e-12, "T GND"));
            var up = Turns(b, 10e-6, 200).Where(t => t.High).Select(t => t.At).ToList();
            double hertz = (up.Count - 2) / (up[^1] - up[1]);
            _out.WriteLine($"{hertz / 1e6:0.00} MHz, {up.Count} periods");
            Assert.InRange(hertz, 1.2e6, 2.5e6);
        }

        /// <summary>A voltage at CONT moves both levels: the capacitor goes to and fro between it and its half.</summary>
        [Fact]
        public void AVoltageAtContMovesItsPeriod()
        {
            const double vcc = 12, control = 5, ra = 10e3, rb = 22e3, farads = 100e-9;
            var b = Wire("ne555", vcc, "D T T CV VCC VCC OUT GND", R(ra, "VCC D"), R(rb, "D T"), C(farads, "T GND"), ("dc-source", Invariant($"rs=0.01;voltage={control}"), "CV GND"));
            double high = (ra + rb) * farads * Math.Log((vcc - control / 2) / (vcc - control)), low = rb * farads * Math.Log(2);
            var up = Turns(b, 12 * (high + low), 60).Where(t => t.High).Select(t => t.At).ToList();
            double period = (up[^1] - up[1]) / (up.Count - 2);
            _out.WriteLine($"{period * 1e6:0.0} us, closed form {(high + low) * 1e6:0.0}");
            Assert.InRange(period / (high + low), 0.985, 1.015);
        }

        /// <summary>
        /// What burns one: more than its highest supply, its discharge pin straight on the supply (a potentiometer turned to its end), its output shorted. A relay's coil, an LED or a
        /// buzzer do not.
        /// </summary>
        [Theory]
        [InlineData("ne555", 24, 1e3, 1e3, true)]
        [InlineData("tlc555", 24, 1e3, 1e3, true)]
        [InlineData("ne555", 15, 0.1, 1e3, true)]
        [InlineData("ne555", 15, 1e3, 0.1, true)]
        [InlineData("ne555", 12, 1e3, 70, false)]
        [InlineData("ne555", 5, 1e3, 220, false)]
        public void ItBurnsOnTooMuch(string part, double vcc, double ra, double load, bool burns)
        {
            var b = Wire(part, vcc, "D T T CV VCC VCC OUT GND", R(ra, "VCC D"), R(100e3, "D T"), C(1e-6, "T GND"), R(load, "OUT GND"));
            for (int i = 0; i < 12000 && !b.Timer.IsFailed; i++) b.Sim.Step(0.01);   // its package takes 40 s to warm
            _out.WriteLine($"{part} {vcc} V, RA {ra}, load {load}: {b.Timer.Thermal.TemperatureC:0} °C at {b.Sim.Time:0.0} s, {b.Timer.FailureReasonEnglish}");
            Assert.Equal(burns, b.Timer.IsFailed);
        }

        /// <summary>More than its output gives, and an input on nothing, are told of; the bipolar one's RESET pulls itself high, the CMOS one's does not.</summary>
        [Theory]
        [InlineData("ne555", 40, false)]
        [InlineData("ne555", 220, false)]
        [InlineData("tlc555", 220, false)]
        [InlineData("tlc555", 10e3, true)]
        public void FaultFindingKnowsIt(string part, double load, bool resetFloats)
        {
            // a CMOS one's RESET on nothing holds its output low: its load is judged with RESET on the supply
            string reset = part == "ne555" || resetFloats ? "RS" : "VCC";
            var b = Wire(part, 12, $"D T T CV VCC {reset} OUT GND", R(10e3, "VCC D"), R(47e3, "D T"), C(1e-6, "T GND"), R(load, "OUT GND"));
            var stress = new StressTracker();
            for (int i = 0; i < 4000; i++)
            {
                b.Sim.Step(1e-3);
                stress.Sample(b.Compiled.Circuit, b.Sim.Time);
            }

            var told = DiagnosticsTests.InEnglishToo(CircuitDiagnostics.Analyze(b.Sheet, Lib, b.Compiled, b.Sim, stress));
            foreach (var d in told) _out.WriteLine($"{d.Code}: {d.InEnglish().Title} | {d.InEnglish().Detail} | {d.InEnglish().Suggestion}");
            string refDes = b.Compiled.PartOf(b.Timer)!;
            Assert.Equal(resetFloats, told.Any(d => d.Code == "FLOATING_INPUT" && d.Title.Contains(refDes + ".RESET", StringComparison.Ordinal)));
            Assert.DoesNotContain(told, d => d.Code == "FLOATING_INPUT" && !d.Title.Contains(".RESET", StringComparison.Ordinal));
            Assert.Equal(load < 50 || part == "tlc555" && load < 1e3, told.Any(d => d.Code == "OVER_RATING" && d.Parts.Contains(refDes)));
        }

        /// <summary>The ready circuit: its LED blinks once in ln 2·(10 k + 2·68 k)·10 µF = 1.01 s, on for 0.54 of it.</summary>
        [Fact]
        public void TheReadyBlinkerBlinksOnceASecond()
        {
            var compiled = CircuitCompiler.Compile(CircuitExamples.Build("timer-555", Lib)!, Lib);
            var sim = new AnalogSimulator(compiled.Circuit);
            sim.Initialize();
            var led = compiled.Circuit.Devices.OfType<Led>().Single();
            var rises = new List<double>();
            double lit = 0, most = 0;
            for (bool on = false; sim.Time < 8; sim.Step(1e-3))
            {
                bool now = led.Current > 2e-3;
                if (now && !on) rises.Add(sim.Time);
                if (rises.Count is > 1 and < 6 && now) lit += 1e-3;
                on = now;
                most = Math.Max(most, led.Current);
            }

            double period = (rises[5] - rises[1]) / 4;
            _out.WriteLine($"one blink in {period:F3} s, lit for {lit / (rises[5] - rises[1]):F3} of it at {most * 1e3:F1} mA");
            Assert.InRange(period, 0.95, 1.07);
            Assert.InRange(lit / (rises[5] - rises[1]), 0.51, 0.57);
            Assert.DoesNotContain(compiled.Circuit.Devices, d => d.IsFailed);
        }

        /// <summary>A drawing's own 555, with the pin names its library gives it.</summary>
        [Theory]
        [InlineData("NE555P", "bipolar")]
        [InlineData("TLC555xP", "cmos")]
        public void ADrawingsTimerBecomesIt(string name, string type)
        {
            string pins = string.Concat(new[] { ("power_in", "GND", 1), ("input", "TR", 2), ("output", "Q", 3), ("input", "R", 4), ("input", "CV", 5), ("input", "THR", 6), ("input", "DIS", 7), ("power_in", "VCC", 8) }
                .Select(p => $"(pin {p.Item1} line (at 0 {p.Item3 * 2.54} 0) (length 2.54) (name \"{p.Item2}\") (number \"{p.Item3}\"))"));
            var symbol = Formats.KiCadLibraryImport.ImportSymbolLibrary($"(kicad_symbol_lib (version 20231120) (symbol \"{name}\" (property \"Reference\" \"U\" (at 0 0 0)) (property \"Value\" \"{name}\" (at 0 0 0)) (symbol \"{name}_1_1\" {pins})))", "Timer").Single();
            var made = Formats.KiCadLibraryImport.ToCustomPart(symbol, null, Lib, out string report);
            _out.WriteLine(report);
            Assert.Equal("timer555", made!.BasePartId);
            Assert.Equal(type, made.Parameters.TryGetValue("type", out var t) ? t : "bipolar");
        }

        /// <summary>
        /// [555-besleme] A timer whose DISCH is on its own weak supply, or whose output is below its ground: it pulls down what turns its transistors on. The
        /// solver was told of their own voltages only, and found no step short enough from 0.7 V of supply on, or took a dozen turns and more for each.
        /// </summary>
        [Theory]
        [InlineData(false, 1000.0, 0.0)]
        [InlineData(false, 10000.0, -5.0)]
        [InlineData(true, 1000.0, 0.0)]
        [InlineData(true, 100.0, -5.0)]
        public void ATimerThatPullsItsOwnSupplyDownIsSolved(bool cmos, double ohms, double under)
        {
            var c = new AnalogCircuit();
            int source = c.Node("source"), supply = c.Node("supply"), output = c.Node("output"), below = c.Node("below");
            c.Add(new VoltageSource("V", source, 0, 9));
            c.Add(new Resistor("R", source, supply, ohms));
            c.Add(new Capacitor("C", supply, 0, 1e-9));
            c.Add(new VoltageSource("U", below, 0, under));
            c.Add(new Resistor("L", output, below, 100));
            var timer = c.Add(new Timer555("T", supply, 0, source, output, supply, c.Node("control"), source, supply, cmos));
            var solver = new AnalogSimulator(c);
            solver.Initialize();
            int steps = 0;
            for (int i = 0; i < 20; i++)
            {
                solver.Step(1e-3);
                steps += solver.Statistics.Substeps;
                Assert.Equal(0, solver.Statistics.ForcedSteps);
            }

            double v = solver.NodeVoltage(supply);
            _out.WriteLine(Invariant($"{v:F4} V on its supply, {timer.DischargeCurrent * 1e3:F3} mA into DISCH, {steps} steps"));
            Assert.False(timer.OutputState);
            Assert.InRange(v, 0.05, 3);
            Assert.InRange(steps, 1, 2000);
            double taken = timer.DischargeCurrent + v / timer.DividerResistance / 3 + timer.Draws(v, out _) + (cmos ? 0 : 0.1e-3 * v / Math.Max(1, v));
            Assert.InRange(taken / ((9 - v) / ohms), 0.9999, 1.0001);   // Kirchhoff at its supply
        }

        /// <summary>
        /// [555-besleme] A timer being wired: any of its pins still open, its ground among them, the supply the right way round or not. An unfed chip's
        /// base currents were still there, sources between nodes that nothing held, and a circuit with its two supply pins open was given up.
        /// </summary>
        [Theory]
        [InlineData(5.0)]
        [InlineData(-9.0)]
        public void ATimerHalfWiredIsSolved(double volts)
        {
            var wrong = new List<string>();
            for (int open = 0; open < 512; open++)
            {
                bool cmos = open >= 256;
                var c = new AnalogCircuit();
                int v = c.Node("v"), d = c.Node("d"), t = c.Node("t"), cv = c.Node("cv"), o = c.Node("o");
                c.Add(new VoltageSource("V", v, 0, volts));
                c.Add(new Resistor("R1", v, d, 1000));
                c.Add(new Resistor("R2", d, t, 10000));
                c.Add(new Capacitor("C", t, 0, 1e-7));
                c.Add(new Capacitor("CV", cv, 0, 1e-8));
                c.Add(new Resistor("RL", o, 0, 430));
                int Pin(int k, int to) => (open >> k & 1) != 0 ? c.Node("open" + k) : to;
                c.Add(new Timer555("T", Pin(0, v), Pin(1, 0), Pin(2, t), Pin(3, o), Pin(4, v), Pin(5, cv), Pin(6, t), Pin(7, d), cmos));
                var solver = new AnalogSimulator(c);
                try
                {
                    solver.Initialize();
                    int forced = 0;
                    for (int i = 0; i < 5; i++)
                    {
                        solver.Step(1e-3);
                        forced += solver.Statistics.ForcedSteps;
                    }

                    if (forced > 0) wrong.Add($"{(cmos ? "TLC" : "NE")} {open & 255}: {forced} steps taken unsolved");
                }
                catch (AnalogSimulationException e)
                {
                    wrong.Add($"{(cmos ? "TLC" : "NE")} {open & 255}: {e.Message}");
                }
            }

            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong.Take(20)));
        }
    }
}
