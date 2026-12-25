/*
 * esp32-hal implementation for the RoboTwin simulation: GPIO, interrupts, ADC,
 * DAC, LEDC/analogWrite/tone, touch, hardware timers, time, sleep, ESP class,
 * random/map and other Arduino helpers. All electrical effects are delegated to
 * the host through rw::api; this file keeps the Arduino-level state and rules
 * (valid pins, input-only pads, ADC2 vs Wi-Fi, LEDC channels...).
 */
#include "Arduino.h"
#include "soc/gpio_struct.h"
#include "rw_internal.h"
#ifdef ROBOTWIN_STM32
#include "rw_stm32_board.h"
#endif

using namespace rw;

namespace {

/* ---------------------------------------------------------------- per-call execution time (ns) */
const double kCostPinMode = 1000.0;
const double kCostDigitalWrite = 100.0;
const double kCostDigitalRead = 100.0;
const double kCostAnalogRead = 10000.0;
const double kCostLedc = 1000.0;
const double kCostLedcSetup = 10000.0;
const double kCostDac = 2000.0;
const double kCostTouch = 500000.0;
const double kCostTime = 50.0;
const double kCostYield = 100.0;
const double kCostMisc = 100.0;

struct Edge {
    uint64_t time;
    uint8_t level;
};

struct PinState {
    uint8_t mode;
    uint8_t out;
    uint8_t in;
    bool in_known;
    int8_t ledc;
    bool ledc_v3;
    bool ledc_inv;   // [led-solma] the LEDC signal inverted at the GPIO matrix (ledcOutputInvert)
    float sdm;       // [led-solma] the sigma-delta modulator's sample rate on this pin (sigmaDeltaAttach); 0 none
    bool dac;
    bool tone;
    int tone_event;
    uint8_t atten;
    voidFuncPtr isr0;
    voidFuncPtrArg isr1;
    void* isr_arg;
    int isr_mode;
    bool isr_enabled;
    uint32_t edge_count;
    Edge edges[16];
};

struct Channel {
    bool used;
    double freq;
    uint8_t res;
    uint32_t duty;
    uint64_t pending_until;   // when the last duty update takes effect (the LEDC timer's next period boundary)
};

/* the model's pins: an ESP32's 40 GPIOs, a Pico's 31, [stm32] a Nucleo-64's 52 digital pins */
#define RW_MAX_PINS 64
PinState g_pins[RW_MAX_PINS];
Channel g_ch[16];
/* [led-solma] A channel's hardware fade: every `cycle` PWM periods the duty steps by `scale` until it is at its target. */
struct Fade {
    bool on;
    uint32_t from, to, scale;
    uint64_t start, steps;
    double step_ns;
    int event;
    voidFuncPtr fn0;
    voidFuncPtrArg fn1;
    void* arg;
};
Fade g_fade[16];
/* [dokunma-kesmesi] a touch pad in use, as the core's driver keeps it */
struct TouchPad {
    uint8_t pin;
    voidFuncPtr fn0;
    voidFuncPtrArg fn1;
    void* arg;
    touch_value_t threshold;
    uint32_t smooth;    /* the software filter's output: what touchRead gives */
    bool ready;
    bool touched;
};
TouchPad g_touch[10];
int g_touch_event;
float g_touch_ratio = 0.015f;
uint8_t g_read_bits = 12;
uint8_t g_write_bits = 8;
double g_write_freq = 1000.0;
uint32_t g_write_freq_pin[RW_MAX_PINS];
uint8_t g_write_bits_pin[RW_MAX_PINS];
uint32_t g_cpu_mhz = 240;
uint64_t g_sleep_timer_us = 0;
bool g_sleep_timer = false;
int g_ext0_gpio = -1;
int g_ext0_level = 0;
uint8_t g_gpio_wake[RW_MAX_PINS];                /* gpio_wakeup_enable: 4 low level, 5 high level, 0 none */
bool g_gpio_wake_on = false;            /* esp_sleep_enable_gpio_wakeup */
int g_light_wake_cause = 0;             /* the last light sleep's wake-up cause (0: none yet) */
uint32_t g_min_free_heap = 0xFFFFFFFFu;

#if defined(ROBOTWIN_STM32)
/* [stm32] the variant's digital pins (rw_stm32_board.h): a sketch's pin number, or PIN_Ax, names the model's digital pin;
   every one an output, the flash inside the chip */
inline int rw_pin(int p) { return rw_stm32_digital(p); }
inline int rw_analog_pin(int p) { return rw_stm32_analog(p); }
inline bool valid_pin(int p) { return p >= 0 && p < RW_STM32_DIGITAL && kStm32Digital[p] != 0xFF; }
inline bool output_pin(int p) { return valid_pin(p); }
inline bool flash_pin(int) { return false; }
/* a timer channel on the pin (PinMap_TIM): analogWrite() makes a PWM there */
inline bool stm32_pwm_pin(int p) { return rw_stm32_pwm(p); }
#elif defined(ROBOTWIN_RP2040)
/* [rp2040] GPIO0-29, every one an output, none on the flash (the QSPI pins are not GPIOs); [pico-w] 30 is the CYW43439's
   GPIO0 (pin 64 in a Pico W's sketch, where its LED is): on a plain Pico nothing is on it */
inline int rw_pin(int p) { return p == 64 ? 30 : p; }
inline int rw_analog_pin(int p) { return rw_pin(p); }
inline bool valid_pin(int p) { return p >= 0 && p <= 30; }
inline bool output_pin(int p) { return valid_pin(p); }
inline bool flash_pin(int) { return false; }
#else
inline int rw_pin(int p) { return p; }
inline int rw_analog_pin(int p) { return p; }
inline bool valid_pin(int p) { return p >= 0 && p < 40 && p != 20 && p != 24 && !(p >= 28 && p <= 31); }
inline bool output_pin(int p) { return valid_pin(p) && p < 34; }
inline bool flash_pin(int p) { return p >= 6 && p <= 11; }
#endif
inline unsigned long now_ms() { return (unsigned long)(uptime_ns() / 1000000ull); }

/* Arduino-ESP32 3.x log format: [  1234][E][file:line] func(): message */
void core_log(int level, const char* file, int line, const char* func, const char* format, ...) {
    char msg[384];
    va_list ap;
    va_start(ap, format);
    vsnprintf(msg, sizeof msg, format, ap);
    va_end(ap);
    rw::log(level, "[%6lu][%c][%s:%d] %s(): %s", now_ms(), level == RW_LOG_ERROR ? 'E' : level == RW_LOG_WARN ? 'W' : 'I',
            file, line, func, msg);
}

int adc_unit(int p) {
#ifdef ROBOTWIN_RP2040
    return p >= 26 && p <= 29 ? 1 : 0;   // [rp2040] ADC0-3 on GP26-29
#endif
#ifdef ROBOTWIN_STM32
    return rw_stm32_adc_channel(p) >= 0 ? 1 : 0;   // [stm32] ADC1: PA0-PA7 IN0-7, PB0/PB1 IN8/9 (the F401's PC0-PC5 IN10-15)
#endif
    if (p >= 32 && p <= 39) return 1;
    switch (p) {
    case 0: case 2: case 4: case 12: case 13: case 14: case 15: case 25: case 26: case 27: return 2;
    default: return 0;
    }
}

int adc_channel(int p) {
#ifdef ROBOTWIN_STM32
    return rw_stm32_adc_channel(p);
#endif
    switch (p) {
    case 36: return 0; case 37: return 1; case 38: return 2; case 39: return 3;
    case 32: return 4; case 33: return 5; case 34: return 6; case 35: return 7;
    case 4: return 0; case 0: return 1; case 2: return 2; case 15: return 3; case 13: return 4;
    case 12: return 5; case 14: return 6; case 27: return 7; case 25: return 8; case 26: return 9;
    default: return -1;
    }
}

int touch_channel(int p) {
    switch (p) {
    case 4: return 0; case 0: return 1; case 2: return 2; case 15: return 3; case 13: return 4;
    case 12: return 5; case 14: return 6; case 27: return 7; case 33: return 8; case 32: return 9;
    default: return -1;
    }
}

bool g_wifi_on = false;

/* ---------------------------------------------------------------- host helpers */
void host_pin_mode(int pin, int mode) {
    if (!has_api || !api.pin_mode) return;
    ApiScope s;
    api.pin_mode(api.user, pin, mode);
}

void host_write(int pin, int level) {
    if (!has_api || !api.digital_write) return;
    ApiScope s;
    api.digital_write(api.user, pin, level);
}

int host_read(int pin) {
    if (!has_api || !api.digital_read) return 0;
    ApiScope s;
    return api.digital_read(api.user, pin) ? 1 : 0;
}

void host_pwm(int pin, double freq, double duty) {
    hal_pcnt_pwm(pin, freq, duty, now_ns());   // [pcnt-pwm] a pulse counter on this pin counts the chip's own PWM
    hal_mcpwm_cap_pwm(pin, freq, duty, now_ns());   // and a capture channel on it catches its edges
    if (!has_api || !api.pwm_write) return;
    ApiScope s;
    api.pwm_write(api.user, pin, freq, duty);
}

void host_dac(int pin, double volts) {
    if (!has_api || !api.dac_write) return;
    ApiScope s;
    api.dac_write(api.user, pin, volts);
}

/* ---------------------------------------------------------------- LEDC */
double channel_duty_fraction(const Channel& c) {
    uint64_t full = 1ull << c.res;
    uint64_t duty = c.duty;
    uint64_t max_duty = full - 1;
    if (duty == max_duty && max_duty != 1) duty = full;  // "all bits set" means fully on (core behaviour)
    if (duty >= full) return 1.0;
    return (double)duty / (double)full;
}

void ledc_apply(int channel) {
    const Channel& c = g_ch[channel];
    double frac = channel_duty_fraction(c);
    for (int p = 0; p < RW_MAX_PINS; p++) {
        if (g_pins[p].ledc == channel) host_pwm(p, c.freq, g_pins[p].ledc_inv ? 1.0 - frac : frac);
    }
}

void ledc_detach_pin(int pin, bool release_channel) {
    PinState& s = g_pins[pin];
    if (s.ledc < 0) return;
    int c = s.ledc;
    s.ledc = -1;
    s.ledc_v3 = false;
    s.ledc_inv = false;
    s.tone = false;
    host_pwm(pin, 0.0, -1.0);
    if (release_channel) {
        bool still = false;
        for (int p = 0; p < RW_MAX_PINS; p++) if (g_pins[p].ledc == c) still = true;
        if (!still) {
            g_ch[c].used = false;
            if (g_fade[c].on) {
                cancel_event(g_fade[c].event);
                g_fade[c].on = false;
                notify(&g_fade[c]);
            }
        }
    }
}

/* [led-solma] The sigma-delta modulator lets go of the pin. */
void sdm_detach_pin(int pin) {
    if (!(g_pins[pin].sdm > 0.0f)) return;
    g_pins[pin].sdm = 0.0f;
    host_pwm(pin, 0.0, -1.0);
}

void dac_disable_pin(int pin) {
    sdm_detach_pin(pin);
    if (!g_pins[pin].dac) return;
    g_pins[pin].dac = false;
    host_dac(pin, -1.0);
}

bool ledc_config_ok(double freq, uint8_t res) {
    if (res < 1 || res > 20) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 60, "ledcSetup", "No more LEDC channels available! (resolution %u bits is out of range 1-20)", res);
        return false;
    }

    if (!(freq > 0.0) || freq * (double)(1ull << res) > 80000000.0) {
        rw::log(RW_LOG_ERROR, "E (%lu) ledc: requested frequency %.0f Hz and duty resolution %u bits can not be achieved, try reducing freq_hz or duty_resolution",
                now_ms(), freq, res);
        return false;
    }

    return true;
}

int ledc_free_channel() {
    for (int c = 0; c < 16; c++) if (!g_ch[c].used) return c;
    return -1;
}

int ledc_resolve(uint8_t x) {
    if (x < RW_MAX_PINS && g_pins[x].ledc >= 0 && (g_pins[x].ledc_v3 || !(x < 16 && g_ch[x].used))) return g_pins[x].ledc;
    if (x < 16 && g_ch[x].used) return x;
    if (x < RW_MAX_PINS && g_pins[x].ledc >= 0) return g_pins[x].ledc;
    return -1;
}

