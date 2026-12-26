// An MCP2515 on SPI at 500 kbit/s, its INT told of every message. D7 low: a sender, a counted frame every 3 ms.
// Otherwise a receiver: with D8 low it reads whenever it finds INT low, else when INT's falling edge interrupted it.
#include <SPI.h>

#if defined(ESP32)
const int CS = 5, IRQ = 4, SENDS = 25, LOOKS = 26;
#elif defined(ARDUINO_ARCH_RP2040)
const int CS = 17, IRQ = 15, SENDS = 14, LOOKS = 13;
#else
const int CS = 10, IRQ = 2, SENDS = 7, LOOKS = 8;
#endif

volatile bool told = false;
unsigned long reads = 0, empty = 0, twice = 0, missed = 0, next = 0, last = 0, shown = 0;

void onInt() { told = true; }

uint8_t ask(uint8_t a, uint8_t b, uint8_t c, uint8_t n) {
  digitalWrite(CS, LOW);
  uint8_t v = SPI.transfer(a);
  if (n > 1) v = SPI.transfer(b);
  if (n > 2) v = SPI.transfer(c);
  digitalWrite(CS, HIGH);
  return v;
}

void put(uint8_t at, uint8_t v) { ask(0x02, at, v, 3); }

// one message of the chip's, if it has one
bool take() {
  uint8_t have = ask(0xA0, 0, 0, 2) & 3;
  if (!have) return false;
  digitalWrite(CS, LOW);
  SPI.transfer(have & 1 ? 0x92 : 0x96);
  unsigned long n = SPI.transfer(0);
  n = n << 8 | SPI.transfer(0);
  digitalWrite(CS, HIGH);
  if (reads && n == last) twice++;
  else if (reads && n != last + 1) missed += n - last - 1;
  last = n;
  reads++;
  return true;
}

void setup() {
  Serial.begin(115200);
  pinMode(CS, OUTPUT);
  digitalWrite(CS, HIGH);
  pinMode(SENDS, INPUT_PULLUP);
  pinMode(LOOKS, INPUT_PULLUP);
  pinMode(IRQ, INPUT);
  SPI.begin();
  SPI.beginTransaction(SPISettings(8000000, MSBFIRST, SPI_MODE0));
  ask(0xC0, 0, 0, 1);
  delay(10);
  put(0x28, 0x02);
  put(0x29, 0x90);
  put(0x2A, 0x00);
  put(0x60, 0x64);  // any frame, a second one into the other buffer
  put(0x70, 0x60);
  if (digitalRead(SENDS)) {
    put(0x2B, 0x03);  // a message in either buffer
    attachInterrupt(digitalPinToInterrupt(IRQ), onInt, FALLING);
  }
  put(0x0F, 0x00);
  delay(20);
}

void loop() {
  if (!digitalRead(SENDS)) {
    if (millis() < next) return;
    next = millis() + 3;
    digitalWrite(CS, LOW);
    const uint8_t frame[] = {0x40, 0x24, 0x60, 0, 0, 2, (uint8_t)(reads >> 8), (uint8_t)reads};
    for (uint8_t b : frame) SPI.transfer(b);
    digitalWrite(CS, HIGH);
    ask(0x81, 0, 0, 1);
    reads++;
    return;
  }

  if (!digitalRead(LOOKS)) {
    if (!digitalRead(IRQ) && !take()) empty++;
  } else if (told) {
    told = false;
    while (take()) {}
  }

  if (millis() - shown >= 100) {
    shown = millis();
    Serial.print(F("R "));
    Serial.print(reads);
    Serial.print(' ');
    Serial.print(empty);
    Serial.print(' ');
    Serial.print(twice);
    Serial.print(' ');
    Serial.print(missed);
    Serial.print(' ');
    Serial.println(last);
  }
}
