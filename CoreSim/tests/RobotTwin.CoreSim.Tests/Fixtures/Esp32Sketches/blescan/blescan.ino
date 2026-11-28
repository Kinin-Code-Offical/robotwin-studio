#include <BLEDevice.h>
#include <BLEScan.h>
#include <BLEAdvertisedDevice.h>
void setup() {
  Serial.begin(115200);
  BLEDevice::init("rw-tarayici");
  Serial.println("BLE hazir");
  BLEScan *scan = BLEDevice::getScan();
  scan->setActiveScan(true);
  scan->setInterval(100);
  scan->setWindow(99);
  BLEScanResults *found = scan->start(2, false);
  Serial.printf("SONUC n=%d\n", found->getCount());
  for (int i = 0; i < found->getCount(); i++) {
    BLEAdvertisedDevice d = found->getDevice(i);
    Serial.printf("CIHAZ %s rssi=%d ad=%s\n", d.getAddress().toString().c_str(), d.getRSSI(), d.getName().c_str());
  }
}
void loop() { delay(100); }