bool ledc_attach_v3(uint8_t pin, double freq, uint8_t res, int channel) {
    if (!output_pin(pin)) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 75, "ledcAttachChannel", "Pin %u is not a valid output pin", pin);
        return false;
    }

    if (!ledc_config_ok(freq, res)) return false;
    if (channel < 0) channel = ledc_free_channel();
    if (channel < 0 || channel > 15) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 80, "ledcAttach", "No more LEDC channels available!");
        return false;
    }

    if (g_pins[pin].ledc >= 0 && g_pins[pin].ledc != channel) ledc_detach_pin(pin, true);
    dac_disable_pin(pin);
    g_ch[channel].used = true;
    g_ch[channel].freq = freq;
    g_ch[channel].res = res;
    g_ch[channel].duty = 0;
    g_pins[pin].ledc = (int8_t)channel;
    g_pins[pin].ledc_v3 = true;
    ledc_apply(channel);
    return true;
}

/* ---------------------------------------------------------------- interrupts */
void call_plain_isr(void* fn) { reinterpret_cast<voidFuncPtr>(fn)(); }

void fire_isr(int pin) {
    PinState& s = g_pins[pin];
    if (s.isr1) raise_isr(reinterpret_cast<isr_fn>(s.isr1), s.isr_arg);
    else if (s.isr0) raise_isr(call_plain_isr, reinterpret_cast<void*>(s.isr0));
}

/* ---------------------------------------------------------------- tone */
void tone_stop_event(void* arg) {
    int pin = (int)(intptr_t)arg;
    g_pins[pin].tone_event = 0;
    noTone((uint8_t)pin);
}

/* ---------------------------------------------------------------- ADC model */
uint32_t adc_raw12(double v, int atten) {
#if defined(ROBOTWIN_RP2040) || defined(ROBOTWIN_STM32)
    {
        // [rp2040] a 12-bit SAR against ADC_VREF (3.3 V on the Pico), linear, no attenuation; [stm32] against VDDA (3.3 V)
        (void)atten;
        double linear = v / 3.3 * 4095.0;
        if (!(linear == linear) || linear < 0.0) linear = 0.0;
        if (linear > 4095.0) linear = 4095.0;
        return (uint32_t)(linear + 0.5);
    }
#endif
    static const double kFullScale[4] = {1.1, 1.5, 2.2, 3.3};
    if (!(v == v)) v = 0.0;
    double fs = kFullScale[atten & 3];
    double code;
    if (config.adc_model == 1) {
        // Typical ESP32 transfer curve (11 dB shape, scaled to the attenuation): dead zone near 0 V,
        // compression and saturation near full scale.
        static const double kV[] = {0.0, 0.13, 1.0, 2.0, 2.5, 2.8, 3.0, 3.13, 3.3};
        static const double kC[] = {0.0, 0.0, 1088.0, 2370.0, 2985.0, 3400.0, 3790.0, 4095.0, 4095.0};
        double u = v / fs * 3.3;
        if (u <= 0.0) code = 0.0;
        else if (u >= kV[8]) code = 4095.0;
        else {
            int i = 0;
            while (i < 7 && u > kV[i + 1]) i++;
            double t = (u - kV[i]) / (kV[i + 1] - kV[i]);
            code = kC[i] + t * (kC[i + 1] - kC[i]);
        }
    } else {
        code = v / fs * 4095.0;
    }

    if (code < 0.0) code = 0.0;
    if (code > 4095.0) code = 4095.0;
    return (uint32_t)(code + 0.5);
}

}  // namespace

/* [adc-surucu] what the older IDF driver (rw_adc_driver.cpp) asks: the pin voltage a 12-bit reading stands for, and Wi-Fi's hold on ADC2 */
double rw_adc_volts_of(uint32_t raw12, int atten) {
    double lo = 0.0, hi = 3.3;
    for (int i = 0; i < 40; i++) {   // the curve only rises: halved until the reading's own voltage is left
        const double mid = 0.5 * (lo + hi);
        if (adc_raw12(mid, atten) < raw12 || (raw12 == 0 && adc_raw12(mid, atten) == 0)) lo = mid;
        else hi = mid;
    }

    return 0.5 * (lo + hi);
}
bool rw_hal_wifi_on() { return g_wifi_on; }

namespace {
bool adc_prepare(uint8_t pin, const char* func) {
    int unit = adc_unit(pin);
    if (!valid_pin(pin) || unit == 0) {
        core_log(RW_LOG_ERROR, "esp32-hal-adc.c", 254, func, "Pin %u is not ADC pin!", pin);
        return false;
    }

    if (unit == 2 && g_wifi_on) {
        log_once(0x2000 + pin, RW_LOG_ERROR, "[%6lu][E][esp32-hal-adc.c:279] %s(): GPIO%u: ADC2 is in use by Wi-Fi (ESP_ERR_TIMEOUT); use an ADC1 pin (GPIO32-39)",
                 now_ms(), func, pin);
        return false;
    }

    if (g_pins[pin].mode != ANALOG) {
        // analogRead() attaches the pad to the ADC: it becomes an analog input (pulls off).
        if (g_pins[pin].ledc >= 0) ledc_detach_pin(pin, true);
        dac_disable_pin(pin);
        g_pins[pin].mode = ANALOG;
        host_pin_mode(pin, ANALOG);
    }

    return true;
}

double adc_volts(uint8_t pin) {
    if (!has_api || !api.analog_read) return 0.0;
    ApiScope s;
    return api.analog_read(api.user, pin);
}

/* ---------------------------------------------------------------- hardware timers */
struct TimerState {
    bool used;
    uint32_t freq;
    bool running;
    uint64_t base_count;
    uint64_t base_time;
    uint64_t alarm;
    bool autoreload;
    uint64_t reload_count;
    uint64_t fired;
    bool alarm_enabled;
    voidFuncPtr fn0;
    voidFuncPtrArg fn1;
    void* arg;
    int event_id;
    uint64_t event_at;
};

}  // namespace

struct rw_hw_timer {
    TimerState s;
};

namespace {

rw_hw_timer g_timers[4];

uint64_t timer_count(const TimerState& t) {
    if (!t.running || t.freq == 0) return t.base_count;
    uint64_t dt = now_ns() > t.base_time ? now_ns() - t.base_time : 0;
    return t.base_count + (uint64_t)((double)dt * (double)t.freq / 1e9);
}

void timer_fire(void* arg);

void timer_schedule(rw_hw_timer* timer) {
    TimerState& t = timer->s;
    if (t.event_id) cancel_event(t.event_id);
    t.event_id = 0;
    if (!t.running || !t.alarm_enabled || t.freq == 0) return;
    uint64_t count = timer_count(t);
    uint64_t remaining = t.alarm > count ? t.alarm - count : 0;
    uint64_t at = now_ns() + (uint64_t)((double)remaining * 1e9 / (double)t.freq);
    t.event_at = at;
    t.event_id = schedule_event(at, timer_fire, timer);
}

void timer_fire(void* arg) {
    rw_hw_timer* timer = static_cast<rw_hw_timer*>(arg);
    TimerState& t = timer->s;
    t.event_id = 0;
    uint64_t at = t.event_at;
    t.fired++;
    if (t.autoreload) {
        t.base_count = 0;
        t.base_time = at;
        bool more = t.reload_count == 0 || t.fired < t.reload_count;
        if (more && t.alarm > 0) {
            t.event_at = at + (uint64_t)((double)t.alarm * 1e9 / (double)t.freq);
            t.event_id = schedule_event(t.event_at, timer_fire, timer);
        } else {
            t.alarm_enabled = false;
        }
    } else {
        t.alarm_enabled = false;
    }

    if (t.fn1) t.fn1(t.arg);
    else if (t.fn0) t.fn0();
}

rw_hw_timer* timer_alloc(int index, uint32_t freq) {
    if (index < 0) {
        for (int i = 0; i < 4; i++) {
            if (!g_timers[i].s.used) { index = i; break; }
        }
    }

    if (index < 0 || index > 3) {
        core_log(RW_LOG_ERROR, "esp32-hal-timer.c", 100, "timerBegin", "No free hardware timer (the ESP32 has 4)");
        return nullptr;
    }

    rw_hw_timer* timer = &g_timers[index];
    if (timer->s.event_id) cancel_event(timer->s.event_id);
    memset(&timer->s, 0, sizeof timer->s);
    timer->s.used = true;
    timer->s.freq = freq ? freq : 1000000;
    timer->s.running = true;
    timer->s.base_time = now_ns();
    return timer;
}

}  // namespace

/* ======================================================================= rw:: hooks */
static void sleep_wake_reset();   /* [uyku-uyandirma] */

namespace rw {
uint32_t cpu_mhz() { return g_cpu_mhz; }   // [h-esp32-hesap-zamani] for the runtime's charges


void hal_reset() {
    twdt_reset();
    memset(g_pins, 0, sizeof g_pins);
    for (int p = 0; p < RW_MAX_PINS; p++) {
        g_pins[p].ledc = -1;
        g_pins[p].atten = ADC_11db;
    }

    memset(g_ch, 0, sizeof g_ch);
    memset(g_fade, 0, sizeof g_fade);
    memset(g_touch, 0, sizeof g_touch);
    g_touch_event = 0;
    g_touch_ratio = 0.015f;
    memset(g_write_freq_pin, 0, sizeof g_write_freq_pin);
    memset(g_write_bits_pin, 0, sizeof g_write_bits_pin);
    memset(g_timers, 0, sizeof g_timers);
#ifdef ROBOTWIN_RP2040
    g_read_bits = 10;     // [rp2040] Arduino-Pico's analogRead() is 10 bits until analogReadResolution()
    g_cpu_mhz = 133;
#elif defined(ROBOTWIN_STM32)
    g_read_bits = 10;     // [stm32] STM32duino's ADC_RESOLUTION: 10 bits until analogReadResolution()
    g_cpu_mhz = RW_STM32_MHZ;
#else
    g_read_bits = 12;
    g_cpu_mhz = 240;
#endif
    g_write_bits = 8;
    g_write_freq = 1000.0;
    g_sleep_timer = false;
    g_sleep_timer_us = 0;
    g_ext0_gpio = -1;
    memset(g_gpio_wake, 0, sizeof g_gpio_wake);
    g_gpio_wake_on = false;
    g_light_wake_cause = 0;
    sleep_wake_reset();
    g_wifi_on = false;
    g_min_free_heap = 0xFFFFFFFFu;
    hal_wifi_reset();
    hal_rmt_reset();
    hal_pcnt_reset();
    hal_gpio_driver_reset();
    hal_mcpwm_reset();
    hal_timers_reset();
    hal_mcpwm_cap_reset();
    hal_mcpwm_legacy_reset();
#ifdef ROBOTWIN_RP2040
    hal_pio_reset();
#endif
}

void hal_pin_changed(int gpio, int level, uint64_t time_ns) {
    if (!valid_pin(gpio)) return;
    PinState& s = g_pins[gpio];
    uint8_t lv = level ? 1 : 0;
    if (s.in_known && s.in == lv) return;
    bool first = !s.in_known;
    s.in = lv;
    s.in_known = true;
    if (first) return;
    Edge& e = s.edges[s.edge_count % 16];
    e.time = time_ns;
    e.level = lv;
    s.edge_count++;
    hal_pcnt_edge(gpio, lv, time_ns);   // the pulse counters see the edge too
    hal_mcpwm_cap_edge(gpio, lv, time_ns);   // and the MCPWM's capture channels
    hal_mcpwm_fault_edge(gpio, lv);          // and its fault inputs
    hal_mcpwm_sync_edge(gpio, lv, time_ns);  // and its sync inputs
#ifdef ROBOTWIN_RP2040
    hal_pio_edge(gpio, lv, time_ns);         // [pio] and the state machines reading it
#endif
    if (!s.isr_enabled || (!s.isr0 && !s.isr1)) return;
    int m = s.isr_mode;
    if ((m == RISING && lv) || (m == FALLING && !lv) || m == CHANGE) fire_isr(gpio);
}

void hal_pwm_out(int gpio, double frequency, double duty) {
    gpio = rw_pin(gpio);   // [stm32] a timer's pin as the sketch named it
    if (!valid_pin(gpio)) return;
    host_pwm(gpio, frequency, duty);
}

int hal_pin_level(int gpio) {
    if (!valid_pin(gpio) || !g_pins[gpio].in_known) return -1;
    return g_pins[gpio].in;
}

int hal_pin_out_level(int gpio) {
    if (!valid_pin(gpio)) return -1;
    const PinState& s = g_pins[gpio];
    if ((s.mode & 0x02) && !(s.mode & OPEN_DRAIN) && s.ledc < 0 && !s.dac) return s.out;
    return -1;
}

bool hal_pin_drives(int gpio) {
    if (!valid_pin(gpio)) return false;
    const PinState& s = g_pins[gpio];
    return (s.mode & 0x02) != 0 || s.ledc >= 0 || s.dac || s.tone;
}

void hal_slice_start() {
    for (int p = 0; p < RW_MAX_PINS; p++) {
        PinState& s = g_pins[p];
        if (!s.isr_enabled || (!s.isr0 && !s.isr1) || !s.in_known) continue;
        int m = s.isr_mode;
        if (((m == ONLOW || m == ONLOW_WE) && !s.in) || ((m == ONHIGH || m == ONHIGH_WE) && s.in)) fire_isr(p);
    }
}

bool hal_slice_idle() {
    for (const PinState& s : g_pins)
        if (s.isr_enabled && (s.isr_mode == ONLOW || s.isr_mode == ONLOW_WE || s.isr_mode == ONHIGH || s.isr_mode == ONHIGH_WE)) return false;
#ifdef ROBOTWIN_RP2040
    if (!hal_pio_idle()) return false;
#endif
    return hal_pcnt_idle();
}

}  // namespace rw

