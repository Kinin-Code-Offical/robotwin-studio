/*
 * [ledc-surucu] The IDF's LED PWM driver (driver/ledc.h). Channel n of the high-speed mode is the core's channel n, of the low-speed mode
 * n + 8; a timer's frequency and resolution are those of every channel bound to it. ledc_set_duty() only writes the duty down,
 * ledc_update_duty() puts it out at the next period, a fade takes the channel until it ends, as in the IDF.
 */
#include "Arduino.h"
#include "driver/ledc.h"
#include "rw_internal.h"

#if !defined(ROBOTWIN_RP2040) && !defined(ROBOTWIN_STM32)
/* rw_hal.cpp */
bool rw_ledc_channel(int c, double freq, uint8_t res, uint32_t duty);
bool rw_ledc_pin(int c, int gpio, bool invert);
void rw_ledc_idle(int c, int level);
bool rw_ledc_fading(int c);
void rw_ledc_wait(int c);
uint32_t rw_ledc_duty(int c);
void rw_ledc_fade(int c, uint32_t target, uint32_t scale, uint32_t cycle, voidFuncPtr fn0, voidFuncPtrArg fn1, void* arg);
void rw_ledc_fade_time(int c, uint32_t target, int max_ms, voidFuncPtr fn0, voidFuncPtrArg fn1, void* arg);

namespace {
struct Timer {
    uint32_t freq;
    uint8_t res;
};
struct Driven {
    bool on, fade_by_time;
    int timer;
    uint32_t duty, target, scale, cycle;
    int time_ms;
    ledc_cb_t done;
    void* arg;
};
Timer g_timer[2][4];
Driven g_driven[16];
bool g_fades = false;

int index_of(ledc_mode_t mode, ledc_channel_t channel) { return (int)mode < 2 && (int)channel < 8 ? (int)mode * 8 + (int)channel : -1; }

esp_err_t refuse(const char* function, const char* why) {
    rw::log(RW_LOG_ERROR, "E (%lu) ledc: %s: %s", (unsigned long)millis(), function, why);
    return ESP_ERR_INVALID_ARG;
}

bool achievable(uint32_t freq, uint8_t res) { return freq > 0 && res >= 1 && res <= 20 && (double)freq * (double)(1ull << res) <= 80e6; }

void fade_done(void* arg) {
    const int c = (int)(intptr_t)arg;
    Driven& d = g_driven[c];
    d.duty = d.target;
    if (!d.done) return;
    ledc_cb_param_t p = {LEDC_FADE_END_EVT, (uint32_t)(c / 8), (uint32_t)(c % 8), rw_ledc_duty(c)};
    d.done(&p, d.arg);
}
}  // namespace

extern "C" esp_err_t ledc_timer_config(const ledc_timer_config_t* t) {
    if (!t || (int)t->speed_mode > 1 || (int)t->timer_num > 3) return refuse("ledc_timer_config", "invalid argument");
    rw::charge(rw::cost(20000.0));
    if (t->deconfigure) {
        g_timer[t->speed_mode][t->timer_num] = Timer{};
        return ESP_OK;
    }

    if (!achievable(t->freq_hz, (uint8_t)t->duty_resolution)) {
        rw::log(RW_LOG_ERROR, "E (%lu) ledc: requested frequency %lu and duty resolution %d can not be achieved, try reducing freq_hz or duty_resolution",
                (unsigned long)millis(), (unsigned long)t->freq_hz, (int)t->duty_resolution);
        return ESP_FAIL;
    }

    g_timer[t->speed_mode][t->timer_num] = Timer{t->freq_hz, (uint8_t)t->duty_resolution};
    for (int c = (int)t->speed_mode * 8; c < (int)t->speed_mode * 8 + 8; c++)
        if (g_driven[c].on && g_driven[c].timer == (int)t->timer_num) rw_ledc_channel(c, t->freq_hz, (uint8_t)t->duty_resolution, rw_ledc_duty(c));
    return ESP_OK;
}

