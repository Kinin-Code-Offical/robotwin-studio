// An MS5611 on SPI (SCK 13, SDO 12, SDA 11, CSB 10): its coefficients, then pressure (Pa) and temperature (0.01 °C).
#include <SPI.h>

uint16_t C[7];

uint32_t ask(uint8_t what, uint8_t n) {
  uint32_t v = 0;
  digitalWrite(10, LOW);
  SPI.transfer(what);
  while (n--) v = v << 8 | SPI.transfer(0);
  digitalWrite(10, HIGH);
  return v;
}

void setup() {
  Serial.begin(115200);
  pinMode(10, OUTPUT);
  digitalWrite(10, HIGH);
  SPI.begin();
  SPI.beginTransaction(SPISettings(4000000, MSBFIRST, SPI_MODE0));
  ask(0x1E, 0);
  delay(10);
  for (int i = 1; i < 7; i++) C[i] = ask(0xA0 + 2 * i, 2);
}

void loop() {
  ask(0x48, 0);
  delay(10);
  int64_t d1 = ask(0x00, 3);
  ask(0x58, 0);
  delay(10);
  int64_t dT = (int64_t)ask(0x00, 3) - (int64_t)C[5] * 256;
  int64_t off = (int64_t)C[2] * 65536 + C[4] * dT / 128, sens = (int64_t)C[1] * 32768 + C[3] * dT / 256;
  Serial.print(F("S "));
  Serial.print((long)((d1 * sens / 2097152 - off) / 32768));
  Serial.print(' ');
  Serial.println((long)(2000 + dT * C[6] / 8388608));
}
