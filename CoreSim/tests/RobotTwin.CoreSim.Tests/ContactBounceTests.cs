using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kontak-sicramasi] Contacts bounce as they meet: a button, a switch and a relay changed once and cleanly, so a sketch that
    /// counts presses by an interrupt counted right here and wrong on a real board. Measured by J. Ganssle on 18 switches, 300
    /// times each: 1.56 ms on average and 6.2 ms at most (two odd ones apart); a microswitch parted 7 times for 12–86 µs in one press.
    /// </summary>
    public class ContactBounceTests
    {
        private readonly ITestOutputHelper _out;

        public ContactBounceTests(ITestOutputHelper output) => _out = output;

        /// <summary>Sixteen buttons, 300 presses each: the mean is the one asked for, the longest within what is measured, no two alike.</summary>
        [Fact]
        public void PressesLastAsMeasuredOnesDo()
        {
            var closing = new List<double>();
            var opening = new List<double>();
            var flights = new List<double>();
            var parted = new List<int>();
            for (int b = 0; b < 16; b++)
                for (ulong n = 0; n < 300; n++)
                {
                    var turns = Switch.Bounces("SW" + b, n, 1.5e-3, true);
                    Assert.Equal(turns, Switch.Bounces("SW" + b, n, 1.5e-3, true));
                    Assert.True(turns.Length % 2 == 0 && turns.All(t => t > 0));
                    closing.Add(turns.Sum());
                    parted.Add(turns.Length / 2);
                    flights.AddRange(turns.Where((_, i) => i % 2 == 1));
                    opening.Add(Switch.Bounces("SW" + b, n, 1.5e-3, false).Sum());
                }

            _out.WriteLine($"meeting: {closing.Average() * 1e3:F3} ms on average, {closing.Max() * 1e3:F2} at most, parted {parted.Average():F1} times ({parted.Min()}–{parted.Max()}) for {flights.Min() * 1e6:F1}–{flights.Max() * 1e6:F0} µs (median {flights.OrderBy(f => f).ElementAt(flights.Count / 2) * 1e6:F0}); "
                + $"parting: {opening.Average() * 1e3:F3} ms on average, clean {opening.Count(o => o == 0) * 100.0 / opening.Count:F0} %");
            Assert.InRange(closing.Average(), 1.5e-3 * 0.97, 1.5e-3 * 1.03);
            Assert.True(closing.Max() < 6.2e-3 && closing.Min() > 0.3e-3);
            Assert.InRange(parted.Average(), 5, 12);
            Assert.InRange(opening.Count(o => o == 0) / (double)opening.Count, 0.45, 0.55);
            Assert.True(opening.Average() < 0.35 * closing.Average());
            Assert.Equal(closing.Count, closing.Distinct().Count());
            Assert.Empty(Switch.Bounces("SW1", 0, 0, true));
        }

        /// <summary>A button from a pin with its pull-up to ground, pressed after 80 ms and let go 25 ms later: the pin's edges.</summary>
        private const double At = 80e-3;

        private static List<(double Time, bool Level)> Edges(double bounce, double capacitance, out Switch button, Action<AnalogSimulator>? pressed = null)
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), d2 = c.Node("d2"), key = c.Node("key");
            c.Add(new VoltageSource("V1", vcc, 0, 5.0));
            var pin = c.Add(new DigitalPin("D2", d2, vcc, 0) { Mode = PinMode.Input, RecordEdges = true });
            c.Add(new Resistor("RP", vcc, d2, 10e3));
            c.Add(new Resistor("RS", d2, key, 100));
            if (capacitance > 0) c.Add(new Capacitor("C1", d2, 0, capacitance));
            button = c.Add(new Switch("SW1", key, 0) { BounceTime = bounce });
            var sim = new AnalogSimulator(c);
            sim.Initialize();
            sim.Step(At);   // (the filter's capacitor fills)
            button.Closed = true;
            pressed?.Invoke(sim);
            sim.Step(25e-3);
            button.Closed = false;
            sim.Step(60e-3);
            return pin.TakeEdges().Where(e => e.Time > At - 1e-3).ToList();   // (its first rise, as the capacitor fills, is told too)
        }

        /// <summary>A press gives the pin a train of edges as long as the plan's and ends pressed; a resistor and a capacitor leave one; 0 asked, one too.</summary>
        [Fact]
        public void APressIsATrainOfEdgesAndAFilterLeavesOne()
        {
            var raw = Edges(1.5e-3, 0, out var button);
            var plan = Switch.Bounces("SW1", 0, 1.5e-3, true);
            var press = raw.Where(e => e.Time < At + 20e-3).ToList();
            _out.WriteLine(string.Join(" ", press.Select(e => FormattableString.Invariant($"{(e.Time - At) * 1e6:F1}{(e.Level ? "↑" : "↓")}"))));
            Assert.Equal(plan.Length + 1, press.Count);
            for (int i = 0; i < press.Count; i++)
            {
                Assert.Equal(i % 2 == 1, press[i].Level);
                Assert.InRange(press[i].Time - At - plan.Take(i).Sum(), -1e-7, 1e-6);
            }

            Assert.False(button.Touching);
            Assert.Equal(raw, Edges(1.5e-3, 0, out _));   // the same run, the same edges

            Assert.Equal(new[] { false, true }, Edges(1.5e-3, 1e-6, out _).Select(e => e.Level));
            Assert.Equal(new[] { false, true }, Edges(0, 0, out _).Select(e => e.Level));
        }

        /// <summary>Let go while it still bounces, a contact ends open; pressed again at once, closed.</summary>
        /// <summary>A circuit run again from its start: its contacts are new and at rest, and the same press bounces alike; so does a part put in for a worn one.</summary>
        [Fact]
        public void ANewRunAndANewPartHaveNewContacts()
        {
            var c = new AnalogCircuit();
            int vcc = c.Node("vcc"), load = c.Node("load");
            c.Add(new VoltageSource("V1", vcc, 0, 24.0));
            c.Add(new Resistor("RL", load, 0, 12));
            var contact = c.Add(new Switch("SW1", vcc, load) { BounceTime = 1.5e-3 });
            var sim = new AnalogSimulator(c);
            (double Wear, double Energy, string Seen) Run()
            {
                sim.Initialize();
                Assert.Equal(0, contact.Wear);
                Assert.Equal(contact.Closed, contact.Touching);
                sim.Step(1e-3);
                contact.Closed = true;
                var seen = new System.Text.StringBuilder();
                for (int i = 0; i < 600; i++)
                {
                    sim.Step(10e-6);
                    seen.Append(contact.Touching ? '1' : '0');
                }

                contact.Closed = false;
                sim.Step(20e-3);
                return (contact.Wear, contact.ArcEnergy, seen.ToString());
            }

            var first = Run();
            _out.WriteLine($"wear {first.Wear:E3}, arcs {first.Energy * 1e3:F2} mJ");
            Assert.True(first.Wear > 0 && first.Energy > 1e-3 && first.Seen.TrimStart('0').TrimEnd('1').Contains('0'));
            Assert.Equal(first, Run());

            contact.Repair();
            Assert.Equal(0, contact.Wear);

            // a relay put in for a worn one: 48 V and 5 A are more than its contacts break
            c = new AnalogCircuit();
            int five = c.Node("five"), coil = c.Node("coil"), hot = c.Node("hot"), no = c.Node("no");
            c.Add(new VoltageSource("V1", five, 0, 5));
            var key = c.Add(new Switch("S1", five, coil, true) { ContactMaterial = null });
            c.Add(new Diode("D1", 0, coil));
            c.Add(new VoltageSource("V2", hot, 0, 48));
            c.Add(new Resistor("RL", no, 0, 48 / 5.0));
            var relay = c.Add(new Relay("K1", coil, 0, hot, no, c.Node("nc")));
            sim = new AnalogSimulator(c);
            sim.Initialize();
            sim.Step(50e-3);
            key.Closed = false;
            for (int i = 0; i < 200 && !Contact().IsFailed; i++) sim.Step(10e-3);
            Assert.True(Contact().IsFailed && Contact().Wear > 0.99);
            relay.Repair();
            Assert.False(Contact().IsFailed);
            Assert.Equal(0, Contact().Wear);
            key.Closed = true;
            sim.Step(50e-3);
            Assert.InRange(sim.NodeVoltage(no), 47, 48);

            Switch Contact() => c.Devices.OfType<Switch>().Single(d => d.Id == "K1#no");
        }

        [Fact]
        public void WorkedAgainWhileItBouncesItEndsAsAsked()
        {
            Edges(1.5e-3, 0, out var button, sim =>
            {
                for (int i = 0; i < 40; i++)
                {
                    button_(sim).Closed = i % 2 == 1;
                    sim.Step(0.13e-3);
                }

                Assert.True(button_(sim).Closed);
                sim.Step(5e-3);
                Assert.True(button_(sim).Touching);
                Assert.InRange(button_(sim).Voltage, 0, 1e-3);
            });
            Assert.False(button.Touching);
            static Switch button_(AnalogSimulator sim) => sim.Circuit.Devices.OfType<Switch>().Single();
        }

        /// <summary>
        /// A relay on 24 V and 2 A: the contact its coil closes bounces about as long as measured (0.41–1.08 ms), the one its spring
        /// closes longer (2.3–2.9 ms), and each parting under that load draws an arc that wears it a little.
        /// </summary>
        [Fact]
        public void ARelaysContactsBounceAndWear()
        {
            double[] Chatter(double bounce, out double wear)
            {
                var c = new AnalogCircuit();
                int coil = c.Node("coil"), vcc = c.Node("vcc"), no = c.Node("no"), nc = c.Node("nc");
                var drive = c.Add(new VoltageSource("VC", coil, 0, 0));
                c.Add(new VoltageSource("V1", vcc, 0, 24.0));
                c.Add(new Relay("K1", coil, 0, vcc, no, nc) { BounceTime = bounce });
                c.Add(new Resistor("RNO", no, 0, 12));
                c.Add(new Resistor("RNC", nc, 0, 12));
                var sim = new AnalogSimulator(c);
                sim.Initialize();
                double on = 0, off = 0;
                for (int n = 0; n < 6; n++)
                {
                    drive.Waveform = new DcWaveform(n % 2 == 0 ? 5 : 0);
                    var contact = sim.Circuit.Devices.OfType<Switch>().Single(s => s.Id == (n % 2 == 0 ? "K1#no" : "K1#nc"));
                    double met = double.NaN, last = double.NaN;
                    bool was = false;
                    for (int i = 0; i < 3000; i++)
                    {
                        sim.Step(1e-5);
                        if (contact.Touching != was && contact.Closed)
                        {
                            was = contact.Touching;
                            if (double.IsNaN(met)) met = sim.Time;
                            last = sim.Time;
                        }
                    }

                    if (n % 2 == 0) on += (last - met) / 3;
                    else off += (last - met) / 3;
                    Assert.True(contact.Touching && Math.Abs(contact.Current - 2) < 0.04);
                }

                wear = sim.Circuit.Devices.OfType<Switch>().Max(s => s.Wear);
                return new[] { on, off };
            }

            var clean = Chatter(0, out double without);
            var bounced = Chatter(1e-3, out double with);
            _out.WriteLine($"closing {bounced[0] * 1e3:F2} ms, letting go {bounced[1] * 1e3:F2} ms; worn {with:E2} ({without:E2} without a bounce)");
            Assert.Equal(new[] { 0.0, 0.0 }, clean);
            Assert.InRange(bounced[0], 0.4e-3, 2.2e-3);
            Assert.InRange(bounced[1], 1.04e-3, 5.8e-3);
            Assert.True(with > without && with < 1e-3);
        }

        /// <summary>
        /// [role-gecis] A relay's common contact leaves one side, flies 0.7 mm at 0.5 m/s and only then meets the other: for 1.4 ms it
        /// touches neither, and the operate time ends as it arrives. When the coil lets it go on its way it turns back. (Both
        /// changed at the same moment.)
        /// </summary>
        [Fact]
        public void ARelayLeavesOneSideBeforeItMeetsTheOther()
        {
            var c = new AnalogCircuit();
            int coil = c.Node("coil"), vcc = c.Node("vcc"), no = c.Node("no"), nc = c.Node("nc");
            var drive = c.Add(new VoltageSource("VC", coil, 0, 0));
            c.Add(new VoltageSource("V1", vcc, 0, 12.0));
            var relay = c.Add(new Relay("K1", coil, 0, vcc, no, nc) { DropOutCurrent = 0.045 });
            c.Add(new Resistor("RNO", no, 0, 1000));
            c.Add(new Resistor("RNC", nc, 0, 1000));
            var sim = new AnalogSimulator(c);
            sim.Initialize();
            Assert.Equal(1.4e-3, relay.TransferTime, 9);
            var one = sim.Circuit.Devices.OfType<Switch>().Single(s => s.Id == "K1#no");
            var other = sim.Circuit.Devices.OfType<Switch>().Single(s => s.Id == "K1#nc");

            // the times at which each contact opened and closed over the next `seconds`, counted from now
            (List<double> No, List<double> Nc) Watch(double seconds)
            {
                var (a, b, from, noWas, ncWas) = (new List<double>(), new List<double>(), sim.Time, one.Touching, other.Touching);
                while (sim.Time < from + seconds - 1e-9)
                {
                    sim.Step(1e-5);
                    Assert.False(one.Touching && other.Touching);
                    if (one.Touching != noWas) a.Add(sim.Time - from);
                    if (other.Touching != ncWas) b.Add(sim.Time - from);
                    (noWas, ncWas) = (one.Touching, other.Touching);
                }

                return (a, b);
            }

            Watch(5e-3);
            drive.Waveform = new DcWaveform(5);
            var on = Watch(20e-3);
            double pull = -0.1 / 70 * Math.Log(1 - 0.05 / (5.0 / 70));   // the coil's current is there after L/R·ln(1/(1 − I/I0)); then the operate time
            _out.WriteLine($"pulls: NC opens {on.Nc[0] * 1e3:F2} ms, NO closes {on.No[0] * 1e3:F2} ms (its coil's current is up at {pull * 1e3:F2} ms)");
            Assert.InRange(on.No.Single(), pull + 5e-3 - 2e-5, pull + 5e-3 + 1.5e-4);
            Assert.InRange(on.No[0] - on.Nc.Single(), 1.38e-3, 1.42e-3);
            Assert.True(relay.Energized);

            drive.Waveform = new DcWaveform(0);
            var off = Watch(20e-3);
            _out.WriteLine($"lets go: NO opens {off.No[0] * 1e3:F2} ms, NC closes {off.Nc[0] * 1e3:F2} ms");
            Assert.InRange(off.Nc.Single() - off.No.Single(), 1.38e-3, 1.42e-3);

            // the coil is cut while the contact is on its way: it goes back, in as long as it had flown
            drive.Waveform = new DcWaveform(5);
            var first = Watch(on.Nc[0]);
            drive.Waveform = new DcWaveform(0);
            var back = Watch(20e-3);
            _out.WriteLine($"cut on its way: NC opened {string.Join(" ", first.Nc.Select(t => (t * 1e3).ToString("F2")))}, closed again {string.Join(" ", back.Nc.Select(t => (t * 1e3).ToString("F2")))} ms after the cut");
            Assert.Empty(first.No);
            Assert.Empty(back.No);
            Assert.Equal(2, first.Nc.Count + back.Nc.Count);
            Assert.True(other.Touching && !relay.Energized);
            Assert.InRange(back.Nc[^1], 0.9e-3, 1.1e-3);   // half a millisecond until the coil's current is too weak for it there, and as long back
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args.Replace('\'', '"') + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static ApiSession Counter(string bounce)
        {
            var s = new ApiSession();
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'arduino-uno','ref':'U1'},{'op':'add_part','part':'button','ref':'S1'" + bounce + "},"
                + "{'op':'connect','a':'S1.A','b':'U1.D2'},{'op':'connect','a':'S1.B','b':'U1.GND'}]}");
            string hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "button-count.hex"));
            Ok(s, "circuit.edit", "{'ops':[{'op':'firmware','board':'U1','file_name':'button-count.hex','hex':" + JsonSerializer.Serialize(hex) + "}]}");
            Ok(s, "circuit.run");
            Ok(s, "sim.step", "{'dt':0.01,'steps':5}");
            return s;
        }

        private static void Press(ApiSession s, int times)
        {
            for (int i = 0; i < times; i++)
            {
                Ok(s, "sim.step", "{'dt':0.01,'steps':5,'actions':[{'method':'control.set','params':{'id':'S1','value':true}}]}");
                Ok(s, "sim.step", "{'dt':0.01,'steps':5,'actions':[{'method':'control.set','params':{'id':'S1','value':false}}]}");
            }
        }

        private static (int Edges, int Presses) Last(ApiSession s)
        {
            var words = ((string)Ok(s, "serial.read")["U1"]!).Trim().Split('\n').Last().Trim().Split(' ');
            return (int.Parse(words[0]), int.Parse(words[1]));
        }

        /// <summary>
        /// An Arduino's sketch counts ten presses of a button wired to D2, once by its interrupt and once when the pin has stood
        /// still for 10 ms: the first counts several for each, the second ten; without a bounce both ten.
        /// </summary>
        [Fact]
        public void ASketchesInterruptCountsBouncesAndADebouncedOneDoesNot()
        {
            using var clean = Counter(",'params':{'bounce':0}");
            Press(clean, 10);
            Assert.Equal((10, 10), Last(clean));
            using var real = Counter("");
            Press(real, 10);
            var (edges, presses) = Last(real);
            _out.WriteLine($"{edges} falling edges in {presses} presses");
            Assert.Equal(10, presses);
            Assert.InRange(edges, 50, 250);
        }

        /// <summary>A run put back to a checkpoint taken while the contacts bounce goes on with the same edges.</summary>
        [Fact]
        public void ARunPutBackBouncesOnAlike()
        {
            using var s = Counter("");
            Press(s, 2);
            Ok(s, "control.set", "{'id':'S1','value':true}");
            Ok(s, "sim.step", "{'dt':0.0002,'steps':1}");
            string at = (string)Ok(s, "sim.checkpoint", "{'name':'mid'}")["id"]!;
            string Rest()
            {
                Ok(s, "sim.step", "{'dt':0.01,'steps':5}");
                Ok(s, "control.set", "{'id':'S1','value':false}");
                Ok(s, "sim.step", "{'dt':0.01,'steps':5}");
                Press(s, 3);
                return Ok(s, "serial.read")!.ToJsonString();
            }

            Ok(s, "serial.read");
            string first = Rest();
            Ok(s, "sim.checkpoint_restore", "{'id':'" + at + "'}");
            Ok(s, "serial.read");
            string again = Rest();
            _out.WriteLine(first);
            Assert.Equal(first, again);
        }
    }
}
