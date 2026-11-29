// STM32 Blue Pill: TIM1's channel 1 drives the servo on PA8 at 50 Hz, its pulse from the pot on PA0;
// TIM2's update interrupt blinks the LED on PC13 twice a second on its own.
HardwareTimer *servo = new HardwareTimer(TIM1);
HardwareTimer *blink = new HardwareTimer(TIM2);

void toggle() { digitalToggle(LED_BUILTIN); }

void setup() {
  Serial.begin(115200);
  pinMode(LED_BUILTIN, OUTPUT);
  servo->setMode(1, TIMER_OUTPUT_COMPARE_PWM1, PA8);
  servo->setOverflow(20000, MICROSEC_FORMAT);              // 50 Hz: 20 ms a period
  servo->setCaptureCompare(1, 1500, MICROSEC_COMPARE_FORMAT);
  servo->resume();
  blink->setOverflow(4, HERTZ_FORMAT);                     // toggles 4 times a second: blinks twice
  blink->attachInterrupt(toggle);
  blink->resume();
  Serial.println("Blue Pill hazir: TIM1 servo, TIM2 LED");
}

void loop() {
  int pot = analogRead(PA0);                               // 10 bits
  int us = map(pot, 0, 1023, 1000, 2000);
  servo->setCaptureCompare(1, us, MICROSEC_COMPARE_FORMAT);
  static unsigned long last = 0;
  if (millis() - last >= 500) {
    last = millis();
    Serial.printf("pot=%4d darbe=%d us\n", pot, us);
  }
  delay(20);
}