/* Wi-Fi radio state, set by WiFi.cpp (ADC2 conflict, supply current). */
void rw_hal_set_wifi(bool on) {
    if (g_wifi_on == on) return;
    g_wifi_on = on;
    if (has_api && api.system_event) {
        ApiScope s;
        api.system_event(api.user, RW_EVENT_WIFI, on ? 1 : 0);
    }
}

/* [radio-current] The Bluetooth controller is on while any user holds it (bit 1 BLE, 2 serial, 4 Bluepad32): the supply current. */
static unsigned g_bt_users = 0;
void rw_hal_set_bt(unsigned user, bool on) {
    unsigned before = g_bt_users;
    g_bt_users = on ? (g_bt_users | user) : (g_bt_users & ~user);
    if ((before != 0) == (g_bt_users != 0)) return;
    if (has_api && api.system_event) {
        ApiScope s;
        api.system_event(api.user, RW_EVENT_BT, g_bt_users != 0 ? 1 : 0);
    }
}

/* Internal pin configuration used by peripherals (Wire, Serial): no Arduino-level checks. */
void rw_hal_pin_function(int pin, int mode, int level) {
    pin = rw_pin(pin);   // [stm32] a library's pin as the sketch named it (PIN_Ax too)
    if (!output_pin(pin)) return;
    if (g_pins[pin].ledc >= 0) ledc_detach_pin(pin, true);
    dac_disable_pin(pin);
    g_pins[pin].mode = (uint8_t)mode;
    g_pins[pin].out = (uint8_t)(level ? 1 : 0);
    host_write(pin, level ? 1 : 0);
    host_pin_mode(pin, mode);
}

/* ======================================================================= GPIO */
extern "C" void pinMode(uint8_t pin, uint8_t mode) {
    charge(cost(kCostPinMode));
    pin = (uint8_t)rw_pin(pin);
    if (!valid_pin(pin)) {
        core_log(RW_LOG_ERROR, "esp32-hal-gpio.c", 102, "__pinMode", "Invalid IO %u selected", pin);
        return;
    }

    if (flash_pin(pin)) {
        log_once(0x100 + pin, RW_LOG_WARN, "[%6lu][W][esp32-hal-gpio.c:110] __pinMode(): GPIO%u is wired to the SPI flash on ESP32 modules; "
                 "using it resets a real board (ignored in the simulation)", now_ms(), pin);
        return;
    }

    if ((mode & 0x02) && !output_pin(pin)) {
        rw::log(RW_LOG_ERROR, "E (%lu) gpio: gpio_config(%u): GPIO%u can only be used as input mode (GPIO34-39 have no output driver)",
                now_ms(), 340u, pin);
        return;
    }

    if ((mode & (PULLUP | PULLDOWN)) && pin >= 34) {
        log_once(0x200 + pin, RW_LOG_WARN, "W (%lu) gpio: GPIO%u has no internal pull-up/pull-down resistors (GPIO34-39); add an external resistor",
                 now_ms(), pin);
        mode = (uint8_t)(mode & ~(PULLUP | PULLDOWN));
    }

    PinState& s = g_pins[pin];
    if (s.ledc >= 0) ledc_detach_pin(pin, true);
    dac_disable_pin(pin);
#ifdef ROBOTWIN_RP2040
    hal_pio_pin_mode(pin);   // [pio] Arduino-Pico's pinMode() is gpio_init(): the pin's function is the SIO again
#endif
    s.mode = mode;
    host_pin_mode(pin, mode);
}

extern "C" void digitalWrite(uint8_t pin, uint8_t val) {
    charge(cost(kCostDigitalWrite));
    pin = (uint8_t)rw_pin(pin);
    if (!valid_pin(pin)) {
        core_log(RW_LOG_ERROR, "esp32-hal-gpio.c", 145, "__digitalWrite", "Invalid IO %u selected", pin);
        return;
    }

    if (!output_pin(pin)) {
        log_once(0x300 + pin, RW_LOG_ERROR, "E (%lu) gpio: gpio_set_level(%u): GPIO output gpio_num error (GPIO%u is input only)", now_ms(), 226u, pin);
        return;
    }

    uint8_t level = val ? 1 : 0;
    PinState& s = g_pins[pin];
    if (s.out == level) return;
    s.out = level;
    host_write(pin, level);
}

extern "C" int digitalRead(uint8_t pin) {
    charge(cost(kCostDigitalRead));
    pin = (uint8_t)rw_pin(pin);
    if (!valid_pin(pin)) return 0;
    const PinState& s = g_pins[pin];
    // Push-pull outputs read back the level they drive (the input buffer sees the pad);
    // returning the register avoids a one-slice lag for digitalWrite(p, !digitalRead(p)).
    if ((s.mode & 0x02) && !(s.mode & OPEN_DRAIN) && s.ledc < 0 && !s.dac) return s.out;
    if ((s.mode & OPEN_DRAIN) && !s.out) return 0;
    return host_read(pin);
}

/* ============================================================ GPIO registers (soc/gpio_struct.h) */
/* A pin's output latch, as digitalWrite sets it (no checks: a register write is not refused). */
static void reg_latch(int pin, uint8_t level) {
    if (!output_pin(pin)) return;
    PinState& s = g_pins[pin];
    if (s.out == level) return;
    s.out = level;
    host_write(pin, level);
}

/* A pin's output driver on or off; its input and pulls stay as pinMode left them. */
static void reg_enable(int pin, bool on) {
    if (on && !output_pin(pin)) return;
    PinState& s = g_pins[pin];
    uint8_t mode = on ? (uint8_t)(s.mode | OUTPUT) : (uint8_t)(s.mode & ~(0x02 | OPEN_DRAIN));
    if (!on && (mode & (INPUT | PULLUP | PULLDOWN)) == 0) mode = INPUT;   // a disabled driver leaves the pad an input
    if (mode == s.mode) return;
    s.mode = mode;
    host_pin_mode(pin, mode);
}

/* ---- port registers (portOutputRegister ...): copies a library writes through a pointer, settled into the pins at
   each HAL call (charge), and the input copy refreshed then */
namespace {
volatile uint32_t g_port[3][2];   // [output, input, enable][GPIO0-31, GPIO32-39]
uint32_t g_port_seen[3][2];       // each copy as the pins were when last settled
bool g_port_used[3][2];
bool g_port_settling;
}  // namespace

static uint32_t port_from_pins(int kind, int port) {
    uint32_t mask = 0xFFFFFFFFu;
    if (kind == 1) {
        // only the input pins: what drives an output is in the output copy
        mask = 0;
        for (int b = 0; b < 32; b++) {
            int pin = port * 32 + b;
            if (valid_pin(pin) && !(g_pins[pin].mode & 0x02)) mask |= 1u << b;
        }
    }

    uint32_t v = 0;
    for (int b = 0; b < 32; b++) {
        if ((mask >> b & 1) == 0) continue;
        int pin = port * 32 + b;
        if (!valid_pin(pin)) continue;
        const PinState& s = g_pins[pin];
        bool bit = kind == 0 ? s.out != 0 : kind == 2 ? (s.mode & 0x02) != 0 : host_read(pin) != 0;
        if (bit) v |= 1u << b;
    }

    return v;
}

extern "C" volatile uint32_t* rw_port_register(int kind, int port) {
    if (kind < 0 || kind > 2) kind = 0;
    port = port ? 1 : 0;
    uint32_t now = port_from_pins(kind, port);
    g_port[kind][port] = now;
    g_port_seen[kind][port] = now;
    g_port_used[kind][port] = true;
    g_port_registers_used = true;
    return &g_port[kind][port];
}

namespace rw {
void hal_port_settle() {
    if (g_port_settling) return;
    g_port_settling = true;
    for (int port = 0; port < 2; port++) {
        for (int kind = 0; kind < 3; kind++) {
            if (!g_port_used[kind][port]) continue;
            if (kind != 1) {
                // the bits the library changed since the last settle go to the pins; the copy then shows the pins again
                uint32_t v = g_port[kind][port], changed = v ^ g_port_seen[kind][port];
                for (int b = 0; b < 32 && changed != 0; b++) {
                    if ((changed >> b & 1) == 0) continue;
                    int pin = port * 32 + b;
                    if (!valid_pin(pin)) continue;
                    bool bit = (v >> b & 1) != 0;
                    if (kind == 0) reg_latch(pin, bit ? 1 : 0);
                    else reg_enable(pin, bit);
                }
            }

            uint32_t now = port_from_pins(kind, port);
            g_port[kind][port] = now;
            g_port_seen[kind][port] = now;
        }
    }

    g_port_settling = false;
}
}  // namespace rw

extern "C" uint32_t rw_gpio_reg_read(int reg, uint32_t mask) {
    charge(cost(kCostDigitalRead));
    bool high = reg == rw_gpio::Out1 || reg == rw_gpio::Enable1 || reg == rw_gpio::In1;
    uint32_t v = 0;
    for (int b = 0; b < 32; b++) {
        if ((mask >> b & 1) == 0) continue;
        int pin = (high ? 32 : 0) + b;
        if (!valid_pin(pin)) continue;
        const PinState& s = g_pins[pin];
        bool bit = false;
        switch (reg) {
            case rw_gpio::In:
            case rw_gpio::In1:
                // as digitalRead: a push-pull output reads back what it drives, an open drain driving low reads low
                if ((s.mode & 0x02) && !(s.mode & OPEN_DRAIN) && s.ledc < 0 && !s.dac) bit = s.out != 0;
                else if ((s.mode & OPEN_DRAIN) && !s.out) bit = false;
                else bit = host_read(pin) != 0;
                break;
            case rw_gpio::Out:
            case rw_gpio::Out1:
                bit = s.out != 0;
                break;
            case rw_gpio::Enable:
            case rw_gpio::Enable1:
                bit = (s.mode & 0x02) != 0;
                break;
            default:
                break;   // the set / clear registers read 0
        }

        if (bit) v |= 1u << b;
    }

    return v;
}

extern "C" void rw_gpio_reg_write(int reg, uint32_t value) {
    charge(cost(kCostDigitalWrite));
    bool high = reg == rw_gpio::Out1 || reg == rw_gpio::Out1Set || reg == rw_gpio::Out1Clear ||
                reg == rw_gpio::Enable1 || reg == rw_gpio::Enable1Set || reg == rw_gpio::Enable1Clear;
    for (int b = 0; b < 32; b++) {
        int pin = (high ? 32 : 0) + b;
        if (!valid_pin(pin)) continue;
        bool bit = (value >> b & 1) != 0;
        switch (reg) {
            case rw_gpio::Out:
            case rw_gpio::Out1:
                reg_latch(pin, bit ? 1 : 0);
                break;
            case rw_gpio::OutSet:
            case rw_gpio::Out1Set:
                if (bit) reg_latch(pin, 1);
                break;
            case rw_gpio::OutClear:
            case rw_gpio::Out1Clear:
                if (bit) reg_latch(pin, 0);
                break;
            case rw_gpio::Enable:
            case rw_gpio::Enable1:
                reg_enable(pin, bit);
                break;
            case rw_gpio::EnableSet:
            case rw_gpio::Enable1Set:
                if (bit) reg_enable(pin, true);
                break;
            case rw_gpio::EnableClear:
            case rw_gpio::Enable1Clear:
                if (bit) reg_enable(pin, false);
                break;
            default:
                return;   // the input registers are read-only
        }
    }
}

