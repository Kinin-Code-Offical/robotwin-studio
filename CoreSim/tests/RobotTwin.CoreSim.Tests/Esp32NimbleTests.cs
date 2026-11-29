using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [nimble] NimBLE-Arduino 2.6.0's API in the fast mode, between two ESP32s on the world's radio: its classes, callbacks
    /// and defaults as the library has them.
    /// </summary>
    public sealed class Esp32NimbleTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-nimble-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public Esp32NimbleTests(ITestOutputHelper output) => _out = output;

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string Run(string a, string b, int steps)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var e1 = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose());
            e1.Firmware = new FirmwareSource { FileName = "a.ino", Source = a };
            var e2 = w.AddComponent(lib, Esp32Parts.DevKitCId, new WorldPose { X = 1.0 });
            e2.Firmware = new FirmwareSource { FileName = "b.ino", Source = b };
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, Path.Combine(_dir, "esp32"));
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var runner = new WorldRunner(w, options);
            for (int i = 0; i < steps; i++) runner.Step(0.01);
            foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            var serial = runner.ReadSerial(null, false);
            foreach (var kv in serial) _out.WriteLine($"--- {kv.Key}{Environment.NewLine}{kv.Value}");
            return string.Concat(serial.Values).Replace("\r", "");
        }

        private const string Server = @"#include <NimBLEDevice.h>
static uint8_t level = 42;
static bool subscribed = false;
static int reads = 0;
NimBLECharacteristic* lvl;
class ServerCb : public NimBLEServerCallbacks {
  void onConnect(NimBLEServer* s, NimBLEConnInfo& info) override { Serial.printf(""SRV baglandi %s\n"", info.getAddress().toString().c_str()); }
  void onDisconnect(NimBLEServer* s, NimBLEConnInfo& info, int reason) override { Serial.printf(""SRV koptu %d\n"", reason); }
};
class ChrCb : public NimBLECharacteristicCallbacks {
  void onRead(NimBLECharacteristic* c, NimBLEConnInfo& info) override { reads++; c->setValue(level); }
  void onWrite(NimBLECharacteristic* c, NimBLEConnInfo& info) override { level = c->getValue<uint8_t>(); Serial.printf(""SRV yazildi %u\n"", level); }
  void onSubscribe(NimBLECharacteristic* c, NimBLEConnInfo& info, uint16_t sub) override { subscribed = sub != 0; Serial.printf(""SRV abone %u\n"", sub); }
};
void setup() {
  Serial.begin(115200);
  NimBLEDevice::init(""NimBLE-Srv"");
  NimBLEServer* srv = NimBLEDevice::createServer();
  srv->setCallbacks(new ServerCb());
  NimBLEService* svc = srv->createService(""BAAD"");
  lvl = svc->createCharacteristic(""F00D"", NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::WRITE | NIMBLE_PROPERTY::NOTIFY);
  lvl->setCallbacks(new ChrCb());
  lvl->setValue(level);
  NimBLECharacteristic* food = svc->createCharacteristic(""BEEF"", NIMBLE_PROPERTY::READ);
  food->setValue(""Burger"");
  svc->start();
  NimBLEAdvertising* adv = NimBLEDevice::getAdvertising();
  adv->setName(""NimBLE-Srv"");
  adv->addServiceUUID(""BAAD"");
  adv->start();
}
void loop() {
  delay(100);
  if (subscribed) { level++; lvl->setValue(level); lvl->notify(); }
  static unsigned long last = 0;
  if (millis() - last > 1000) { last = millis(); Serial.printf(""SRV okuma=%d\n"", reads); }
}
";

        private const string Client = @"#include <NimBLEDevice.h>
