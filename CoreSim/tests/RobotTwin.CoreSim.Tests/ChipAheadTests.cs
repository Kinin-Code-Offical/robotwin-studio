using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cip-onde] An Uno's chip runs its next slice beside the circuit's: the run is the one in a row to the last bit, whatever the
    /// program does with its pins, its buses, its converter and its serial line, and a slice taken back leaves nothing behind.
    /// </summary>
    public class ChipAheadTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public ChipAheadTests(ITestOutputHelper output) => _out = output;

        private static string Of(object o) => StateDigest.Hex(StateDigest.Of(new[] { o })[0]);

        private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

        // ================================================================ the chip kept and given back

        private sealed class Echo : II2cDevice, ISpiDevice
        {
            public int Calls;
            public byte Address => 0x3C;
            public bool Start(bool read) => ++Calls > 0;
            public bool Write(byte value) => ++Calls > 0;
            public byte Read(bool ack) => (byte)++Calls;
            public void Stop() => Calls++;
            public void Select(bool selected) => Calls++;
            public byte Transfer(byte mosi) => (byte)++Calls;
        }

        private static (Atmega328P Chip, Echo Wire, Func<int> Edges) Chip(int seed)
        {
            var rnd = new Random(seed);
            var chip = new Atmega328P();
            var wire = new Echo();
            int edges = 0;
            chip.I2c.Devices.Add(wire);
            chip.Spi.Slaves.Add(new SpiSlave("X1", wire, 13, 12, 11, 10, () => true));
            chip.WatchPin(6, (_, _) => edges++);
            // a program that writes anything to any register: every peripheral is started, stopped and set wrong
            int[] registers = { 0x24, 0x25, 0x27, 0x28, 0x2A, 0x2B, 0x44, 0x45, 0x47, 0x4C, 0x4D, 0x4E, 0x5F, 0x60, 0x68, 0x69, 0x6B, 0x6C, 0x6D, 0x6E, 0x6F, 0x70, 0x7A, 0x7C, 0x80, 0x81, 0x85, 0x84, 0x89,
                0x88, 0xB0, 0xB1, 0xB3, 0xB8, 0xB9, 0xBB, 0xBC, 0xC0, 0xC1, 0xC2, 0xC4, 0xC6, 0x3F, 0x40, 0x41 };
            var words = new List<ushort>();
            for (int i = 0; i < 0x34; i++) words.Add(i == 0 ? (ushort)(0xC000 | 0x33) : (ushort)0x9518);   // the vectors: start, and return from each
            while (words.Count < 900)
            {
                int kind = rnd.Next(10);
                if (kind < 4)
                {
                    int at = registers[rnd.Next(registers.Length)], v = rnd.Next(256);
                    if (at == 0xBC) v |= 0x84;                              // TWCR: the flag cleared, the bus on
                    if (at == 0xC4) v = rnd.Next(12);                       // a fast serial line
                    if (at == 0x7A) v = v & 0xF8 | rnd.Next(1, 5);          // a fast converter
                    if (at == 0xB8) v = rnd.Next(8);
                    if (at == 0x60) v = rnd.Next(4) == 0 ? 0x08 : 0;        // the watchdog bites at 16 ms
                    words.Add((ushort)(0xE000 | (v & 0xF0) << 4 | v & 0xF | 0 << 4));   // ldi r16, v
                    words.Add(0x9300);                                      // sts at, r16
                    words.Add((ushort)at);
                }
                else if (kind < 6)
                {
                    words.Add(0x9110);                                      // lds r17, at
                    words.Add((ushort)registers[rnd.Next(registers.Length)]);
                    words.Add(0x9310);                                      // sts ram, r17
                    words.Add((ushort)(0x100 + rnd.Next(0x700)));
                }
                else if (kind == 6) words.Add(0x9478);                      // sei
                else if (kind == 7) words.Add(rnd.Next(4) == 0 ? (ushort)0x9588 : (ushort)0x0000);   // sleep
                else words.Add((ushort)(0x0C00 | rnd.Next(0x400)));         // add of any two
            }

            words.Add((ushort)(0xC000 | (0x34 - words.Count - 1) & 0xFFF));
            chip.LoadProgram(words.ToArray());
            for (int i = 0; i < 20; i++) chip.SetPinInput(i, rnd.Next(2) == 0);
            for (int i = 0; i < 8; i++) chip.SetAnalogInput(i, rnd.NextDouble() * 5);
            chip.WriteSerial("typed " + seed);
            for (int i = 0; i < 40; i++) chip.QueuePinInput(rnd.Next(20), rnd.Next(2) == 0, (ulong)rnd.Next(60000));
            chip.FeedUartRxLine(Enumerable.Range(1, 60).Select(i => ((ulong)(i * 137), i % 3 == 0)).ToArray(), 9000);
            return (chip, wire, () => edges);
        }

        /// <summary>Run ahead with inputs that did not hold and taken back, a chip is the one it was, and nothing outside it was touched.</summary>
        [Fact]
        public void AChipTakenBackIsTheChipItWas()
        {
            int asked = 0, slices = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var (chip, wire, edges) = Chip(seed);
                var (plain, plainWire, plainEdges) = Chip(seed);
                for (int slice = 0; slice < 25; slice++, slices++)
                {
                    string was = Of(chip);
                    int calls = wire.Calls, turned = edges();
                    chip.Mark();
                    chip.GoesAhead(() => asked++ < 0);
                    chip.RecordPortWrites = true;
                    chip.RunCycles(800);
                    chip.GoesAhead(null);
                    chip.TakeBack();
                    Assert.Equal(calls, wire.Calls);
                    Assert.Equal(turned, edges());
                    Assert.Equal(was, Of(chip));

                    // ahead again, its inputs holding this time, and in a row
                    chip.Mark();
                    chip.GoesAhead(() => true);
                    chip.RunCycles(800);
                    chip.GoesAhead(null);
                    plain.RunCycles(800);
                    Assert.Equal(Of(plain), Of(chip));
                    Assert.Equal(plainWire.Calls, wire.Calls);
                    Assert.Equal(plainEdges(), edges());
                }
            }

            _out.WriteLine($"{slices} slices taken back, {asked} of them stopped at the outside");
            Assert.InRange(asked, slices / 10, slices);
        }

        /// <summary>What a slice run ahead does not change: the program, what is set from outside between slices, and what it waits for the circuit to touch.</summary>
        private static readonly string[] NotChangedAhead =
        {
            "_flash", "_eeprom", "_analog", "_pinWatchers", "_ask", "_wrong", "_mark", "NominalClockHz", "ClockError", "Vcc", "HoldReset", "DebugHook", "Halted", "ArefVoltage", "Trace", "Spi", "I2c"
        };

        /// <summary>Every field of the chip is given back, one added later too: or it is on the list above, for a reason.</summary>
        [Fact]
        public void EveryFieldOfTheChipIsGivenBack()
        {
            var rnd = new Random(5);
            var left = new List<string>();
            int fields = 0;
            foreach (var f in StateCopy.FieldsOf(typeof(Atmega328P)))
            {
                string name = StateDiff.Name(f);
                if (NotChangedAhead.Contains(name)) continue;
                fields++;
                var (chip, _, _) = Chip(3);
                chip.RunCycles(2000);
                string was = Of(chip);
                chip.Mark();
                var v = f.GetValue(chip);
                switch (v)
                {
                    case byte[] a: for (int i = 0; i < a.Length; i++) a[i] = (byte)(a[i] + 1 + rnd.Next(200)); break;
                    case bool[] a: for (int i = 0; i < a.Length; i++) a[i] = !a[i]; break;
                    case StringBuilder s: s.Append("more"); break;
                    case Queue<byte> q: q.Enqueue(7); q.Dequeue(); q.Enqueue(9); break;
                    case Queue<(byte, byte)> q: q.Enqueue((7, 1)); break;
                    case IList l: l.Clear(); l.Add(Activator.CreateInstance(l.GetType().GetGenericArguments()[0])); break;
                    case bool b: f.SetValue(chip, !b); break;
                    case byte b: f.SetValue(chip, (byte)(b + 1)); break;
                    case int b: f.SetValue(chip, b + 1); break;
                    case long b: f.SetValue(chip, b + 1); break;
                    case ulong b: f.SetValue(chip, b + 1); break;
                    case double b: f.SetValue(chip, b + 1.5); break;
                    case Enum: f.SetValue(chip, Enum.ToObject(f.FieldType, 3)); break;
                    case null when f.FieldType == typeof((byte, byte)?): f.SetValue(chip, ((byte)3, (byte)4)); break;
                    default: left.Add(name + ": what is it?"); continue;
                }

                Assert.True(was != Of(chip), name + " was not changed");
                chip.TakeBack();
                if (was != Of(chip)) left.Add(name);
            }

            _out.WriteLine(fields + " fields");
            Assert.Empty(left);
            Assert.InRange(fields, 55, 200);
        }

        // ================================================================ whole runs

        private static void Tie(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb) =>
            w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb });

        private static WorldObject Uno(WorldDocument w, string program)
        {
            var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { X = 0.1 * w.Objects.Count });
            uno.Firmware = new FirmwareSource { FileName = program, Hex = Fixture(program) };
            return uno;
        }

        private static WorldDocument World(string name)
        {
            if (WorldCatalog.Build(name, Lib) is { } ready) return ready;
            var w = new WorldDocument();
            switch (name)
            {
                case "strip":
                {
                    var uno = Uno(w, "neopixel-avr.hex");
                    var strip = w.AddComponent(Lib, "ws2812-strip", new WorldPose { X = 0.1 });
                    strip.Parameters["count"] = "3";
                    Tie(w, uno, "5V", strip, "VDD");
                    Tie(w, uno, "GND1", strip, "GND");
                    Tie(w, uno, "D6", strip, "DIN");
                    return w;
                }

                case "imu":
                {
                    var uno = Uno(w, "I2cMpu6050.ino.hex");
                    var imu = w.AddComponent(Lib, "mpu6050", new WorldPose { X = 0.1 });
                    Tie(w, uno, "5V", imu, "VCC");
                    Tie(w, uno, "GND1", imu, "GND");
                    Tie(w, uno, "A4", imu, "SDA");
                    Tie(w, uno, "A5", imu, "SCL");
                    return w;
                }

                case "bluetooth":
                {
                    var uno = Uno(w, "hc05-at-uno.hex");
                    var hc = w.AddComponent(Lib, "hc-05", new WorldPose { X = 0.06 });
                    Tie(w, uno, "5V", hc, "VCC");
                    Tie(w, uno, "GND1", hc, "GND");
                    Tie(w, uno, "3V3", hc, "EN");
                    Tie(w, uno, "D11", hc, "RXD");
                    Tie(w, hc, "TXD", uno, "D10");
                    return w;
                }

                case "two boards":
                {
                    // the first one's serial line into the second's receiver, a converter channel and an input driven by the other's pins
                    var a = Uno(w, "uart-flags.hex");
                    var b = Uno(w, "arduino-compat.hex");
                    Tie(w, a, "GND1", b, "GND1");
                    Tie(w, a, "D0", b, "D1");
                    Tie(w, a, "D1", b, "D0");
                    Tie(w, b, "D9", a, "A0");
                    Tie(w, b, "D13", a, "D2");
                    return w;
                }

                default: throw new ArgumentException(name);
            }
        }

        private static WorldRunner Run(string world, FirmwareCoSimulation.Ahead ahead, bool lanes, List<string> at, Action<WorldRunner, int>? between = null)
        {
            var options = new RunnerOptions { SideBySide = lanes, RopesBeside = lanes, Clock = 1.8e9 };
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (Path.Combine(d.FullName, "Studio", "RobotWin.Studio", "Firmware") is { } programs && Directory.Exists(programs)) options.FirmwareSearchPath.Add(programs);
            var r = new WorldRunner(World(world), options);
            var boards = r.Boards.Where(b => b.Avr != null).ToList();
            Assert.NotEmpty(boards);
            foreach (var b in boards) b.Avr!.RunsAhead = ahead;
            double[] calls = { 0.0101, 0.00003, 0.05, 0.0004, 0.12, 0.02, 0.1995 };
            for (int k = 0; k < calls.Length; k++)
            {
                r.Step(calls[k]);
                between?.Invoke(r, k);
                foreach (var (part, hash) in Parts(r)) at.Add(k + " " + part + " " + hash);
            }

            return r;
        }

        private static IEnumerable<(string, string)> Parts(SimRunner r)
        {
            var fields = StateCopy.FieldsOf(r.GetType()).Where(f => !StateCopy.Measure(f)).ToList();
            var hashes = StateDigest.Of(fields.Select(f => f.GetValue(r)).ToList());
            return fields.Select((f, i) => (StateDiff.Name(f), StateDigest.Hex(hashes[i])));
        }

        /// <summary>
        /// A world whose Unos run ahead of the circuit whenever they can goes through the states of the one whose Unos never do: its
        /// chips, circuit, bodies, cables and all it said, digest for digest, after calls of any length.
        /// </summary>
        [Theory]
        [InlineData("servo-arm", false)]
        [InlineData("servo-arm", true)]
        [InlineData("z-axis", false)]
        [InlineData("z-axis", true)]
        [InlineData("line-follower", true)]
        [InlineData("strip", false)]
        [InlineData("imu", false)]
        [InlineData("bluetooth", false)]
        [InlineData("two boards", false)]
        public void AheadOfTheCircuitItIsTheRunInARow(string world, bool lanes)
        {
            List<string> row = new List<string>(), ahead = new List<string>();
            long kept = FirmwareCoSimulation.KeptAhead, back = FirmwareCoSimulation.TakenBack;
            using var a = Run(world, FirmwareCoSimulation.Ahead.Never, lanes, row);
            using var b = Run(world, FirmwareCoSimulation.Ahead.Always, lanes, ahead);
            _out.WriteLine($"{world}: about {FirmwareCoSimulation.KeptAhead - kept} slices kept, {FirmwareCoSimulation.TakenBack - back} taken back; " +
                string.Concat(b.ReadSerial(null, false).Values).Replace("\r\n", "|"));
            foreach (var (x, y) in a.Boards.Where(q => q.Avr != null).Zip(b.Boards.Where(q => q.Avr != null), (x, y) => (x.Avr!, y.Avr!)))
                if (StateDiff.Of(x, y, "board", 0) is { Equal: false } d) _out.WriteLine($"{string.Join(", ", d.Fields.Take(8))}: {d.FirstKey} {d.FirstA} / {d.FirstB}");
            Assert.Equal(row.Count, ahead.Count);
            Assert.Empty(row.Zip(ahead, (x, y) => (x, y)).Where(p => p.x != p.y).Select(p => p.y.Substring(0, p.y.LastIndexOf(' '))));
        }

        /// <summary>Whoever looks at the chip, types on its serial line or listens to every slice does so where the circuit is, and changes nothing by it.</summary>
        [Fact]
        public void ALookAtTheChipSeesItWhereTheCircuitIs()
        {
            List<string> Look(FirmwareCoSimulation.Ahead ahead)
            {
                var said = new List<string>();
                using var r = Run("z-axis", ahead, false, said, (run, k) =>
                {
                    var avr = run.Boards.First(b => b.Avr != null).Avr!;
                    avr.Mcu.WriteSerial("x" + k);
                    int n = 0;
                    void Slice(double dt)
                    {
                        if (++n % 7 == 0) said.Add($"{avr.Mcu.Cycles} {avr.Mcu.ProgramCounter} {avr.ProgramTime:R}");
                    }

                    run.Sliced += Slice;
                    run.Step(0.004);
                    run.Sliced -= Slice;
                });
                return said;
            }

            Assert.Equal(Look(FirmwareCoSimulation.Ahead.Never), Look(FirmwareCoSimulation.Ahead.Always));
        }
    }
}
