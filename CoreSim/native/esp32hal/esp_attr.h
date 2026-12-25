/*
 * [uyku-bellegi] Where a variable lives. RTC_DATA_ATTR puts it in the RTC memory, which stays powered through deep sleep: it
 * wakes with the value it had and starts from its initial value after any other reset. RTC_NOINIT_ATTR is never set at a
 * start: it keeps its value through deep sleep and restarts, and after a power-on holds whatever the memory woke with.
 * Here both are sections of the sketch's program that the board keeps (rw_rtc.cpp).
 */
#ifndef RW_ESP_ATTR_H
#define RW_ESP_ATTR_H

#if defined(_MSC_VER)
#pragma section(".rtcdat$m", read, write)
#pragma section(".rtcnoi$m", read, write)
#define RTC_DATA_ATTR __declspec(allocate(".rtcdat$m"))
#define RTC_NOINIT_ATTR __declspec(allocate(".rtcnoi$m"))
#else
#define RTC_DATA_ATTR __attribute__((section("rw_rtc_data")))
#define RTC_NOINIT_ATTR __attribute__((section("rw_rtc_noinit")))
#endif
#define RTC_SLOW_ATTR RTC_DATA_ATTR
#define RTC_FAST_ATTR RTC_DATA_ATTR
#define RTC_RODATA_ATTR
#define RTC_IRAM_ATTR

#define IRAM_ATTR
#define DRAM_ATTR
#define DMA_ATTR
#define EXT_RAM_ATTR
#define EXT_RAM_BSS_ATTR
#define EXT_RAM_NOINIT_ATTR
#define __NOINIT_ATTR
#define WORD_ALIGNED_ATTR
#define NOINLINE_ATTR
#define FORCE_INLINE_ATTR static inline
#define DRAM_STR(str) (str)

#endif
