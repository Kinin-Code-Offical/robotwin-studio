#include "RobotWinHil.h"

RobotWinHilClass RobotWinHil;

#if defined(ESP32)
static const long kMilliVolts = 3300;
static const long kCounts = 4095;
#elif defined(ARDUINO_ARCH_RP2040) || defined(ARDUINO_ARCH_STM32)
static const long kMilliVolts = 3300;
static const long kCounts = 1023;
#else
static const long kMilliVolts = 5000;
static const long kCounts = 1023;
#endif

#ifdef ARDUINO_BOARD
static const char kBoard[] = ARDUINO_BOARD;
#else
static const char kBoard[] = "board";
#endif

uint8_t RobotWinHilClass::crc8(const char *s) {
  uint8_t crc = 0;
  for (; *s; s++) {
    crc ^= (uint8_t)*s;
    for (uint8_t i = 0; i < 8; i++) crc = (crc & 0x80) ? (uint8_t)((crc << 1) ^ 0x07) : (uint8_t)(crc << 1);
  }
  return crc;
}

void RobotWinHilClass::begin(Stream &line) {
  _line = &line;
  for (int i = 0; i < ROBOTWIN_HIL_PINS; i++) {
    _mv[i] = -1;
    _out[i] = -1;
    _outType[i] = 0;
  }
  char hello[48];
  snprintf(hello, sizeof hello, "RWHIL/1 %s", kBoard);
  sendText('H', hello);
}

void RobotWinHilClass::send(char type, int pin, long value) {
  if (!_line) return;
  char body[24];
  snprintf(body, sizeof body, "%c%d=%ld", type, pin, value);
  char crc[4];
  snprintf(crc, sizeof crc, "*%02X", crc8(body));
  _line->print(body);
  _line->print(crc);
  _line->print('\n');
}

void RobotWinHilClass::sendText(char type, const char *text) {
  if (!_line) return;
  char body[48];
  snprintf(body, sizeof body, "%c%s", type, text);
  char crc[4];
  snprintf(crc, sizeof crc, "*%02X", crc8(body));
  _line->print(body);
  _line->print(crc);
  _line->print('\n');
}

void RobotWinHilClass::handle(char *line) {
  char *star = strrchr(line, '*');
  if (!star || strlen(star) != 3) return;
  uint8_t given = (uint8_t)strtol(star + 1, nullptr, 16);
  *star = 0;
  if (crc8(line) != given) return;
  _lastLine = millis();
  char type = line[0];
  if (type == 'T') {
    sendText('T', line + 1);  // echo: the simulation measures the round trip
    return;
  }
  if (type == 'H') {
    char hello[48];
    snprintf(hello, sizeof hello, "RWHIL/1 %s", kBoard);
    sendText('H', hello);
    _lastResend = 0;  // the simulation (re)started: it hears every output again
    return;
  }
  if (type != 'A' && type != 'I') return;
  char *eq = strchr(line, '=');
  if (!eq) return;
  int pin = atoi(line + 1);
  long value = atol(eq + 1);
  if (pin < 0 || pin >= ROBOTWIN_HIL_PINS) return;
  _mv[pin] = type == 'A' ? (int16_t)value : (int16_t)(value ? kMilliVolts : 0);
}

void RobotWinHilClass::poll() {
  if (!_line) return;
  while (_line->available() > 0) {
    char c = (char)_line->read();
    if (c == '\n') {
      _buf[_len] = 0;
      if (_len > 0) handle(_buf);
      _len = 0;
    } else if (c != '\r') {
      if (_len < sizeof _buf - 1) _buf[_len++] = c;
      else _len = 0;  // a torn line
    }
  }
  // every output again now and then: a simulation that started late hears the board's state
  if (millis() - _lastResend >= 250) {
    _lastResend = millis();
    for (int i = 0; i < ROBOTWIN_HIL_PINS; i++)
      if (_outType[i]) send(_outType[i], i, _out[i]);
  }
}

void RobotWinHilClass::delay(unsigned long ms) {
  unsigned long start = millis();
  do {
    poll();
  } while (millis() - start < ms);
}

void RobotWinHilClass::digitalWrite(uint8_t pin, uint8_t value) {
  ::digitalWrite(pin, value);
  if (pin >= ROBOTWIN_HIL_PINS) return;
  int16_t v = value ? 1 : 0;
  if (_outType[pin] == 'D' && _out[pin] == v) return;
  _outType[pin] = 'D';
  _out[pin] = v;
  send('D', pin, v);
}

void RobotWinHilClass::analogWrite(uint8_t pin, int value) {
  ::analogWrite(pin, value);
  if (pin >= ROBOTWIN_HIL_PINS) return;
  int16_t v = (int16_t)constrain(value, 0, 255);
  if (_outType[pin] == 'P' && _out[pin] == v) return;
  _outType[pin] = 'P';
  _out[pin] = v;
  send('P', pin, v);
}

void RobotWinHilClass::servoWrite(uint8_t pin, int microseconds) {
  if (pin >= ROBOTWIN_HIL_PINS) return;
  int16_t v = (int16_t)constrain(microseconds, 0, 20000);
  if (_outType[pin] == 'S' && _out[pin] == v) return;
  _outType[pin] = 'S';
  _out[pin] = v;
  send('S', pin, v);
}

int RobotWinHilClass::millivolts(uint8_t pin) {
  poll();
  return pin < ROBOTWIN_HIL_PINS && _mv[pin] >= 0 ? _mv[pin] : 0;
}

int RobotWinHilClass::analogRead(uint8_t pin) {
  long mv = millivolts(pin);
  return (int)constrain(mv * kCounts / kMilliVolts, 0, kCounts);
}

int RobotWinHilClass::digitalRead(uint8_t pin) {
  return (long)millivolts(pin) * 10 > kMilliVolts * 6 ? HIGH : LOW;  // long: an AVR int overflows at 32767
}

bool RobotWinHilClass::connected() { return _lastLine != 0 && millis() - _lastLine < 1000; }
