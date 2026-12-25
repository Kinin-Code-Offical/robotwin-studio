/* [cizim-zamanlayici] Software timers on simulated time: ESP-IDF's esp_timer, FreeRTOS's timers and the RP2040's alarms.

   The chip runs esp_timer's callbacks in the "esp_timer" task (priority 22) and FreeRTOS's in "Tmr Svc", on the core loop() does
   not run on. Both tasks here come before the sketch's own, so a busy loop() holds a callback up as little as it does there. The
   RP2040's alarms call back in the timer's interrupt. */
#include <string.h>
#include <new>
#include "Arduino.h"
#include "freertos/timers.h"
#ifdef ROBOTWIN_RP2040
#include "pico/time.h"
#endif
#include "rw_internal.h"

using namespace rw;

struct esp_timer {
    int64_t at;          /* the alarm, in us since the reset */
    esp_timer* next;
    bool armed;
    bool skip;
    uint64_t period;     /* 0: once */
    esp_timer_cb_t callback;
    void* arg;
};

struct rw_timer {
    int64_t at;          /* the expiry, in ticks since the start */
    rw_timer* next;
    bool armed;
    bool reload;
    bool fixed;          /* in the sketch's own StaticTimer_t */
    bool deleted;        /* from its own callback, or while that waits */
    TickType_t period;
    const char* name;
    void* id;
    TimerCallbackFunction_t callback;
};

namespace {

const double kCostCall = 1000.0;
const double kCostDispatch = 2000.0;
const int kServicePriority = 22;      /* esp_timer's own: configMAX_PRIORITIES - 3 */
const uint64_t kMinPeriodUs = 50;     /* esp_timer_impl_get_min_period_us() on the ESP32 */

int64_t now_us() { return (int64_t)(uptime_ns() / 1000ull); }
int64_t now_ticks() { return (int64_t)(uptime_ns() / 1000000ull); }

/* The instant `at` units after the reset. */
uint64_t instant(int64_t at, uint64_t unit_ns) {
    if (at < 0) return 0;
    if ((uint64_t)at > (UINT64_MAX / 2) / unit_ns) return kForever;
    return config.time_origin_ns + (uint64_t)at * unit_ns;
}

/* The armed timers of one kind, the soonest first and the older one first among equals. Tasks take turns, and only where they call
   the chip's functions: nothing comes in between here. */
template <typename T> struct Armed {
    T* first;

    void add(T* t) {
        T** p = &first;
        while (*p && (*p)->at <= t->at) p = &(*p)->next;
        t->next = *p;
        *p = t;
        t->armed = true;
        if (first == t) notify(this);
    }

    void remove(T* t) {
        if (!t->armed) return;
        for (T** p = &first; *p; p = &(*p)->next)
            if (*p == t) { *p = t->next; break; }
        t->next = nullptr;
        t->armed = false;
    }
};

Armed<esp_timer> g_esp;
esp_timer* g_esp_calling = nullptr;
void* g_esp_task = nullptr;

void esp_timer_main(void*) {
    for (;;) {
        if (!g_esp.first || g_esp.first->at > now_us()) {
            wait_on(&g_esp, g_esp.first ? instant(g_esp.first->at, 1000ull) : kForever);
            continue;
        }

        charge(cost(kCostDispatch));
        esp_timer* t = g_esp.first;       // (an interrupt during that may have stopped it)
        int64_t now = now_us();
        if (!t || t->at > now) continue;
        g_esp.remove(t);
        if (t->period) {
            // each period missed is called for in turn, unless the timer asked to skip them
            bool skip = t->skip && (now - t->at) / (int64_t)t->period > 1;
            t->at = (skip ? now : t->at) + (int64_t)t->period;
            g_esp.add(t);
        }

        g_esp_calling = t;
        t->callback(t->arg);              // (it may delete the timer)
        g_esp_calling = nullptr;
    }
}

esp_err_t esp_start(esp_timer_handle_t t, uint64_t after_us, uint64_t period_us) {
    charge(cost(kCostCall));
    if (!t) return ESP_ERR_INVALID_ARG;
    if (t->armed) return ESP_ERR_INVALID_STATE;
    t->at = now_us() + (int64_t)after_us;
    t->period = period_us;
    g_esp.add(t);
    return ESP_OK;
}

/* ------------------------------------------------------------------- FreeRTOS */
struct Pended {
    PendedFunction_t fn;
    void* p1;
    uint32_t p2;
    Pended* next;
};

Armed<rw_timer> g_rtos;
Pended* g_pended = nullptr;
rw_timer* g_calling = nullptr;
void* g_rtos_task = nullptr;

void release(rw_timer* t) {
    if (!t->fixed) delete t;
}

void timer_service_main(void*) {
    for (;;) {
        if (Pended* p = g_pended) {
            g_pended = p->next;
            Pended call = *p;
            delete p;
            charge(cost(kCostDispatch));
            call.fn(call.p1, call.p2);
            continue;
        }

        if (!g_rtos.first || g_rtos.first->at > now_ticks()) {
            wait_on(&g_rtos, g_rtos.first ? instant(g_rtos.first->at, 1000000ull) : kForever);
            continue;
        }

        charge(cost(kCostDispatch));
        rw_timer* t = g_rtos.first;
        if (!t || t->at > now_ticks()) continue;
        g_rtos.remove(t);
        if (t->reload) {
            t->at += t->period;
            g_rtos.add(t);
        }

        g_calling = t;
        t->callback(t);
        g_calling = nullptr;
        if (t->deleted) release(t);
    }
}

void need_service() {
    if (!g_rtos_task) g_rtos_task = create_task(timer_service_main, "Tmr Svc", 0, nullptr, kServicePriority);
}

BaseType_t rtos_start(rw_timer* t) {
    charge(cost(kCostCall));
    configASSERT(t);
    if (!t || t->deleted) return pdFAIL;
    g_rtos.remove(t);
    t->at = now_ticks() + t->period;
    g_rtos.add(t);
    return pdPASS;
}

BaseType_t rtos_stop(rw_timer* t) {
    charge(cost(kCostCall));
    configASSERT(t);
    if (!t) return pdFAIL;
    g_rtos.remove(t);
    return pdPASS;
}

TimerHandle_t rtos_create(const char* name, TickType_t period, BaseType_t reload, void* id, TimerCallbackFunction_t callback, void* at) {
    charge(cost(kCostCall));
    configASSERT(period > 0);
    if (!callback) return nullptr;
    need_service();
    rw_timer* t = at ? new (at) rw_timer() : new rw_timer();
    t->fixed = at != nullptr;
    t->name = name;
    t->period = period;
    t->reload = reload != pdFALSE;
    t->id = id;
    t->callback = callback;
    return t;
}

void woke(BaseType_t* woken) {
    if (woken) *woken = pdTRUE;
}

}  // namespace

