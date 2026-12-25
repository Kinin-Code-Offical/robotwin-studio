/* Ticker: a function called at a fixed interval, or once after a while. Arduino-ESP32's runs on esp_timer (its callbacks in the
   "esp_timer" task), Arduino-Pico's on the default alarm pool (its callbacks in the timer's interrupt). */
#ifndef RW_TICKER_H
#define RW_TICKER_H
#include <functional>
#include "Arduino.h"
#ifdef ROBOTWIN_STM32
#error "STM32duino has no Ticker library: use HardwareTimer"
#endif
#ifdef ROBOTWIN_RP2040
#include "pico/time.h"
#endif

class Ticker {
public:
    typedef void (*callback_with_arg_t)(void*);
    typedef std::function<void(void)> callback_function_t;

    Ticker() {}
    ~Ticker() { detach(); }

    void attach(float seconds, callback_function_t callback) { begin((uint64_t)(1000000.0f * seconds), true, std::move(callback)); }
    void attach_ms(uint64_t milliseconds, callback_function_t callback) { begin(1000ull * milliseconds, true, std::move(callback)); }
    void attach_us(uint64_t micros, callback_function_t callback) { begin(micros, true, std::move(callback)); }
    void once(float seconds, callback_function_t callback) { begin((uint64_t)(1000000.0f * seconds), false, std::move(callback)); }
    void once_ms(uint64_t milliseconds, callback_function_t callback) { begin(1000ull * milliseconds, false, std::move(callback)); }
    void once_us(uint64_t micros, callback_function_t callback) { begin(micros, false, std::move(callback)); }

    template <typename TArg> void attach(float seconds, void (*callback)(TArg), TArg arg) { attach(seconds, with(callback, arg)); }
    template <typename TArg> void attach_ms(uint64_t milliseconds, void (*callback)(TArg), TArg arg) { attach_ms(milliseconds, with(callback, arg)); }
    template <typename TArg> void attach_us(uint64_t micros, void (*callback)(TArg), TArg arg) { attach_us(micros, with(callback, arg)); }
    template <typename TArg> void once(float seconds, void (*callback)(TArg), TArg arg) { once(seconds, with(callback, arg)); }
    template <typename TArg> void once_ms(uint64_t milliseconds, void (*callback)(TArg), TArg arg) { once_ms(milliseconds, with(callback, arg)); }
    template <typename TArg> void once_us(uint64_t micros, void (*callback)(TArg), TArg arg) { once_us(micros, with(callback, arg)); }

#ifdef ROBOTWIN_RP2040
    void detach() {
        if (_alarm > 0) cancel_alarm(_alarm);
        _alarm = 0;
    }
    bool active() const { return _alarm > 0; }

private:
    void begin(uint64_t us, bool repeat, callback_function_t callback) {
        detach();
        _callback = std::move(callback);
        _period = repeat ? (int64_t)us : 0;
        _alarm = add_alarm_in_us(us, fired, this, true);
    }
    static int64_t fired(alarm_id_t id, void* self) {
        Ticker* t = static_cast<Ticker*>(self);
        int64_t period = t->_period;
        if (!period) t->_alarm = 0;
        callback_function_t callback = t->_callback;   // (the callback may attach another)
        if (callback) callback();
        return period && t->_alarm == id ? -period : 0;
    }
    alarm_id_t _alarm = 0;
    int64_t _period = 0;
#else
    void detach() {
        if (!_timer) return;
        esp_timer_stop(_timer);
        esp_timer_delete(_timer);
        _timer = nullptr;
    }
    bool active() const { return _timer && esp_timer_is_active(_timer); }

private:
    void begin(uint64_t us, bool repeat, callback_function_t callback) {
        detach();
        _callback = std::move(callback);
        esp_timer_create_args_t args = {};
        args.callback = fired;
        args.arg = this;
        args.name = "Ticker";
        if (esp_timer_create(&args, &_timer) != ESP_OK) return;
        if (repeat) esp_timer_start_periodic(_timer, us);
        else esp_timer_start_once(_timer, us);
    }
    static void fired(void* self) {
        callback_function_t callback = static_cast<Ticker*>(self)->_callback;   // (the callback may attach another)
        if (callback) callback();
    }
    esp_timer_handle_t _timer = nullptr;
#endif
    template <typename TArg> static callback_function_t with(void (*callback)(TArg), TArg arg) {
        static_assert(sizeof(TArg) <= sizeof(void*), "a Ticker's argument is no larger than a pointer");
        return [callback, arg]() { callback(arg); };
    }
    callback_function_t _callback;
};
#endif
