/* RoboTwin ESP32 simulation - the ROM's ets_sys.h: its printf and its wait. */
#pragma once
#include "Arduino.h"

inline void ets_delay_us(uint32_t us) { delayMicroseconds(us); }
inline void esp_rom_delay_us(uint32_t us) { delayMicroseconds(us); }