extern "C" esp_err_t ledc_channel_config(const ledc_channel_config_t* k) {
    const int c = k ? index_of(k->speed_mode, k->channel) : -1;
    if (c < 0 || (int)k->timer_sel > 3) return refuse("ledc_channel_config", "invalid argument");
    if (k->gpio_num < 0 || k->gpio_num > 33) return refuse("ledc_channel_config", "gpio_num argument is invalid");
    rw::charge(rw::cost(20000.0));
    const Timer& t = g_timer[k->speed_mode][k->timer_sel];
    Driven& d = g_driven[c];
    d.on = true;
    d.timer = (int)k->timer_sel;
    d.duty = k->duty;
    // a channel on a timer not set up yet has no clock: it stands at its low level until ledc_timer_config()
    rw_ledc_channel(c, t.freq ? t.freq : 5000, t.freq ? t.res : 13, t.freq ? k->duty : 0);
    return rw_ledc_pin(c, k->gpio_num, k->flags.output_invert != 0) ? ESP_OK : ESP_ERR_INVALID_ARG;
}

extern "C" uint32_t ledc_find_suitable_duty_resolution(uint32_t src_clk_freq, uint32_t timer_freq) {
    uint32_t res = 0;
    while (res < 20 && timer_freq > 0 && ((uint64_t)timer_freq << (res + 1)) <= src_clk_freq) res++;
    return res;
}

extern "C" esp_err_t ledc_set_pin(int gpio_num, ledc_mode_t mode, ledc_channel_t channel) {
    const int c = index_of(mode, channel);
    return c >= 0 && rw_ledc_pin(c, gpio_num, false) ? ESP_OK : ESP_ERR_INVALID_ARG;
}

extern "C" esp_err_t ledc_set_duty(ledc_mode_t mode, ledc_channel_t channel, uint32_t duty) {
    const int c = index_of(mode, channel);
    if (c < 0) return refuse("ledc_set_duty", "invalid argument");
    if (!g_driven[c].on) return ESP_ERR_INVALID_STATE;
    rw::charge(rw::cost(2000.0));
    rw_ledc_wait(c);   // the channel is a fade's until it ends
    g_driven[c].duty = duty;
    return ESP_OK;
}

extern "C" esp_err_t ledc_set_duty_with_hpoint(ledc_mode_t mode, ledc_channel_t channel, uint32_t duty, uint32_t) { return ledc_set_duty(mode, channel, duty); }

extern "C" esp_err_t ledc_update_duty(ledc_mode_t mode, ledc_channel_t channel) {
    const int c = index_of(mode, channel);
    if (c < 0) return refuse("ledc_update_duty", "invalid argument");
    Driven& d = g_driven[c];
    const Timer& t = g_timer[mode][d.timer];
    if (!d.on || !t.freq) return ESP_ERR_INVALID_STATE;
    rw::charge(rw::cost(2000.0));
    return rw_ledc_channel(c, t.freq, t.res, d.duty) ? ESP_OK : ESP_FAIL;
}

extern "C" esp_err_t ledc_set_duty_and_update(ledc_mode_t mode, ledc_channel_t channel, uint32_t duty, uint32_t) {
    const esp_err_t e = ledc_set_duty(mode, channel, duty);
    return e == ESP_OK ? ledc_update_duty(mode, channel) : e;
}

extern "C" uint32_t ledc_get_duty(ledc_mode_t mode, ledc_channel_t channel) {
    const int c = index_of(mode, channel);
    return c < 0 ? 0xFFFFFFFFu : rw_ledc_duty(c);
}

extern "C" esp_err_t ledc_set_freq(ledc_mode_t mode, ledc_timer_t timer, uint32_t freq_hz) {
    if ((int)mode > 1 || (int)timer > 3) return refuse("ledc_set_freq", "invalid argument");
    ledc_timer_config_t t = {mode, (ledc_timer_bit_t)g_timer[mode][timer].res, timer, freq_hz, LEDC_AUTO_CLK, false};
    return ledc_timer_config(&t);
}

extern "C" uint32_t ledc_get_freq(ledc_mode_t mode, ledc_timer_t timer) { return (int)mode < 2 && (int)timer < 4 ? g_timer[mode][timer].freq : 0; }

extern "C" esp_err_t ledc_stop(ledc_mode_t mode, ledc_channel_t channel, uint32_t idle_level) {
    const int c = index_of(mode, channel);
    if (c < 0) return refuse("ledc_stop", "invalid argument");
    if (!g_driven[c].on) return ESP_ERR_INVALID_STATE;
    rw_ledc_idle(c, idle_level ? 1 : 0);
    return ESP_OK;
}

