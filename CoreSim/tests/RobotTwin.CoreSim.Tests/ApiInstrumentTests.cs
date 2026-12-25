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
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Instruments;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [alet-api] The oscilloscope, its decoder and the multimeter through the API: they read what circuits of known answer carry,
    /// load them as the real ones do, leave them as they were when they are taken off, and are there again after a reset, a
    /// restore and an edit.
    /// </summary>
    public class ApiInstrumentTests
    {
        private static readonly int Scale = int.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_HUNT"), out int n) && n > 0 ? n : 1;

        private readonly ITestOutputHelper _out;

        public ApiInstrumentTests(ITestOutputHelper output) => _out = output;

        private static string T(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static JsonObject Send(ApiSession s, string method, string args = "{}")
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonObject Error(ApiSession s, string method, string args)
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] != null, method + " should fail: " + r.ToJsonString());
            return r["error"]!.AsObject();
        }

        private static double D(JsonNode? n) => n == null ? double.NaN : (double)n;

        /// <summary>A generator behind a resistor: "OUT" over a load of its own to ground.</summary>
        private static ApiSession Divider(string generator, double series, double load, bool run = true)
        {
            var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"signal-generator\",\"ref\":\"V1\",\"params\":{" + generator + ",\"rs\":\"0\"}},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R1\",\"params\":{\"resistance\":\"" + T(series) + "\"}},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R2\",\"params\":{\"resistance\":\"" + T(load) + "\"}},"
                + "{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R1.A\",\"net\":\"IN\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"R2.A\",\"net\":\"OUT\"},"
                + "{\"op\":\"net\",\"pins\":[\"V1.-\",\"R2.B\"],\"name\":\"GND\"}]}");
            if (run) Ok(s, "circuit.run", "{\"max_step\":2e-5}");
            return s;
        }

        private static JsonObject Channel(JsonNode read, int channel) => read["channels"]!.AsArray().Select(x => x!.AsObject()).Single(x => (int)x["channel"]! == channel);

        [Fact]
        public void AProbeReadsANetAndLoadsIt()
        {
            var random = new Random(4711);
            for (int k = 0; k < 12 * Scale; k++)
            {
                double f = Math.Round(100 * Math.Pow(10, random.NextDouble())), duty = 0.2 + 0.6 * random.NextDouble(), amplitude = 1 + 9 * random.NextDouble();
                double series = Math.Pow(10, 3 + 1.7 * random.NextDouble()), load = series * (0.5 + 3 * random.NextDouble());
                int probe = random.Next(2) == 0 ? 1 : 10;
                using var s = Divider("\"shape\":\"square\",\"frequency\":\"" + T(f) + "\",\"amplitude\":\"" + T(amplitude) + "\",\"duty\":\"" + T(duty) + "\"", series, load);
                Ok(s, "sim.step", "{\"duration\":0.004}");   // it goes on a circuit that runs already
                Ok(s, "scope.set", "{\"channels\":[{\"net\":\"OUT\",\"probe\":" + probe + "},{\"part\":\"R1\"},{\"net\":\"IN\",\"reference\":\"OUT\"}]}");
                Ok(s, "sim.step", "{\"duration\":" + T(8 / f) + "}");
                var read = Ok(s, "scope.read");
                double input = probe == 1 ? 1e6 : 10e6;
                double both = 1 / (1 / load + 1 / input + 1 / 10e6 * 0), top = amplitude * both / (both + 1 / (1 / series + 1 / 10e6));
                var ch = Channel(read, 1);
                string at = $"#{k} f {f} duty {duty:F3} {amplitude:F2} V {series:F0}/{load:F0} Ω {probe}×: " + ch.ToJsonString();
                Assert.True(Math.Abs(D(ch["top"]) - top) < 0.03 * top, at + " top " + top);
                Assert.True(Math.Abs(D(ch["base"])) < 0.03 * top, at);
                Assert.True(Math.Abs(D(ch["frequency"]) - f) < 0.01 * f, at);
                Assert.True(Math.Abs(D(ch["duty"]) - duty) < 0.02, at);
                Assert.False((bool)ch["clipped"]!, at);
                var current = Channel(read, 2);
                Assert.Equal("A", (string)current["unit"]!);
                double drop = amplitude - top;
                if (drop / series > 0.02) Assert.True(Math.Abs(D(current["peak_to_peak"]) - drop / series) < 0.1 * drop / series, at + current.ToJsonString());
                // by its mean: at an edge the whole step stands over R1 until the probe's own capacitance has charged
                Assert.True(Math.Abs(D(Channel(read, 3)["mean"]) - duty * drop) < 0.03 * amplitude, at + Channel(read, 3).ToJsonString() + " drop " + drop);
                Assert.True((string)read["status"]! == "triggered", at + " " + read["status"] + " " + read["trigger"]!.ToJsonString() + " s/div " + read["seconds_per_div"] + " start " + read["start"] + " time " + read["time"]);
            }
        }

        [Fact]
        public void TheCircuitIsItselfAgainWithoutThem()
        {
            using var s = Divider("\"shape\":\"sine\",\"frequency\":\"50\",\"amplitude\":\"0\",\"offset\":\"5\"", 1e6, 1e6);
            Ok(s, "sim.step", "{\"duration\":0.01}");
            double bare = D(Ok(s, "circuit.voltage", "{\"node\":\"OUT\"}"));
            Assert.Equal(2.5, bare, 5);
            Ok(s, "scope.set", "{\"channels\":[{\"net\":\"OUT\",\"probe\":1}]}");
            Ok(s, "meter.set", "{\"red\":\"OUT\"}");
            Ok(s, "sim.step", "{\"duration\":0.05}");
            double both = D(Ok(s, "circuit.voltage", "{\"node\":\"R2:A\"}"));   // the same net by its pin
            Assert.Equal(5 / 1e6 / (1 / 1e6 + 1 / 1e6 + 1 / 1e6 + 1 / 10e6), both, 4);
            Assert.Contains("~DMM:V", ((JsonObject)Ok(s, "circuit.signals")).Select(kv => kv.Key));
            Ok(s, "scope.set", "{\"off\":true}");
            Ok(s, "meter.set", "{\"off\":true}");
            Ok(s, "sim.step", "{\"duration\":0.05}");
            Assert.True(Math.Abs(bare - D(Ok(s, "circuit.voltage", "{\"node\":\"OUT\"}"))) < 1e-7);   // R1 is warmer by the current they took
            Assert.DoesNotContain("~DMM:V", ((JsonObject)Ok(s, "circuit.signals")).Select(kv => kv.Key));
            Assert.Equal("no_instrument", (string)Error(s, "scope.read", "{}")["data"]!["reason"]!);
            Assert.Equal("no_instrument", (string)Error(s, "meter.read", "{}")["data"]!["reason"]!);
        }

        [Fact]
        public void AMeterReadsInEveryFunction()
        {
            var random = new Random(97);
            for (int k = 0; k < 4 * Scale; k++)
            {
                double series = Math.Pow(10, 2 + 2 * random.NextDouble()), load = series * (0.5 + 2 * random.NextDouble());
                double f = Math.Round(60 + 900 * random.NextDouble()), amplitude = 1 + 8 * random.NextDouble(), offset = 2 * random.NextDouble();
                using var s = Divider("\"shape\":\"sine\",\"frequency\":\"" + T(f) + "\",\"amplitude\":\"" + T(amplitude) + "\",\"offset\":\"" + T(offset) + "\"", series, load);
                double part = load / (series + load);

                JsonObject Read(string set, double seconds = 1.7)
                {
                    Ok(s, "meter.set", set);
                    Ok(s, "sim.step", "{\"duration\":" + T(seconds) + "}");
                    return Ok(s, "meter.read").AsObject();
                }

                void Near(double expected, JsonObject read, double percent, double digits, string unit)
                {
                    Assert.Equal(unit, (string)read["unit"]!);
                    Assert.True((bool)read["valid"]!, read.ToJsonString());
                    Assert.True(Math.Abs(D(read["value"]) - expected) <= percent / 100 * Math.Abs(expected) + digits, $"#{k} f {f} expected {expected:G6} " + read.ToJsonString());
                }

                // its converter adds up over 0.3 s: of a ripple that is no whole number of periods there, the last piece is left
                Near(offset * part, Read("{\"red\":\"OUT\",\"black\":\"GND\"}"), 0.6, 0.005 + amplitude * part / (Math.PI * f * 0.3), "V");
                Near(amplitude * part / Math.Sqrt(2), Read("{\"mode\":\"acv\"}"), 1.5, 0.01, "V");
                Near(f, Read("{\"mode\":\"freq\"}", 2.5), 0.3, 0.2, "Hz");
                // over R1 its shunt takes the resistor's current
                var amps = Read("{\"red\":\"IN\",\"black\":\"OUT\",\"mode\":\"aca\"}");
                Assert.Equal("ma", (string)amps["jack"]!);
                double shunt = MultimeterSpec.Ranges(MultimeterMode.AcCurrent).Single(r => r.Label == (string)amps["range"]!).Aux;
                Near(amplitude / (load + shunt * series / (shunt + series)) * series / (shunt + series) / Math.Sqrt(2), amps, 1.6, 2e-5, "A");
                // a range too small for it says so, null lets it choose again
                Assert.True((bool)Read("{\"red\":\"IN\",\"black\":\"GND\",\"mode\":\"acv\",\"range\":0.4}")["overload"]!);
                Near(amplitude / Math.Sqrt(2), Read("{\"range\":null}"), 1.5, 0.05, "V");
                // resistance in a circuit that is live is no reading, and it says why in English
                var ohm = Read("{\"mode\":\"ohm\",\"red\":\"OUT\"}");
                Assert.StartsWith("The circuit is live!", (string)ohm["warning"]!);
            }
        }

        [Fact]
        public void TheOneOnTheSchematicIsSetAndRead()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R1\",\"params\":{\"resistance\":\"4700\"}},{\"op\":\"add_part\",\"part\":\"multimeter\",\"ref\":\"XMM1\"},"
                + "{\"op\":\"connect\",\"a\":\"XMM1.VΩ\",\"b\":\"R1.A\",\"net\":\"A\"},{\"op\":\"net\",\"pins\":[\"XMM1.COM\",\"R1.B\"],\"name\":\"GND\"}]}");
            Ok(s, "circuit.run");
            Ok(s, "meter.set", "{\"part\":\"XMM1\",\"mode\":\"ohm\"}");
            Ok(s, "sim.step", "{\"duration\":2.5}");
            var placed = Ok(s, "meter.read", "{\"part\":\"XMM1\"}");
            Assert.True(Math.Abs(D(placed["value"]) - 4700) < 60, placed.ToJsonString());
            Assert.Equal("invalid_param", (string)Error(s, "meter.set", "{\"part\":\"XMM1\",\"red\":\"A\"}")["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Error(s, "meter.read", "{\"part\":\"R1\"}")["data"]!["reason"]!);
        }

        [Fact]
        public void ASpectrumAndADecoderReadTheScreen()
        {
            // 0x55 again and again: its bits and its start and stop make a square wave of half the baud rate
            using var s = Divider("\"shape\":\"square\",\"frequency\":\"4800\",\"amplitude\":\"5\",\"duty\":\"0.5\"", 100, 1e6);
            Ok(s, "scope.set", "{\"channels\":[{\"net\":\"OUT\"}],\"decode\":{\"protocol\":\"uart\",\"baud\":9600},\"seconds_per_div\":0.001}");
            Ok(s, "sim.step", "{\"duration\":0.03}");
            var read = Ok(s, "scope.read", "{\"points\":200}");
            var bytes = read["decoded"]!.AsArray().Where(x => !(bool)x!["error"]!).ToList();
            Assert.True(bytes.Count >= 6, read.ToJsonString());
            Assert.All(bytes, b => Assert.Equal(0x55, (int)b!["value"]!));
            Assert.Equal(200, read["channels"]![0]!["trace"]!["low"]!.AsArray().Count);

            Ok(s, "scope.set", "{\"decode\":null,\"math\":{\"function\":\"fft\"},\"seconds_per_div\":0.002}");
            read = Ok(s, "scope.read");
            Assert.Null(read["decoded"]);
            Assert.Equal(4800, D(read["math"]!["peak_hz"]), 0);   // the memory is read again with the new time, without a step
            double line = 5 * 2 / Math.PI / Math.Sqrt(2);
            Assert.True(Math.Abs(D(read["math"]!["peak_db"]) - 20 * Math.Log10(line)) < 0.2, read["math"]!.ToJsonString());
        }

        [Fact]
        public void SingleWaitsForItsEdgeAndHoldsIt()
        {
            using var s = Divider("\"shape\":\"square\",\"frequency\":\"2\",\"amplitude\":\"5\",\"duty\":\"0.25\"", 100, 1e4);
            Ok(s, "sim.step", "{\"duration\":0.2}");
            var set = Ok(s, "scope.set", "{\"channels\":[{\"net\":\"OUT\"}],\"seconds_per_div\":1e-3,\"trigger\":{\"level\":2.5},\"acquire\":\"single\"}");
            Assert.Equal("waiting", (string)set["status"]!);
            var read = Ok(s, "scope.read");
            Assert.Null(read["start"]);
            Assert.Contains("trigger", (string)read["note"]!);
            Ok(s, "sim.step", "{\"duration\":0.2}");
            Assert.Equal("waiting", (string)Ok(s, "scope.read")["status"]!);
            Ok(s, "sim.step", "{\"duration\":0.7}");   // its edges are at 0.5 and at 1.0 s
            read = Ok(s, "scope.read");
            Assert.Equal("stopped", (string)read["status"]!);
            Assert.Equal(0.5, D(read["trigger"]!["time"]), 4);
            Assert.Equal(0.495, D(read["start"]), 4);
            Ok(s, "sim.step", "{\"duration\":0.5}");
            Assert.Equal(0.5, D(Ok(s, "scope.read")["trigger"]!["time"]), 4);
        }

        [Fact]
        public void TheyAreThereAfterAResetARestoreAndAnEdit()
        {
            using var s = Divider("\"shape\":\"sine\",\"frequency\":\"200\",\"amplitude\":\"3\"", 1e3, 1e4);
            Ok(s, "sim.step", "{\"duration\":0.02}");
            Ok(s, "scope.set", "{\"channels\":[{\"net\":\"OUT\",\"label\":\"filter\"},{\"part\":\"R1\"}],\"trigger\":{\"slope\":\"falling\"}}");
            Ok(s, "meter.set", "{\"red\":\"IN\",\"mode\":\"acv\"}");
            Ok(s, "sim.step", "{\"duration\":0.4}");
            string snapshot = (string)Ok(s, "sim.snapshot")["id"]!, checkpoint = (string)Ok(s, "sim.checkpoint")["id"]!;

            string Go()
            {
                Ok(s, "sim.step", "{\"duration\":0.7}");
                var o = Ok(s, "scope.read", "{\"points\":50}").AsObject();
                foreach (var ch in o["channels"]!.AsArray()) ch!.AsObject().Remove("position");
                return Ok(s, "meter.read")["value"]!.ToJsonString() + " " + D(o["channels"]![0]!["frequency"]).ToString("F1", CultureInfo.InvariantCulture)
                    + " " + D(o["trigger"]!["time"]).ToString("F6", CultureInfo.InvariantCulture) + " " + (string)o["channels"]![0]!["label"]!
                    + " " + D(Ok(s, "circuit.voltage", "{\"node\":\"OUT\"}")).ToString("F9", CultureInfo.InvariantCulture);
            }

            string first = Go();
            Ok(s, "sim.restore", "{\"id\":\"" + snapshot + "\"}");
            Assert.Equal(first, Go());
            Ok(s, "sim.checkpoint_restore", "{\"id\":\"" + checkpoint + "\"}");
            Assert.Equal(first, Go());
            Ok(s, "world.reset");
            string reset = Go();
            Assert.Contains("200.0", reset);
            Assert.Contains("filter", reset);

            // the draft goes on and is run again: the probes stay on the nets there still are
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"set\",\"ref\":\"V1\",\"params\":{\"frequency\":\"500\"}},{\"op\":\"remove\",\"ref\":\"R1\"},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R7\",\"params\":{\"resistance\":\"100\"}},{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R7.A\"},{\"op\":\"connect\",\"a\":\"R7.B\",\"b\":\"R2.A\",\"net\":\"OUT\"}]}");
            var run = Ok(s, "circuit.run", "{\"max_step\":2e-5}");
            Assert.Contains("CH2 (R1)", run["warnings"]!.ToJsonString());
            Ok(s, "sim.step", "{\"duration\":0.05}");
            var read = Ok(s, "scope.read");
            Assert.Single(read["channels"]!.AsArray());
            Assert.Equal(500, D(Channel(read, 1)["frequency"]), 0);
        }

        /// <summary>In a world a net is "object:pin" and a part its object's name; the circuit is solved beside the bodies.</summary>
        [Fact]
        public void InAWorldTheyGoOnTheObjectsPins()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[100,100,100],\"position\":[0.5,0,0.3],\"name\":\"Kutu\",\"mass_g\":1000}," +
                "{\"op\":\"add_part\",\"part\":\"signal-generator\",\"position\":[-0.2,0,0],\"name\":\"Gen\",\"fixed\":true,\"params\":{\"shape\":\"sine\",\"frequency\":40,\"amplitude\":5,\"rs\":0}}," +
                "{\"op\":\"add_part\",\"part\":\"resistor\",\"position\":[-0.4,0,0],\"name\":\"R\",\"fixed\":true,\"params\":{\"resistance\":\"1k\"}}," +
                "{\"op\":\"connect\",\"a\":\"Gen:+\",\"b\":\"R:A\"},{\"op\":\"connect\",\"a\":\"R:B\",\"b\":\"Gen:-\"}]}");
            Ok(s, "sim.step", "{\"duration\":0.05}");
            string bare = (string)Ok(s, "sim.checkpoint")["id"]!;
            Ok(s, "scope.set", "{\"channels\":[{\"net\":\"R:A\",\"reference\":\"R:B\",\"label\":\"over R\"},{\"part\":\"R\"}]}");
            Ok(s, "meter.set", "{\"red\":\"Gen:+\",\"black\":\"Gen:-\",\"mode\":\"acv\"}");
            void Reads(double seconds, double frequency)
            {
                Ok(s, "sim.step", "{\"duration\":" + T(seconds) + "}");
                var read = Ok(s, "scope.read");
                Assert.Equal("over R", (string)Channel(read, 1)["label"]!);
                Assert.True(Math.Abs(D(Channel(read, 1)["frequency"]) - frequency) < 0.02 * frequency, read.ToJsonString());
                Assert.True(Math.Abs(D(Channel(read, 1)["peak_to_peak"]) - 10) < 0.5, read.ToJsonString());
                Assert.True(Math.Abs(D(Channel(read, 2)["rms"]) - 0.005 / Math.Sqrt(2)) < 0.0001, read.ToJsonString());   // its clamp has 0.4 mA of noise
                if (seconds > 1) Assert.True(Math.Abs(D(Ok(s, "meter.read")["value"]) - 5 / Math.Sqrt(2)) < 0.06);
            }

            Reads(1.6, 40);

            // an edit builds the world anew: they are on it, and so after it is taken back
            var edited = Ok(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Gen\",\"params\":{\"frequency\":80}}]}");
            Assert.Null(edited["warnings"]);
            Reads(0.3, 80);
            Ok(s, "world.undo");
            Reads(0.3, 40);
            Assert.DoesNotContain("CH", Ok(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Kutu\",\"name\":\"Kasa\"}]}")["warnings"]?.ToJsonString() ?? "");
            Assert.Contains("CH1", Ok(s, "world.edit", "{\"ops\":[{\"op\":\"remove\",\"id\":\"R\"}]}")["warnings"]!.ToJsonString());
        }

        /// <summary>A checkpoint of before they were put on is the run without them; looking at a screen changes nothing of a run.</summary>
        [Fact]
        public void ACheckpointHasTheInstrumentsOfItsMoment()
        {
            using var s = Divider("\"shape\":\"sine\",\"frequency\":\"200\",\"amplitude\":\"3\"", 1e6, 1e6);
            Ok(s, "sim.step", "{\"duration\":0.02}");
            string bare = (string)Ok(s, "sim.checkpoint")["id"]!, snapshot = (string)Ok(s, "sim.snapshot")["id"]!;
            double Out()
            {
                Ok(s, "sim.step", "{\"duration\":0.0012}");
                return D(Ok(s, "circuit.voltage", "{\"node\":\"OUT\"}"));
            }

            double alone = Out();
            Ok(s, "scope.set", "{\"channels\":[{\"net\":\"OUT\",\"probe\":1}]}");
            string on = (string)Ok(s, "sim.checkpoint")["id"]!;
            double loaded = Out();
            foreach (string id in new[] { bare, snapshot })
            {
                Ok(s, id == bare ? "sim.checkpoint_restore" : "sim.restore", "{\"id\":\"" + id + "\"}");
                Assert.Equal(alone, Out(), 9);
                Assert.Equal("no_instrument", (string)Error(s, "scope.read", "{}")["data"]!["reason"]!);
                Ok(s, "scope.set", "{\"channels\":[{\"net\":\"IN\"}]}");   // and one can be put on it
                Ok(s, "sim.step", "{\"duration\":0.02}");
                Assert.Equal(200, D(Channel(Ok(s, "scope.read"), 1)["frequency"]), 0);
                Ok(s, "scope.set", "{\"off\":true}");
            }

            Ok(s, "sim.checkpoint_restore", "{\"id\":\"" + on + "\"}");
            for (int i = 0; i < 5; i++) Ok(s, "scope.read", "{\"points\":100}");
            Assert.Equal(loaded, Out(), 9);
        }

        /// <summary>
        /// A channel that is turned over or shows its ripple alone is scaled by what its screen shows: AUTO centred it on the signal as
        /// it was recorded, so an inverted 5 V stood two screens away.
        /// </summary>
        [Fact]
        public void AChannelFitsTheScreenWhateverItsCoupling()
        {
            var random = new Random(31);
            for (int k = 0; k < 200 * Scale; k++)
            {
                double offset = (random.NextDouble() - 0.5) * 20, amplitude = Math.Pow(10, -1 + 2 * random.NextDouble()), f = Math.Pow(10, 1.5 + 3 * random.NextDouble());
                var src = new SampleBuffer();
                double now = 0.25, step = Math.Max(1e-6, Math.Min(1 / f / 40, 1e-3));
                for (double t = 0; t < now; t += step) src.Add(t, offset + amplitude * Math.Sin(2 * Math.PI * f * t));
                var scope = new Oscilloscope(4) { NoiseEnabled = false };
                var ch = scope.Channels[0];
                (ch.Source, ch.Enabled, ch.Invert) = (src, true, random.Next(2) == 0);
                ch.Coupling = random.Next(2) == 0 ? ScopeCoupling.AC : ScopeCoupling.DC;
                bool auto = random.Next(3) == 0;
                if (auto) scope.Autoset(now);
                else Assert.True(scope.AutoScaleChannel(ch, now, true));
                scope.ResetTriggerScan();
                var frame = scope.Acquire(now)!;
                var trace = frame.TraceOf(ch)!;
                string at = $"#{k} {offset:F2} ± {amplitude:F2} V {f:F0} Hz {ch.Coupling} invert {ch.Invert} autoset {auto}: {ch.Scale} V/div at {ch.Position}";
                Assert.False(trace.Clipped, at);
                double mid = ((ch.Invert ? -1 : 1) * (ch.Coupling == ScopeCoupling.AC ? 0 : offset)) / ch.Scale + ch.Position;
                Assert.True(Math.Abs(mid) + amplitude / ch.Scale <= 4.01, at);
                double periods = 10 * scope.SecondsPerDiv * f;
                if (auto) Assert.True(periods > 2.45 && periods < 6.3, at + " " + periods + " periods on the screen");
                double own = Oscilloscope.SuggestSecondsPerDiv(ch, now) * 10 * f;
                Assert.True(own > 2.45 && own < 6.3, at + " " + own + " periods suggested");
            }
        }

        /// <summary>
        /// An edge is timed where it is: one that fell between two samples was timed from the edge before it, a period too long.
        /// </summary>
        [Fact]
        public void AnEdgeIsTimedOnItsOwn()
        {
            var random = new Random(77);
            for (int k = 0; k < 200 * Scale; k++)
            {
                double period = 1e-3, duty = 0.2 + 0.6 * random.NextDouble(), rise = Math.Pow(10, -8 + 4 * random.NextDouble()), fall = Math.Pow(10, -8 + 4 * random.NextDouble());
                var src = new SampleBuffer();
                for (int i = 0; i < 12; i++)
                {
                    double at0 = (i + 0.3) * period;
                    if (i == 0) src.Add(0, 0);
                    src.Add(at0, 0);
                    src.Add(at0 + rise, 5);
                    src.Add(at0 + duty * period, 5);
                    src.Add(at0 + duty * period + fall, 0);
                }

                var scope = new Oscilloscope(4) { NoiseEnabled = false, SecondsPerDiv = random.Next(2) == 0 ? 2e-4 : 5e-4, TriggerLevel = 2.5, RecordLength = 20_000 };
                var ch = scope.Channels[0];
                (ch.Source, ch.Enabled, ch.Scale, ch.Position) = (src, true, 1, -2.5);
                var frame = scope.Acquire(11.2e-3)!;
                var m = frame.TraceOf(ch)!.Measurements;
                string at = $"#{k} rise {rise:G3} fall {fall:G3} duty {duty:F2} dt {frame.SampleInterval:G2}: {m.RiseTime:G4} {m.FallTime:G4}";
                Assert.True(Math.Abs(m.RiseTime - 0.8 * rise) < 0.02 * rise + 2 * frame.SampleInterval, at);
                Assert.True(Math.Abs(m.FallTime - 0.8 * fall) < 0.02 * fall + 2 * frame.SampleInterval, at);
            }
        }

        /// <summary>
        /// A board's serial line on a pin nothing is wired to costs the circuit no steps; with a probe on it every edge is there to be
        /// decoded, and when the probe is taken off it costs none again.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AProbeOnAFreePinHearsItsSerialLine(bool parts)
        {
            const string text = "ax=0.012 v=1.234\r\n";
            const double baud = 115200, call = 1e-3;
            var sch = new Schematic();
            var esp = sch.AddPart(PartLibrary.Default, "esp32-devkit-v1", new GridPoint(0, 0));
            var ground = PartLibrary.Default.Get(esp.PartId).FindPin("GND1")!;
            sch.Labels.Add(new NetLabel { Name = "GND", Position = esp.Transform(ground.X, ground.Y) });
            var compiled = CircuitCompiler.Compile(sch, PartLibrary.Default);
            var tx = compiled.Device<DigitalPin>(esp.RefDes + ".IO17")!;
            int node = compiled.PinNode(esp.RefDes, "IO17");
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { SplitIndependentParts = parts });
            sim.Initialize(InitialState.OperatingPoint);
            var line = new UartLine(null, tx, baud, SerialFormat.Parse("8N1"));
            int Send()
            {
                double start = sim.Time + 0.37 * call;
                line.Send(System.Text.Encoding.ASCII.GetBytes(text), start);
                int steps = 0;
                while (sim.Time < start + (text.Length * 10 + 5) / baud) steps += sim.Step(call).Substeps;
                return steps;
            }

            for (int i = 0; i < 40; i++) sim.Step(call);
            int free = Send();
            Assert.True(tx.Alone);

            var probe = new ScopeProbeLoad("~CH1") { Node = node };
            var heard = new SampleBuffer();
            Action<double> hear = t => heard.Add(t, sim.NodeVoltage(node));
            sim.Attach(probe, node);
            sim.Observe(new[] { node }, hear);
            sim.Step(call);
            int probed = Send();
            Assert.False(tx.Alone);
            var scope = new Oscilloscope(4) { NoiseEnabled = false, SecondsPerDiv = 2e-4, TriggerMode = TriggerMode.Auto, RecordLength = 100_000, DecodeProtocol = "UART", DecodeBaud = baud };
            (scope.Channels[0].Source, scope.Channels[0].Enabled, scope.TriggerLevel) = (heard, true, 1e6);   // no trigger: the last two milliseconds
            var said = string.Concat(scope.Decode(scope.Acquire(sim.Time)!).Where(f => !f.Error && f.Value >= 0).Select(f => (char)f.Value));
            _out.WriteLine($"free {free} steps, probed {probed}: {said}");
            Assert.Contains("v=1.234\r\n", said);
            Assert.True(probed > 100);

            sim.StopObserving(hear);
            sim.Detach(probe);
            for (int i = 0; i < 10; i++) sim.Step(call);
            int again = Send();
            Assert.True(tx.Alone);
            Assert.True(again < 30 && free < 30, $"free {free}, again {again}");
        }

        [Fact]
        public void WhatCannotBeIsRefusedAndChangesNothing()
        {
            using var s = Divider("\"shape\":\"sine\"", 1e3, 1e4);
            Ok(s, "scope.set", "{\"channels\":[{\"net\":\"OUT\"}]}");
            string before = Ok(s, "scope.set").ToJsonString();
            foreach (string bad in new[]
                     {
                         "{\"channels\":[{\"net\":\"NOWHERE\"}]}", "{\"channels\":[{\"part\":\"R9\"}]}", "{\"channels\":[{\"net\":\"OUT\",\"part\":\"R1\"}]}", "{\"channels\":[{\"channel\":3}]}",
                         "{\"channels\":[{\"part\":\"R1\",\"reference\":\"OUT\"}]}", "{\"channels\":[{\"net\":\"IN\"},{\"channel\":1,\"net\":\"OUT\"}]}", "{\"channels\":[{\"net\":\"IN\",\"probe\":5}]}",
                         "{\"channels\":[{\"net\":\"IN\"},{\"net\":\"IN\"},{\"net\":\"IN\"},{\"net\":\"IN\"},{\"net\":\"IN\"}]}", "{\"channels\":[{\"channel\":2,\"net\":\"IN\",\"scale\":1000}]}",
                         "{\"channels\":[{\"net\":\"IN\"}],\"trigger\":{\"channel\":5}}", "{\"channels\":[{\"net\":\"IN\"}],\"math\":{\"a\":1}}", "{\"channels\":[{\"net\":\"IN\"}],\"decode\":{\"protocol\":\"morse\"}}",
                         "{\"channels\":[{\"net\":\"IN\"}],\"off\":true}", "{\"channels\":[{\"net\":\"IN\"}],\"seconds_per_div\":0}", "{\"channels\":[{\"net\":\"IN\"}],\"acquire\":\"later\"}",
                     })
            {
                Error(s, "scope.set", bad);
                Assert.Equal(before, Ok(s, "scope.set").ToJsonString());
            }

            foreach (string bad in new[] { "{}", "{\"red\":\"NOWHERE\"}", "{\"red\":\"OUT\",\"black\":\"OUT\"}", "{\"red\":\"OUT\",\"mode\":\"watts\"}", "{\"red\":\"OUT\",\"range\":5000}", "{\"part\":\"R1\"}" })
                Error(s, "meter.set", bad);
            Assert.Equal("no_instrument", (string)Error(s, "meter.read", "{}")["data"]!["reason"]!);
        }

        /// <summary>
        /// Random circuits of several islands, solved in parts and whole: instruments go on and come off as they run, within an island or
        /// from one to another. Both give the voltages of the same circuit that had its instruments from the start.
        /// </summary>
        [Fact]
        public void TheyGoOnAndComeOffACircuitInParts()
        {
            var random = new Random(2026);
            int joined = 0, split = 0;
            for (int k = 0; k < 60 * Scale; k++)
            {
                int islands = 2 + random.Next(3), seed = random.Next();
                double t1 = random.Next(3) * 1e-3, t2 = t1 + 1e-3 + random.Next(4) * 1e-3;
                int from = 1 + random.Next(islands), to = random.Next(islands + 1);
                double load = Math.Pow(10, 3 + 3 * random.NextDouble());

                (AnalogSimulator Sim, List<int> Outs) Build(bool parts, bool there)
                {
                    var c = new AnalogCircuit();
                    var r = new Random(seed);
                    var outs = new List<int> { 0 };
                    for (int i = 1; i <= islands; i++)
                    {
                        int a = c.Node("a" + i), b = c.Node("b" + i);
                        c.Add(new VoltageSource("V" + i, a, 0, new SineWaveform(r.NextDouble() * 3, 1 + 4 * r.NextDouble(), 50 + 300 * r.NextDouble())));
                        c.Add(new Resistor("R" + i, a, b, 1e3 * (1 + 9 * r.NextDouble())));
                        c.Add(new Capacitor("C" + i, b, 0, 1e-7 * (0.2 + r.NextDouble())));
                        outs.Add(b);
                    }

                    if (there) c.Add(new Resistor("RP", outs[from], outs[to], load));
                    var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 5e-6, SplitIndependentParts = parts });
                    sim.Initialize(InitialState.OperatingPoint);
                    return (sim, outs);
                }

                if (from == to) continue;
                foreach (bool parts in new[] { false, true })
                {
                    var (sim, outs) = Build(parts, false);
                    var (bare, _) = Build(parts, false);
                    var (with, _) = Build(parts, true);
                    var probe = new ScopeProbeLoad("~P") { Node = outs[from], Reference = outs[to], Resistance = load, Capacitance = 0 };
                    var heard = new SampleBuffer();
                    Action<double> hear = t => heard.Add(t, sim.NodeVoltage(outs[from]) - sim.NodeVoltage(outs[to]));

                    void Run(double seconds)
                    {
                        for (int i = 0; i < (int)Math.Round(seconds / 2.5e-4); i++)
                        {
                            sim.Step(2.5e-4);
                            bare.Step(2.5e-4);
                            with.Step(2.5e-4);
                        }
                    }

                    void Same(AnalogSimulator other, string when)
                    {
                        foreach (int n in outs)
                            Assert.True(Math.Abs(sim.NodeVoltage(n) - other.NodeVoltage(n)) < 2e-3, $"#{k} {when} parts {parts} node {n}: {sim.NodeVoltage(n)} ≠ {other.NodeVoltage(n)} (from {from} to {to}, {load:G3} Ω)");
                    }

                    if (t1 > 0) Run(t1);
                    Same(bare, "before");
                    int count = sim.PartCount;
                    sim.Attach(probe, outs[from]);
                    sim.Observe(new[] { outs[from], outs[to] }, hear);
                    Run(t2 - t1 + 8e-3);   // eight of the slowest time constants: what it was before is forgotten
                    Same(with, "with it");
                    Assert.True(heard.Count > 1000, $"#{k} {heard.Count} samples");
                    if (parts && to > 0 && sim.PartCount < count) joined++;
                    if (parts && sim.PartCount > 1) split++;
                    sim.StopObserving(hear);
                    Assert.True(sim.Detach(probe));
                    Assert.False(sim.Detach(probe));
                    int had = heard.Count;
                    Run(9e-3);
                    Same(bare, "after");
                    Assert.Equal(had, heard.Count);
                }
            }

            _out.WriteLine($"{joined} joined two parts, {split} left the circuit in parts");
            Assert.True(joined > 5 && split > 20, $"{joined} joined, {split} in parts");
        }
    }
}
