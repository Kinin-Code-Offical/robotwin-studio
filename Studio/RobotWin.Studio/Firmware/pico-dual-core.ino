// Raspberry Pi Pico, iki çekirdek: 0. çekirdek GP26'daki (A0) potansiyometreyi okur, GP15'teki LED'in parlaklığını PWM ile ayarlar;
// 1. çekirdek kartın yeşil LED'ini (GP25) 0. çekirdekten bağımsız yakıp söndürür. Ölçümler seri monitöre yazılır.
const int POT = A0;   // GP26, ADC0
const int LED = 15;

void setup() {
  Serial.begin(115200);
  analogReadResolution(12);   // RP2040'ın ADC'si 12 bittir (analogRead istenmezse 10 bit verir)
  analogWriteFreq(5000);      // 5 kHz'lik PWM
  analogWriteRange(4095);     // görev oranı ADC'nin kendi adımlarıyla
  Serial.println("Pico hazir: cekirdek 0 isik ayari, cekirdek 1 kalp atisi");
}

void loop() {
  static unsigned long lastPrint = 0;
  int raw = analogRead(POT);   // 0..3,3 V için 0..4095
  analogWrite(LED, raw);
  if (millis() - lastPrint >= 200) {
    lastPrint = millis();
    Serial.printf("pot=%4d  %4d mV  parlaklik=%3d%%\n", raw, raw * 3300 / 4095, raw * 100 / 4095);
  }
  delay(10);
}

// İkinci çekirdek (setup1 ve loop1 orada kendi başına çalışır)
void setup1() {
  pinMode(LED_BUILTIN, OUTPUT);
}

void loop1() {
  digitalWrite(LED_BUILTIN, HIGH);
  delay(250);
  digitalWrite(LED_BUILTIN, LOW);
  delay(250);
}
