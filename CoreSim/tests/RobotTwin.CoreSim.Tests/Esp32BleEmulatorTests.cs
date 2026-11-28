using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Xtensa;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ble] Bluetooth LE in the hardware-compatible mode: the firmware's own Bluedroid over the emulator's HCI controller on
    /// the world's radio. The firmware tests take a build of the matching sketch (RW_ESP32_BLE_ELF: a scanner); without it they
    /// are skipped. The controller's own tests run always.
    /// </summary>
    public class Esp32BleEmulatorTests
    {
        private readonly ITestOutputHelper _out;

        public Esp32BleEmulatorTests(ITestOutputHelper output) => _out = output;

        public sealed class BleElfFactAttribute : FactAttribute
        {
            public BleElfFactAttribute()
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RW_ESP32_BLE_ELF"))) Skip = "RW_ESP32_BLE_ELF verilmedi.";
            }
        }

        private static PartLibrary Lib => PartLibrary.Default;

        /// <summary>A real BLE scanner sketch (BLEDevice, BLEScan) on the emulated chip finds the beacon beside it, by name.</summary>
        [BleElfFact]
        public void TheFirmwaresScannerFindsTheBeacon()
        {
            string elf = Environment.GetEnvironmentVariable("RW_ESP32_BLE_ELF")!;
            string merged = Path.ChangeExtension(elf, ".merged.bin");
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "blescan.ino", Source = "// hazır derleme" };
            var beacon = w.AddComponent(Lib, WirelessParts.BeaconId, new WorldPose { X = 1.0 });
            beacon.Parameters["name"] = "RW-Isaretci";
            var options = new RunnerOptions
            {
                Esp32Mode = "hardware",
                Esp32HardwareBuilder = _ => (File.ReadAllBytes(elf), File.Exists(merged) ? File.ReadAllBytes(merged) : null),
            };
            using var runner = new WorldRunner(w, options);
            runner.Step(5.0);
            string text = string.Concat(runner.ReadSerial(null, false).Values);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            _out.WriteLine(text);
            Assert.Contains("BLE hazir", text);
            Assert.Contains("ad=RW-Isaretci", text);
        }

        /// <summary>Runs only with the real-chip builds of the BLE server and client sketches (and the fast mode's compiler).</summary>
        public sealed class BlePairFactAttribute : FactAttribute
        {
            public BlePairFactAttribute(bool server, bool client)
            {
                if (server && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RW_ESP32_BLE_SERVER_ELF"))) Skip = "RW_ESP32_BLE_SERVER_ELF verilmedi.";
                else if (client && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RW_ESP32_BLE_CLIENT_ELF"))) Skip = "RW_ESP32_BLE_CLIENT_ELF verilmedi.";
                else if ((!server || !client) && !RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler.IsToolchainAvailable) Skip = "Hızlı mod derleyicisi (MSVC) yok.";
            }
        }

        private static string Sketch(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Esp32Sketches", name, name + ".ino"));

        /// <summary>
        /// A BLE server and a client on two boards, each in the mode asked: the client scans for the server's service, connects,
        /// reads the characteristic, subscribes and writes; the server counts up in notifications. Returns both serial outputs.
        /// </summary>
        private (string Server, string Client) Pair(bool serverOnChip, bool clientOnChip)
        {
            var w = new WorldDocument();
            var server = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            server.Name = "Sunucu";
            var client = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose { X = 1.5 });
            client.Name = "Istemci";
            server.Firmware = new FirmwareSource { FileName = "bleserver.ino", Source = Sketch("bleserver") };
            client.Firmware = new FirmwareSource { FileName = "bleclient.ino", Source = Sketch("bleclient") };
            if (serverOnChip) server.Parameters[Esp32Parts.ModeKey] = Esp32Parts.HardwareMode;
            if (clientOnChip) client.Parameters[Esp32Parts.ModeKey] = Esp32Parts.HardwareMode;
            (byte[], byte[]?) Elf(string variable)
            {
                string elf = Environment.GetEnvironmentVariable(variable)!, merged = Path.ChangeExtension(elf, ".merged.bin");
                return (File.ReadAllBytes(elf), File.Exists(merged) ? File.ReadAllBytes(merged) : null);
            }

            string dir = Path.Combine(Path.GetTempPath(), "robotwin-ble-pair-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32HardwareBuilder = src => Elf(src.Contains("BLEServer.h") ? "RW_ESP32_BLE_SERVER_ELF" : "RW_ESP32_BLE_CLIENT_ELF"),
                Esp32Builder = src =>
                {
                    var build = new RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler().Compile(src, Path.Combine(dir, src.Contains("BLEServer.h") ? "s" : "c"));
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                },
            };
            using var runner = new WorldRunner(w, options);
            runner.Step(8.0);
            var serial = runner.ReadSerial(null, false);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            foreach (var kv in serial) _out.WriteLine($"--- {kv.Key}\n{kv.Value}");
            string Of(WorldObject o) => serial.FirstOrDefault(kv => kv.Key.StartsWith(o.Id + "/", StringComparison.Ordinal)).Value ?? string.Empty;
            return (Of(server), Of(client));
        }

        private static void Check(string server, string client)
        {
            Assert.Contains("SONUC baglandi=1 okunan=merhaba", client);
            Assert.Contains("BAGLANDI", server);
            Assert.Contains("YAZILDI selam", server);
            var m = System.Text.RegularExpressions.Regex.Match(client, @"bildirim=(\d+) son=(\d+)");
            Assert.True(m.Success, client);
            Assert.True(int.Parse(m.Groups[1].Value) >= 5, "the server's notifications arrived");
        }

        /// <summary>[ble] The real firmware's BLEServer (Bluedroid's GATT server) with a fast-mode client.</summary>
        [BlePairFact(true, false)]
        public void AFirmwareServerTalksToAFastModeClient()
        {
            var (server, client) = Pair(serverOnChip: true, clientOnChip: false);
            Check(server, client);
        }

        /// <summary>[ble] The real firmware's BLEClient (Bluedroid's GATT client) with a fast-mode server.</summary>
        [BlePairFact(false, true)]
        public void AFirmwareClientTalksToAFastModeServer()
        {
            var (server, client) = Pair(serverOnChip: false, clientOnChip: true);
            Check(server, client);
        }

        /// <summary>[ble] Both boards on their real firmware, each Bluedroid over its own emulated controller.</summary>
        [BlePairFact(true, true)]
        public void TwoFirmwaresTalkOverBle()
        {
            var (server, client) = Pair(serverOnChip: true, clientOnChip: true);
            Check(server, client);
        }

        /// <summary>The controller answers the host's start-up with Bluetooth 4.2 and LE, and the address it was given.</summary>
        [Fact]
        public void TheControllerAnswersTheHostsStartUp()
        {
            var hci = new Esp32HciController(null);
            hci.FromHost(new byte[] { 0x01, 0x03, 0x0C, 0x00 }, 0);          // Reset
            hci.FromHost(new byte[] { 0x01, 0x01, 0x10, 0x00 }, 0);          // Read Local Version Information
            hci.FromHost(new byte[] { 0x01, 0x18, 0x20, 0x00 }, 0);          // LE Rand
            hci.FromHost(new byte[] { 0x01, 0x34, 0x12, 0x00 }, 0);          // not a command anyone knows
            var events = Enumerable.Range(0, 8).Select(_ => hci.TakeForHost(1, out var p) ? p : null).Where(p => p != null).ToList();
            Assert.Equal(4, events.Count);
            Assert.Equal(new byte[] { 0x04, 0x0E, 0x04, 0x01, 0x03, 0x0C, 0x00 }, events[0]);
            Assert.Equal(8, events[1]![7]);                                    // HCI version 4.2
            Assert.Equal(0x02E5, events[1]![11] | events[1]![12] << 8);       // Espressif
            Assert.Equal(3 + 3 + 1 + 8, events[2]!.Length);
            Assert.Equal(0x01, events[3]![6]);                                 // unknown HCI command
        }
    }
}
