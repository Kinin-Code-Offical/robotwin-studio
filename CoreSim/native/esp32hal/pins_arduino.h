/* variants/esp32/pins_arduino.h (ESP32-DevKitC / DevKit V1) */
#ifndef RW_PINS_ARDUINO_H
#define RW_PINS_ARDUINO_H
#include <stdint.h>

#if defined(ROBOTWIN_STM32)
/* [stm32] STM32duino's numbers (rw_stm32_board.h): a pin is its variant's digital pin, an analog-capable one PIN_Ax
   (0xC0 + x, PNUM_ANALOG_BASE), which the core takes through analogInputPin[]; analogRead(0) is A0. */
#define PNUM_ANALOG_BASE 0xC0
#define PNUM_ANALOG_INDEX 0x3F
#define PNUM_NOT_DEFINED 0xFFFFFFFF
#define PIN_A0 PNUM_ANALOG_BASE
#define PIN_A1 (PIN_A0 + 1)
#define PIN_A2 (PIN_A0 + 2)
#define PIN_A3 (PIN_A0 + 3)
#define PIN_A4 (PIN_A0 + 4)
#define PIN_A5 (PIN_A0 + 5)
#define PIN_A6 (PIN_A0 + 6)
#define PIN_A7 (PIN_A0 + 7)
#define PIN_A8 (PIN_A0 + 8)
#define PIN_A9 (PIN_A0 + 9)
#define PIN_A10 (PIN_A0 + 10)
#define PIN_A11 (PIN_A0 + 11)
#define PIN_A12 (PIN_A0 + 12)
#define PIN_A13 (PIN_A0 + 13)
#define PIN_A14 (PIN_A0 + 14)
#define PIN_A15 (PIN_A0 + 15)
#if defined(ROBOTWIN_NUCLEO_F401RE)
/* variant_NUCLEO_F401RE: D0-D15 the Arduino headers, D16-D51 the ST morpho ones; the LED LD2 on PA5 (D13), the user button
   B1 on PC13 (low while pressed), Serial on USART2 PA2/PA3 (the ST-LINK's virtual COM port) */
#define PA3   PIN_A13
#define PA2   PIN_A14
#define PA10  2
#define PB3   3
#define PB5   4
#define PB4   5
#define PB10  6
#define PA8   7
#define PA9   8
#define PC7   9
#define PB6   10
#define PA7   PIN_A6
#define PA6   PIN_A7
#define PA5   PIN_A15
#define PB9   14
#define PB8   15
#define PC10  16
#define PC12  17
/* D18: not connected (BOOT0) */
#define PA13  19
#define PA14  20
#define PA15  21
#define PB7   22
#define PC13  23
#define PC14  24
#define PC15  25
#define PH0   26
#define PH1   27
#define PC2   PIN_A8
#define PC3   PIN_A9
#define PC11  30
#define PD2   31
#define PC9   32
#define PC8   33
#define PC6   34
#define PC5   PIN_A10
#define PA12  36
#define PA11  37
#define PB12  38
#define PB11  39
#define PB2   40
#define PB1   PIN_A11
#define PB15  42
#define PB14  43
#define PB13  44
#define PC4   PIN_A12
#define PA0   PIN_A0
#define PA1   PIN_A1
#define PA4   PIN_A2
#define PB0   PIN_A3
#define PC1   PIN_A4
#define PC0   PIN_A5
#define NUM_DIGITAL_PINS 52
#define NUM_ANALOG_INPUTS 16
#define LED_GREEN PA5
#define USER_BTN PC13
#define PIN_SERIAL_RX PA3
#define PIN_SERIAL_TX PA2
#define PIN_WIRE_SDA 14
#define PIN_WIRE_SCL 15
#define PIN_SPI_SS 10
#define PIN_SPI_MOSI 11
#define PIN_SPI_MISO 12
#define PIN_SPI_SCK 13
#else
/* variant_PILL_F103Cx: D0-D16 down the left side from the USB, D17-D34 the right; the LED on PC13 (lit when low) */
#define PB9   0
#define PB8   1
#define PB7   2
#define PB6   3
#define PB5   4
#define PB4   5
#define PB3   6
#define PA15  7
#define PA12  8
#define PA11  9
#define PA10  10
#define PA9   11
#define PA8   12
#define PB15  13
#define PB14  14
#define PB13  15
#define PB12  16
#define PC13  17
#define PC14  18
#define PC15  19
#define PA0   PIN_A0
#define PA1   PIN_A1
#define PA2   PIN_A2
#define PA3   PIN_A3
#define PA4   PIN_A4
#define PA5   PIN_A5
#define PA6   PIN_A6
#define PA7   PIN_A7
#define PB0   PIN_A8
#define PB1   PIN_A9
#define PB10  30
#define PB11  31
#define PB2   32
#define PA13  33
#define PA14  34
#define NUM_DIGITAL_PINS 35
#define NUM_ANALOG_INPUTS 10
#define LED_GREEN PC13
#define USER_BTN PNUM_NOT_DEFINED
#define PIN_SERIAL_RX PA10
#define PIN_SERIAL_TX PA9
#define PIN_WIRE_SDA PB7
#define PIN_WIRE_SCL PB6
#define PIN_SPI_SS PA4
#define PIN_SPI_MOSI PA7
#define PIN_SPI_MISO PA6
#define PIN_SPI_SCK PA5
#endif
#define LED_BUILTIN LED_GREEN
#ifdef __cplusplus
#if defined(ROBOTWIN_NUCLEO_F401RE)
enum { A0 = PIN_A0, A1 = PIN_A1, A2 = PIN_A2, A3 = PIN_A3, A4 = PIN_A4, A5 = PIN_A5, A6 = PIN_A6, A7 = PIN_A7, A8 = PIN_A8, A9 = PIN_A9, A10 = PIN_A10, A11 = PIN_A11, A12 = PIN_A12, A13 = PIN_A13, A14 = PIN_A14, A15 = PIN_A15 };
#else
enum { A0 = PIN_A0, A1 = PIN_A1, A2 = PIN_A2, A3 = PIN_A3, A4 = PIN_A4, A5 = PIN_A5, A6 = PIN_A6, A7 = PIN_A7, A8 = PIN_A8, A9 = PIN_A9 };
#endif
static const uint32_t TX = PIN_SERIAL_TX;
static const uint32_t RX = PIN_SERIAL_RX;
static const uint32_t SDA = PIN_WIRE_SDA;
static const uint32_t SCL = PIN_WIRE_SCL;
static const uint32_t SS = PIN_SPI_SS;
static const uint32_t MOSI = PIN_SPI_MOSI;
static const uint32_t MISO = PIN_SPI_MISO;
static const uint32_t SCK = PIN_SPI_SCK;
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
