/* [pio] pico-sdk's hardware_irq for the RP2040's interrupts the model raises: the PIOs' two lines each. */
#pragma once
#include <stdint.h>
#include "hardware/gpio.h"

typedef void (*irq_handler_t)(void);

#define TIMER_IRQ_0 0
#define TIMER_IRQ_1 1
#define TIMER_IRQ_2 2
#define TIMER_IRQ_3 3
#define PWM_IRQ_WRAP 4
#define USBCTRL_IRQ 5
#define XIP_IRQ 6
#define PIO0_IRQ_0 7
#define PIO0_IRQ_1 8
#define PIO1_IRQ_0 9
#define PIO1_IRQ_1 10
#define DMA_IRQ_0 11
#define DMA_IRQ_1 12
#define IO_IRQ_BANK0 13
#define IO_IRQ_QSPI 14
#define SIO_IRQ_PROC0 15
#define SIO_IRQ_PROC1 16
#define CLOCKS_IRQ 17
#define SPI0_IRQ 18
#define SPI1_IRQ 19
#define UART0_IRQ 20
#define UART1_IRQ 21
#define ADC_IRQ_FIFO 22
#define I2C0_IRQ 23
#define I2C1_IRQ 24
#define RTC_IRQ 25
#define PICO_SHARED_IRQ_HANDLER_DEFAULT_ORDER_PRIORITY 0x80
#define PICO_DEFAULT_IRQ_PRIORITY 0x80

void irq_set_exclusive_handler(uint num, irq_handler_t handler);
irq_handler_t irq_get_exclusive_handler(uint num);
void irq_add_shared_handler(uint num, irq_handler_t handler, uint8_t order_priority);
void irq_remove_handler(uint num, irq_handler_t handler);
void irq_set_enabled(uint num, bool enabled);
bool irq_is_enabled(uint num);
static inline void irq_set_mask_enabled(uint32_t mask, bool enabled) { for (uint n = 0; n < 32; n++) if (mask >> n & 1u) irq_set_enabled(n, enabled); }
static inline void irq_set_priority(uint num, uint8_t priority) { (void)num; (void)priority; }
static inline uint irq_get_priority(uint num) { (void)num; return PICO_DEFAULT_IRQ_PRIORITY; }
