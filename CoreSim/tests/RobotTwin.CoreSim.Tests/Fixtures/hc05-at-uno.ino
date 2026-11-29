// The everyday way to set up an HC-05: an Uno talks to it over SoftwareSerial (D10 RX, D11 TX) at the AT mode's
// 38400 baud while EN is held high, and echoes its answers to the serial monitor. Built into hc05-at-uno.hex for Hc05Tests.
#include <SoftwareSerial.h>

SoftwareSerial bt(10, 11);   // RX, TX

String ask(const char* command) {
  bt.print(command);
  String reply;
  unsigned long t0 = millis();
  while (millis() - t0 < 200) {
    while (bt.available()) reply += (char)bt.read();
  }
  reply.replace("\r\n", "|");
  return reply;
}

void setup() {
  Serial.begin(9600);
  bt.begin(38400);
  delay(100);
  Serial.println("1 " + ask("AT\r\n"));
  Serial.println("2 " + ask("AT+NAME=ROBOTWIN\r\n"));
  Serial.println("3 " + ask("AT+NAME?\r\n"));
  Serial.println("4 " + ask("AT+VERSION?\r\n"));
  Serial.println("BITTI");
}

void loop() {
}
