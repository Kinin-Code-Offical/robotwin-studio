// STM32 Blue Pill: TIM1'in 1. kanalı PA8'deki servoyu 50 Hz ile sürer, darbesini PA0'daki potansiyometre verir;
// TIM2'nin taşma kesmesi PC13'teki LED'i kendi başına saniyede iki kez yakıp söndürür.
HardwareTimer *servo = new HardwareTimer(TIM1);
HardwareTimer *blink = new HardwareTimer(TIM2);

void toggle() { digitalToggle(LED_BUILTIN); }

void setup() {
  Serial.begin(115200);
  pinMode(LED_BUILTIN, OUTPUT);
  servo->setMode(1, TIMER_OUTPUT_COMPARE_PWM1, PA8);
  servo->setOverflow(20000, MICROSEC_FORMAT);              // 50 Hz: periyot 20 ms
  servo->setCaptureCompare(1, 1500, MICROSEC_COMPARE_FORMAT);
  servo->resume();
  blink->setOverflow(4, HERTZ_FORMAT);                     // saniyede 4 kez değişir: iki kez yanar
  blink->attachInterrupt(toggle);
  blink->resume();
  Serial.println("Blue Pill hazir: TIM1 servo, TIM2 LED");
}

void loop() {
  int pot = analogRead(PA0);                               // 10 bit
  int us = map(pot, 0, 1023, 1000, 2000);
  servo->setCaptureCompare(1, us, MICROSEC_COMPARE_FORMAT);
  static unsigned long last = 0;
  if (millis() - last >= 500) {
    last = millis();
    Serial.printf("pot=%4d darbe=%d us\n", pot, us);
  }
  delay(20);
}