/* ======================================================================= esp_timer */
extern "C" esp_err_t esp_timer_create(const esp_timer_create_args_t* args, esp_timer_handle_t* out) {
    charge(cost(kCostCall));
    if (!args || !args->callback || !out || args->dispatch_method != ESP_TIMER_TASK) return ESP_ERR_INVALID_ARG;
    if (!g_esp_task) g_esp_task = create_task(esp_timer_main, "esp_timer", 0, nullptr, kServicePriority);
    esp_timer* t = new esp_timer();
    t->callback = args->callback;
    t->arg = args->arg;
    t->skip = args->skip_unhandled_events;
    *out = t;
    return ESP_OK;
}

extern "C" esp_err_t esp_timer_start_once(esp_timer_handle_t t, uint64_t timeout_us) { return esp_start(t, timeout_us, 0); }

extern "C" esp_err_t esp_timer_start_periodic(esp_timer_handle_t t, uint64_t period_us) {
    uint64_t period = period_us < kMinPeriodUs ? kMinPeriodUs : period_us;
    return esp_start(t, period, period);
}

extern "C" esp_err_t esp_timer_restart(esp_timer_handle_t t, uint64_t timeout_us) {
    if (!t) return ESP_ERR_INVALID_ARG;
    if (!t->armed) return ESP_ERR_INVALID_STATE;
    bool periodic = t->period != 0;
    g_esp.remove(t);
    return periodic ? esp_timer_start_periodic(t, timeout_us) : esp_timer_start_once(t, timeout_us);
}

