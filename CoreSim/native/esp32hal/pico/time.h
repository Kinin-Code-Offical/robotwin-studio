/* [cizim-zamanlayici] pico-sdk's pico/time.h: the time since the boot, sleeping, alarms and repeating timers (their callbacks run
   in the timer's interrupt). */
#pragma once
#include <stdint.h>
#include <stdbool.h>
#include "Arduino.h"

typedef uint64_t absolute_time_t;
typedef int32_t alarm_id_t;
typedef int64_t (*alarm_callback_t)(alarm_id_t id, void* user_data);
typedef struct alarm_pool alarm_pool_t;
typedef struct repeating_timer repeating_timer_t;
typedef bool (*repeating_timer_callback_t)(repeating_timer_t* rt);
struct repeating_timer {
    int64_t delay_us;
    alarm_pool_t* pool;
    alarm_id_t alarm_id;
    repeating_timer_callback_t callback;
    void* user_data;
};

#define at_the_end_of_time ((absolute_time_t)INT64_MAX)
#define nil_time ((absolute_time_t)0)

#ifdef __cplusplus
extern "C" {
#endif
void rw_sleep_until_us(uint64_t at_us);
alarm_pool_t* alarm_pool_get_default(void);
alarm_pool_t* rw_alarm_pool_create(unsigned int max_timers);
void alarm_pool_destroy(alarm_pool_t* pool);
alarm_id_t alarm_pool_add_alarm_at(alarm_pool_t* pool, absolute_time_t time, alarm_callback_t callback, void* user_data, bool fire_if_past);
bool alarm_pool_cancel_alarm(alarm_pool_t* pool, alarm_id_t alarm_id);
int64_t alarm_pool_remaining_alarm_time_us(alarm_pool_t* pool, alarm_id_t alarm_id);
bool alarm_pool_add_repeating_timer_us(alarm_pool_t* pool, int64_t delay_us, repeating_timer_callback_t callback, void* user_data, repeating_timer_t* out);
bool cancel_repeating_timer(repeating_timer_t* timer);
#ifdef __cplusplus
}
#endif

static inline uint64_t time_us_64(void) { return (uint64_t)esp_timer_get_time(); }
static inline uint32_t time_us_32(void) { return (uint32_t)time_us_64(); }
static inline absolute_time_t get_absolute_time(void) { return time_us_64(); }
static inline uint32_t us_to_ms(uint64_t us) { return (uint32_t)(us / 1000u); }
static inline uint32_t to_ms_since_boot(absolute_time_t t) { return (uint32_t)(t / 1000u); }
static inline uint64_t to_us_since_boot(absolute_time_t t) { return t; }
static inline absolute_time_t from_us_since_boot(uint64_t us) { return us; }
static inline int64_t absolute_time_diff_us(absolute_time_t from, absolute_time_t to) { return (int64_t)(to - from); }
static inline absolute_time_t absolute_time_min(absolute_time_t a, absolute_time_t b) { return a < b ? a : b; }
static inline bool is_nil_time(absolute_time_t t) { return t == 0; }
static inline bool is_at_the_end_of_time(absolute_time_t t) { return t == at_the_end_of_time; }
static inline absolute_time_t delayed_by_us(absolute_time_t t, uint64_t us) { return t > at_the_end_of_time - us ? at_the_end_of_time : t + us; }
static inline absolute_time_t delayed_by_ms(absolute_time_t t, uint32_t ms) { return delayed_by_us(t, (uint64_t)ms * 1000u); }
static inline absolute_time_t make_timeout_time_us(uint64_t us) { return delayed_by_us(get_absolute_time(), us); }
static inline absolute_time_t make_timeout_time_ms(uint32_t ms) { return delayed_by_ms(get_absolute_time(), ms); }
static inline bool time_reached(absolute_time_t t) { return get_absolute_time() >= t; }

