// STM32 Nucleo-F401RE: A0'daki potansiyometre kartın LD2'sinin parlaklığını ayarlar (D13 = PA5, TIM2'nin 1. kanalından PWM);
// D14/D15'teki MPU-6050 (I2C1) kartın eğimini verir; eğim ST-LINK'in sanal COM portuna (USART2) yazılır.
#include <Wire.h>

const uint8_t MPU = 0x68;

void setup() {
  Serial.begin(115200);
  Wire.begin();
  Wire.beginTransmission(MPU);
  Wire.write(0x6B);   // PWR_MGMT_1: uykudan uyandırır
  Wire.write(0);
  Wire.endTransmission();
  pinMode(LED_BUILTIN, OUTPUT);
}

int16_t read16() {
  int16_t hi = Wire.read();
  return (int16_t)(hi << 8 | Wire.read());
}

void loop() {
  int pot = analogRead(A0);            // 10 bit
  analogWrite(LED_BUILTIN, pot / 4);   // 1 kHz'de 8 bit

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
