// ESP32 NeoPixel: IO5'teki 8 LED'li WS2812B şeritte gökkuşağı akar; parlaklığını IO34'teki potansiyometre ayarlar.
// Adafruit_NeoPixel iki çalışma kipinde de çalışır (hızlı simülasyon ve donanıma uyumlu, RMT üzerinden).
#include <Adafruit_NeoPixel.h>

const int STRIP_PIN = 5;
const int LEDS = 8;
const int POT = 34;

Adafruit_NeoPixel strip(LEDS, STRIP_PIN, NEO_GRB + NEO_KHZ800);

void setup() {
  Serial.begin(115200);
  analogReadResolution(12);
  strip.begin();
  strip.show();   // bütün LED'ler sönük
  Serial.println("ESP32 NeoPixel hazir");
}

void loop() {
  static uint16_t hue = 0;
  static unsigned long lastPrint = 0;
  int raw = analogRead(POT);                        // 0..4095
  uint8_t bright = map(raw, 0, 4095, 4, 255);
  strip.setBrightness(bright);
  strip.rainbow(hue, 1, 255, 255, true);           // şerit boyunca renk çemberinin bir turu
  strip.show();
  hue += 512;

  if (millis() - lastPrint >= 500) {
    lastPrint = millis();
    Serial.printf("parlaklik=%3d  renk=%5u\n", bright, hue);
  }
  delay(20);
}
