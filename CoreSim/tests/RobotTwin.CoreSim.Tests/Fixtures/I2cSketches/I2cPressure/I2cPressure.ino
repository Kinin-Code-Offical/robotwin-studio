// An MS5611 (0x77), an MS5837-30BA (0x76) and an ADXL375 (0x53) read as their sheets say: the coefficients once, then the
// two conversions with the longest oversampling and the sheets' integer compensation; the accelerometer's six bytes.
#include <Wire.h>

uint16_t C[2][7];
const uint8_t CHIP[2] = {0x77, 0x76};

bool command(uint8_t chip, uint8_t what) {
  Wire.beginTransmission(chip);
  Wire.write(what);
  return Wire.endTransmission() == 0;
}

uint32_t read(uint8_t chip, uint8_t n) {
  uint32_t v = 0;
  Wire.requestFrom(chip, n);
  while (Wire.available()) v = v << 8 | Wire.read();
  return v;
}

uint32_t convert(uint8_t chip, uint8_t what) {
  command(chip, what);
  delay(20);
  command(chip, 0x00);
  return read(chip, 3);
}

void setup() {
  Serial.begin(115200);
  Wire.begin();
  for (int k = 0; k < 2; k++) {
    Serial.print(command(CHIP[k], 0x1E) ? F("ok ") : F("no "));
    delay(10);
    for (int i = 1; i < 7; i++) {
      command(CHIP[k], 0xA0 + 2 * i);
      C[k][i] = read(CHIP[k], 2);
    }
  }
  command(0x53, 0x00);
  Serial.println(read(0x53, 1), HEX);
  Wire.beginTransmission(0x53);
  Wire.write(0x2D);
  Wire.write(0x08);
  Wire.endTransmission();
}

void loop() {
  for (int k = 0; k < 2; k++) {
    bool deep = k == 1;
    uint8_t osr = deep ? 0x0A : 0x08;
    int64_t d1 = convert(CHIP[k], 0x40 + osr), d2 = convert(CHIP[k], 0x50 + osr);
    int64_t dT = d2 - (int64_t)C[k][5] * 256;
    int64_t temp = 2000 + dT * C[k][6] / 8388608;
    int64_t off = (int64_t)C[k][2] * 65536 + C[k][4] * dT / 128;
    int64_t sens = (int64_t)C[k][1] * 32768 + C[k][3] * dT / 256;
    int64_t warm = temp - 2000;
    if (deep && warm >= 0) {
      off -= warm * warm / 16;
      temp -= 2 * dT * dT / 137438953472LL;
    } else if (!deep && warm < 0) {
      off -= 5 * warm * warm / 2;
      sens -= 5 * warm * warm / 4;
      temp -= dT * dT / 2147483648LL;
    }
    int64_t p = (d1 * sens / 2097152 - off) / (deep ? 8192 : 32768) * (deep ? 10 : 1);
    Serial.print(deep ? F(" D ") : F("B "));
    Serial.print((long)p);
    Serial.print(' ');
    Serial.print((long)temp);
  }
  command(0x53, 0x32);
  Wire.requestFrom(0x53, 6);
  Serial.print(F(" G"));
  for (int i = 0; i < 3; i++) {
    int16_t v = Wire.read();
    v |= Wire.read() << 8;
    Serial.print(' ');
    Serial.print(v);
  }
  Serial.println();
}
