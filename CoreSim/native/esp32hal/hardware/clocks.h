/* [pio] pico-sdk's hardware_clocks: the clocks a sketch asks for (clk_sys sets the PIO's pace). */
#pragma once
#include <stdint.h>
#include "hardware/gpio.h"

enum clock_index { clk_gpout0 = 0, clk_gpout1, clk_gpout2, clk_gpout3, clk_ref, clk_sys, clk_peri, clk_usb, clk_adc, clk_rtc, CLK_COUNT };
typedef enum clock_index clock_handle_t;

uint32_t rw_clock_get_hz(int clk);
bool rw_set_sys_clock_khz(uint32_t khz);

static inline uint32_t clock_get_hz(enum clock_index clk) { return rw_clock_get_hz((int)clk); }
static inline bool set_sys_clock_khz(uint32_t freq_khz, bool required) { (void)required; return rw_set_sys_clock_khz(freq_khz); }
static inline bool set_sys_clock_hz(uint32_t freq_hz, bool required) { (void)required; return rw_set_sys_clock_khz(freq_hz / 1000u); }
static inline uint32_t frequency_count_khz(uint src) { (void)src; return rw_clock_get_hz(clk_sys) / 1000u; }
