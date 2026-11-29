// STM32 Nucleo-F401RE: the pot on A0 sets the brightness of the board's LD2 (D13 = PA5, a PWM on TIM2's channel 1);
// the MPU-6050 on D14/D15 (I2C1) gives the board's tilt, written to the ST-LINK's virtual COM port (USART2).
#include <Wire.h>

const uint8_t MPU = 0x68;

void setup() {
  Serial.begin(115200);
  Wire.begin();
  Wire.beginTransmission(MPU);
  Wire.write(0x6B);   // PWR_MGMT_1: wake it up
  Wire.write(0);
  Wire.endTransmission();
  pinMode(LED_BUILTIN, OUTPUT);
}

int16_t read16() {
  int16_t hi = Wire.read();
  return (int16_t)(hi << 8 | Wire.read());
}

void loop() {
  int pot = analogRead(A0);            // 10 bits
  analogWrite(LED_BUILTIN, pot / 4);   // 8 bits at 1 kHz

  Wire.beginTransmission(MPU);
  Wire.write(0x3B);                    // ACCEL_XOUT_H
  Wire.endTransmission(false);
  Wire.requestFrom(MPU, (uint8_t)6);
  int16_t ax = read16();
  int16_t ay = read16();
  int16_t az = read16();
  (void)ay;
  float tilt = atan2((float)ax, (float)az) * 180.0f / PI;

  Serial.print("pot ");
  Serial.print(pot);
  Serial.print("  egim ");
  Serial.print(tilt, 1);
  Serial.println(" derece");
  delay(200);
}
