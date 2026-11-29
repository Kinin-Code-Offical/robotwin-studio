/* [pio] pico-sdk's pico/stdlib.h: the GPIO, time and clock helpers an Arduino-Pico sketch calls next to Arduino's. */
#pragma once
#include <stdint.h>
#include "Arduino.h"
#include "hardware/gpio.h"
#include "hardware/clocks.h"

typedef uint64_t absolute_time_t;

static inline void stdio_init_all(void) {}
static inline void sleep_ms(uint32_t ms) { delay(ms); }
static inline void sleep_us(uint64_t us) { delayMicroseconds((unsigned int)us); }
static inline void busy_wait_us_32(uint32_t us) { delayMicroseconds(us); }
static inline void busy_wait_us(uint64_t us) { delayMicroseconds((unsigned int)us); }
static inline void busy_wait_ms(uint32_t ms) { delay(ms); }
static inline uint32_t time_us_32(void) { return (uint32_t)micros(); }
static inline uint64_t time_us_64(void) { return (uint64_t)micros(); }
static inline absolute_time_t get_absolute_time(void) { return (absolute_time_t)micros(); }
static inline uint32_t to_ms_since_boot(absolute_time_t t) { return (uint32_t)(t / 1000u); }
static inline uint64_t to_us_since_boot(absolute_time_t t) { return t; }
static inline int64_t absolute_time_diff_us(absolute_time_t from, absolute_time_t to) { return (int64_t)(to - from); }
static inline absolute_time_t make_timeout_time_ms(uint32_t ms) { return get_absolute_time() + (uint64_t)ms * 1000u; }
static inline absolute_time_t make_timeout_time_us(uint64_t us) { return get_absolute_time() + us; }
static inline absolute_time_t delayed_by_us(absolute_time_t t, uint64_t us) { return t + us; }
static inline absolute_time_t delayed_by_ms(absolute_time_t t, uint32_t ms) { return t + (uint64_t)ms * 1000u; }
static inline bool time_reached(absolute_time_t t) { return get_absolute_time() >= t; }
