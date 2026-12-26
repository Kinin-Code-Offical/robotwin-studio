// The sensor on the bus (MPU-6050, ADXL375 or HMC5883L) interrupts at D2 for each measurement; the sketch counts them and reads each.
// D7 low: the MPU-6050 holds its line until its data is read, and it pulls it down (open drain, the pin's own pull-up).
#include <Wire.h>

volatile unsigned long count = 0;
unsigned long from = 0, at = 0, seen = 0, read = 0;
uint8_t chip = 0, data = 0, many = 0;

void onInt() { count++; }

void put(uint8_t r, uint8_t v) {
  Wire.beginTransmission(chip);
  Wire.write(r);
  Wire.write(v);
  Wire.endTransmission();
}

bool there(uint8_t a) {
  Wire.beginTransmission(a);
  return Wire.endTransmission() == 0;
}

long look() {
  Wire.beginTransmission(chip);
  Wire.write(data);
  Wire.endTransmission(false);
  Wire.requestFrom(chip, many);
  long sum = 0;
  while (Wire.available()) sum += Wire.read();
  return sum;
}

void setup() {
  Serial.begin(115200);
  pinMode(2, INPUT);
  pinMode(7, INPUT_PULLUP);
  Wire.begin();
  Wire.setClock(400000);
  bool held = !digitalRead(7);
  int edge = RISING;
  const uint8_t known[] = {0x68, 0x69, 0x53, 0x1E};
  for (uint8_t a : known) if (!chip && there(a)) chip = a;
  Serial.print(F("A "));
  Serial.println(chip, HEX);
  if (chip == 0x68 || chip == 0x69) {
    data = 0x3B;
    many = 14;
    put(0x6B, 0);     // awake
    put(0x1A, 1);     // the low-pass filter: 1 kHz
    put(0x19, 9);     // a tenth of it
    put(0x37, held ? 0xF0 : 0);
    if (held) {
      pinMode(2, INPUT_PULLUP);
      edge = FALLING;
    }
    put(0x38, 1);
  } else if (chip == 0x53) {
    data = 0x32;
    many = 6;
    put(0x2C, 0x0A);  // 100 Hz
    put(0x2E, 0x80);
    put(0x2D, 0x08);
  } else {
    data = 0x03;
    many = 6;
    edge = FALLING;
    put(0x00, 0x18);  // 75 Hz
    put(0x02, 0x00);
  }

  attachInterrupt(digitalPinToInterrupt(2), onInt, edge);
  look();
  delay(100);
  noInterrupts();
  from = count;
  interrupts();
  at = millis();
}

void loop() {
  noInterrupts();
  unsigned long n = count;
  interrupts();
  if (n != seen) {
    seen = n;
    look();
    read++;
  }

  if (at && millis() - at >= 1000) {
    at = 0;
    Serial.print(F("D "));
    Serial.print(n - from);
    Serial.print(' ');
    Serial.println(read);
  }
}
