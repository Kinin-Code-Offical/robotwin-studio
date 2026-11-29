// [bt-classic] A BluetoothSerial slave: found as "BTSlave", it answers each line it gets in capitals.
#include "BluetoothSerial.h"

BluetoothSerial bt;
String line;

void setup() {
  Serial.begin(115200);
  bt.begin("BTSlave");
  Serial.println("KOLE hazir");
}

void loop() {
  static bool had = false;
  bool has = bt.hasClient();
  if (has != had) {
    Serial.printf("KOLE istemci=%d\n", has);
    had = has;
  }
  while (bt.available()) {
    char c = (char)bt.read();
    if (c == '\n') {
      Serial.printf("KOLE aldi: %s\n", line.c_str());
      line.toUpperCase();
      bt.print(line + "\n");
      line = "";
    } else {
      line += c;
    }
  }
  delay(5);
}