static inline void sleep_until(absolute_time_t t) { rw_sleep_until_us(t); }
static inline void sleep_ms(uint32_t ms) { delay(ms); }
static inline void sleep_us(uint64_t us) { rw_sleep_until_us(make_timeout_time_us(us)); }
static inline bool best_effort_wfe_or_timeout(absolute_time_t t) { rw_sleep_until_us(t); return true; }
static inline void busy_wait_until(absolute_time_t t) { rw_sleep_until_us(t); }
static inline void busy_wait_us_32(uint32_t us) { delayMicroseconds(us); }
static inline void busy_wait_us(uint64_t us) { delayMicroseconds((unsigned int)us); }
static inline void busy_wait_ms(uint32_t ms) { delay(ms); }

static inline alarm_pool_t* alarm_pool_create(unsigned int timer_alarm_num, unsigned int max_timers) { (void)timer_alarm_num; return rw_alarm_pool_create(max_timers); }
static inline alarm_pool_t* alarm_pool_create_with_unused_hardware_alarm(unsigned int max_timers) { return rw_alarm_pool_create(max_timers); }
static inline alarm_id_t alarm_pool_add_alarm_in_us(alarm_pool_t* pool, uint64_t us, alarm_callback_t callback, void* user_data, bool fire_if_past) {
    return alarm_pool_add_alarm_at(pool, make_timeout_time_us(us), callback, user_data, fire_if_past);
}
static inline alarm_id_t alarm_pool_add_alarm_in_ms(alarm_pool_t* pool, uint32_t ms, alarm_callback_t callback, void* user_data, bool fire_if_past) {
    return alarm_pool_add_alarm_at(pool, make_timeout_time_ms(ms), callback, user_data, fire_if_past);
}
static inline alarm_id_t add_alarm_at(absolute_time_t time, alarm_callback_t callback, void* user_data, bool fire_if_past) {
    return alarm_pool_add_alarm_at(alarm_pool_get_default(), time, callback, user_data, fire_if_past);
}
static inline alarm_id_t add_alarm_in_us(uint64_t us, alarm_callback_t callback, void* user_data, bool fire_if_past) {
    return alarm_pool_add_alarm_in_us(alarm_pool_get_default(), us, callback, user_data, fire_if_past);
}
static inline alarm_id_t add_alarm_in_ms(uint32_t ms, alarm_callback_t callback, void* user_data, bool fire_if_past) {
    return alarm_pool_add_alarm_in_ms(alarm_pool_get_default(), ms, callback, user_data, fire_if_past);
}
static inline bool cancel_alarm(alarm_id_t alarm_id) { return alarm_pool_cancel_alarm(alarm_pool_get_default(), alarm_id); }
static inline int64_t remaining_alarm_time_us(alarm_id_t alarm_id) { return alarm_pool_remaining_alarm_time_us(alarm_pool_get_default(), alarm_id); }
static inline int32_t remaining_alarm_time_ms(alarm_id_t alarm_id) {
    int64_t us = remaining_alarm_time_us(alarm_id);
    return us < 0 ? (int32_t)us : (int32_t)((us + 999) / 1000);
}
static inline bool alarm_pool_add_repeating_timer_ms(alarm_pool_t* pool, int32_t delay_ms, repeating_timer_callback_t callback, void* user_data, repeating_timer_t* out) {
    return alarm_pool_add_repeating_timer_us(pool, (int64_t)delay_ms * 1000, callback, user_data, out);
}
static inline bool add_repeating_timer_us(int64_t delay_us, repeating_timer_callback_t callback, void* user_data, repeating_timer_t* out) {
    return alarm_pool_add_repeating_timer_us(alarm_pool_get_default(), delay_us, callback, user_data, out);
}
static inline bool add_repeating_timer_ms(int32_t delay_ms, repeating_timer_callback_t callback, void* user_data, repeating_timer_t* out) {
    return alarm_pool_add_repeating_timer_us(alarm_pool_get_default(), (int64_t)delay_ms * 1000, callback, user_data, out);
}
