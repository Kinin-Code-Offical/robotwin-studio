// [bluepad32] A Bluepad32 host: takes a new controller, lights it red with a short rumble and prints what it reads.
#include <Bluepad32.h>

ControllerPtr pad = nullptr;

void onConnected(ControllerPtr c) {
  if (pad != nullptr) return;
  pad = c;
  ControllerProperties p = c->getProperties();
  Serial.printf("BAGLANDI model=%s vid=%04x pid=%04x\n", c->getModelName().c_str(), p.vendor_id, p.product_id);
  c->setColorLED(255, 0, 0);
  c->playDualRumble(0, 200, 0x80, 0x40);
}

void onDisconnected(ControllerPtr c) {
  if (c != pad) return;
  pad = nullptr;
  Serial.println("AYRILDI");
}

void setup() {
  Serial.begin(115200);
  BP32.setup(&onConnected, &onDisconnected);
  BP32.enableNewBluetoothConnections(true);
  Serial.println("BP32 hazir");
}

void loop() {
  BP32.update();
  static unsigned long last = 0;
  if (pad && pad->isConnected() && millis() - last > 200) {
    last = millis();
    Serial.printf("x=%d y=%d rx=%d ry=%d gaz=%d fren=%d tus=0x%04x dpad=0x%02x\n", pad->axisX(), pad->axisY(), pad->axisRX(),
                  pad->axisRY(), pad->throttle(), pad->brake(), pad->buttons(), pad->dpad());
  }
  delay(5);
}
