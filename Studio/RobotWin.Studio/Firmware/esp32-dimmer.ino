// ESP32 ışık ayarı: IO34'teki potansiyometre IO25'teki LED'in parlaklığını ayarlar (LEDC PWM, 5 kHz, 10 bit).
// Kartın mavi LED'i (GPIO2) kalp atışı gibi yanıp söner; ölçümler seri monitöre yazılır.
const int POT = 34;
const int LED = 25;
const int HEARTBEAT = 2;

void setup() {
  Serial.begin(115200);
  analogReadResolution(12);
  ledcAttach(LED, 5000, 10);
  pinMode(HEARTBEAT, OUTPUT);
  Serial.println("ESP32 dimmer hazir");
}

void loop() {
  static unsigned long lastPrint = 0;
  int raw = analogRead(POT);                 // 0..4095
  int duty = map(raw, 0, 4095, 0, 1023);     // 10 bitlik görev oranı
  ledcWrite(LED, duty);
  digitalWrite(HEARTBEAT, (millis() / 250) % 2);

  if (millis() - lastPrint >= 200) {
    lastPrint = millis();
    Serial.printf("pot=%4d  %4lu mV  parlaklik=%3d%%\n", raw, analogReadMilliVolts(POT), duty * 100 / 1023);
  }
  delay(10);
}