extern "C" void attachInterruptArg(uint8_t pin, voidFuncPtrArg handler, void* arg, int mode) {
    charge(cost(kCostPinMode));
    pin = (uint8_t)rw_pin(pin);
    if (!valid_pin(pin)) {
        core_log(RW_LOG_ERROR, "esp32-hal-gpio.c", 210, "__attachInterruptFunctionalArg", "Invalid IO %u selected", pin);
        return;
    }

    PinState& s = g_pins[pin];
    s.isr0 = nullptr;
    s.isr1 = handler;
    s.isr_arg = arg;
    s.isr_mode = mode == 0 ? ONLOW : mode;  // LOW is accepted as "while low"
    s.isr_enabled = handler != nullptr;
}

extern "C" void attachInterrupt(uint8_t pin, voidFuncPtr handler, int mode) {
    pin = (uint8_t)rw_pin(pin);
    attachInterruptArg(pin, nullptr, nullptr, mode);
    if (valid_pin(pin)) {
        g_pins[pin].isr0 = handler;
        g_pins[pin].isr_enabled = handler != nullptr;
    }
}

extern "C" void detachInterrupt(uint8_t pin) {
    charge(cost(kCostPinMode));
    pin = (uint8_t)rw_pin(pin);
    if (!valid_pin(pin)) return;
    g_pins[pin].isr0 = nullptr;
    g_pins[pin].isr1 = nullptr;
    g_pins[pin].isr_enabled = false;
}

extern "C" void enableInterrupt(uint8_t pin) {
    pin = (uint8_t)rw_pin(pin);
    if (valid_pin(pin)) g_pins[pin].isr_enabled = g_pins[pin].isr0 || g_pins[pin].isr1;
}

extern "C" void disableInterrupt(uint8_t pin) {
    pin = (uint8_t)rw_pin(pin);
    if (valid_pin(pin)) g_pins[pin].isr_enabled = false;
}

extern "C" void rw_set_interrupts(int enabled) { set_interrupts_enabled(enabled != 0); }

extern "C" int8_t rw_digital_pin_to_analog_channel(uint8_t pin) {
    pin = (uint8_t)rw_pin(pin);
    int unit = adc_unit(pin);
    if (unit == 0) return -1;
    return (int8_t)(unit == 1 ? adc_channel(pin) : 10 + adc_channel(pin));
}

extern "C" int8_t rw_digital_pin_to_touch_channel(uint8_t pin) { return (int8_t)touch_channel(pin); }

/* ======================================================================= time */
extern "C" unsigned long millis(void) {
    charge(cost(kCostTime));
    return (unsigned long)(uptime_ns() / 1000000ull);
}

extern "C" unsigned long micros(void) {
    charge(cost(kCostTime));
    return (unsigned long)(uptime_ns() / 1000ull);
}

extern "C" int64_t esp_timer_get_time(void) {
    charge(cost(kCostTime));
    return (int64_t)(uptime_ns() / 1000ull);
}

extern "C" void delay(uint32_t ms) {
    // Arduino-ESP32's delay() is vTaskDelay(ms): it ends at a tick boundary, n-1 to n ms later (delay(0) yields).
    charge(cost(kCostTime));
    if (ms == 0) {
        yield_task();
        return;
    }
#ifdef ROBOTWIN_RP2040
    // [rp2040] Arduino-Pico's delay() is the SDK's sleep_ms(): exactly ms (no FreeRTOS ticks)
    rw::sleep_until(deadline_ns((uint64_t)ms * 1000000ull));
    return;
#endif

    rw::sleep_until(tick_deadline(ms));
}

extern "C" void delayMicroseconds(uint32_t us) {
    // Busy wait on a real ESP32: the time is charged to the running task (no task switch).
    charge((uint64_t)us * 1000ull);
}

extern "C" void yield(void) {
    charge(cost(kCostYield));
    yield_task();
}

extern "C" uint32_t getCpuFrequencyMhz(void) { return g_cpu_mhz; }

extern "C" bool setCpuFrequencyMhz(uint32_t mhz) {
    if (mhz != 240 && mhz != 160 && mhz != 80 && mhz != 40 && mhz != 20 && mhz != 10) return false;
    g_cpu_mhz = mhz;
    return true;
}

extern "C" uint32_t getXtalFrequencyMhz(void) { return 40; }
extern "C" uint32_t getApbFrequency(void) { return 80000000u; }

/* ======================================================================= ADC */
extern "C" uint16_t analogReadRaw(uint8_t pin) {
    charge(cost(kCostAnalogRead));
#ifdef ROBOTWIN_STM32
    if (rw_analog_pin(pin) < 0) return 0;   // [stm32] analogInputPin[]: not an analog input, NC, 0
#endif
    pin = (uint8_t)rw_analog_pin(pin);
    if (!adc_prepare(pin, "__analogReadRaw")) return 0;
    return (uint16_t)adc_raw12(adc_volts(pin), g_pins[pin].atten);
}

extern "C" uint16_t analogRead(uint8_t pin) {
    charge(cost(kCostAnalogRead));
#ifdef ROBOTWIN_STM32
    if (rw_analog_pin(pin) < 0) return 0;   // [stm32] analogInputPin[]: not an analog input, NC, 0
#endif
    pin = (uint8_t)rw_analog_pin(pin);
    if (!adc_prepare(pin, "__analogRead")) return 0;
    uint32_t raw = adc_raw12(adc_volts(pin), g_pins[pin].atten);
    if (g_read_bits < 12) return (uint16_t)(raw >> (12 - g_read_bits));
    if (g_read_bits > 12) return (uint16_t)(raw << (g_read_bits - 12));
    return (uint16_t)raw;
}

extern "C" uint32_t analogReadMilliVolts(uint8_t pin) {
    static const double kFullScale[4] = {1.1, 1.5, 2.2, 3.3};
    charge(cost(kCostAnalogRead));
#ifdef ROBOTWIN_STM32
    if (rw_analog_pin(pin) < 0) return 0;   // [stm32] analogInputPin[]: not an analog input, NC, 0
#endif
    pin = (uint8_t)rw_analog_pin(pin);
    if (!adc_prepare(pin, "__analogReadMilliVolts")) return 0;
    double v = adc_volts(pin);
    if (!(v == v)) v = 0.0;
    double fs = kFullScale[g_pins[pin].atten & 3];
    double lo = 0.0, hi = fs;
    if (config.adc_model == 1) {
        lo = 0.075 * fs / 3.3;
        hi = 3.13 * fs / 3.3;
    }

    if (v < lo) v = lo;
    if (v > hi) v = hi;
    return (uint32_t)(v * 1000.0 + 0.5);
}

extern "C" void analogReadResolution(uint8_t bits) {
    if (bits < 1 || bits > 16) {
        core_log(RW_LOG_ERROR, "esp32-hal-adc.c", 180, "__analogReadResolution", "Invalid resolution %u (1-16)", bits);
        return;
    }

    g_read_bits = bits;
}

extern "C" void analogSetWidth(uint8_t bits) {
    if (bits >= 9 && bits <= 12) g_read_bits = bits;
}

extern "C" void analogSetAttenuation(adc_attenuation_t attenuation) {
    for (int p = 0; p < RW_MAX_PINS; p++) g_pins[p].atten = (uint8_t)(attenuation & 3);
}

extern "C" void analogSetPinAttenuation(uint8_t pin, adc_attenuation_t attenuation) {
    if (pin < RW_MAX_PINS) g_pins[pin].atten = (uint8_t)(attenuation & 3);
}

void analogSetAttenuation(int attenuation) { analogSetAttenuation((adc_attenuation_t)(attenuation & 3)); }
void analogSetPinAttenuation(uint8_t pin, int attenuation) { analogSetPinAttenuation(pin, (adc_attenuation_t)(attenuation & 3)); }

extern "C" void analogSetClockDiv(uint8_t) {}
extern "C" void analogSetVRefPin(uint8_t) {}

extern "C" bool adcAttachPin(uint8_t pin) {
    charge(cost(kCostPinMode));
    return adc_prepare(pin, "adcAttachPin");
}

/* ======================================================================= DAC */
extern "C" void dacWrite(uint8_t pin, uint8_t value) {
    charge(cost(kCostDac));
    if (pin != 25 && pin != 26) {
        core_log(RW_LOG_ERROR, "esp32-hal-dac.c", 50, "__dacWrite", "DAC is only available on GPIO25 and GPIO26 (pin %u)", pin);
        return;
    }

    PinState& s = g_pins[pin];
    if (s.ledc >= 0) ledc_detach_pin(pin, true);
    if (s.mode != ANALOG) {
        s.mode = ANALOG;
        host_pin_mode(pin, ANALOG);
    }

    s.dac = true;
    host_dac(pin, 3.3 * value / 255.0);
}

extern "C" void dacDisable(uint8_t pin) {
    if (pin == 25 || pin == 26) dac_disable_pin(pin);
}

/* ======================================================================= touch */
static TouchPad& touch_ready(int channel, uint8_t pin);

extern "C" touch_value_t touchRead(uint8_t pin) {
    charge(cost(kCostTouch));
    const int channel = touch_channel(pin);
    if (channel < 0) {
        core_log(RW_LOG_ERROR, "esp32-hal-touch.c", 240, "__touchRead", "No touch pad on selected pin %u!", pin);
        return 0;
    }

    return touch_ready(channel, pin).smooth;
}

static int touch_value(int pin) {
    if (!has_api || !api.touch_read) return 0;
    ApiScope s;
    const int v = api.touch_read(api.user, pin);
    return v < 0 ? 0 : v;
}

/* The core's driver looks at its pads every 10 ms: the filter takes half of the new count and half of what it had, and a pad's handler runs
   when the filtered value goes under its threshold and when it is back at it or over it. */
static const uint64_t kTouchFilterNs = 10000000ull;

static void touch_scan(void*) {
    g_touch_event = schedule_event(now_ns() + kTouchFilterNs, touch_scan, nullptr);
    for (TouchPad& t : g_touch) {
        if (!t.ready) continue;
        const uint32_t raw = (uint32_t)touch_value(t.pin);
        t.smooth = t.smooth ? t.smooth - (t.smooth >> 1) + (raw >> 1) : raw;
    }

    for (TouchPad& t : g_touch) {
        const bool touched = t.ready && t.smooth < t.threshold;
        if (!t.ready || touched == t.touched) continue;
        t.touched = touched;
        if (t.fn1) t.fn1(t.arg);
        else if (t.fn0) t.fn0();
    }
}

static void touch_restart() {
    if (g_touch_event) cancel_event(g_touch_event);
    g_touch_event = schedule_event(now_ns() + kTouchFilterNs, touch_scan, nullptr);
}

/* A pad's first use: three measurements of the pads in use (5 ms each) under the driver's first threshold of 1000, which any pad is below,
   so it counts as touched until the filter's next look; its own threshold is a share under what they gave. */
static TouchPad& touch_ready(int channel, uint8_t pin) {
    TouchPad& t = g_touch[channel];
    if (t.ready) return t;
    int pads = 1;
    for (const TouchPad& other : g_touch) pads += other.ready;
    charge(3ull * pads * 5030000ull);
    t.pin = pin;
    t.smooth = (uint32_t)touch_value(pin);
    t.touched = t.smooth < 1000;
    t.threshold = (touch_value_t)((float)t.smooth * (1.0f - g_touch_ratio));
    t.ready = true;
    touch_restart();
    return t;
}

static void touch_attach(uint8_t pin, voidFuncPtr fn0, voidFuncPtrArg fn1, void* arg, touch_value_t threshold) {
    const int channel = touch_channel(pin);
    if (channel < 0) {
        core_log(RW_LOG_ERROR, "esp32-hal-touch.c", 240, "__touchConfigInterrupt", "No touch pad on selected pin %u!", pin);
        return;
    }

    TouchPad& t = fn0 || fn1 ? touch_ready(channel, pin) : g_touch[channel];
    if (!t.ready) return;
    t.fn0 = fn0;
    t.fn1 = fn1;
    t.arg = arg;
    if (!threshold) return;
    t.threshold = threshold;
    touch_restart();
}

extern "C" void touchAttachInterrupt(uint8_t pin, voidFuncPtr userFunc, touch_value_t threshold) { touch_attach(pin, userFunc, nullptr, nullptr, threshold); }
extern "C" void touchAttachInterruptArg(uint8_t pin, voidFuncPtrArg userFunc, void* arg, touch_value_t threshold) { touch_attach(pin, nullptr, userFunc, arg, threshold); }
extern "C" void touchDetachInterrupt(uint8_t pin) {
    const int channel = touch_channel(pin);
    if (channel >= 0) g_touch[channel].fn0 = nullptr, g_touch[channel].fn1 = nullptr;
}

