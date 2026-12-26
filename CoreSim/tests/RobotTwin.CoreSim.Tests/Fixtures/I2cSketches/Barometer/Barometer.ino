// A BMP280 driven register by register: "id 58", then every 100 ms
//   F <Pa read right after the start> <Pa once it is done> <°C x100> <µs it measured>
#include <Wire.h>

const uint8_t At = 0x76;
uint16_t T1, P1;
int16_t T2, T3, P2, P3, P4, P5, P6, P7, P8, P9;
int32_t fine;

void put(uint8_t r, uint8_t v) { Wire.beginTransmission(At); Wire.write(r); Wire.write(v); Wire.endTransmission(); }

void get(uint8_t r, uint8_t *to, uint8_t n) {
  Wire.beginTransmission(At); Wire.write(r); Wire.endTransmission(false);
  Wire.requestFrom(At, n);
  while (n--) *to++ = Wire.read();
}

uint16_t word16(uint8_t r) { uint8_t b[2]; get(r, b, 2); return b[0] | (uint16_t)b[1] << 8; }

int32_t celsius(int32_t adc) {
  int32_t v1 = ((((adc >> 3) - ((int32_t)T1 << 1))) * (int32_t)T2) >> 11;
  int32_t v2 = (((((adc >> 4) - (int32_t)T1) * ((adc >> 4) - (int32_t)T1)) >> 12) * (int32_t)T3) >> 14;
  fine = v1 + v2;
  return (fine * 5 + 128) >> 8;
}

uint32_t pascal(int32_t adc) {
  int64_t v1 = (int64_t)fine - 128000, v2 = v1 * v1 * (int64_t)P6, p;
  v2 += (v1 * (int64_t)P5) << 17;
  v2 += (int64_t)P4 << 35;
  v1 = ((v1 * v1 * (int64_t)P3) >> 8) + ((v1 * (int64_t)P2) << 12);
  v1 = ((((int64_t)1) << 47) + v1) * (int64_t)P1 >> 33;
  if (v1 == 0) return 0;
  p = 1048576 - adc;
  p = (((p << 31) - v2) * 3125) / v1;
  v1 = ((int64_t)P9 * (p >> 13) * (p >> 13)) >> 25;
  v2 = ((int64_t)P8 * p) >> 19;
  p = ((p + v1 + v2) >> 8) + ((int64_t)P7 << 4);
  return (uint32_t)p;
}

int32_t warm;

uint32_t air() {
  uint8_t b[6];
  get(0xF7, b, 6);
  warm = celsius((int32_t)b[3] << 12 | (int32_t)b[4] << 4 | b[5] >> 4);
  return pascal((int32_t)b[0] << 12 | (int32_t)b[1] << 4 | b[2] >> 4) / 256;
}

void setup() {
  Serial.begin(115200);
  Wire.begin();
  Wire.setClock(400000);
  delay(5);
  uint8_t id;
  get(0xD0, &id, 1);
  Serial.print(F("id ")); Serial.println(id, HEX);
  T1 = word16(0x88); T2 = word16(0x8A); T3 = word16(0x8C);
  P1 = word16(0x8E); P2 = word16(0x90); P3 = word16(0x92); P4 = word16(0x94); P5 = word16(0x96);
  P6 = word16(0x98); P7 = word16(0x9A); P8 = word16(0x9C); P9 = word16(0x9E);
}

void loop() {
  put(0xF4, 0x55);                   // forced: 37.5 ms
  unsigned long from = micros();
  uint32_t before = air();
  uint8_t s;
  do get(0xF3, &s, 1); while (s & 8);
  unsigned long took = micros() - from;
  uint32_t now = air();
  Serial.print(F("F ")); Serial.print(before); Serial.print(' '); Serial.print(now); Serial.print(' ');
  Serial.print(warm); Serial.print(' '); Serial.println(took);
  delay(60);
}
