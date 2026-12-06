// RobotWinHil: a real board in the loop of a RobotWin Studio world, over its serial line (RWHIL/1).
// The board stands in for a board of the world: what it writes to its pins (digitalWrite, analogWrite, servo pulses)
// drives the simulated motors, LEDs and drivers, and the simulated sensors' voltages come back to it.
//
//   #include <RobotWinHil.h>
//   void setup() { Serial.begin(115200); RobotWinHil.begin(Serial); }
//   void loop()  { RobotWinHil.analogWrite(5, 120); int v = RobotWinHil.analogRead(A0); RobotWinHil.delay(2); }
//
// Each call also drives the real pin, so the same sketch runs a real robot. Call RobotWinHil.poll() (or use
// RobotWinHil.delay) often: the simulation's lines wait in the serial buffer until then.
#ifndef ROBOTWIN_HIL_H
#define ROBOTWIN_HIL_H

#include <Arduino.h>

#ifndef ROBOTWIN_HIL_PINS
#define ROBOTWIN_HIL_PINS 48
#endif

class RobotWinHilClass {
 public:
  void begin(Stream &line);
  void poll();
  void delay(unsigned long ms);

  void digitalWrite(uint8_t pin, uint8_t value);
  void analogWrite(uint8_t pin, int value);
  // A servo pulse in microseconds (544-2400 for 0-180 degrees); the real pin is left to the Servo library.
  void servoWrite(uint8_t pin, int microseconds);

  // The simulated input: analogRead in this board's own ADC counts, digitalRead as HIGH / LOW.
  int analogRead(uint8_t pin);
  int digitalRead(uint8_t pin);
  int millivolts(uint8_t pin);

  // A line came from the simulation within the last second.
  bool connected();

 private:
  void send(char type, int pin, long value);
  void sendText(char type, const char *text);
  void handle(char *line);
  static uint8_t crc8(const char *s);

  Stream *_line = nullptr;
  char _buf[40];
  uint8_t _len = 0;
  int16_t _mv[ROBOTWIN_HIL_PINS];
  int16_t _out[ROBOTWIN_HIL_PINS];
  char _outType[ROBOTWIN_HIL_PINS];
  unsigned long _lastLine = 0;
  unsigned long _lastResend = 0;
};

extern RobotWinHilClass RobotWinHil;

#endif
