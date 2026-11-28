#include <BLEDevice.h>
static BLEUUID svc("4fafc201-1fb5-459e-8fcc-c5c9c331914b");
static BLEUUID chr("beb5483e-36e1-4688-b7f5-ea07361b26a8");
volatile int notes = 0;
volatile uint32_t last = 0;
static void onNotify(BLERemoteCharacteristic *c, uint8_t *d, size_t n, bool isNotify) { notes++; if (n >= 4) memcpy((void *)&last, d, 4); }
void setup() {
  Serial.begin(115200);
  BLEDevice::init("rw-istemci");
  delay(1000);
  BLEScan *sc = BLEDevice::getScan();
  sc->setActiveScan(true);
  BLEScanResults *r = sc->start(2, false);
  BLEAdvertisedDevice *found = nullptr;
  for (int i = 0; i < r->getCount(); i++) {
    BLEAdvertisedDevice d = r->getDevice(i);
    if (d.haveServiceUUID() && d.isAdvertisingService(svc)) found = new BLEAdvertisedDevice(d);
  }
  if (!found) { Serial.println("SONUC bulunamadi"); return; }
  BLEClient *c = BLEDevice::createClient();
  bool ok = c->connect(found);
  BLERemoteService *s = ok ? c->getService(svc) : nullptr;
  BLERemoteCharacteristic *ch = s ? s->getCharacteristic(chr) : nullptr;
  String v = ch ? ch->readValue() : String("yok");
  if (ch) { ch->registerForNotify(onNotify); ch->writeValue("selam"); }
  delay(2000);
  Serial.printf("SONUC baglandi=%d okunan=%s bildirim=%d son=%u\n", ok ? 1 : 0, v.c_str(), notes, (unsigned)last);
}
void loop() { delay(100); }
