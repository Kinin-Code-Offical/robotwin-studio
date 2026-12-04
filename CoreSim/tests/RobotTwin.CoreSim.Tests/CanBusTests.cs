using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Can;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d8-8] CAN: frames take the time their stuffed bits take, the lowest identifier wins the arbitration, a frame no one
    /// acknowledges is an ACK error; MCP2515 controllers driven over SPI as a sketch's library drives them send and receive
    /// through it, with their bit timing, modes and filters; two ESP32 boards talk through two modules wired CANH to CANH.
    /// </summary>
    public class CanBusTests
    {
        private readonly ITestOutputHelper _out;

        public CanBusTests(ITestOutputHelper output) => _out = output;

        private double _now;

        /// <summary>One SPI frame: CS low, the bytes, CS high; what came back on MISO.</summary>
        private static byte[] Spi(Mcp2515 m, params byte[] bytes)
        {
            m.Select(true);
            var back = bytes.Select(m.Transfer).ToArray();
            m.Select(false);
            return back;
        }

        private static void Write(Mcp2515 m, byte address, params byte[] data) => Spi(m, new byte[] { 0x02, address }.Concat(data).ToArray());

        private static byte Read(Mcp2515 m, byte address) => Spi(m, 0x03, address, 0)[2];

        /// <summary>As the libraries do: reset, 500 kbit/s from an 8 MHz crystal (CNF1 0x00, CNF2 0x90, CNF3 0x02), a mode.</summary>
        private Mcp2515 Node(CanBus bus, byte mode = 0x00, byte cnf1 = 0x00)
        {
            var m = new Mcp2515(bus, () => _now);
            Spi(m, 0xC0);
            Write(m, Mcp2515.Cnf3, 0x02);
            Write(m, Mcp2515.Cnf2, 0x90);
            Write(m, Mcp2515.Cnf1, cnf1);
            Write(m, Mcp2515.RxB0Ctrl, 0x60);   // any frame
            Write(m, Mcp2515.RxB1Ctrl, 0x60);
            Write(m, Mcp2515.CanCtrl, mode);
            return m;
        }

        private static void Send(Mcp2515 m, uint id, params byte[] data)
        {
            Spi(m, new byte[] { 0x40, (byte)(id >> 3), (byte)((id & 7) << 5), 0, 0, (byte)data.Length }.Concat(data).ToArray());   // LOAD TX BUFFER 0
            Spi(m, 0x81);   // RTS TXB0
        }

        [Fact]
        public void AFrameTakesItsStuffedBitsAtTheBitRate()
        {
            var f = new CanFrame { Id = 0x123, Dlc = 8, Data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 } };
            int bits = f.BitsOnWire();
            _out.WriteLine($"0x123 [8]: {bits} bits");
            Assert.InRange(bits, 111, 111 + 24);   // 108 + IFS, at most 24 stuff bits
            var zeros = new CanFrame { Id = 0, Dlc = 0 };
            Assert.True(zeros.BitsOnWire() > 44 + 3, "nineteen dominant bits in a row need stuff bits");
            var ext = new CanFrame { Id = 0x1ABCDEF, Extended = true, Dlc = 8, Data = new byte[8] };
            Assert.InRange(ext.BitsOnWire(), 131, 131 + 29);

            var bus = new CanBus();
            var a = Node(bus);
            var b = Node(bus);
            _now = 0;
            Send(a, 0x123, 0xDE, 0xAD, 0xBE);
            double duration = new CanFrame { Id = 0x123, Dlc = 3, Data = new byte[] { 0xDE, 0xAD, 0xBE } }.BitsOnWire() / 500e3;
            _out.WriteLine($"500 kbit/s: {a.ConfiguredBitRate / 1e3:F1} kbit/s, the frame {duration * 1e6:F0} µs");
            Assert.Equal(500e3, a.ConfiguredBitRate, 3);
            _now = duration * 0.9;
            Assert.Equal(0, Spi(b, 0xA0, 0)[1] & 0x01);   // not there yet
            _now = duration * 1.01;
            Assert.Equal(1, Spi(b, 0xA0, 0)[1] & 0x01);   // RX0IF
            Assert.Equal(0x08, Spi(a, 0xA0, 0)[1] & 0x0C);   // TX0IF, TXREQ cleared
            var rx = Spi(b, 0x90, 0, 0, 0, 0, 0, 0, 0, 0);   // READ RX BUFFER 0 from SIDH
            Assert.Equal(0x123u, (uint)(rx[1] << 3 | rx[2] >> 5));
            Assert.Equal(3, rx[5] & 0x0F);
            Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE }, rx.Skip(6).Take(3).ToArray());
            Assert.Equal(0, Read(b, Mcp2515.CanIntF) & 0x01);   // the read cleared RX0IF
        }

        [Fact]
        public void TheLowestIdentifierWinsAndTheOtherFollows()
        {
            var bus = new CanBus();
            var order = new List<uint>();
            bus.Traffic += (s, e, n, f, ack) => order.Add(f.Id);
            var a = Node(bus);
            var b = Node(bus);
            var c = Node(bus, 0x60);   // listen-only: hears both, acknowledges none
            _now = 0;
            Send(a, 0x200, 1);
            Send(b, 0x100, 2);
            _now = 1e-3;
            Spi(c, 0xA0, 0);
            Assert.Equal(new uint[] { 0x100, 0x200 }, order);
            Assert.Equal(0x03, Read(c, Mcp2515.CanIntF) & 0x03);   // both buffers full
        }

        [Fact]
        public void ANodeAloneGetsNoAckAndCountsErrors()
        {
            var bus = new CanBus();
            var a = Node(bus);
            _now = 0;
            Send(a, 0x55, 9);
            _now = 5e-3;
            Spi(a, 0xA0, 0);
            byte ctrl = Read(a, Mcp2515.TxB0Ctrl), tec = Read(a, Mcp2515.Tec);
            _out.WriteLine($"alone: TXB0CTRL {ctrl:X2}, TEC {tec}");
            Assert.NotEqual(0, ctrl & 0x10);   // TXERR
            Assert.NotEqual(0, ctrl & 0x08);   // still asking (retries)
            Assert.Equal(128, tec);   // error passive: ACK errors no longer count
            Assert.NotEqual(0, Read(a, Mcp2515.CanIntF) & 0x80);   // MERRF

            // one-shot mode gives up after the first
            var bus2 = new CanBus();
            var b = Node(bus2, 0x08);
            _now = 0;
            Send(b, 0x55, 9);
            _now = 1e-3;
            Spi(b, 0xA0, 0);
            Assert.Equal(0x10, Read(b, Mcp2515.TxB0Ctrl) & 0x18);
        }

        [Fact]
        public void ADifferentBitRateOrAFilterKeepsTheFrameOut()
        {
            var bus = new CanBus();
            var a = Node(bus);
            var slow = Node(bus, cnf1: 0x01);   // BRP 1: 250 kbit/s
            _now = 0;
            Send(a, 0x123, 1);
            _now = 2e-3;
            Assert.Equal(250e3, slow.ConfiguredBitRate, 3);
            Assert.Equal(0, Read(slow, Mcp2515.CanIntF) & 0x03);
            Assert.NotEqual(0, Read(a, Mcp2515.TxB0Ctrl) & 0x10);   // nobody at its rate: no ACK

            var bus2 = new CanBus();
            var s = Node(bus2);
            var r = new Mcp2515(bus2, () => _now);
            Spi(r, 0xC0);
            Write(r, Mcp2515.Cnf3, 0x02);
            Write(r, Mcp2515.Cnf2, 0x90);
            Write(r, Mcp2515.Cnf1, 0x00);
            Write(r, 0x20, 0xFF, 0xE0, 0, 0);   // mask 0: all eleven bits
            Write(r, 0x24, 0xFF, 0xE0, 0, 0);   // mask 1
            Write(r, 0x00, 0x100 >> 3, 0, 0, 0);   // filter 0: 0x100
            Write(r, Mcp2515.CanCtrl, 0x00);
            _now = 0;
            Send(s, 0x123, 1);
            _now = 1e-3;
            Assert.Equal(0, Read(r, Mcp2515.CanIntF) & 0x03);   // filtered out (the bus still saw an ACK from no one else)
            Send(s, 0x100, 2);
            _now = 2e-3;
            Assert.Equal(0x01, Read(r, Mcp2515.CanIntF) & 0x03);
        }

        private static void Wire(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb) =>
            w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb });

        /// <summary>
        /// The ESP32's own controller (ESP-IDF's TWAI driver, an SN65HVD230 on IO21/IO22) and an MCP2515 on another board, on one
        /// bus: the TWAI side sends 0x321 with a count, the MCP2515 side answers 0x0A1 with the count doubled, the TWAI side reads it.
        /// </summary>
        [Esp32Fact]
        public void TheEsp32sOwnControllerTalksToAnMcp2515()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var a = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            var b = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = 0.2 });
            var xcvr = w.AddComponent(lib, "can-transceiver", new WorldPose { X = 0.05 });
            var mod = w.AddComponent(lib, "mcp2515-module", new WorldPose { X = 0.15 });
            Wire(w, a, "3V3", xcvr, "3V3");
            Wire(w, a, "GND1", xcvr, "GND");
            Wire(w, a, "IO21", xcvr, "CTX");
            Wire(w, a, "IO22", xcvr, "CRX");
            Wire(w, b, "5V", mod, "VCC");
            Wire(w, b, "GND1", mod, "GND");
            Wire(w, b, "IO18", mod, "SCK");
            Wire(w, b, "IO23", mod, "SI");
            Wire(w, b, "IO19", mod, "SO");
            Wire(w, b, "IO5", mod, "CS");
            Wire(w, xcvr, "CANH", mod, "CANH");
            Wire(w, xcvr, "CANL", mod, "CANL");
            a.Firmware = new FirmwareSource { FileName = "twai.ino", Source = @"
#include ""driver/twai.h""
int n = 0;
void setup() {
  Serial.begin(115200);
  twai_general_config_t g = TWAI_GENERAL_CONFIG_DEFAULT(GPIO_NUM_21, GPIO_NUM_22, TWAI_MODE_NORMAL);
  twai_timing_config_t t = TWAI_TIMING_CONFIG_500KBITS();
  twai_filter_config_t f = TWAI_FILTER_CONFIG_ACCEPT_ALL();
  int i = twai_driver_install(&g, &t, &f);
  int s = twai_start();
  Serial.printf(""install %d start %d\n"", i, s);
}
void loop() {
  twai_message_t m = {};
  m.identifier = 0x321; m.data_length_code = 2; m.data[0] = n >> 8; m.data[1] = n & 0xFF;
  twai_transmit(&m, pdMS_TO_TICKS(10));
  twai_message_t r;
  if (twai_receive(&r, pdMS_TO_TICKS(20)) == ESP_OK) Serial.printf(""answer %03X %d\n"", (unsigned)r.identifier, (r.data[0] << 8) | r.data[1]);
  n++;
  delay(20);
}
" };
            b.Firmware = new FirmwareSource { FileName = "mcp.ino", Source = @"
#include <SPI.h>
void wr(uint8_t a, uint8_t v) { digitalWrite(5, LOW); SPI.transfer(0x02); SPI.transfer(a); SPI.transfer(v); digitalWrite(5, HIGH); }
uint8_t rd(uint8_t a) { digitalWrite(5, LOW); SPI.transfer(0x03); SPI.transfer(a); uint8_t v = SPI.transfer(0); digitalWrite(5, HIGH); return v; }
void setup() {
  Serial.begin(115200);
  pinMode(5, OUTPUT); digitalWrite(5, HIGH);
  SPI.begin(); SPI.beginTransaction(SPISettings(4000000, MSBFIRST, SPI_MODE0));
  digitalWrite(5, LOW); SPI.transfer(0xC0); digitalWrite(5, HIGH); delay(5);
  wr(0x2A, 0x00); wr(0x29, 0x90); wr(0x28, 0x02); wr(0x60, 0x60); wr(0x0F, 0x00);
}
void loop() {
  if (rd(0x2C) & 1) {
    int v = (rd(0x66) << 8) | rd(0x67);
    wr(0x2C, 0);
    v *= 2;
    digitalWrite(5, LOW); SPI.transfer(0x40); SPI.transfer(0x0A1 >> 3); SPI.transfer((0x0A1 & 7) << 5); SPI.transfer(0); SPI.transfer(0); SPI.transfer(2);
    SPI.transfer(v >> 8); SPI.transfer(v & 0xFF); digitalWrite(5, HIGH);
    digitalWrite(5, LOW); SPI.transfer(0x81); digitalWrite(5, HIGH);
  }
  delay(1);
}
" };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-twai-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, Path.Combine(dir, src.Contains("twai_driver_install") ? "a" : "b"));
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var runner = new WorldRunner(w, options);
            runner.Step(1.0);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Contains("install 0 start 0", text);
            var answers = text.Split('\n').Where(l => l.StartsWith("answer 0A1 ", StringComparison.Ordinal)).Select(l => int.Parse(l.Substring(11).Trim())).ToList();
            Assert.True(answers.Count >= 8, "answers: " + answers.Count);
            Assert.All(answers, v => Assert.Equal(0, v % 2));   // each the count doubled
        }

        /// <summary>Two ESP32 boards, an MCP2515 module each, CANH to CANH and CANL to CANL: one counts, the other prints what it hears.</summary>
        [Esp32Fact]
        public void TwoBoardsTalkThroughTheirModules()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var tx = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            var rx = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = 0.2 });
            var ca = w.AddComponent(lib, "mcp2515-module", new WorldPose { X = 0.05 });
            var cb = w.AddComponent(lib, "mcp2515-module", new WorldPose { X = 0.15 });
            foreach (var (esp, mod) in new[] { (tx, ca), (rx, cb) })
            {
                Wire(w, esp, "5V", mod, "VCC");
                Wire(w, esp, "GND1", mod, "GND");
                Wire(w, esp, "IO18", mod, "SCK");
                Wire(w, esp, "IO23", mod, "SI");
                Wire(w, esp, "IO19", mod, "SO");
                Wire(w, esp, "IO5", mod, "CS");
            }

            Wire(w, ca, "CANH", cb, "CANH");
            Wire(w, ca, "CANL", cb, "CANL");
            const string common = @"
