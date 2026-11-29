#pragma once
/*
 * [stm32] The STM32 boards' own tables, as STM32duino's variants have them (variants/STM32F1xx/F103C8T_F103CB(T-U)/
 * variant_PILL_F103Cx.cpp and variants/STM32F4xx/F401R(B-C-D-E)T/variant_NUCLEO_F401RE.cpp): a sketch's pin number is the
 * variant's digital pin (its index in digitalPin[]), and so is the model's; an analog pin's number is PIN_Ax (0xC0 + x), a
 * digital pin of its own through analogInputPin[]. Each digital pin's port and number (port << 4 | n, port A = 0 … H = 7;
 * 0xFF: not connected), its ADC1 channel and whether a timer channel is on it (PeripheralPins.c's PinMap_ADC and
 * PinMap_TIM, the plain entries: an analogWrite() makes a PWM there).
 */
#include <stdint.h>

#if defined(ROBOTWIN_NUCLEO_F401RE)
/* NUCLEO-F401RE (STM32F401RET6, Cortex-M4F at 84 MHz): D0-D15 the Arduino headers, D16-D51 the ST morpho ones */
#define RW_STM32_DIGITAL 52
#define RW_STM32_ANALOG 16
#define RW_STM32_MHZ 84
static const uint8_t kStm32Digital[RW_STM32_DIGITAL] = {
    0x03, 0x02, 0x0A, 0x13, 0x15, 0x14, 0x1A, 0x08, 0x09, 0x27, 0x16, 0x07, 0x06, 0x05, 0x19, 0x18,   // D0-D15
    0x2A, 0x2C, 0xFF, 0x0D, 0x0E, 0x0F, 0x17, 0x2D, 0x2E, 0x2F, 0x70, 0x71, 0x22, 0x23,               // CN7 left: D16-D29
    0x2B, 0x32,                                                                                       // CN7 right: D30, D31
    0x29,                                                                                             // CN10 left: D32
    0x28, 0x26, 0x25, 0x0C, 0x0B, 0x1C, 0x1B, 0x12, 0x11, 0x1F, 0x1E, 0x1D, 0x24,                   // CN10 right: D33-D45
    0x00, 0x01, 0x04, 0x10, 0x21, 0x20};                                                              // D46-D51: A0-A5
static const uint8_t kStm32Analog[RW_STM32_ANALOG] = {46, 47, 48, 49, 50, 51, 11, 12, 28, 29, 35, 41, 45, 0, 1, 13};
/* PinMap_TIM (F401R): PA0-3, PA5-11, PA15, PB0, PB1, PB3-10, PB13-15, PC6-9 */
static inline bool rw_stm32_timer_pin(uint8_t code) {
    switch (code) {
    case 0x00: case 0x01: case 0x02: case 0x03: case 0x05: case 0x06: case 0x07: case 0x08: case 0x09: case 0x0A: case 0x0B: case 0x0F:
    case 0x10: case 0x11: case 0x13: case 0x14: case 0x15: case 0x16: case 0x17: case 0x18: case 0x19: case 0x1A: case 0x1D: case 0x1E:
    case 0x1F: case 0x26: case 0x27: case 0x28: case 0x29: return true;
    default: return false;
    }
}
#else
/* the Blue Pill (STM32F103C8T6, Cortex-M3 at 72 MHz): D0-D16 down its left side from the USB, D17-D34 the right */
#define RW_STM32_BLUEPILL 1
#define RW_STM32_DIGITAL 35
#define RW_STM32_ANALOG 10
#define RW_STM32_MHZ 72
static const uint8_t kStm32Digital[RW_STM32_DIGITAL] = {
    0x19, 0x18, 0x17, 0x16, 0x15, 0x14, 0x13, 0x0F, 0x0C, 0x0B, 0x0A, 0x09, 0x08, 0x1F, 0x1E, 0x1D, 0x1C,   // D0-D16
    0x2D, 0x2E, 0x2F, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x10, 0x11, 0x1A, 0x1B, 0x12, 0x0D, 0x0E};   // D17-D34
static const uint8_t kStm32Analog[RW_STM32_ANALOG] = {20, 21, 22, 23, 24, 25, 26, 27, 28, 29};
/* PinMap_TIM (F103C8): PA0-3, PA6-11, PA15, PB0, PB1, PB3-11, PB13-15 */
static inline bool rw_stm32_timer_pin(uint8_t code) {
    switch (code) {
    case 0x00: case 0x01: case 0x02: case 0x03: case 0x06: case 0x07: case 0x08: case 0x09: case 0x0A: case 0x0B: case 0x0F:
    case 0x10: case 0x11: case 0x13: case 0x14: case 0x15: case 0x16: case 0x17: case 0x18: case 0x19: case 0x1A: case 0x1B:
    case 0x1D: case 0x1E: case 0x1F: return true;
    default: return false;
    }
}
#endif

#define RW_PNUM_ANALOG_BASE 0xC0
#define RW_PNUM_ANALOG_INDEX 0x3F

/* digitalPinToPinName's pin: a digital pin, or an analog pin (PIN_Ax) through analogInputPin[]; -1 none */
static inline int rw_stm32_digital(int p) {
    if (p >= 0 && p < RW_STM32_DIGITAL) return kStm32Digital[p] == 0xFF ? -1 : p;
    if ((p & RW_PNUM_ANALOG_BASE) == RW_PNUM_ANALOG_BASE && (p & RW_PNUM_ANALOG_INDEX) < RW_STM32_ANALOG) return kStm32Analog[p & RW_PNUM_ANALOG_INDEX];
    return -1;
}

/* analogInputToDigitalPin: analogRead(0) is A0; PIN_Ax too; any other number is not an analog input (-1) */
static inline int rw_stm32_analog(int p) {
    if (p >= 0 && p < RW_STM32_ANALOG) return kStm32Analog[p];
    if ((p & RW_PNUM_ANALOG_BASE) == RW_PNUM_ANALOG_BASE && (p & RW_PNUM_ANALOG_INDEX) < RW_STM32_ANALOG) return kStm32Analog[p & RW_PNUM_ANALOG_INDEX];
    return -1;
}

/* a digital pin's ADC1 channel: PA0-PA7 IN0-7, PB0/PB1 IN8/9, PC0-PC5 IN10-15; -1 none */
static inline int rw_stm32_adc_channel(int d) {
    if (d < 0 || d >= RW_STM32_DIGITAL) return -1;
    uint8_t c = kStm32Digital[d];
    int port = c >> 4, n = c & 15;
    if (c == 0xFF) return -1;
    if (port == 0 && n < 8) return n;
    if (port == 1 && n < 2) return 8 + n;
#if defined(ROBOTWIN_NUCLEO_F401RE)
    if (port == 2 && n < 6) return 10 + n;
#endif
    return -1;
}

static inline bool rw_stm32_pwm(int d) { return d >= 0 && d < RW_STM32_DIGITAL && kStm32Digital[d] != 0xFF && rw_stm32_timer_pin(kStm32Digital[d]); }