extern "C" bool touchInterruptGetLastStatus(uint8_t pin) {
    const int channel = touch_channel(pin);
    return channel >= 0 && g_touch[channel].touched;
}

extern "C" void touchSetDefaultThreshold(float percentage) { g_touch_ratio = percentage / 100.0f; }
extern "C" void touchSetCycles(uint16_t, uint16_t) {}

extern "C" float temperatureRead(void) { return 53.3f; }
extern "C" int hallRead(void) { return 0; }

/* ======================================================================= analogWrite */
#ifdef ROBOTWIN_RP2040
int rw_rp2040_scale(int value);
#endif
void analogWrite(uint8_t pin, int value) {
    charge(cost(kCostLedc));
    pin = (uint8_t)rw_pin(pin);
    if (!output_pin(pin)) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 250, "analogWrite", "Pin %u is not a valid output pin", pin);
        return;
    }
#ifdef ROBOTWIN_STM32
    if (!stm32_pwm_pin(pin)) {
        // [stm32] STM32duino on a pin with no timer channel: a digital level, high from half the range up
        uint8_t bits = g_write_bits_pin[pin] ? g_write_bits_pin[pin] : g_write_bits;
        uint32_t half = 1u << (bits - 1);
        if (g_pins[pin].ledc >= 0) ledc_detach_pin(pin, true);
        pinMode(pin, OUTPUT);
        digitalWrite(pin, (uint32_t)(value < 0 ? 0 : value) >= half ? HIGH : LOW);
        return;
    }
#endif

    PinState& s = g_pins[pin];
    uint8_t bits = g_write_bits_pin[pin] ? g_write_bits_pin[pin] : g_write_bits;
    double freq = g_write_freq_pin[pin] ? (double)g_write_freq_pin[pin] : g_write_freq;
    if (s.ledc < 0) {
        if (!ledc_attach_v3(pin, freq, bits, -1)) return;
    }

    int c = s.ledc;
    uint32_t maxv = (1u << g_ch[c].res) - 1u;
#ifdef ROBOTWIN_RP2040
    value = rw_rp2040_scale(value);   // [rp2040] analogWriteRange()'s value onto the 16-bit counter
#endif
    if (value < 0) value = 0;
    g_ch[c].duty = (uint32_t)value > maxv ? maxv : (uint32_t)value;
    ledc_apply(c);
}

void analogWriteResolution(uint8_t bits) {
    if (bits >= 1 && bits <= 20) g_write_bits = bits;
}

void analogWriteResolution(uint8_t pin, uint8_t bits) {
    pin = (uint8_t)rw_pin(pin);
    if (pin < RW_MAX_PINS && bits >= 1 && bits <= 20) {
        g_write_bits_pin[pin] = bits;
        if (g_pins[pin].ledc >= 0) ledcChangeFrequency(pin, g_ch[g_pins[pin].ledc].freq, bits);
    }
}

void analogWriteFrequency(double freq) {
    if (freq > 0.0) g_write_freq = freq;
}

#ifdef ROBOTWIN_RP2040
/* [rp2040] Arduino-Pico's PWM: a range (the value that is full on, 255 by default) and a frequency (1 kHz by default) for
   every pin; the slice's 16-bit counter carries it */
static uint32_t g_write_range = 0;
void analogWriteFreq(uint32_t freq) {
    if (freq >= 100 && freq <= 1000000) g_write_freq = (double)freq;
}
void analogWriteRange(uint32_t range) {
    if (range < 15 || range > 65535) return;
    // the slice's counter wraps at the range (its TOP): as many bits as it needs carry the duty
    uint8_t bits = 1;
    while (bits < 16 && ((1u << bits) - 1u) < range) bits++;
    g_write_range = range;
    g_write_bits = bits;
}
int rw_rp2040_scale(int value) {
    if (g_write_range == 0) return value;
    if (value < 0) value = 0;
    if ((uint32_t)value > g_write_range) value = (int)g_write_range;
    uint32_t full = (1u << g_write_bits) - 1u;
    return (int)(((uint64_t)value * full + g_write_range / 2) / g_write_range);
}
RP2040 rp2040;
uint32_t RP2040::getCycleCount() { return (uint32_t)(uptime_ns() * 133ull / 1000ull); }
uint64_t RP2040::getCycleCount64() { return uptime_ns() * 133ull / 1000ull; }
void RP2040::reboot() { ESP.restart(); }
#endif

void analogWriteFrequency(uint8_t pin, uint32_t freq) {
    pin = (uint8_t)rw_pin(pin);
    if (pin < RW_MAX_PINS && freq > 0) {
        g_write_freq_pin[pin] = freq;
        if (g_pins[pin].ledc >= 0) ledcChangeFrequency(pin, freq, g_ch[g_pins[pin].ledc].res);
    }
}

/* ======================================================================= LEDC */
double ledcSetup(uint8_t channel, double freq, uint8_t res) {
    charge(cost(kCostLedcSetup));
    if (channel > 15) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 60, "ledcSetup", "No more LEDC channels available! (channel %u > 15)", channel);
        return 0.0;
    }

    if (!ledc_config_ok(freq, res)) return 0.0;
    Channel& c = g_ch[channel];
    c.used = true;
    c.freq = freq;
    c.res = res;
    c.duty = 0;
    ledc_apply(channel);
    return freq;
}

void ledcAttachPin(uint8_t pin, uint8_t channel) {
    charge(cost(kCostLedc));
    if (!output_pin(pin)) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 90, "ledcAttachPin", "Pin %u is not a valid output pin", pin);
        return;
    }

    if (channel > 15) return;
    if (!g_ch[channel].used) {
        // Like the 2.x core this works with the channel's defaults until ledcSetup() is called.
        g_ch[channel].used = true;
        g_ch[channel].freq = 5000.0;
        g_ch[channel].res = 8;
    }

    dac_disable_pin(pin);
    g_pins[pin].ledc = (int8_t)channel;
    g_pins[pin].ledc_v3 = false;
    const Channel& c = g_ch[channel];
    ledc_apply(channel);
    (void)c;
}

void ledcDetachPin(uint8_t pin) {
    charge(cost(kCostLedc));
    if (pin < RW_MAX_PINS) ledc_detach_pin(pin, false);
}

bool ledcAttach(uint8_t pin, uint32_t freq, uint8_t resolution) {
    charge(cost(kCostLedcSetup));
    return ledc_attach_v3(pin, freq, resolution, -1);
}

bool ledcAttachChannel(uint8_t pin, uint32_t freq, uint8_t resolution, uint8_t channel) {
    charge(cost(kCostLedcSetup));
    if (channel > 15) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 70, "ledcAttachChannel", "Channel %u is not available (0-15)", channel);
        return false;
    }

    return ledc_attach_v3(pin, freq, resolution, channel);
}

bool ledcDetach(uint8_t pin) {
    charge(cost(kCostLedc));
    if (pin >= 40 || g_pins[pin].ledc < 0) return false;
    ledc_detach_pin(pin, true);
    return true;
}

bool ledcWrite(uint8_t chanOrPin, uint32_t duty) {
    charge(cost(kCostLedc));
    int c = ledc_resolve(chanOrPin);
    if (c < 0) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 120, "ledcWrite", "Pin/channel %u is not attached to LEDC. Call ledcAttach() (or ledcSetup() + ledcAttachPin()) first", chanOrPin);
        return false;
    }

    // As IDF 5's ledc_set_duty does on the chip: while the previous duty update has not taken effect (DUTY_START still
    // set: it lands at the LEDC timer's next period boundary) it waits a tick at a time. Writing a 50 Hz servo more often
    // than every 20 ms holds the caller to the servo's period, on the chip and here alike.
    Channel& ch = g_ch[c];
    while (on_task() && !in_isr() && g_fade[c].on) wait_on(&g_fade[c], now_ns() + 1000000000ull);   // the channel is the fade's until it ends
    if (ch.freq > 0.0) {
        while (on_task() && !in_isr() && now_ns() < ch.pending_until) vTaskDelay(1);
        double period_ns = 1e9 / ch.freq;
        double next = (floor((double)now_ns() / period_ns) + 1.0) * period_ns;
        ch.pending_until = (uint64_t)next;
    }

    uint32_t full = (uint32_t)(1ull << ch.res);
    ch.duty = duty > full ? full : duty;
    ledc_apply(c);
    return true;
}

double ledcWriteTone(uint8_t chanOrPin, double freq) {
    charge(cost(kCostLedc));
    int c = ledc_resolve(chanOrPin);
    if (c < 0) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 150, "ledcWriteTone", "Pin/channel %u is not attached to LEDC", chanOrPin);
        return 0.0;
    }

    Channel& ch = g_ch[c];
    if (!(freq > 0.0)) {
        ch.duty = 0;
        ledc_apply(c);
        return 0.0;
    }

    if (!ledc_config_ok(freq, 10)) return 0.0;
    ch.freq = freq;
    ch.res = 10;
    ch.duty = 0x1FF;
    ledc_apply(c);
    return freq;
}

double ledcWriteNote(uint8_t chanOrPin, note_t note, uint8_t octave) {
    static const uint16_t kNotes[12] = {4186, 4435, 4699, 4978, 5274, 5588, 5920, 6272, 6645, 7040, 7459, 7902};
    if (octave > 8 || note >= NOTE_MAX) return 0.0;
    double freq = (double)kNotes[note] / (double)(1u << (8 - octave));
    return ledcWriteTone(chanOrPin, freq);
}

uint32_t ledcRead(uint8_t chanOrPin) {
    int c = ledc_resolve(chanOrPin);
    return c < 0 ? 0 : g_ch[c].duty;
}

double ledcReadFreq(uint8_t chanOrPin) {
    int c = ledc_resolve(chanOrPin);
    return c < 0 || g_ch[c].duty == 0 ? 0.0 : g_ch[c].freq;
}

double ledcChangeFrequency(uint8_t chanOrPin, double freq, uint8_t resolution) {
    charge(cost(kCostLedcSetup));
    int c = ledc_resolve(chanOrPin);
    if (c < 0) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 170, "ledcChangeFrequency", "Pin/channel %u is not attached to LEDC", chanOrPin);
        return 0.0;
    }

    if (!ledc_config_ok(freq, resolution)) return 0.0;
    Channel& ch = g_ch[c];
    if (resolution != ch.res) {
        ch.duty = (uint32_t)((uint64_t)ch.duty * (1ull << resolution) / (1ull << ch.res));
    }

    ch.freq = freq;
    ch.res = resolution;
    ledc_apply(c);
    return freq;
}

/* [led-solma] The fade as IDF's driver programs the hardware: with more PWM periods in the time than steps to make, the duty
   goes one at a time every `cycle` periods (1023 at the most), else by `scale` every period; rounding down makes it end
   somewhat before the time it was given, as on the chip. Steps closer than a millisecond reach the circuit together. */
static void ledc_fade_event(void* arg) {
    const int c = (int)(intptr_t)arg;
    Fade& f = g_fade[c];
    if (!f.on) return;
    Channel& ch = g_ch[c];
    const uint64_t now = now_ns();
    uint64_t k = now > f.start ? (uint64_t)((double)(now - f.start) / f.step_ns + 1e-6) : 0;
    if (k >= f.steps) {
        ch.duty = f.to;
        ledc_apply(c);
        f.on = false;
        f.event = 0;
        notify(&f);
        if (f.fn1) f.fn1(f.arg);
        else if (f.fn0) f.fn0();
        return;
    }

    const uint32_t moved = (uint32_t)(k * f.scale);
    ch.duty = f.to > f.from ? f.from + moved : f.from - moved;
    if (k > 0) ledc_apply(c);
    uint64_t stride = (uint64_t)ceil(1e6 / f.step_ns);
    if (stride < 1) stride = 1;
    uint64_t next = (k / stride + 1) * stride;
    if (next > f.steps) next = f.steps;
    f.event = schedule_event(f.start + (uint64_t)((double)next * f.step_ns + 0.5), ledc_fade_event, arg);
}

