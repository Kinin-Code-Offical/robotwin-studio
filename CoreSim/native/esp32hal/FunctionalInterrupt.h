/* RoboTwin ESP32 simulation - the core's FunctionalInterrupt.h: a pin's or a timer's interrupt handled by a std::function. */
#pragma once
#include <functional>
#include "Arduino.h"

void attachInterrupt(uint8_t pin, std::function<void(void)> intRoutine, int mode);
void timerAttachInterrupt(hw_timer_t* timer, std::function<void(void)> userFunc);
