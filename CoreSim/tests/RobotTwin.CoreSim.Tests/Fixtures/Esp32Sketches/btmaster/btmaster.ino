// [bt-classic] A BluetoothSerial master: finds "BTSlave" by name, connects, sends lines and prints the answers.
#include "BluetoothSerial.h"

BluetoothSerial bt;
String line;
int sent = 0, got = 0;

void setup() {
  Serial.begin(115200);
  bt.begin("BTMaster", true);
  bt.setPin("1234", 4);   // a module that pairs the legacy way asks for it (an ESP32 slave pairs with SSP)
  Serial.println("ANA basladi");
  unsigned long t0 = millis();
  bool ok = bt.connect("BTSlave");
  Serial.printf("ANA baglandi=%d sure=%lu\n", ok, millis() - t0);
}

void loop() {
  while (bt.available()) {
    char c = (char)bt.read();
    if (c == '\n') {
      got++;
      Serial.printf("ANA aldi: %s\n", line.c_str());
      line = "";
    } else {
      line += c;
    }
  }
  static unsigned long last = 0;
  if (bt.connected() && sent < 5 && millis() - last > 300) {
    last = millis();
    bt.printf("merhaba %d\n", sent++);
  }
  delay(5);
}
