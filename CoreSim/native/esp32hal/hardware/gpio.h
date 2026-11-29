/* [pio] pico-sdk's hardware_gpio as an Arduino-Pico sketch sees it, on RobotWin's RP2040 model: SIO pins through the
   Arduino API, a pin's function (SIO, PIO0, PIO1) and pulls kept by the PIO model (rw_pio.cpp). */
#pragma once
#include <stdint.h>
#include "Arduino.h"

#ifndef RW_PICO_TYPES
#define RW_PICO_TYPES
typedef unsigned int uint;
#endif

#define NUM_BANK0_GPIOS 30

/* pico/platform.h's, which every SDK header brings */
static inline void tight_loop_contents(void) {}
static inline void __breakpoint(void) {}
static inline uint get_core_num(void) { return 0; }

enum gpio_function {
    GPIO_FUNC_XIP = 0, GPIO_FUNC_SPI = 1, GPIO_FUNC_UART = 2, GPIO_FUNC_I2C = 3, GPIO_FUNC_PWM = 4, GPIO_FUNC_SIO = 5,
    GPIO_FUNC_PIO0 = 6, GPIO_FUNC_PIO1 = 7, GPIO_FUNC_GPCK = 8, GPIO_FUNC_USB = 9, GPIO_FUNC_NULL = 0x1f,
};
typedef enum gpio_function gpio_function_t;

#define GPIO_OUT 1
#define GPIO_IN 0

/* the model's side (rw_pio.cpp) */
void rw_gpio_set_function(uint gpio, int fn);
int rw_gpio_get_function(uint gpio);
void rw_gpio_set_pulls(uint gpio, bool up, bool down);
bool rw_gpio_pull_up_on(uint gpio);
bool rw_gpio_pull_down_on(uint gpio);

static inline void gpio_set_function(uint gpio, enum gpio_function fn) { rw_gpio_set_function(gpio, (int)fn); }
static inline enum gpio_function gpio_get_function(uint gpio) { return (enum gpio_function)rw_gpio_get_function(gpio); }
static inline void gpio_init(uint gpio) { pinMode((uint8_t)gpio, INPUT); rw_gpio_set_function(gpio, GPIO_FUNC_SIO); }
static inline void gpio_deinit(uint gpio) { rw_gpio_set_function(gpio, GPIO_FUNC_NULL); }
static inline void gpio_init_mask(uint32_t mask) { for (uint g = 0; g < 32; g++) if (mask >> g & 1u) gpio_init(g); }
static inline void gpio_set_pulls(uint gpio, bool up, bool down) { rw_gpio_set_pulls(gpio, up, down); }
static inline void gpio_pull_up(uint gpio) { rw_gpio_set_pulls(gpio, true, false); }
static inline void gpio_pull_down(uint gpio) { rw_gpio_set_pulls(gpio, false, true); }
static inline void gpio_disable_pulls(uint gpio) { rw_gpio_set_pulls(gpio, false, false); }
static inline bool gpio_is_pulled_up(uint gpio) { return rw_gpio_pull_up_on(gpio); }
static inline bool gpio_is_pulled_down(uint gpio) { return rw_gpio_pull_down_on(gpio); }
static inline void gpio_set_dir(uint gpio, bool out) {
    if (out) pinMode((uint8_t)gpio, OUTPUT);
    else pinMode((uint8_t)gpio, rw_gpio_pull_up_on(gpio) ? INPUT_PULLUP : rw_gpio_pull_down_on(gpio) ? INPUT_PULLDOWN : INPUT);
    rw_gpio_set_function(gpio, GPIO_FUNC_SIO);
}
static inline void gpio_put(uint gpio, bool value) { digitalWrite((uint8_t)gpio, value ? HIGH : LOW); }
static inline bool gpio_get(uint gpio) { return digitalRead((uint8_t)gpio) != 0; }
static inline bool gpio_get_out_level(uint gpio) { return digitalRead((uint8_t)gpio) != 0; }
static inline void gpio_set_mask(uint32_t mask) { for (uint g = 0; g < 32; g++) if (mask >> g & 1u) gpio_put(g, true); }
static inline void gpio_clr_mask(uint32_t mask) { for (uint g = 0; g < 32; g++) if (mask >> g & 1u) gpio_put(g, false); }
static inline void gpio_xor_mask(uint32_t mask) { for (uint g = 0; g < 32; g++) if (mask >> g & 1u) gpio_put(g, !gpio_get(g)); }
static inline void gpio_put_masked(uint32_t mask, uint32_t value) { for (uint g = 0; g < 32; g++) if (mask >> g & 1u) gpio_put(g, (value >> g & 1u) != 0); }
static inline void gpio_put_all(uint32_t value) { gpio_put_masked((1u << NUM_BANK0_GPIOS) - 1u, value); }
static inline uint32_t gpio_get_all(void) { uint32_t v = 0; for (uint g = 0; g < NUM_BANK0_GPIOS; g++) v |= (uint32_t)gpio_get(g) << g; return v; }
static inline void gpio_set_dir_out_masked(uint32_t mask) { for (uint g = 0; g < 32; g++) if (mask >> g & 1u) gpio_set_dir(g, true); }
static inline void gpio_set_dir_in_masked(uint32_t mask) { for (uint g = 0; g < 32; g++) if (mask >> g & 1u) gpio_set_dir(g, false); }
static inline void gpio_set_dir_masked(uint32_t mask, uint32_t value) { for (uint g = 0; g < 32; g++) if (mask >> g & 1u) gpio_set_dir(g, (value >> g & 1u) != 0); }
