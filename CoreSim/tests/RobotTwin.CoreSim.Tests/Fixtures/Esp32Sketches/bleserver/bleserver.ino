#include <BLEDevice.h>
#include <BLEServer.h>
#include <BLE2902.h>
#define SVC "4fafc201-1fb5-459e-8fcc-c5c9c331914b"
#define CHR "beb5483e-36e1-4688-b7f5-ea07361b26a8"
BLECharacteristic *ch;
volatile bool connected = false;
class ServerCb : public BLEServerCallbacks {
  void onConnect(BLEServer *s) { connected = true; Serial.println("BAGLANDI"); }
  void onDisconnect(BLEServer *s) { connected = false; Serial.println("AYRILDI"); s->startAdvertising(); }
};
class WriteCb : public BLECharacteristicCallbacks {
  void onWrite(BLECharacteristic *c) { Serial.printf("YAZILDI %s\n", c->getValue().c_str()); }
};
void setup() {
  Serial.begin(115200);
  BLEDevice::init("rw-sunucu");
  BLEServer *s = BLEDevice::createServer();
  s->setCallbacks(new ServerCb());
  BLEService *svc = s->createService(SVC);
  ch = svc->createCharacteristic(CHR, BLECharacteristic::PROPERTY_READ | BLECharacteristic::PROPERTY_WRITE | BLECharacteristic::PROPERTY_NOTIFY);
  ch->addDescriptor(new BLE2902());
  ch->setCallbacks(new WriteCb());
  ch->setValue("merhaba");
  svc->start();
  BLEAdvertising *a = BLEDevice::getAdvertising();
  a->addServiceUUID(SVC);
  a->setScanResponse(true);
  BLEDevice::startAdvertising();
  Serial.println("YAYINDA");
}
uint32_t n = 0;
void loop() {
  if (connected) { n++; ch->setValue((uint8_t *)&n, 4); ch->notify(); }
  delay(200);
}
