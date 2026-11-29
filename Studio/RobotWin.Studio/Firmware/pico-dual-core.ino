// Raspberry Pi Pico, both cores: core 0 reads the pot on GP26 (A0) and sets the brightness of the LED on GP15 with PWM;
// core 1 blinks the green on-board LED (GP25) on its own, whatever core 0 is doing. Readings go to the serial monitor.
const int POT = A0;   // GP26, ADC0
const int LED = 15;

void setup() {
  Serial.begin(115200);
  analogReadResolution(12);   // the RP2040's ADC is 12 bits (analogRead gives 10 unless asked)
  analogWriteFreq(5000);      // 5 kHz PWM
  analogWriteRange(4095);     // duty in the ADC's own steps
  Serial.println("Pico hazir: cekirdek 0 isik ayari, cekirdek 1 kalp atisi");
}

void loop() {
  static unsigned long lastPrint = 0;
  int raw = analogRead(POT);   // 0..4095 over 0..3.3 V
  analogWrite(LED, raw);
  if (millis() - lastPrint >= 200) {
    lastPrint = millis();
    Serial.printf("pot=%4d  %4d mV  parlaklik=%3d%%\n", raw, raw * 3300 / 4095, raw * 100 / 4095);
  }
  delay(10);
}

// The second core (setup1/loop1 run there on their own)
void setup1() {
  pinMode(LED_BUILTIN, OUTPUT);
}

void loop1() {
  digitalWrite(LED_BUILTIN, HIGH);
  delay(250);
  digitalWrite(LED_BUILTIN, LOW);
  delay(250);
}