#include <SPI.h>
void wr(uint8_t a, uint8_t v) { digitalWrite(5, LOW); SPI.transfer(0x02); SPI.transfer(a); SPI.transfer(v); digitalWrite(5, HIGH); }
uint8_t rd(uint8_t a) { digitalWrite(5, LOW); SPI.transfer(0x03); SPI.transfer(a); uint8_t v = SPI.transfer(0); digitalWrite(5, HIGH); return v; }
void canBegin() {
  pinMode(5, OUTPUT); digitalWrite(5, HIGH);
  SPI.begin(); SPI.beginTransaction(SPISettings(4000000, MSBFIRST, SPI_MODE0));
  digitalWrite(5, LOW); SPI.transfer(0xC0); digitalWrite(5, HIGH); delay(5);
  wr(0x2A, 0x00); wr(0x29, 0x90); wr(0x28, 0x02);   // 500 kbit/s at 8 MHz
  wr(0x60, 0x60);
  wr(0x0F, 0x00);   // normal mode
}
";
            tx.Firmware = new FirmwareSource { FileName = "tx.ino", Source = common + @"
int n = 0;
void setup() { Serial.begin(115200); canBegin(); }
void loop() {
  digitalWrite(5, LOW); SPI.transfer(0x40); SPI.transfer(0x24); SPI.transfer(0x00); SPI.transfer(0); SPI.transfer(0); SPI.transfer(2);
  SPI.transfer(n >> 8); SPI.transfer(n & 0xFF); digitalWrite(5, HIGH);
  digitalWrite(5, LOW); SPI.transfer(0x81); digitalWrite(5, HIGH);
  n++;
  delay(50);
}
" };
            rx.Firmware = new FirmwareSource { FileName = "rx.ino", Source = common + @"
void setup() { Serial.begin(115200); canBegin(); }
void loop() {
  if (rd(0x2C) & 1) {
    uint16_t id = (rd(0x61) << 3) | (rd(0x62) >> 5);
    int v = (rd(0x66) << 8) | rd(0x67);
    wr(0x2C, 0);
    Serial.printf(""rx %03X %d\n"", id, v);
  }
  delay(2);
}
" };
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-can-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, Path.Combine(dir, src.Contains("int n = 0") ? "tx" : "rx"));
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var runner = new WorldRunner(w, options);
            runner.Step(1.0);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            _out.WriteLine(text);
            Assert.Single(runner.Can.Buses);
            Assert.Equal(2, runner.Can.Buses.Single().Nodes.Count);
            var heard = text.Split('\n').Where(l => l.StartsWith("rx 120 ", StringComparison.Ordinal)).Select(l => int.Parse(l.Substring(7).Trim())).ToList();
            Assert.True(heard.Count >= 8, "frames heard: " + heard.Count);
            Assert.Equal(Enumerable.Range(heard[0], heard.Count), heard);   // every one, in order
        }
    }
}