extern "C" esp_err_t ledc_bind_channel_timer(ledc_mode_t mode, ledc_channel_t channel, ledc_timer_t timer) {
    const int c = index_of(mode, channel);
    if (c < 0 || (int)timer > 3) return refuse("ledc_bind_channel_timer", "invalid argument");
    g_driven[c].timer = (int)timer;
    const Timer& t = g_timer[mode][timer];
    if (g_driven[c].on && t.freq) rw_ledc_channel(c, t.freq, t.res, rw_ledc_duty(c));
    return ESP_OK;
}

extern "C" esp_err_t ledc_fade_func_install(int) {
    if (g_fades) return ESP_ERR_INVALID_STATE;
    g_fades = true;
    return ESP_OK;
}

extern "C" void ledc_fade_func_uninstall(void) { g_fades = false; }

extern "C" esp_err_t ledc_cb_register(ledc_mode_t mode, ledc_channel_t channel, ledc_cbs_t* cbs, void* user_arg) {
    const int c = index_of(mode, channel);
    if (c < 0) return refuse("ledc_cb_register", "invalid argument");
    if (!g_fades) return ESP_ERR_INVALID_STATE;
    g_driven[c].done = cbs ? cbs->fade_cb : nullptr;
    g_driven[c].arg = user_arg;
    return ESP_OK;
}

static esp_err_t fade_set(ledc_mode_t mode, ledc_channel_t channel, const char* function, int& c) {
    c = index_of(mode, channel);
    if (c < 0) return refuse(function, "invalid argument");
    if (!g_fades) {
        rw::log(RW_LOG_ERROR, "E (%lu) ledc: %s: Fade service not installed, call ledc_fade_func_install", (unsigned long)millis(), function);
        return ESP_ERR_INVALID_STATE;
    }

    rw_ledc_wait(c);
    return g_driven[c].on ? ESP_OK : ESP_ERR_INVALID_STATE;
}

extern "C" esp_err_t ledc_set_fade_with_time(ledc_mode_t mode, ledc_channel_t channel, uint32_t target_duty, int desired_fade_time_ms) {
    int c;
    const esp_err_t e = fade_set(mode, channel, "ledc_set_fade_with_time", c);
    if (e != ESP_OK) return e;
    g_driven[c].fade_by_time = true;
    g_driven[c].target = target_duty;
    g_driven[c].time_ms = desired_fade_time_ms;
    return ESP_OK;
}

extern "C" esp_err_t ledc_set_fade_with_step(ledc_mode_t mode, ledc_channel_t channel, uint32_t target_duty, uint32_t scale, uint32_t cycle_num) {
    int c;
    const esp_err_t e = fade_set(mode, channel, "ledc_set_fade_with_step", c);
    if (e != ESP_OK) return e;
    g_driven[c].fade_by_time = false;
    g_driven[c].target = target_duty;
    g_driven[c].scale = scale;
    g_driven[c].cycle = cycle_num;
    return ESP_OK;
}

extern "C" esp_err_t ledc_fade_start(ledc_mode_t mode, ledc_channel_t channel, ledc_fade_mode_t fade_mode) {
    int c;
    const esp_err_t e = fade_set(mode, channel, "ledc_fade_start", c);
    if (e != ESP_OK) return e;
    Driven& d = g_driven[c];
    rw::charge(rw::cost(4000.0));
    if (d.fade_by_time) rw_ledc_fade_time(c, d.target, d.time_ms, nullptr, fade_done, (void*)(intptr_t)c);
    else rw_ledc_fade(c, d.target, d.scale, d.cycle, nullptr, fade_done, (void*)(intptr_t)c);
    if (fade_mode == LEDC_FADE_WAIT_DONE) rw_ledc_wait(c);
    return ESP_OK;
}

extern "C" esp_err_t ledc_set_fade_time_and_start(ledc_mode_t mode, ledc_channel_t channel, uint32_t target_duty, uint32_t desired_fade_time_ms, ledc_fade_mode_t fade_mode) {
    const esp_err_t e = ledc_set_fade_with_time(mode, channel, target_duty, (int)desired_fade_time_ms);
    return e == ESP_OK ? ledc_fade_start(mode, channel, fade_mode) : e;
}

extern "C" esp_err_t ledc_set_fade_step_and_start(ledc_mode_t mode, ledc_channel_t channel, uint32_t target_duty, uint32_t scale, uint32_t cycle_num, ledc_fade_mode_t fade_mode) {
    const esp_err_t e = ledc_set_fade_with_step(mode, channel, target_duty, scale, cycle_num);
    return e == ESP_OK ? ledc_fade_start(mode, channel, fade_mode) : e;
}
#endif