extern "C" esp_err_t esp_timer_stop(esp_timer_handle_t t) {
    charge(cost(kCostCall));
    if (!t) return ESP_ERR_INVALID_ARG;
    if (!t->armed) return ESP_ERR_INVALID_STATE;
    g_esp.remove(t);
    return ESP_OK;
}

extern "C" esp_err_t esp_timer_stop_blocking(esp_timer_handle_t t, uint32_t ticks) {
    charge(cost(kCostCall));
    if (!t) return ESP_ERR_INVALID_ARG;
    g_esp.remove(t);
    if (t != g_esp_calling) return ESP_OK;
    if (in_isr()) return ESP_ERR_NOT_FINISHED;
    if (current_task() == g_esp_task) return ESP_OK;      // by its own callback, which ends after this
    uint64_t deadline = wait_deadline(ticks);
    while (t == g_esp_calling) {
        if (now_ns() >= deadline) return ESP_ERR_TIMEOUT;
        rw::sleep_until(tick_deadline(1));
    }
    return ESP_OK;
}

extern "C" esp_err_t esp_timer_delete(esp_timer_handle_t t) {
    charge(cost(kCostCall));
    if (!t) return ESP_ERR_INVALID_ARG;
    if (t->armed) return ESP_ERR_INVALID_STATE;
    if (t == g_esp_calling) g_esp_calling = nullptr;
    delete t;
    return ESP_OK;
}

extern "C" bool esp_timer_is_active(esp_timer_handle_t t) { return t && (t->armed || t == g_esp_calling); }

extern "C" int64_t esp_timer_get_next_alarm(void) { return g_esp.first ? g_esp.first->at : INT64_MAX; }

extern "C" int64_t esp_timer_get_next_alarm_for_wake_up(void) {
    for (const esp_timer* t = g_esp.first; t; t = t->next)
        if (!t->skip) return t->at;
    return INT64_MAX;
}

extern "C" esp_err_t esp_timer_get_period(esp_timer_handle_t t, uint64_t* period) {
    if (!t || !period) return ESP_ERR_INVALID_ARG;
    *period = t->period;
    return ESP_OK;
}

extern "C" esp_err_t esp_timer_get_expiry_time(esp_timer_handle_t t, uint64_t* expiry) {
    if (!t || !expiry) return ESP_ERR_INVALID_ARG;
    if (t->period) return ESP_ERR_NOT_SUPPORTED;
    *expiry = (uint64_t)t->at;
    return ESP_OK;
}

/* ======================================================================= FreeRTOS's timers */
extern "C" TimerHandle_t xTimerCreate(const char* name, TickType_t period, BaseType_t reload, void* id, TimerCallbackFunction_t callback) {
    return rtos_create(name, period, reload, id, callback, nullptr);
}

extern "C" TimerHandle_t xTimerCreateStatic(const char* name, TickType_t period, BaseType_t reload, void* id, TimerCallbackFunction_t callback,
                                            StaticTimer_t* buffer) {
    static_assert(sizeof(rw_timer) <= sizeof(StaticTimer_t), "StaticTimer_t holds a timer");
    configASSERT(buffer);
    return buffer ? rtos_create(name, period, reload, id, callback, buffer) : nullptr;
}

extern "C" BaseType_t xTimerStart(TimerHandle_t t, TickType_t) { return rtos_start(t); }
extern "C" BaseType_t xTimerReset(TimerHandle_t t, TickType_t) { return rtos_start(t); }
extern "C" BaseType_t xTimerStop(TimerHandle_t t, TickType_t) { return rtos_stop(t); }

extern "C" BaseType_t xTimerChangePeriod(TimerHandle_t t, TickType_t period, TickType_t) {
    configASSERT(period > 0);
    if (t) t->period = period;
    return rtos_start(t);   // (a dormant timer starts with it)
}

extern "C" BaseType_t xTimerDelete(TimerHandle_t t, TickType_t) {
    if (!rtos_stop(t)) return pdFAIL;
    if (t == g_calling) t->deleted = true;
    else release(t);
    return pdPASS;
}