void rw_ledc_fade(int c, uint32_t target, uint32_t scale, uint32_t cycle, voidFuncPtr fn0, voidFuncPtrArg fn1, void* arg) {
    Fade& f = g_fade[c];
    Channel& ch = g_ch[c];
    f.from = ch.duty;
    f.to = target;
    const uint32_t delta = f.to > f.from ? f.to - f.from : f.from - f.to;
    f.scale = scale ? scale : delta;
    f.steps = delta && f.scale ? (delta + f.scale - 1) / f.scale : 1;
    f.step_ns = 1e9 / ch.freq * (cycle ? cycle : 1);
    f.start = now_ns();
    f.fn0 = fn0;
    f.fn1 = fn1;
    f.arg = arg;
    f.on = true;
    ledc_fade_event((void*)(intptr_t)c);
}

void rw_ledc_fade_time(int c, uint32_t target, int max_ms, voidFuncPtr fn0, voidFuncPtrArg fn1, void* arg) {
    const Channel& ch = g_ch[c];
    const uint32_t delta = target > ch.duty ? target - ch.duty : ch.duty - target;
    const uint32_t total = (uint32_t)((double)(max_ms > 0 ? max_ms : 0) * ch.freq / 1000.0);
    uint32_t scale = 0, cycle = 0;
    if (delta > 0 && total > 0) {
        if (total > delta) {
            scale = 1;
            cycle = total / delta > 1023 ? 1023 : total / delta;
        } else {
            cycle = 1;
            scale = delta / total > 1023 ? 1023 : delta / total;
        }
    }

    rw_ledc_fade(c, target, scale, cycle, fn0, fn1, arg);
}

/* [ledc-surucu] what the IDF's driver (rw_ledc_driver.cpp) does with a channel */
bool rw_ledc_channel(int c, double freq, uint8_t res, uint32_t duty) {
    Channel& ch = g_ch[c];
    const uint32_t full = (uint32_t)(1ull << res);
    ch.used = true;
    ch.freq = freq;
    ch.res = res;
    ch.duty = duty > full ? full : duty;
    ledc_apply(c);
    return true;
}

bool rw_ledc_pin(int c, int gpio, bool invert) {
    if (!output_pin(gpio)) return false;
    if (g_pins[gpio].ledc >= 0 && g_pins[gpio].ledc != c) ledc_detach_pin(gpio, true);
    dac_disable_pin(gpio);
    g_pins[gpio].ledc = (int8_t)c;
    g_pins[gpio].ledc_v3 = true;
    g_pins[gpio].ledc_inv = invert;
    ledc_apply(c);
    return true;
}

void rw_ledc_idle(int c, int level) {
    if (g_fade[c].on) {
        cancel_event(g_fade[c].event);
        g_fade[c].on = false;
        notify(&g_fade[c]);
    }

    g_ch[c].duty = level ? (uint32_t)(1ull << g_ch[c].res) : 0;
    ledc_apply(c);
}

bool rw_ledc_fading(int c) { return g_fade[c].on; }
uint32_t rw_ledc_duty(int c) { return g_ch[c].duty; }
void rw_ledc_wait(int c) {
    while (on_task() && !in_isr() && g_fade[c].on) wait_on(&g_fade[c], now_ns() + 1000000000ull);
}

static bool ledc_fade_begin(uint8_t pin, uint32_t start_duty, uint32_t target_duty, int max_ms, voidFuncPtr fn0, voidFuncPtrArg fn1, void* arg) {
    pin = (uint8_t)rw_pin(pin);
    const int c = pin < RW_MAX_PINS ? g_pins[pin].ledc : -1;
    if (c < 0) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 560, "ledcFadeConfig", "Pin %u is not attached to LEDC. Call ledcAttach first!", pin);
        return false;
    }

    if (g_fade[c].on) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 480, "ledcFadeConfig", "LEDC Fade is still running on pin %u! SoC does not support stopping fade.", pin);
        return false;
    }

    const uint32_t max_duty = (uint32_t)((1ull << g_ch[c].res) - 1ull);
    if (target_duty >= max_duty && max_duty != 1) target_duty = max_duty + 1;
    else if (start_duty >= max_duty && max_duty != 1) start_duty = max_duty + 1;
    if (!ledcWrite(pin, start_duty)) return false;
    while (on_task() && !in_isr() && now_ns() < g_ch[c].pending_until) vTaskDelay(1);   // the start duty takes effect at the next period
    rw_ledc_fade_time(c, target_duty, max_ms, fn0, fn1, arg);
    return true;
}

bool ledcFade(uint8_t pin, uint32_t start_duty, uint32_t target_duty, int max_fade_time_ms) {
    return ledc_fade_begin(pin, start_duty, target_duty, max_fade_time_ms, nullptr, nullptr, nullptr);
}

bool ledcFadeWithInterrupt(uint8_t pin, uint32_t start_duty, uint32_t target_duty, int max_fade_time_ms, voidFuncPtr userFunc) {
    return ledc_fade_begin(pin, start_duty, target_duty, max_fade_time_ms, userFunc, nullptr, nullptr);
}

bool ledcFadeWithInterruptArg(uint8_t pin, uint32_t start_duty, uint32_t target_duty, int max_fade_time_ms, voidFuncPtrArg userFunc, void* arg) {
    return ledc_fade_begin(pin, start_duty, target_duty, max_fade_time_ms, nullptr, userFunc, arg);
}

bool ledcWriteChannel(uint8_t channel, uint32_t duty) {
    if (channel > 15 || !g_ch[channel].used) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 300, "ledcWriteChannel", "Channel %u is not available", channel);
        return false;
    }

    for (int p = 0; p < RW_MAX_PINS; p++) {
        if (g_pins[p].ledc == channel && g_pins[p].ledc_v3) return ledcWrite((uint8_t)p, duty);
    }

    return ledcWrite(channel, duty);
}

bool ledcOutputInvert(uint8_t pin, bool out_invert) {
    pin = (uint8_t)rw_pin(pin);
    if (pin >= RW_MAX_PINS || g_pins[pin].ledc < 0) {
        core_log(RW_LOG_ERROR, "esp32-hal-ledc.c", 440, "ledcOutputInvert", "Pin %u is not attached to LEDC. Call ledcAttach first!", pin);
        return false;
    }

    g_pins[pin].ledc_inv = out_invert;
    ledc_apply(g_pins[pin].ledc);
    return true;
}

/* ======================================================================= sigma-delta modulator (esp32-hal-sigmadelta.h)
 * A first-order modulator at `freq` samples a second: of every 256 samples `duty` are high, spread as evenly as they go, so the
 * pin changes the oftener the nearer the duty is to a half. The circuit gets that rate and that share. */
bool sigmaDeltaAttach(uint8_t pin, uint32_t freq) {
    charge(cost(kCostLedcSetup));
    pin = (uint8_t)rw_pin(pin);
    if (!output_pin(pin) || freq == 0) return false;
    if (g_pins[pin].ledc >= 0) ledc_detach_pin(pin, true);
    dac_disable_pin(pin);
    g_pins[pin].sdm = (float)freq;
    host_pwm(pin, (double)freq, 0.0);
    return true;
}

bool sigmaDeltaWrite(uint8_t pin, uint8_t duty) {
    charge(cost(kCostLedc));
    pin = (uint8_t)rw_pin(pin);
    if (pin >= RW_MAX_PINS || !(g_pins[pin].sdm > 0.0f)) return false;
    const double share = duty / 256.0;
    const double pulses = (double)g_pins[pin].sdm * (share < 0.5 ? share : 1.0 - share);
    host_pwm(pin, pulses > 0.0 ? pulses : (double)g_pins[pin].sdm, share);
    return true;
}

bool sigmaDeltaDetach(uint8_t pin) {
    pin = (uint8_t)rw_pin(pin);
    if (pin >= RW_MAX_PINS || !(g_pins[pin].sdm > 0.0f)) return false;
    sdm_detach_pin(pin);
    return true;
}

/* ======================================================================= tone */
void tone(uint8_t pin, unsigned int frequency, unsigned long duration) {
    charge(cost(kCostLedc));
    pin = (uint8_t)rw_pin(pin);
    if (!output_pin(pin)) {
        core_log(RW_LOG_ERROR, "Tone.cpp", 120, "tone", "Pin %u is not a valid output pin", pin);
        return;
    }

    PinState& s = g_pins[pin];
    if (s.tone_event) {
        cancel_event(s.tone_event);
        s.tone_event = 0;
    }

    if (frequency == 0) {
        noTone(pin);
        return;
    }

    if (s.ledc < 0) {
        if (!ledc_attach_v3(pin, frequency, 10, -1)) return;
        s.tone = true;
    }

    ledcWriteTone(pin, frequency);
    if (duration > 0) s.tone_event = schedule_event(now_ns() + ms_to_ns(duration), tone_stop_event, (void*)(intptr_t)pin);
}

void noTone(uint8_t pin) {
    pin = (uint8_t)rw_pin(pin);
    if (pin >= RW_MAX_PINS) return;
    PinState& s = g_pins[pin];
    if (s.tone_event) {
        cancel_event(s.tone_event);
        s.tone_event = 0;
    }

    if (s.ledc >= 0) {
        g_ch[s.ledc].duty = 0;
        ledc_apply(s.ledc);
        ledc_detach_pin(pin, true);
    }
}

/* ======================================================================= pulseIn */
static unsigned long pulse_in(uint8_t pin, uint8_t state, unsigned long timeout_us) {
    charge(cost(kCostDigitalRead * 10));
    pin = (uint8_t)rw_pin(pin);
    if (!valid_pin(pin)) return 0;
    PinState& s = g_pins[pin];
    uint8_t want = state ? 1 : 0;
    uint64_t deadline = now_ns() + (uint64_t)timeout_us * 1000ull;
    uint32_t seen = s.edge_count;
    bool have_start = false;
    uint64_t start = 0;
    for (;;) {
        // Examine the edges reported by the host since the call (they carry exact times).
        while (seen < s.edge_count) {
            if (s.edge_count - seen > 16) seen = s.edge_count - 16;
            const Edge& e = s.edges[seen % 16];
            seen++;
            if (!have_start) {
                if (e.level == want) {
                    have_start = true;
                    start = e.time;
                }
            } else if (e.level != want) {
                uint64_t width = e.time > start ? e.time - start : 0;
                return (unsigned long)(width / 1000ull);
            }
        }

        if (now_ns() >= deadline) return 0;
        wait_slice(deadline);
    }
}

unsigned long pulseIn(uint8_t pin, uint8_t state, unsigned long timeout) { return pulse_in(pin, state, timeout); }
unsigned long pulseInLong(uint8_t pin, uint8_t state, unsigned long timeout) { return pulse_in(pin, state, timeout); }

/* ======================================================================= hardware timers */
hw_timer_t* timerBegin(uint32_t frequency) {
    charge(cost(kCostLedcSetup));
    return timer_alloc(-1, frequency);
}

hw_timer_t* timerBegin(uint8_t num, uint16_t divider, bool) {
    charge(cost(kCostLedcSetup));
    if (divider < 2) divider = 2;
    return timer_alloc(num, 80000000u / divider);
}

void timerEnd(hw_timer_t* timer) {
    if (!timer) return;
    if (timer->s.event_id) cancel_event(timer->s.event_id);
    memset(&timer->s, 0, sizeof timer->s);
}

void timerStart(hw_timer_t* timer) {
    if (!timer || timer->s.running) return;
    timer->s.running = true;
    timer->s.base_time = now_ns();
    timer_schedule(timer);
}

void timerStop(hw_timer_t* timer) {
    if (!timer || !timer->s.running) return;
    timer->s.base_count = timer_count(timer->s);
    timer->s.running = false;
    timer_schedule(timer);
}

void timerRestart(hw_timer_t* timer) {
    if (!timer) return;
    timer->s.base_count = 0;
    timer->s.base_time = now_ns();
    timer_schedule(timer);
}

void timerWrite(hw_timer_t* timer, uint64_t val) {
    if (!timer) return;
    timer->s.base_count = val;
    timer->s.base_time = now_ns();
    timer_schedule(timer);
}

uint64_t timerRead(hw_timer_t* timer) { return timer ? timer_count(timer->s) : 0; }

uint64_t timerReadMicros(hw_timer_t* timer) {
    return timer && timer->s.freq ? (uint64_t)((double)timer_count(timer->s) * 1e6 / timer->s.freq) : 0;
}

uint64_t timerReadMilis(hw_timer_t* timer) {
    return timer && timer->s.freq ? (uint64_t)((double)timer_count(timer->s) * 1e3 / timer->s.freq) : 0;
}

double timerReadSeconds(hw_timer_t* timer) {
    return timer && timer->s.freq ? (double)timer_count(timer->s) / timer->s.freq : 0.0;
}

