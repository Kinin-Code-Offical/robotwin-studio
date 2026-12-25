/* RoboTwin ESP32 simulation - the ROM's rtc.h: why each core started and what woke the chip, in the ROM's own numbers. */
#pragma once
#include "Arduino.h"
#include "esp_sleep.h"
#include "esp_system.h"

typedef enum {
    NO_MEAN = 0,
    POWERON_RESET = 1,
    SW_RESET = 3,
    OWDT_RESET = 4,
    DEEPSLEEP_RESET = 5,
    SDIO_RESET = 6,
    TG0WDT_SYS_RESET = 7,
    TG1WDT_SYS_RESET = 8,
    RTCWDT_SYS_RESET = 9,
    INTRUSION_RESET = 10,
    TGWDT_CPU_RESET = 11,
    SW_CPU_RESET = 12,
    RTCWDT_CPU_RESET = 13,
    EXT_CPU_RESET = 14,
    RTCWDT_BROWN_OUT_RESET = 15,
    RTCWDT_RTC_RESET = 16
} RESET_REASON;

typedef enum {
    NO_SLEEP = 0,
    EXT_EVENT0_TRIG = 1 << 0,
    EXT_EVENT1_TRIG = 1 << 1,
    GPIO_TRIG = 1 << 2,
    TIMER_EXPIRE = 1 << 3,
    SDIO_TRIG = 1 << 4,
    MAC_TRIG = 1 << 5,
    UART0_TRIG = 1 << 6,
    UART1_TRIG = 1 << 7,
    TOUCH_TRIG = 1 << 8,
    SAR_TRIG = 1 << 9,
    BT_TRIG = 1 << 10
} WAKEUP_REASON;

inline RESET_REASON rtc_get_reset_reason(int cpu_no) {
    switch (esp_reset_reason()) {
    case ESP_RST_SW:
    case ESP_RST_PANIC: return SW_CPU_RESET;                                  /* esp_restart() and the panic handler's */
    case ESP_RST_INT_WDT:
    case ESP_RST_TASK_WDT: return SW_CPU_RESET;                               /* the watchdogs' panic ends in a restart */
    case ESP_RST_WDT: return RTCWDT_RTC_RESET;
    case ESP_RST_BROWNOUT: return cpu_no ? EXT_CPU_RESET : RTCWDT_BROWN_OUT_RESET;
    case ESP_RST_DEEPSLEEP: return cpu_no ? EXT_CPU_RESET : DEEPSLEEP_RESET;  /* the second core is started by the first */
    default: return cpu_no ? EXT_CPU_RESET : POWERON_RESET;
    }
}

inline WAKEUP_REASON rtc_get_wakeup_cause(void) {
    switch (esp_sleep_get_wakeup_cause()) {
    case ESP_SLEEP_WAKEUP_EXT0: return EXT_EVENT0_TRIG;
    case ESP_SLEEP_WAKEUP_TIMER: return TIMER_EXPIRE;
    default: return NO_SLEEP;
    }
}
