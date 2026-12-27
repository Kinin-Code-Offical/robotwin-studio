using System;
using System.Collections.Generic;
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
    /// <summary>[valf-bobini] A solenoid valve's coil: its current comes and goes with a time constant, and its plunger with it.</summary>
    public class ValveCoilTests
    {
        private readonly ITestOutputHelper _out;

        public ValveCoilTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => SpiceExportTests.Library;

        /// <summary>IEC 60947-5-1's direct-current magnets: 95 % of the current after 6 ms a watt, up to 50 W.</summary>
        [Theory]
        [InlineData("solenoid-valve-12v", "", "+", "-", 12.0, 3.0)]
        [InlineData("solenoid-valve-24v", "", "+", "-", 24.0, 3.6)]
        [InlineData("pneumatic-cylinder", "coil_v=24;coil_w=1", "SOL", "GND", 24.0, 1.0)]
        [InlineData("hydraulic-cylinder", "coil_v=24;coil_w=10", "SOLB", "GND", 24.0, 10.0)]
        [InlineData("hydraulic-cylinder", "coil_v=24;coil_w=80", "SOLA", "GND", 24.0, 80.0)]
        public void ItsCurrentIsThereAfterSixMillisecondsAWatt(string part, string settings, string plus, string minus, double volts, double watts)
        {
            var sheet = SpiceExportTests.Circuit("t", ("dc-source", FormattableString.Invariant($"voltage={volts};rs=0"), "V GND"), ("gnd", "", "GND"));
            string preset = Lib.FindPreset(part) != null ? part : Lib.Presets.First(p => p.PartId == part).Id;
            var u = sheet.AddPart(Lib, preset, new GridPoint(400, 200));
            foreach (string s in settings.Split(';', StringSplitOptions.RemoveEmptyEntries)) u.Parameters[s.Split('=')[0]] = s.Split('=')[1];
            ToleranceAndSourceTests.Tie(sheet, u, plus, "V");
            ToleranceAndSourceTests.Tie(sheet, u, minus, "GND");
            var compiled = CircuitCompiler.Compile(sheet, Lib);
            var coil = compiled.DevicesOf(u.RefDes).OfType<Coil>().First(c => c.A == compiled.PinNode(u.RefDes, plus));
            Assert.Equal(volts * volts / watts, coil.Resistance, 1e-9);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize();
            sim.Step(6e-3 * Math.Min(watts, 50));
            Assert.Equal(1 - Math.Exp(-3), Math.Abs(coil.Current) * volts / watts, 6e-3);   // (its copper has begun to warm)
        }

        /// <summary>
        /// In a world: it opens when its current is there, −τ·ln(1 − 0.65) = 6.3 ms after the switch. Over a diode the current runs on: it shuts 6.5 ms
        /// after the switch opens; without one the contacts' arc takes it down at once.
        /// </summary>
        [Fact]
        public void ItsPlungerComesAndGoesWithItsCurrent()
        {
            double Shuts(bool diode)
            {
                var w = new WorldDocument();
                var (psu, sw, valve) = (w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.2 }), w.AddComponent(Lib, "toggle-spst", new WorldPose { X = -0.2, Y = 0.1 }), w.AddComponent(Lib, "solenoid-valve-12v", new WorldPose()));
                valve.IsStatic = true;
                void Wire(WorldObject a, string from, WorldObject b, string to) => w.Connect(new CableEnd { ObjectId = a.Id, Pin = from }, new CableEnd { ObjectId = b.Id, Pin = to }, 22);
                Wire(psu, "+", sw, "A");
                Wire(sw, "B", valve, "+");
                Wire(valve, "-", psu, "-");
                if (diode)
                {
                    var d = w.AddComponent(Lib, "1n4007", new WorldPose { Y = 0.1 });
                    Wire(d, "K", valve, "+");
                    Wire(d, "A", valve, "-");
                }

                var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
                var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
                sim.Initialize(InitialState.OperatingPoint);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
                double Until(bool open)
                {
                    p.SetSwitch(sw.Id, open);
                    for (int i = 1; i < 100; i++)
                    {
                        sim.Step(1e-3);
                        p.Advance(1e-3, sim);
                        if (p.ValveOpen(valve.Id) == open) return i;
                    }

                    return double.NaN;
                }

                double opens = Until(true);
                for (int i = 0; i < 60; i++)
                {
                    sim.Step(1e-3);
                    p.Advance(1e-3, sim);
                }

                double shuts = Until(false);
                _out.WriteLine($"diode {diode}: opens after {opens} ms, shuts after {shuts} ms");
                Assert.InRange(opens, 6, 9);   // a millisecond's step, a bounce of the switch
                return shuts;
            }

            Assert.InRange(Shuts(true), 6, 9);
            Assert.InRange(Shuts(false), 1, 3);
        }

        /// <summary>Makers' word: on 90 % of its voltage, warm, in a room of 50 °C it still opens; on 70 % of it, it does not.</summary>
        [Theory]
        [InlineData(10.8, true)]
        [InlineData(8.4, false)]
        public void AWarmValveOpensOnNineTenthsOfItsVoltage(double volts, bool opens)
        {
            var c = new AnalogCircuit();
            int plus = c.Node("+");
            var source = c.Add(new VoltageSource("V1", plus, 0, 12.0));
            var coil = c.Add(ValveCoil.Of("L1", plus, 0, 12, 3));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3, QuietMaxStep = 0.1, AmbientTempC = 50 });
            sim.Initialize();
            sim.Step(40);
            Assert.True(ValveCoil.Holds(coil, 0.25, false));
            source.Waveform = new DcWaveform(0);
            sim.Step(0.05);
            Assert.False(ValveCoil.Holds(coil, 0.25, true));
            source.Waveform = new DcWaveform(volts);
            sim.Step(0.05);
            _out.WriteLine($"{volts} V: coil at {coil.Thermal!.TemperatureC:0} °C, {coil.Current * 1000:0} mA of 250");
            Assert.InRange(coil.Thermal.TemperatureC, 90, 110);
            Assert.Equal(opens, ValveCoil.Holds(coil, 0.25, false));
        }

        /// <summary>A transistor that lets go of it without a diode across it: its drain is thrown up to its breakdown; with one it stays by its supply.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATransistorNeedsADiodeAcrossIt(bool diode)
        {
            var parts = new List<(string, string, string)>
            {
                ("dc-source", "voltage=12;rs=0.05", "V GND"), ("siggen-square", "frequency=10", "G GND"), ("gnd", "", "GND"), ("solenoid-valve-12v", "", "V D")
            };
            if (diode) parts.Add(("1n4007", "", "D V"));
            var sheet = SpiceExportTests.Circuit("t", parts.ToArray());
            var q = sheet.AddPart(Lib, "irlz44n", new GridPoint(400, 200));
            foreach (var (pin, net) in new[] { ("G", "G"), ("D", "D"), ("S", "GND") }) ToleranceAndSourceTests.Tie(sheet, q, pin, net);
            var compiled = CircuitCompiler.Compile(sheet, Lib);
            Assert.Equal(!diode, CircuitDiagnostics.Analyze(sheet, Lib).Any(d => d.Code == "NO_FLYBACK"));
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize();
            double most = 0;
            int drain = compiled.NodeByNet["D"];
            sim.Observe(new[] { drain }, t => most = Math.Max(most, sim.NodeVoltage(drain)));
            sim.Step(0.12);
            _out.WriteLine($"diode {diode}: the drain comes to {most:0.0} V");
            if (diode) Assert.InRange(most, 12.4, 13.5);
            else Assert.True(most > 50, most.ToString());
        }

        /// <summary>[bobin-sozu] A 12 V coil on far more is told by its voltage while it lasts, and as a coil when it has burnt: it was a resistor that should have been a stronger one.</summary>
        [Theory]
        [InlineData("solenoid-valve-12v", 12.0, false)]
        [InlineData("solenoid-valve-12v", 36.0, true)]
        [InlineData("electromagnet", 24.0, true)]
        public void TooMuchVoltageIsToldAsACoils(string part, double volts, bool over)
        {
            var sheet = SpiceExportTests.Circuit("t", ("dc-source", FormattableString.Invariant($"voltage={volts};rs=0"), "V GND"), ("gnd", "", "GND"));
            var u = sheet.AddPart(Lib, Lib.FindPreset(part) != null ? part : Lib.Presets.First(p => p.PartId == part).Id, new GridPoint(400, 200));
            ToleranceAndSourceTests.Tie(sheet, u, "+", "V");
            ToleranceAndSourceTests.Tie(sheet, u, "-", "GND");
            var compiled = CircuitCompiler.Compile(sheet, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-3, QuietMaxStep = 0.1 });
            sim.Initialize();
            var stress = new StressTracker();
            void Run(double seconds)
            {
                for (double t = 0; t < seconds; t += 0.1)
                {
                    sim.Step(0.1);
                    stress.Sample(compiled.Circuit, sim.Time);
                }
            }

            Run(2);
            var early = CircuitDiagnostics.Analyze(sheet, Lib, compiled, sim, stress).Where(d => d.Parts.Contains(u.RefDes)).ToList();
            foreach (var d in early) _out.WriteLine($"{d.Code}: {d.InEnglish().Detail}");
            if (!over)
            {
                Assert.Empty(early);
                return;
            }

            Assert.Contains("Coil voltage", Assert.Single(early, d => d.Code == "OVER_RATING").InEnglish().Detail);
            Run(900);   // [paket-isi] nine times its power in its own weight: minutes
            var gone = Assert.Single(CircuitDiagnostics.Analyze(sheet, Lib, compiled, sim, stress), d => d.Code == "FAILED").InEnglish();
            _out.WriteLine($"{gone.Title} | {gone.Detail} | {gone.Suggestion}");
            Assert.Equal(EventCodes.InductorBurnt, compiled.DevicesOf(u.RefDes).OfType<Coil>().Single().FailureCode);
            Assert.Contains("wound for 12 V", gone.Detail);
            Assert.Contains("coil is wound for this voltage", gone.Suggestion);
        }

        /// <summary>The coils of a machine's valve hang between their pin and the ground: switched from above, they need a diode too.</summary>
        [Fact]
        public void AMachinesValveIsToldOfItsDiode()
        {
            var sheet = SpiceExportTests.Circuit("t", ("dc-source", "voltage=24", "V GND"), ("dc-source", "voltage=24", "G GND"), ("gnd", "", "GND"));
            var cylinder = sheet.AddPart(Lib, Lib.Presets.First(p => p.PartId == "pneumatic-cylinder").Id, new GridPoint(400, 200));
            var q = sheet.AddPart(Lib, Lib.Presets.First(p => Lib.Find(p.PartId)?.Symbol == SymbolKind.Pmos).Id, new GridPoint(200, 200));
            foreach (var (pin, net) in new[] { ("G", "G"), ("D", "Y"), ("S", "V") }) ToleranceAndSourceTests.Tie(sheet, q, pin, net);
            foreach (var (pin, net) in new[] { ("SOL", "Y"), ("GND", "GND") }) ToleranceAndSourceTests.Tie(sheet, cylinder, pin, net);
            var told = Assert.Single(CircuitDiagnostics.Analyze(sheet, Lib), d => d.Code == "NO_FLYBACK");
            Assert.Equal(cylinder.RefDes, told.Parts[0]);
            var diode = sheet.AddPart(Lib, "1n4007", new GridPoint(300, 300));
            ToleranceAndSourceTests.Tie(sheet, diode, "K", "Y");
            ToleranceAndSourceTests.Tie(sheet, diode, "A", "GND");
            Assert.DoesNotContain(CircuitDiagnostics.Analyze(sheet, Lib), d => d.Code == "NO_FLYBACK");
        }
    }
}