uint32_t timerGetFrequency(hw_timer_t* timer) { return timer ? timer->s.freq : 0; }

void timerAttachInterrupt(hw_timer_t* timer, void (*userFunc)(void), bool) {
    if (!timer) return;
    timer->s.fn0 = userFunc;
    timer->s.fn1 = nullptr;
}

void timerAttachInterruptArg(hw_timer_t* timer, void (*userFunc)(void*), void* arg) {
    if (!timer) return;
    timer->s.fn0 = nullptr;
    timer->s.fn1 = userFunc;
    timer->s.arg = arg;
}

void timerDetachInterrupt(hw_timer_t* timer) {
    if (!timer) return;
    timer->s.fn0 = nullptr;
    timer->s.fn1 = nullptr;
}

void timerAlarm(hw_timer_t* timer, uint64_t alarm_value, bool autoreload, uint64_t reload_count) {
    if (!timer) return;
    timer->s.alarm = alarm_value;
    timer->s.autoreload = autoreload;
    timer->s.reload_count = reload_count;
    timer->s.fired = 0;
    timer->s.alarm_enabled = true;
    timer_schedule(timer);
}

void timerAlarmWrite(hw_timer_t* timer, uint64_t alarm_value, bool autoreload) {
    if (!timer) return;
    timer->s.alarm = alarm_value;
    timer->s.autoreload = autoreload;
    timer->s.reload_count = 0;
    timer_schedule(timer);
}

void timerAlarmEnable(hw_timer_t* timer) {
    if (!timer) return;
    timer->s.alarm_enabled = true;
    timer->s.fired = 0;
    timer_schedule(timer);
}

void timerAlarmDisable(hw_timer_t* timer) {
    if (!timer) return;
    timer->s.alarm_enabled = false;
    timer_schedule(timer);
}

bool timerAlarmEnabled(hw_timer_t* timer) { return timer && timer->s.alarm_enabled; }

/* ======================================================================= math / helpers */
long random(long howbig) {
    charge(cost(kCostMisc));
    if (howbig <= 0) return 0;
    return (long)(((uint64_t)random32() * (uint64_t)howbig) >> 32);
}

long random(long howsmall, long howbig) {
    if (howsmall >= howbig) return howsmall;
    return random(howbig - howsmall) + howsmall;
}

long random(void) RW_NOTHROW { return (long)(random32() & 0x7FFFFFFFu); }

void randomSeed(unsigned long seed) {
    if (seed != 0) seed_random(seed);
}

long map(long x, long in_min, long in_max, long out_min, long out_max) {
    const long run = in_max - in_min;
    if (run == 0) {
        core_log(RW_LOG_ERROR, "WMath.cpp", 70, "map", "Invalid input range, min == max");
        return -1;
    }

    const long rise = out_max - out_min;
    const long delta = x - in_min;
    return (delta * rise) / run + out_min;
}

uint16_t makeWord(uint16_t w) { return w; }
uint16_t makeWord(uint8_t h, uint8_t l) { return (uint16_t)((h << 8) | l); }

void shiftOut(uint8_t dataPin, uint8_t clockPin, uint8_t bitOrder, uint8_t val) {
    for (uint8_t i = 0; i < 8; i++) {
        if (bitOrder == LSBFIRST) digitalWrite(dataPin, !!(val & (1 << i)));
        else digitalWrite(dataPin, !!(val & (1 << (7 - i))));
        digitalWrite(clockPin, HIGH);
        digitalWrite(clockPin, LOW);
    }
}

uint8_t shiftIn(uint8_t dataPin, uint8_t clockPin, uint8_t bitOrder) {
    uint8_t value = 0;
    for (uint8_t i = 0; i < 8; ++i) {
        digitalWrite(clockPin, HIGH);
        if (bitOrder == LSBFIRST) value |= (uint8_t)(digitalRead(dataPin) << i);
        else value |= (uint8_t)(digitalRead(dataPin) << (7 - i));
        digitalWrite(clockPin, LOW);
    }

    return value;
}

/* ======================================================================= ESP / esp_system / sleep */
EspClass ESP;

static const uint8_t kMac[6] = {0x24, 0x0A, 0xC4, 0x5A, 0x7E, 0x11};
static const uint32_t kHeapSize = 327680u;
static const uint32_t kHeapFreeAtBoot = 296000u;

uint32_t EspClass::getHeapSize() { return kHeapSize; }

uint32_t EspClass::getFreeHeap() {
    size_t used = heap_in_use() + task_stack_bytes();   // a task's stack comes out of the heap, as on the chip
    uint32_t free_heap = used >= kHeapFreeAtBoot ? 0u : kHeapFreeAtBoot - (uint32_t)used;
    if (free_heap < g_min_free_heap) g_min_free_heap = free_heap;
    return free_heap;
}

uint32_t EspClass::getMinFreeHeap() {
    getFreeHeap();
    return g_min_free_heap;
}

uint32_t EspClass::getMaxAllocHeap() {
    uint32_t f = getFreeHeap();
    return f < 110592u ? f : 110592u;
}

/* [wifimgr] the IDF heap's capability API over the same numbers (esp_heap_caps.h): the simulated heap is all internal */
extern "C" size_t heap_caps_get_free_size(uint32_t caps) { return (caps & MALLOC_CAP_SPIRAM) ? 0 : ESP.getFreeHeap(); }
extern "C" size_t heap_caps_get_total_size(uint32_t caps) { return (caps & MALLOC_CAP_SPIRAM) ? 0 : ESP.getHeapSize(); }
extern "C" size_t heap_caps_get_minimum_free_size(uint32_t caps) { return (caps & MALLOC_CAP_SPIRAM) ? 0 : ESP.getMinFreeHeap(); }
extern "C" size_t heap_caps_get_largest_free_block(uint32_t caps) { return (caps & MALLOC_CAP_SPIRAM) ? 0 : ESP.getMaxAllocHeap(); }
extern "C" void heap_caps_get_info(multi_heap_info_t* info, uint32_t caps) {
    if (!info) return;
    memset(info, 0, sizeof *info);
    if (caps & MALLOC_CAP_SPIRAM) return;
    info->total_free_bytes = ESP.getFreeHeap();
    info->total_allocated_bytes = ESP.getHeapSize() - info->total_free_bytes;
    info->largest_free_block = ESP.getMaxAllocHeap();
    info->minimum_free_bytes = ESP.getMinFreeHeap();
    info->allocated_blocks = heap_in_use() > 0 ? 1 : 0;
    info->free_blocks = 1;
    info->total_blocks = info->allocated_blocks + info->free_blocks;
}
extern "C" void* heap_caps_malloc(size_t size, uint32_t) { return malloc(size); }
extern "C" void* heap_caps_calloc(size_t n, size_t size, uint32_t) { return calloc(n, size); }
extern "C" void* heap_caps_realloc(void* ptr, size_t size, uint32_t) { return realloc(ptr, size); }
extern "C" void heap_caps_free(void* ptr) { free(ptr); }

uint32_t EspClass::getCycleCount() { return (uint32_t)(uptime_ns() * g_cpu_mhz / 1000ull); }

uint64_t EspClass::getEfuseMac() {
    uint64_t v = 0;
    for (int i = 5; i >= 0; i--) v = (v << 8) | kMac[i];
    return v;
}

void EspClass::restart() { esp_restart(); }

void EspClass::deepSleep(uint64_t time_us) { esp_deep_sleep(time_us); }

extern "C" uint32_t esp_random(void) {
    charge(cost(kCostMisc));
    return random32();
}

extern "C" void esp_fill_random(void* buf, size_t len) {
    uint8_t* b = static_cast<uint8_t*>(buf);
    for (size_t i = 0; i < len; i++) b[i] = (uint8_t)random32();
}

namespace rw {
void system_restart(int reset_reason) {
    rtc_save();
    if (has_api && api.system_event) {
        ApiScope s;
        api.system_event(api.user, RW_EVENT_RESTART, reset_reason);
    }

    block_forever();
}
}  // namespace rw

extern "C" void esp_restart(void) {
    rw::log(RW_LOG_INFO, "esp_restart() requested by the sketch");
    rw::rtc_save();
    if (has_api && api.system_event) {
        ApiScope s;
        api.system_event(api.user, RW_EVENT_RESTART, 0);
    }

    block_forever();
}

extern "C" esp_reset_reason_t esp_reset_reason(void) { return (esp_reset_reason_t)config.reset_reason; }

extern "C" uint32_t esp_get_free_heap_size(void) { return ESP.getFreeHeap(); }
extern "C" uint32_t esp_get_minimum_free_heap_size(void) { return ESP.getMinFreeHeap(); }

extern "C" esp_err_t esp_efuse_mac_get_default(uint8_t* mac) {
    if (!mac) return ESP_ERR_INVALID_ARG;
    memcpy(mac, kMac, 6);
    return ESP_OK;
}

extern "C" esp_err_t esp_read_mac(uint8_t* mac, esp_mac_type_t type) {
    if (!mac) return ESP_ERR_INVALID_ARG;
    memcpy(mac, kMac, 6);
    mac[5] = (uint8_t)(mac[5] + (int)type);
    return ESP_OK;
}

extern "C" const char* esp_get_idf_version(void) { return "v5.5.6-robotwin-sim"; }

extern "C" const char* esp_err_to_name(esp_err_t code) {
    switch (code) {
    case ESP_OK: return "ESP_OK";
    case ESP_FAIL: return "ESP_FAIL";
    case ESP_ERR_INVALID_ARG: return "ESP_ERR_INVALID_ARG";
    case ESP_ERR_INVALID_STATE: return "ESP_ERR_INVALID_STATE";
    case ESP_ERR_TIMEOUT: return "ESP_ERR_TIMEOUT";
    case ESP_ERR_NO_MEM: return "ESP_ERR_NO_MEM";
    case ESP_ERR_INVALID_SIZE: return "ESP_ERR_INVALID_SIZE";
    case ESP_ERR_NOT_FOUND: return "ESP_ERR_NOT_FOUND";
    case ESP_ERR_NOT_SUPPORTED: return "ESP_ERR_NOT_SUPPORTED";
    default: return "UNKNOWN ERROR";
    }
}

static const char* base_name(const char* path) {
    const char* name = path;
    for (const char* p = path; *p; p++)
        if (*p == '/' || *p == '\\') name = p + 1;
    return name;
}

extern "C" void rw_esp_error_check_report(esp_err_t rc, const char* file, int line, const char* function, const char* expression) {
    rw::log(RW_LOG_ERROR, "ESP_ERROR_CHECK_WITHOUT_ABORT failed: esp_err_t 0x%x (%s) at 0x400d2b6e\r\nfile: \"%s\" line %d\r\nfunc: %s\r\nexpression: %s",
            rc, esp_err_to_name(rc), base_name(file), line, function, expression);
}

extern "C" void rw_esp_error_check_failed(esp_err_t rc, const char* file, int line, const char* function, const char* expression) {
    rw::log(RW_LOG_ERROR, "ESP_ERROR_CHECK failed: esp_err_t 0x%x (%s) at 0x400d2b6e\r\nfile: \"%s\" line %d\r\nfunc: %s\r\nexpression: %s\r\n\r\n"
            "abort() was called at PC 0x4008a5c3 on core 1\r\n\r\nBacktrace: 0x40083b4d:0x3ffb21f0 0x4008a5c1:0x3ffb2210 0x400d2b71:0x3ffb2290\r\n\r\nRebooting...",
            rc, esp_err_to_name(rc), base_name(file), line, function, expression);
    rw::system_restart(ESP_RST_PANIC);
}

extern "C" void rw_assert_failed(const char* file, int line, const char* function, const char* expression) {
    rw::log(RW_LOG_ERROR, "\r\nassert failed: %s %s:%d (%s)\r\n\r\n\r\nBacktrace: 0x40083b4d:0x3ffb21f0 0x4008a5c1:0x3ffb2210 0x400d2b71:0x3ffb2290\r\n\r\nRebooting...",
            function, base_name(file), line, expression);
    rw::system_restart(ESP_RST_PANIC);
}

extern "C" esp_err_t esp_sleep_enable_timer_wakeup(uint64_t time_in_us) {
    g_sleep_timer = true;
    g_sleep_timer_us = time_in_us;
    return ESP_OK;
}

/* [uyku-uyandirma] EXT1's pads, and whether the touch pads in use wake the chip (each under its own threshold). */
static uint64_t g_ext1_pads = 0;
static int g_ext1_high = 0;
static bool g_touch_wake_on = false;
static uint64_t g_light_ext1 = 0;   /* what the last light sleep's EXT1 or touch pads saw */
static int g_light_touch = 0;