extern "C" BaseType_t xTimerStartFromISR(TimerHandle_t t, BaseType_t* woken) { woke(woken); return rtos_start(t); }
extern "C" BaseType_t xTimerResetFromISR(TimerHandle_t t, BaseType_t* woken) { woke(woken); return rtos_start(t); }
extern "C" BaseType_t xTimerStopFromISR(TimerHandle_t t, BaseType_t* woken) { woke(woken); return rtos_stop(t); }
extern "C" BaseType_t xTimerChangePeriodFromISR(TimerHandle_t t, TickType_t period, BaseType_t* woken) { woke(woken); return xTimerChangePeriod(t, period, 0); }

extern "C" BaseType_t xTimerIsTimerActive(TimerHandle_t t) { return t && t->armed ? pdTRUE : pdFALSE; }
extern "C" void* pvTimerGetTimerID(TimerHandle_t t) { return t ? t->id : nullptr; }
extern "C" void vTimerSetTimerID(TimerHandle_t t, void* id) { if (t) t->id = id; }
extern "C" const char* pcTimerGetName(TimerHandle_t t) { return t ? t->name : nullptr; }
extern "C" TickType_t xTimerGetPeriod(TimerHandle_t t) { return t ? t->period : 0; }
extern "C" TickType_t xTimerGetExpiryTime(TimerHandle_t t) { return t ? (TickType_t)t->at : 0; }
extern "C" void vTimerSetReloadMode(TimerHandle_t t, BaseType_t reload) { if (t) t->reload = reload != pdFALSE; }
extern "C" BaseType_t xTimerGetReloadMode(TimerHandle_t t) { return t && t->reload ? pdTRUE : pdFALSE; }
extern "C" UBaseType_t uxTimerGetReloadMode(TimerHandle_t t) { return (UBaseType_t)xTimerGetReloadMode(t); }

extern "C" TaskHandle_t xTimerGetTimerDaemonTaskHandle(void) {
    need_service();
    return g_rtos_task;
}

extern "C" BaseType_t xTimerPendFunctionCall(PendedFunction_t fn, void* p1, uint32_t p2, TickType_t) {
    charge(cost(kCostCall));
    if (!fn) return pdFAIL;
    need_service();
    Pended* call = new Pended{fn, p1, p2, nullptr};
    Pended** last = &g_pended;
    while (*last) last = &(*last)->next;
    *last = call;
    notify(&g_rtos);
    return pdPASS;
}

extern "C" BaseType_t xTimerPendFunctionCallFromISR(PendedFunction_t fn, void* p1, uint32_t p2, BaseType_t* woken) {
    woke(woken);
    return xTimerPendFunctionCall(fn, p1, p2, 0);
}

/* ======================================================================= the RP2040's alarms */
#ifdef ROBOTWIN_RP2040
struct alarm_pool {
    int most;      /* alarms it holds at once; 0: not made */
};

namespace {

struct Alarm {
    alarm_id_t id;      /* 0: free */
    int event;          /* the simulator's, 0 while its callback runs */
    alarm_pool* pool;
    int64_t at;
    alarm_callback_t callback;
    void* user;
};

const int kAlarms = 64;
alarm_pool g_pools[4];
Alarm g_alarms[kAlarms];
alarm_id_t g_last_alarm = 0;

void alarm_fire(void* arg) {
    Alarm* a = static_cast<Alarm*>(arg);
    alarm_id_t id = a->id;
    a->event = 0;
    charge(cost(kCostDispatch));
    int64_t again = a->callback(id, a->user);
    if (a->id != id) return;              // cancelled by its own callback
    if (again == 0) { a->id = 0; return; }
    a->at = again < 0 ? a->at - again : now_us() + again;   // from the last alarm, or from now
    a->event = schedule_event(instant(a->at, 1000ull), alarm_fire, a);
}

Alarm* alarm_of(const alarm_pool* pool, alarm_id_t id) {
    if (id > 0)
        for (Alarm& a : g_alarms)
            if (a.id == id && a.pool == pool) return &a;
    return nullptr;
}

int64_t repeat_fired(alarm_id_t, void* user) {
    repeating_timer_t* rt = static_cast<repeating_timer_t*>(user);
    if (rt->callback(rt)) return rt->delay_us;
    rt->alarm_id = 0;
    return 0;
}

}  // namespace

