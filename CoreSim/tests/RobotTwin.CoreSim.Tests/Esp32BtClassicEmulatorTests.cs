using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bt-classic] Bluetooth Classic in the hardware-compatible mode: the firmware's own Bluedroid (BluetoothSerial) over
    /// the emulator's BR/EDR controller, with a peer on the world's radio. The firmware tests take real-chip builds of the
    /// slave and master sketches (RW_ESP32_BT_SLAVE_ELF, RW_ESP32_BT_MASTER_ELF); without them they are skipped.
    /// </summary>
    public class Esp32BtClassicEmulatorTests
    {
        private readonly ITestOutputHelper _out;

        public Esp32BtClassicEmulatorTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        /// <summary>Runs only with the real-chip builds of the sketches asked for (and the fast mode's compiler for the other side).</summary>
        public sealed class BtPairFactAttribute : FactAttribute
        {
            public BtPairFactAttribute(bool slave, bool master)
            {
                if (slave && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RW_ESP32_BT_SLAVE_ELF"))) Skip = "RW_ESP32_BT_SLAVE_ELF verilmedi.";
                else if (master && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RW_ESP32_BT_MASTER_ELF"))) Skip = "RW_ESP32_BT_MASTER_ELF verilmedi.";
                else if ((!slave || !master) && !RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler.IsToolchainAvailable) Skip = "Hızlı mod derleyicisi (MSVC) yok.";
            }
        }

        /// <summary>Runs only with the real-chip build of the master sketch.</summary>
        public sealed class BtMasterTheoryAttribute : TheoryAttribute
        {
            public BtMasterTheoryAttribute()
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RW_ESP32_BT_MASTER_ELF"))) Skip = "RW_ESP32_BT_MASTER_ELF verilmedi.";
            }
        }

        private static string Sketch(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Esp32Sketches", name, name + ".ino"));

        /// <summary>
        /// A BluetoothSerial slave ("BTSlave") and a master that finds it by name, each in the mode asked: the master sends
        /// five lines, the slave answers each in capitals. Returns both serial outputs.
        /// </summary>
        private (string Slave, string Master) Pair(bool slaveOnChip, bool masterOnChip, double seconds = 9.0)
        {
            var w = new WorldDocument();
            var slave = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            slave.Name = "Kole";
            var master = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose { X = 1.5 });
            master.Name = "Ana";
            slave.Firmware = new FirmwareSource { FileName = "btslave.ino", Source = Sketch("btslave") };
            master.Firmware = new FirmwareSource { FileName = "btmaster.ino", Source = Sketch("btmaster") };
            if (slaveOnChip) slave.Parameters[Esp32Parts.ModeKey] = Esp32Parts.HardwareMode;
            if (masterOnChip) master.Parameters[Esp32Parts.ModeKey] = Esp32Parts.HardwareMode;
            (byte[], byte[]?) Elf(string variable)
            {
                string elf = Environment.GetEnvironmentVariable(variable)!, merged = Path.ChangeExtension(elf, ".merged.bin");
                return (File.ReadAllBytes(elf), File.Exists(merged) ? File.ReadAllBytes(merged) : null);
            }

            string dir = Path.Combine(Path.GetTempPath(), "robotwin-bt-pair-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32HardwareBuilder = src => Elf(src.Contains("begin(\"BTSlave\")") ? "RW_ESP32_BT_SLAVE_ELF" : "RW_ESP32_BT_MASTER_ELF"),
                Esp32Builder = src =>
                {
                    var build = new RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler().Compile(src, Path.Combine(dir, src.Contains("begin(\"BTSlave\")") ? "s" : "m"));
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                },
            };
            try
            {
                using var runner = new WorldRunner(w, options);
                runner.Step(seconds);
                var serial = runner.ReadSerial(null, false);
                foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
                foreach (var kv in serial) _out.WriteLine($"--- {kv.Key}\n{kv.Value}");
                string Of(WorldObject o) => (serial.FirstOrDefault(kv => kv.Key.StartsWith(o.Id + "/", StringComparison.Ordinal)).Value ?? string.Empty).Replace("\r", "");
                return (Of(slave), Of(master));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static void Check(string slave, string master)
        {
            Assert.Contains("ANA baglandi=1", master);
            Assert.Contains("KOLE istemci=1", slave);
            Assert.Contains("KOLE aldi: merhaba 0", slave);
            Assert.Contains("KOLE aldi: merhaba 4", slave);
            Assert.Contains("ANA aldi: MERHABA 0", master);
            Assert.Contains("ANA aldi: MERHABA 4", master);
        }

        /// <summary>[bt-classic] The real firmware's BluetoothSerial slave (Bluedroid's SPP server) with a fast-mode master.</summary>
        [BtPairFact(true, false)]
        public void AFirmwareSlaveServesAFastModeMaster()
        {
            var (slave, master) = Pair(slaveOnChip: true, masterOnChip: false);
            Check(slave, master);
        }

        /// <summary>[bt-classic] The real firmware's BluetoothSerial master (inquiry, SDP, pairing, RFCOMM) with a fast-mode slave.</summary>
        [BtPairFact(false, true)]
        public void AFirmwareMasterFindsAndTalksToAFastModeSlave()
        {
            var (slave, master) = Pair(slaveOnChip: false, masterOnChip: true);
            Check(slave, master);
        }

        /// <summary>
        /// [bt-classic] The real firmware's master and an HC-05 slave named "BTSlave" with its UART looped back: the module has
        /// no Secure Simple Pairing, so Bluedroid finds it without EIR (the name by a remote name request) and pairs the legacy
        /// way with the PIN the sketch set; a PIN the module does not take leaves the master unconnected.
        /// </summary>
        [BtMasterTheory]
        [InlineData("1234", true)]
        [InlineData("0000", false)]
        public void AFirmwareMasterPairsWithAnHc05ByItsPin(string modulePin, bool pairs)
        {
            string elf = Environment.GetEnvironmentVariable("RW_ESP32_BT_MASTER_ELF")!, merged = Path.ChangeExtension(elf, ".merged.bin");
            var w = new WorldDocument();
            var master = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            master.Firmware = new FirmwareSource { FileName = "btmaster.ino", Source = Sketch("btmaster") };
            master.Parameters[Esp32Parts.ModeKey] = Esp32Parts.HardwareMode;
            var hc = w.AddComponent(Lib, "hc-05", new WorldPose { X = 1.0 });
            hc.Parameters["name"] = "BTSlave";
            hc.Parameters["pin"] = modulePin;
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = 1.0, Y = 0.1 });
            void Wire(WorldObject a, string pa, WorldObject b, string pb) =>
                w.Cables.Add(new WorldCable { Id = w.NextId("C"), A = new CableEnd { ObjectId = a.Id, Pin = pa }, B = new CableEnd { ObjectId = b.Id, Pin = pb } });
            Wire(bat, "+", hc, "VCC");
            Wire(bat, "-", hc, "GND");
            Wire(hc, "TXD", hc, "RXD");   // loopback: what comes over the air goes back
            var options = new RunnerOptions { Esp32HardwareBuilder = _ => (File.ReadAllBytes(elf), File.Exists(merged) ? File.ReadAllBytes(merged) : null) };
            using var runner = new WorldRunner(w, options);
            runner.Step(30.0);   // no EIR: the name comes after the 20.48 s inquiry, by a remote name request
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            string text = string.Concat(runner.ReadSerial(null, false).Values).Replace("\r", "");
            _out.WriteLine(text);
            if (pairs)
            {
                Assert.Contains("ANA baglandi=1", text);
                Assert.Contains("ANA aldi: merhaba 0", text);   // the module's UART sent it back unchanged
                Assert.Contains("ANA aldi: merhaba 4", text);
            }
            else
            {
                Assert.Contains("ANA baglandi=0", text);   // found and paged, its pairing failed: connect() gives up
                Assert.DoesNotContain("ANA aldi:", text);
            }
        }

        /// <summary>[bt-classic] Both boards on their real firmware, each Bluedroid over its own emulated controller.</summary>
        [BtPairFact(true, true)]
        public void TwoFirmwaresTalkOverBluetoothClassic()
        {
            var (slave, master) = Pair(slaveOnChip: true, masterOnChip: true);
            Check(slave, master);
        }
    }
}
