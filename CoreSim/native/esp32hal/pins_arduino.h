/* variants/esp32/pins_arduino.h (ESP32-DevKitC / DevKit V1) */
#ifndef RW_PINS_ARDUINO_H
#define RW_PINS_ARDUINO_H
#include <stdint.h>

#if defined(ROBOTWIN_STM32)
/* [stm32] STM32duino's variant_PILL_F103Cx: PA0-PA15 0-15, PB0-PB15 16-31, PC13-PC15 32-34 (the model's pin numbers);
   the LED on PC13 (lit when low), ADC on PA0-PA7, PB0, PB1 */
#define NUM_DIGITAL_PINS 35
#define NUM_ANALOG_INPUTS 10
#ifdef __cplusplus
static const uint8_t PA0 = 0, PA1 = 1, PA2 = 2, PA3 = 3, PA4 = 4, PA5 = 5, PA6 = 6, PA7 = 7, PA8 = 8, PA9 = 9, PA10 = 10, PA11 = 11,
                     PA12 = 12, PA13 = 13, PA14 = 14, PA15 = 15;
static const uint8_t PB0 = 16, PB1 = 17, PB2 = 18, PB3 = 19, PB4 = 20, PB5 = 21, PB6 = 22, PB7 = 23, PB8 = 24, PB9 = 25, PB10 = 26,
                     PB11 = 27, PB12 = 28, PB13 = 29, PB14 = 30, PB15 = 31;
static const uint8_t PC13 = 32, PC14 = 33, PC15 = 34;
static const uint8_t LED_BUILTIN = PC13;
#define LED_BUILTIN LED_BUILTIN
#define LED_GREEN LED_BUILTIN
static const uint8_t A0 = PA0, A1 = PA1, A2 = PA2, A3 = PA3, A4 = PA4, A5 = PA5, A6 = PA6, A7 = PA7, A8 = PB0, A9 = PB1;
static const uint8_t TX = PA9;
static const uint8_t RX = PA10;
static const uint8_t SDA = PB7;
static const uint8_t SCL = PB6;
static const uint8_t SS = PA4;
static const uint8_t MOSI = PA7;
static const uint8_t MISO = PA6;
static const uint8_t SCK = PA5;
#define PIN_SERIAL_TX PA9
#define PIN_SERIAL_RX PA10
#define PIN_WIRE_SDA PB7
#define PIN_WIRE_SCL PB6
#define PIN_SPI_SS PA4
#define PIN_SPI_MOSI PA7
#define PIN_SPI_MISO PA6
#define PIN_SPI_SCK PA5
#endif
#elif defined(ROBOTWIN_RP2040)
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
#endif /* ROBOTWIN_STM32 / ROBOTWIN_RP2040 */
#endif
