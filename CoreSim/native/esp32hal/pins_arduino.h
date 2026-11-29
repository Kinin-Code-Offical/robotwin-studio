/* variants/esp32/pins_arduino.h (ESP32-DevKitC / DevKit V1) */
#ifndef RW_PINS_ARDUINO_H
#define RW_PINS_ARDUINO_H
#include <stdint.h>

#ifdef ROBOTWIN_RP2040
/* [rp2040] variants/rpipico/pins_arduino.h (Arduino-Pico): 30 GPIOs, the LED on GP25, ADC on GP26-29 */
#define NUM_DIGITAL_PINS 30
#define NUM_ANALOG_INPUTS 4
#ifdef ARDUINO_RASPBERRY_PI_PICO_W
/* [pico-w] variants/rpipicow: the LED is on the CYW43439's GPIO0, which the core calls pin 64 */
#define PIN_LED (64u)
#else
#define PIN_LED (25u)
#endif
#define PIN_SERIAL1_TX (0u)
#define PIN_SERIAL1_RX (1u)
#define PIN_SERIAL2_TX (8u)
#define PIN_SERIAL2_RX (9u)
#define PIN_SPI0_MISO (16u)
#define PIN_SPI0_MOSI (19u)
#define PIN_SPI0_SCK (18u)
#define PIN_SPI0_SS (17u)
#define PIN_SPI1_MISO (12u)
#define PIN_SPI1_MOSI (15u)
#define PIN_SPI1_SCK (14u)
#define PIN_SPI1_SS (13u)
#define PIN_WIRE0_SDA (4u)
#define PIN_WIRE0_SCL (5u)
#define PIN_WIRE1_SDA (26u)
#define PIN_WIRE1_SCL (27u)
#ifdef __cplusplus
static const uint8_t LED_BUILTIN = PIN_LED;
#define LED_BUILTIN LED_BUILTIN
static const uint8_t TX = 0;
static const uint8_t RX = 1;
static const uint8_t SDA = 4;
static const uint8_t SCL = 5;
static const uint8_t SS = 17;
static const uint8_t MOSI = 19;
static const uint8_t MISO = 16;
static const uint8_t SCK = 18;
static const uint8_t A0 = 26;
static const uint8_t A1 = 27;
static const uint8_t A2 = 28;
static const uint8_t A3 = 29;
#endif
#else

#define EXTERNAL_NUM_INTERRUPTS 16
#define NUM_DIGITAL_PINS 40
#define NUM_ANALOG_INPUTS 16

#ifdef __cplusplus
static const uint8_t LED_BUILTIN = 2;
#define BUILTIN_LED LED_BUILTIN
#define LED_BUILTIN LED_BUILTIN

static const uint8_t TX = 1;
static const uint8_t RX = 3;
static const uint8_t SDA = 21;
static const uint8_t SCL = 22;
static const uint8_t SS = 5;
static const uint8_t MOSI = 23;
static const uint8_t MISO = 19;
static const uint8_t SCK = 18;

static const uint8_t A0 = 36;
static const uint8_t A3 = 39;
static const uint8_t A4 = 32;
static const uint8_t A5 = 33;
static const uint8_t A6 = 34;
static const uint8_t A7 = 35;
static const uint8_t A10 = 4;
static const uint8_t A11 = 0;
static const uint8_t A12 = 2;
static const uint8_t A13 = 15;
static const uint8_t A14 = 13;
static const uint8_t A15 = 12;
static const uint8_t A16 = 14;
static const uint8_t A17 = 27;
static const uint8_t A18 = 25;
static const uint8_t A19 = 26;

static const uint8_t T0 = 4;
static const uint8_t T1 = 0;
static const uint8_t T2 = 2;
static const uint8_t T3 = 15;
static const uint8_t T4 = 13;
static const uint8_t T5 = 12;
static const uint8_t T6 = 14;
static const uint8_t T7 = 27;
static const uint8_t T8 = 33;
static const uint8_t T9 = 32;

static const uint8_t DAC1 = 25;
static const uint8_t DAC2 = 26;
#endif

#define RX1 9
#define TX1 10
#define RX2 16
#define TX2 17
#endif /* ROBOTWIN_RP2040 */
#endif
