using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gurultu-analizi] Circuit noise analysis (SPICE's .NOISE) against the closed forms: a resistor's 4kTR, an RC's kT/C over
    /// all frequencies whatever R, a diode's shot noise 2qI through its r_d = nV_T/I, a MOSFET's channel ⁸⁄₃kT·g_m, and an
    /// op-amp's noise gain with the data sheet's input noise (NE5532: 5 nV/√Hz and 0.7 pA/√Hz at 1 kHz, 8 and 2.7 at 30 Hz).
    /// </summary>
    [Trait("Category", "Analog")]
    public class NoiseAnalysisTests
    {
        private const double K = 1.380649e-23, Q = 1.602176634e-19, T = 298.15;
        private readonly ITestOutputHelper _out;

        public NoiseAnalysisTests(ITestOutputHelper output) => _out = output;

        private static AnalogSimulator Solve(AnalogCircuit c)
        {
            var sim = new AnalogSimulator(c);
            sim.Initialize(InitialState.OperatingPoint);
            return sim;
        }

        [Fact]
        public void AResistorsNoiseIsFourKTR()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a");
            c.Add(new Resistor("R1", a, 0, 1000));
            var noise = Solve(c).Noise(a, 0, new[] { 10.0, 1e3, 1e5 });
            double expected = Math.Sqrt(4 * K * T * 1000);
            _out.WriteLine($"1 kΩ at 25 °C: {noise.Points[1].Output * 1e9:0.0000} nV/√Hz (√(4kTR) {expected * 1e9:0.0000})");
            ValidationRecord.Row("el.noise-resistor", expected * 1e9, noise.Points[1].Output * 1e9, "nV/√Hz", 4, 2);
            foreach (var p in noise.Points) Assert.Equal(expected, p.Output, 15);
            Assert.Equal(("R1", "thermal"), noise.Points[0].Contributions.Keys.Single());
        }

        [Fact]
        public void AnRcsNoiseOverAllFrequenciesIsKTOverCWhateverTheResistor()
        {
            const double C = 1e-9;
            foreach (double r in new[] { 1e3, 1e6 })
            {
                var c = new AnalogCircuit();
                int a = c.Node("a");
                c.Add(new Resistor("R1", a, 0, r));
                c.Add(new Capacitor("C1", a, 0, C));
                double fc = 1 / (2 * Math.PI * r * C);
                var noise = Solve(c).Noise(a, 0, AnalogSimulator.Decades(fc * 1e-4, fc * 1e4, 40));
                double expected = Math.Sqrt(K * T / C);
                _out.WriteLine($"R {r:0} Ω: {noise.OutputRms * 1e6:0.0000} µV RMS (√(kT/C) {expected * 1e6:0.0000} µV), corner {fc:0.0} Hz");
                if (r == 1e3) ValidationRecord.Row("el.noise-ktc", expected * 1e6, noise.OutputRms * 1e6, "µV", 3, 2);
                Assert.InRange(noise.OutputRms / expected, 0.998, 1.0005);   // the band leaves out 2/π·10⁻⁴ of it
            }
        }

        [Fact]
        public void ADiodesShotNoiseIsTwoQIThroughItsResistance()
        {
            var c = new AnalogCircuit();
            int a = c.Node("a");
            c.Add(new CurrentSource("I1", a, 0, 1e-3));   // pushes 1 mA into the diode
            var d = c.Add(new Diode("D1", a, 0));
            var noise = Solve(c).Noise(a, 0, new[] { 1e3 });
            double rd = d.Ideality * K * T / Q / Math.Abs(d.Current), expected = Math.Sqrt(2 * Q * Math.Abs(d.Current)) * rd;
            _out.WriteLine($"1 mA: r_d {rd:0.000} Ω, {noise.Points[0].Output * 1e9:0.0000} nV/√Hz (√(2qI)·r_d {expected * 1e9:0.0000})");
            ValidationRecord.Row("el.noise-shot", expected * 1e9, noise.Points[0].Output * 1e9, "nV/√Hz", 3, 2);
            Assert.InRange(noise.Points[0].Output / expected, 0.99, 1.01);
        }

        [Fact]
        public void AMosfetsChannelNoiseIsEightThirdsKTGm()
        {
            const double Rd = 1000, Kp = 2e-3;
            var c = new AnalogCircuit();
            int vdd = c.Node("vdd"), g = c.Node("g"), dr = c.Node("d");
            c.Add(new VoltageSource("VDD", vdd, 0, 10));
            c.Add(new VoltageSource("VG", g, 0, 3));
            c.Add(new Resistor("RD", vdd, dr, Rd));
            var m = c.Add(new Mosfet("M1", dr, g, 0) { Threshold = 2, Transconductance = Kp, ChannelModulation = 0 });
            var noise = Solve(c).Noise(dr, 0, new[] { 1e3 });
            double gm = Kp * (3 - 2);
            double expected = Math.Sqrt(8.0 / 3 * K * T * gm * Rd * Rd + 4 * K * T * Rd);
            _out.WriteLine($"I_D {m.DrainCurrent * 1e3:0.000} mA, g_m {gm * 1e3:0.00} mS: {noise.Points[0].Output * 1e9:0.000} nV/√Hz (√(⁸⁄₃kT·g_m·R_D² + 4kT·R_D) {expected * 1e9:0.000})");
            ValidationRecord.Row("el.noise-mosfet", expected * 1e9, noise.Points[0].Output * 1e9, "nV/√Hz", 3, 2);
            Assert.InRange(noise.Points[0].Output / expected, 0.995, 1.005);
        }

        [Fact]
        public void AnOpAmpsNoiseFollowsItsNoiseGain()
        {
            const double R1 = 1000, R2 = 10000, G = 1 + R2 / R1;
            var c = new AnalogCircuit();
            int vp = c.Node("vp"), vn = c.Node("vn"), inp = c.Node("in"), inv = c.Node("inv"), output = c.Node("out");
            c.Add(new VoltageSource("VP", vp, 0, 15));
            c.Add(new VoltageSource("VN", vn, 0, -15));
            c.Add(new VoltageSource("VIN", inp, 0, 0));
            c.Add(new Resistor("R1", inv, 0, R1));
            c.Add(new Resistor("R2", output, inv, R2));
            c.Add(new OpAmp("U1", inp, inv, output, vp, vn)
            {
                GainBandwidth = 10e6, SwingLow = 1.8, SwingHigh = 1.8,
                VoltageNoise = 4.878e-9, VoltageNoiseCorner = 50.69, CurrentNoise = 0.5289e-12, CurrentNoiseCorner = 751.9   // the two points fitted
            });
            var noise = Solve(c).Noise(output, 0, new[] { 30.0, 1e3 }, "VIN");
            // the data sheet's two points
            foreach (var (p, en, inoise) in new[] { (noise.Points[0], 8e-9, 2.7e-12), (noise.Points[1], 5e-9, 0.7e-12) })
            {
                double expected = Math.Sqrt(G * G * en * en + inoise * inoise * R2 * R2 + 4 * K * T * R2 * R2 / R1 + 4 * K * T * R2);
                _out.WriteLine($"{p.Frequency:0} Hz: {p.Output * 1e9:0.00} nV/√Hz out (noise gain formula {expected * 1e9:0.00}), {p.Input * 1e9:0.000} nV/√Hz at the input, gain {p.Gain:0.0000}; "
                               + string.Join(", ", p.Contributions.Select(kv => $"{kv.Key.Part} {kv.Key.Kind} {Math.Sqrt(kv.Value) * 1e9:0.00}")));
                Assert.InRange(p.Output / expected, 0.99, 1.01);
                Assert.InRange(p.Gain, G * 0.995, G * 1.0005);
                Assert.Equal(p.Output / p.Gain, p.Input, 15);
            }

            ValidationRecord.Row("el.noise-opamp", Math.Sqrt(G * G * 25e-18 + 0.49e-24 * R2 * R2 + 4 * K * T * R2 * R2 / R1 + 4 * K * T * R2) * 1e9, noise.Points[1].Output * 1e9, "nV/√Hz", 2, 2);
        }

        [Fact]
        public void TheApiGivesTheDraftsNoiseAndItsSources()
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, string args = "{}")
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!;
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Ok("circuit.new");
            Ok("circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"psu-5v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"10k\"}},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"10k\"}},"
                                   + "{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R1.A\",\"net\":\"IN\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"R2.A\",\"net\":\"OUT\"},{\"op\":\"net\",\"pins\":[\"R2.B\",\"V1.-\"],\"name\":\"GND\"}]}");
            var r = Ok("circuit.noise", "{\"output\":\"OUT\",\"source\":\"V1\",\"from\":10,\"to\":1e5,\"per_decade\":10}");
            double density = Math.Sqrt(4 * K * T * 5000);   // the two 10 kΩ in parallel: the source is a short for noise
            Assert.Equal(density * 1e9, (double)r["output_nv"]![0]!, 6);
            Assert.Equal(0.5, (double)r["gain"]![0]!, 5);   // the supply's own small resistance
            Assert.Equal(2 * density * 1e9, (double)r["input_nv"]![0]!, 4);
            Assert.InRange((double)r["rms_uv"]! / (density * 1e6 * Math.Sqrt(1e5 - 10)), 0.9999, 1.0001);
            var parts = (JsonArray)r["parts"]!;
            Assert.Equal(new[] { "R1", "R2" }, parts.Select(x => (string)x!["part"]!).OrderBy(x => x));
            Assert.All(parts, x => Assert.Equal(0.5, (double)x!["share"]!, 5));
            Assert.Equal("thermal", (string)r["kinds"]![0]!["kind"]!);

            var ac = Ok("circuit.ac", "{\"source\":\"V1\",\"output\":\"OUT\",\"from\":10,\"to\":1e5}");
            Assert.All((JsonArray)ac["db"]!, x => Assert.Equal(20 * Math.Log10(0.5), (double)x!, 4));
            var bad = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"circuit.noise\",\"params\":{\"output\":\"NOPE\"}}")!)!;
            Assert.Contains("OUT", bad["error"]!.ToJsonString());   // the nets it has are named
        }
    }
}