volatile int notes = 0, lastv = -1;
const NimBLEAdvertisedDevice* found = nullptr;
class ScanCb : public NimBLEScanCallbacks {
  void onResult(const NimBLEAdvertisedDevice* d) override {
    if (d->isAdvertisingService(NimBLEUUID(""BAAD""))) { found = d; NimBLEDevice::getScan()->stop(); }
  }
};
void onNote(NimBLERemoteCharacteristic* c, uint8_t* data, size_t len, bool isNotify) { notes++; lastv = data[0]; }
void setup() {
  Serial.begin(115200);
  NimBLEDevice::init("""");
  NimBLEScan* scan = NimBLEDevice::getScan();
  scan->setScanCallbacks(new ScanCb());
  scan->getResults(2000);
  Serial.printf(""CLI bulundu %d ad='%s' uuid=%s\n"", found != nullptr, found ? found->getName().c_str() : """", found ? found->getServiceUUID().toString().c_str() : """");
  if (!found) return;
  NimBLEClient* cl = NimBLEDevice::createClient();
  unsigned long t0 = millis();
  bool ok = cl->connect(found);
  unsigned long tc = millis() - t0;
  NimBLERemoteService* svc = ok ? cl->getService(""BAAD"") : nullptr;
  NimBLERemoteCharacteristic* lvl = svc ? svc->getCharacteristic(""F00D"") : nullptr;
  NimBLERemoteCharacteristic* food = svc ? svc->getCharacteristic(""BEEF"") : nullptr;
  std::string name = food ? std::string(food->readValue()) : std::string(""-"");
  int v1 = lvl ? lvl->readValue<uint8_t>() : -1;
  bool w = lvl && lvl->writeValue((uint8_t)7, true);
  int v2 = lvl ? lvl->readValue<uint8_t>() : -1;
  bool s = lvl && lvl->subscribe(true, onNote);
  Serial.printf(""CLI ok=%d ad=%s v1=%d w=%d v2=%d abone=%d bildirir=%d uuid=%s baglanti<%d\n"", ok, name.c_str(), v1, w, v2, s, lvl ? lvl->canNotify() : -1,
                lvl ? lvl->getUUID().toString().c_str() : """", tc < 200);
}
void loop() { delay(250); Serial.printf(""notes=%d last=%d\n"", notes, lastv); }
";

        /// <summary>
        /// A NimBLE server and a NimBLE client: the client's scan finds the server by the 16-bit service UUID its advertisement
        /// carries (NimBLE prints it "0xbaad"), connects, discovers, reads the fixed value as it is and the other through
        /// onRead(), writes it with a response (onWrite() on the server), subscribes (onSubscribe(…, 1)), and the server's
        /// notify() reaches its callback.
        /// </summary>
        [Esp32Fact]
        public void ANimbleClientFindsReadsWritesAndSubscribesToANimbleServer()
        {
            string text = Run(Server, Client, 400);
            Assert.Contains("CLI bulundu 1 ad='NimBLE-Srv' uuid=0xbaad", text);
            Assert.Contains("CLI ok=1 ad=Burger v1=42 w=1 v2=7 abone=1 bildirir=1 uuid=0xf00d baglanti<1", text);
            Assert.Contains("SRV baglandi", text);
            Assert.Contains("SRV yazildi 7", text);
            Assert.Contains("SRV abone 1", text);
            var last = text.Split('\n').Last(l => l.StartsWith("notes=", StringComparison.Ordinal));
            Assert.True(int.Parse(last.Split(' ')[0].Substring(6)) >= 10, last);
            Assert.True(int.Parse(last.Split(' ')[1].Substring(5)) > 7, last);
            var reads = text.Split('\n').Last(l => l.StartsWith("SRV okuma=", StringComparison.Ordinal));
            Assert.Equal("SRV okuma=2", reads.Trim());   // the two reads of F00D asked the server; BEEF's has no callback either way
        }

        private const string Scanner = @"#include <NimBLEDevice.h>
void setup() {
  Serial.begin(115200);
  NimBLEDevice::init(""tarayici"");
  NimBLEScan* scan = NimBLEDevice::getScan();
  NimBLEScanResults pasif = scan->getResults(1500);
  const NimBLEAdvertisedDevice* p = pasif.getCount() ? pasif.getDevice(0) : nullptr;
  Serial.printf(""PASIF n=%d ad='%s' svc=%d yanit=%d\n"", pasif.getCount(), p ? p->getName().c_str() : """",
                p ? p->isAdvertisingService(NimBLEUUID(""4fafc201-1fb5-459e-8fcc-c5c9c331914b"")) : 0, p ? (int)p->getPayload().size() : 0);
  scan->setActiveScan(true);
  NimBLEScanResults aktif = scan->getResults(1500);
  const NimBLEAdvertisedDevice* a = aktif.getCount() ? aktif.getDevice(0) : nullptr;
  Serial.printf(""AKTIF n=%d ad='%s' svc=%d\n"", aktif.getCount(), a ? a->getName().c_str() : """",
                a ? a->isAdvertisingService(NimBLEUUID(""4fafc201-1fb5-459e-8fcc-c5c9c331914b"")) : 0);
}
void loop() { delay(100); }
";

        /// <summary>
        /// NimBLE scans passively by default: the Bluedroid server's advertisement carries its 128-bit service and its scan
        /// response its name, so a passive scan finds the service but no name; setActiveScan(true) brings the name.
        /// </summary>
        [Esp32Fact]
        public void NimblesDefaultScanIsPassiveAndAnActiveOneSeesTheName()
        {
            string text = Run(Esp32RadioFixture.BleServer, Scanner, 400);
            Assert.Contains("PASIF n=1 ad='' svc=1", text);
            Assert.Contains("AKTIF n=1 ad='RW-Sensor' svc=1", text);
        }
    }
}