extern "C" alarm_pool_t* alarm_pool_get_default(void) {
    if (!g_pools[0].most) g_pools[0].most = 16;   // PICO_TIME_DEFAULT_ALARM_POOL_MAX_TIMERS
    return &g_pools[0];
}

extern "C" alarm_pool_t* rw_alarm_pool_create(unsigned int max_timers) {
    for (int i = 1; i < 4; i++) {
        if (g_pools[i].most) continue;
        g_pools[i].most = max_timers ? (int)max_timers : 1;
        return &g_pools[i];
    }
    return nullptr;   // the RP2040 has four hardware alarms
}

extern "C" void alarm_pool_destroy(alarm_pool_t* pool) {
    if (!pool || pool == &g_pools[0]) return;
    for (Alarm& a : g_alarms)
        if (a.id && a.pool == pool) alarm_pool_cancel_alarm(pool, a.id);
    pool->most = 0;
}

extern "C" alarm_id_t alarm_pool_add_alarm_at(alarm_pool_t* pool, absolute_time_t time, alarm_callback_t callback, void* user, bool fire_if_past) {
    charge(cost(kCostCall));
    if (!pool || !callback) return -1;
    if (!fire_if_past && (int64_t)time <= now_us()) return 0;
    int held = 0;
    Alarm* free = nullptr;
    for (Alarm& a : g_alarms) {
        if (!a.id) { if (!free) free = &a; }
        else if (a.pool == pool) held++;
    }
    if (!free || held >= pool->most) return -1;
    g_last_alarm = g_last_alarm == INT32_MAX ? 1 : g_last_alarm + 1;
    *free = Alarm{g_last_alarm, 0, pool, (int64_t)time, callback, user};
    free->event = schedule_event(instant(free->at, 1000ull), alarm_fire, free);
    return free->id;
}

extern "C" bool alarm_pool_cancel_alarm(alarm_pool_t* pool, alarm_id_t id) {
    charge(cost(kCostCall));
    Alarm* a = alarm_of(pool, id);
    if (!a) return false;
    if (a->event) cancel_event(a->event);
    a->event = 0;
    a->id = 0;
    return true;
}

extern "C" int64_t alarm_pool_remaining_alarm_time_us(alarm_pool_t* pool, alarm_id_t id) {
    const Alarm* a = alarm_of(pool, id);
    return a ? a->at - now_us() : -1;
}

extern "C" bool alarm_pool_add_repeating_timer_us(alarm_pool_t* pool, int64_t delay_us, repeating_timer_callback_t callback, void* user, repeating_timer_t* out) {
    if (!out || !callback) return false;
    if (!delay_us) delay_us = 1;
    out->pool = pool;
    out->callback = callback;
    out->delay_us = delay_us;
    out->user_data = user;
    out->alarm_id = alarm_pool_add_alarm_at(pool, make_timeout_time_us((uint64_t)(delay_us < 0 ? -delay_us : delay_us)), repeat_fired, out, true);
    return out->alarm_id > 0;
}

extern "C" bool cancel_repeating_timer(repeating_timer_t* timer) {
    if (!timer || !timer->alarm_id) return false;
    bool was = alarm_pool_cancel_alarm(timer->pool, timer->alarm_id);
    timer->alarm_id = 0;
    return was;
}

extern "C" void rw_sleep_until_us(uint64_t at_us) {
    uint64_t at = instant((int64_t)at_us, 1000ull);
    if (at > now_ns()) rw::sleep_until(at);
}
#endif

/* The chip's reset: the tasks and the heap the timers were in are gone. */
void rw::hal_timers_reset() {
    g_esp.first = nullptr;
    g_esp_calling = nullptr;
    g_esp_task = nullptr;
    g_rtos.first = nullptr;
    g_pended = nullptr;
    g_calling = nullptr;
    g_rtos_task = nullptr;
#ifdef ROBOTWIN_RP2040
    memset(g_pools, 0, sizeof g_pools);
    memset(g_alarms, 0, sizeof g_alarms);
#endif
}