/* The pads the RTC controller sees: only these wake the chip from deep sleep. */
static bool rtc_pin(int p) { return p == 0 || p == 2 || p == 4 || (p >= 12 && p <= 15) || (p >= 25 && p <= 27) || (p >= 32 && p <= 39); }

extern "C" esp_err_t esp_sleep_enable_ext1_wakeup_io(uint64_t io_mask, esp_sleep_ext1_wakeup_mode_t level_mode) {
    if (level_mode > ESP_EXT1_WAKEUP_ANY_HIGH) return ESP_ERR_INVALID_ARG;
    for (int p = 0; p < 64; p++)
        if ((io_mask >> p & 1) && !rtc_pin(p)) {
            core_log(RW_LOG_ERROR, "sleep_modes.c", 1900, "esp_sleep_enable_ext1_wakeup_io", "Not an RTC IO: GPIO%d", p);
            return ESP_ERR_INVALID_ARG;
        }
    g_ext1_pads |= io_mask;
    g_ext1_high = level_mode;
    return ESP_OK;
}

extern "C" esp_err_t esp_sleep_disable_ext1_wakeup_io(uint64_t io_mask) {
    g_ext1_pads = io_mask ? g_ext1_pads & ~io_mask : 0;
    return ESP_OK;
}

extern "C" esp_err_t esp_sleep_enable_ext1_wakeup(uint64_t io_mask, esp_sleep_ext1_wakeup_mode_t level_mode) {
    if (io_mask == 0 && level_mode > ESP_EXT1_WAKEUP_ANY_HIGH) return ESP_ERR_INVALID_ARG;
    esp_sleep_disable_ext1_wakeup_io(0);   // this call sets them all anew
    return esp_sleep_enable_ext1_wakeup_io(io_mask, level_mode);
}

extern "C" esp_err_t esp_sleep_enable_touchpad_wakeup(void) {
    if (g_ext0_gpio >= 0) {
        core_log(RW_LOG_ERROR, "sleep_modes.c", 1750, "esp_sleep_enable_touchpad_wakeup", "Conflicting wake-up trigger: ext0");
        return ESP_ERR_INVALID_STATE;
    }

    g_touch_wake_on = true;
    return ESP_OK;
}

void touchSleepWakeUpEnable(uint8_t pin, touch_value_t threshold) {
    const int channel = touch_channel(pin);
    (void)threshold;   // the ESP32's core leaves it unused: the pad's own threshold (touchAttachInterrupt's, or a share under the untouched value) decides
    if (channel < 0) return;
    touch_ready(channel, pin);
    esp_sleep_enable_touchpad_wakeup();
}

static void sleep_wake_reset() {
    g_ext1_pads = g_light_ext1 = 0;
    g_ext1_high = g_light_touch = 0;
    g_touch_wake_on = false;
}

static int touch_wake_seen() {
    int seen = 0;
    for (int t = 0; g_touch_wake_on && t < 10; t++)
        if (g_touch[t].ready && touch_value(g_touch[t].pin) < (int)g_touch[t].threshold) seen |= 1 << t;
    return seen;
}

/* What woke it: the last light sleep's own look, else what the host saw as it started the chip again. */
static void woken_by(uint64_t* pads, int* touch) {
    *pads = g_light_ext1;
    *touch = g_light_touch;
    if (g_light_wake_cause) return;
    uint8_t out[12];
    if (rw::radio(RW_RADIO_WOKEN_BY, nullptr, 0, out, sizeof out) < 12) return;
    int32_t t;
    memcpy(pads, out, 8);
    memcpy(&t, out + 8, 4);
    *touch = t;
}

extern "C" uint64_t esp_sleep_get_ext1_wakeup_status(void) {
    uint64_t pads;
    int touch;
    if (esp_sleep_get_wakeup_cause() != ESP_SLEEP_WAKEUP_EXT1) return 0;
    woken_by(&pads, &touch);
    return pads;
}

extern "C" int esp_sleep_get_touchpad_wakeup_status(void) {
    uint64_t pads;
    int touch;
    if (esp_sleep_get_wakeup_cause() != ESP_SLEEP_WAKEUP_TOUCHPAD) return -1;
    woken_by(&pads, &touch);
    return touch;   // the chip's build gives the pads' bits (T0 is 1, T9 512), not the pad's number its header speaks of
}

extern "C" esp_err_t esp_sleep_enable_ext0_wakeup(gpio_num_t gpio_num, int level) {
    if (!rtc_pin(gpio_num) || level < 0 || level > 1) return ESP_ERR_INVALID_ARG;
    if (g_touch_wake_on) {
        core_log(RW_LOG_ERROR, "sleep_modes.c", 1830, "esp_sleep_enable_ext0_wakeup", "Conflicting wake-up triggers: touch / ULP");
        return ESP_ERR_INVALID_STATE;
    }

    g_ext0_gpio = gpio_num;
    g_ext0_level = level ? 1 : 0;
    return ESP_OK;
}

extern "C" esp_err_t esp_sleep_disable_wakeup_source(esp_sleep_source_t source) {
    if (source == ESP_SLEEP_WAKEUP_TIMER || source == ESP_SLEEP_WAKEUP_ALL) g_sleep_timer = false;
    if (source == ESP_SLEEP_WAKEUP_EXT0 || source == ESP_SLEEP_WAKEUP_ALL) g_ext0_gpio = -1;
    if (source == ESP_SLEEP_WAKEUP_EXT1 || source == ESP_SLEEP_WAKEUP_ALL) g_ext1_pads = 0;
    if (source == ESP_SLEEP_WAKEUP_TOUCHPAD || source == ESP_SLEEP_WAKEUP_ALL) g_touch_wake_on = false;
    if (source == ESP_SLEEP_WAKEUP_GPIO || source == ESP_SLEEP_WAKEUP_ALL) g_gpio_wake_on = false;
    return ESP_OK;
}

extern "C" esp_err_t esp_sleep_enable_gpio_wakeup(void) {
    g_gpio_wake_on = true;
    return ESP_OK;
}

extern "C" esp_err_t gpio_wakeup_enable(gpio_num_t gpio_num, gpio_int_type_t intr_type) {
    if (!valid_pin(gpio_num)) return ESP_ERR_INVALID_ARG;
    if (intr_type != GPIO_INTR_LOW_LEVEL && intr_type != GPIO_INTR_HIGH_LEVEL) {
        core_log(RW_LOG_ERROR, "gpio.c", 620, "gpio_wakeup_enable", "GPIO wakeup only supports level mode, but edge mode set. gpio_num:%u", (unsigned)gpio_num);
        return ESP_ERR_INVALID_ARG;
    }

    g_gpio_wake[gpio_num] = (uint8_t)intr_type;
    return ESP_OK;
}

extern "C" esp_err_t gpio_wakeup_disable(gpio_num_t gpio_num) {
    if (!valid_pin(gpio_num)) return ESP_ERR_INVALID_ARG;
    g_gpio_wake[gpio_num] = 0;
    return ESP_OK;
}

extern "C" void esp_deep_sleep_start(void) {
    rw::rtc_save();
    if (g_ext1_pads || g_touch_wake_on) {
        uint8_t in[52];
        const int32_t high = g_ext1_high;
        memcpy(in, &g_ext1_pads, 8);
        memcpy(in + 8, &high, 4);
        for (int t = 0; t < 10; t++) {
            const int32_t below = g_touch_wake_on && g_touch[t].ready ? (int32_t)g_touch[t].threshold : 0;
            memcpy(in + 12 + 4 * t, &below, 4);
        }

        rw::radio(RW_RADIO_SLEEP_WAKE, in, sizeof in, nullptr, 0);
    }

    if (has_api && api.system_event) {
        ApiScope s;
        if (g_ext0_gpio >= 0) api.system_event(api.user, RW_EVENT_EXT0_WAKEUP, g_ext0_gpio | (g_ext0_level << 8));
        api.system_event(api.user, RW_EVENT_DEEP_SLEEP, g_sleep_timer ? (int64_t)g_sleep_timer_us : -1);
    }

    block_forever();
}

extern "C" void esp_deep_sleep(uint64_t time_in_us) {
    esp_sleep_enable_timer_wakeup(time_in_us);
    esp_deep_sleep_start();
}

/* The light-sleep wake level a source sees now, or 0: EXT0's pad at its level, a GPIO at its wake level. */
static int light_sleep_level_cause() {
    if (g_ext0_gpio >= 0 && hal_pin_level(g_ext0_gpio) == g_ext0_level) return ESP_SLEEP_WAKEUP_EXT0;
    g_light_ext1 = 0;
    for (int p = 0; p < 40; p++)
        if ((g_ext1_pads >> p & 1) && hal_pin_level(p) == g_ext1_high) g_light_ext1 |= 1ull << p;
    if (g_ext1_pads && (g_ext1_high ? g_light_ext1 != 0 : g_light_ext1 == g_ext1_pads)) return ESP_SLEEP_WAKEUP_EXT1;
    g_light_touch = touch_wake_seen();
    if (g_light_touch) return ESP_SLEEP_WAKEUP_TOUCHPAD;
    if (g_gpio_wake_on)
        for (int p = 0; p < RW_MAX_PINS; p++) {
            if (!g_gpio_wake[p]) continue;
            int level = hal_pin_level(p);
            if (level < 0) continue;
            if ((g_gpio_wake[p] == GPIO_INTR_LOW_LEVEL && level == 0) || (g_gpio_wake[p] == GPIO_INTR_HIGH_LEVEL && level == 1)) return ESP_SLEEP_WAKEUP_GPIO;
        }
    return 0;
}

/*
 * Light sleep: the sketch's tasks stop and the chip draws its sleep current (the host is told) until the first enabled
 * source fires: the timer, EXT0's pad at its level, or a GPIO at its wake level (pin levels as the circuit delivers them,
 * slice by slice). millis() goes on by the time slept, and esp_sleep_get_wakeup_cause reports the source.
 */
extern "C" esp_err_t esp_light_sleep_start(void) {
    charge(cost(kCostTime));
    bool any = g_sleep_timer || g_ext0_gpio >= 0 || g_ext1_pads || g_touch_wake_on || g_gpio_wake_on;
    if (!any) {
        log_once(0x500, RW_LOG_WARN, "W (%lu) sleep: light sleep without a wake-up source returns immediately in the simulation", now_ms());
        return ESP_OK;
    }

    uint64_t deadline = g_sleep_timer ? now_ns() + g_sleep_timer_us * 1000ull : kForever;
    if (has_api && api.system_event) {
        ApiScope s;
        api.system_event(api.user, RW_EVENT_LIGHT_SLEEP, 1);
    }

    // The pins' levels as the circuit has them after what the sketch just set (a pull-up it turned on reaches the pin at
    // once on the chip; here the host delivers it with the next slice), then the wake sources.
    wait_slice(deadline);
    int cause = 0;
    for (;;) {
        cause = light_sleep_level_cause();
        if (cause) break;
        if (now_ns() >= deadline) {
            cause = ESP_SLEEP_WAKEUP_TIMER;
            break;
        }

        wait_slice(deadline);   // until the host's next slice brings fresh pin levels, or the timer
    }

    if (has_api && api.system_event) {
        ApiScope s;
        api.system_event(api.user, RW_EVENT_LIGHT_SLEEP, 0);
    }

    g_light_wake_cause = cause;
    return ESP_OK;
}

extern "C" esp_sleep_wakeup_cause_t esp_sleep_get_wakeup_cause(void) {
    return (esp_sleep_wakeup_cause_t)(g_light_wake_cause ? g_light_wake_cause : config.wakeup_cause);
}

/* ======================================================================= sketch logging */
extern "C" void rw_sketch_log(int level, const char* format, ...) {
    char msg[384];
    va_list ap;
    va_start(ap, format);
    vsnprintf(msg, sizeof msg, format, ap);
    va_end(ap);
    rw::log(level, "[%6lu][%c][sketch] %s", now_ms(), level == RW_LOG_ERROR ? 'E' : 'W', msg);
}

extern "C" void rw_sketch_log_tag(int level, const char* tag, const char* format, ...) {
    char msg[384];
    va_list ap;
    va_start(ap, format);
    vsnprintf(msg, sizeof msg, format, ap);
    va_end(ap);
    rw::log(level, "%c (%lu) %s: %s", level == RW_LOG_ERROR ? 'E' : 'W', now_ms(), tag ? tag : "", msg);
}
