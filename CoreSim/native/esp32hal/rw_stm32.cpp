/* [stm32] STM32duino's HardwareTimer on simulated time: the counter runs at 72 MHz / PSC and overflows every ARR + 1 ticks;
   the update interrupt (and each channel's compare interrupt) runs on the ISR task at its time; a channel in a PWM mode
   drives its pin at 72 MHz / (PSC · (ARR + 1)) with CCR / (ARR + 1) on. */
#ifdef ROBOTWIN_STM32
#include "Arduino.h"
#include "rw_internal.h"
#include "HardwareTimer.h"

#include "rw_stm32_board.h"

/* digitalPinIsValid / analogInputToDigitalPin (Arduino.h): the variant's pin, or -1 */
int rw_stm32_pin_index(int p) { return rw_stm32_digital(p); }
int rw_stm32_analog_index(int p) { return rw_stm32_analog(p); }

namespace {
const double kClock = (double)RW_STM32_TIMER_CLOCK;   // 72 MHz on the F103C8, 84 MHz on the F401RE

void overflow_event(void* arg) { static_cast<HardwareTimer*>(arg)->rwOverflow(); }

struct CompareCall {
    HardwareTimer* timer;
    callback_function_t fn;
};

void compare_event(void* arg) {
    auto* c = static_cast<CompareCall*>(arg);
    if (c->fn) c->fn();
    delete c;
}
}  // namespace

HardwareTimer::HardwareTimer(TIM_TypeDef* instance)
    : _instance(instance), _psc(1), _arr(0xFFFF), _running(false), _start_ns(0), _event(0) {
    for (int i = 0; i < 4; i++) {
        _mode[i] = TIMER_DISABLED;
        _pin[i] = 0xFFFFFFFFu;
        _ccr[i] = 0;
    }
}

HardwareTimer::HardwareTimer() : HardwareTimer(nullptr) {}

HardwareTimer::~HardwareTimer() {
    if (_event) rw::cancel_event(_event);
}

double HardwareTimer::tick_ns() const { return 1e9 * (double)_psc / kClock; }

void HardwareTimer::pause() {
    rw::charge(rw::cost(200.0));
    if (_event) rw::cancel_event(_event);
    _event = 0;
    _running = false;
    apply_outputs();
}

void HardwareTimer::pauseChannel(uint32_t channel) {
    if (channel >= 1 && channel <= 4 && _pin[channel - 1] != 0xFFFFFFFFu) rw::hal_pwm_out((int)_pin[channel - 1], 0.0, -1.0);
}

void HardwareTimer::resume() {
    rw::charge(rw::cost(200.0));
    if (_running) return;
    _running = true;
    _start_ns = rw::now_ns();
    _event = rw::schedule_event(_start_ns + (uint64_t)(tick_ns() * ((double)_arr + 1.0) + 0.5), overflow_event, this);
    apply_outputs();
}

void HardwareTimer::resumeChannel(uint32_t) { apply_outputs(); }

void HardwareTimer::rwOverflow() {
    _event = 0;
    if (!_running) return;
    uint64_t period = (uint64_t)(tick_ns() * ((double)_arr + 1.0) + 0.5);
    _start_ns += period;   /* the counter wraps on its own clock: no drift from when the handler runs */
    _event = rw::schedule_event(_start_ns + period, overflow_event, this);
    for (int i = 0; i < 4; i++) {
        if (!_compare[i] || _ccr[i] > _arr) continue;
        rw::schedule_event(_start_ns + (uint64_t)(tick_ns() * _ccr[i] + 0.5), compare_event, new CompareCall{this, _compare[i]});
    }

    if (_update) _update();
}

void HardwareTimer::setPrescaleFactor(uint32_t prescaler) {
    _psc = prescaler < 1 ? 1 : prescaler > 65536 ? 65536 : prescaler;
    apply_outputs();
}

uint32_t HardwareTimer::getPrescaleFactor() { return _psc; }

void HardwareTimer::setOverflow(uint32_t val, TimerFormat_t format) {
    // STM32duino's: in µs or Hz the prescaler is the smallest that fits the period in 16 bits
    double cycles;
    switch (format) {
    case MICROSEC_FORMAT: cycles = (double)val * (kClock / 1e6); break;
    case HERTZ_FORMAT: cycles = val ? kClock / val : 0; break;
    default:
        _arr = val ? val - 1 : 0;
        apply_outputs();
        return;
    }

    uint32_t c = (uint32_t)cycles;
    _psc = c / 0x10000u + 1u;
    uint32_t arr = c / _psc;
    _arr = arr ? arr - 1 : 0;
    apply_outputs();
}

uint32_t HardwareTimer::getOverflow(TimerFormat_t format) {
    double ticks = (double)_arr + 1.0;
    switch (format) {
    case MICROSEC_FORMAT: return (uint32_t)(ticks * _psc * 1e6 / kClock + 0.5);
    case HERTZ_FORMAT: return (uint32_t)(kClock / (ticks * _psc) + 0.5);
    default: return (uint32_t)ticks;
    }
}

void HardwareTimer::setCount(uint32_t val, TimerFormat_t format) {
    double ticks = format == MICROSEC_FORMAT ? val * kClock / 1e6 / _psc : (double)val;
    _start_ns = rw::now_ns() - (uint64_t)(ticks * tick_ns());
}

uint32_t HardwareTimer::getCount(TimerFormat_t format) {
    rw::charge(rw::cost(50.0));
    if (!_running) return 0;
    double ticks = (double)(rw::now_ns() - _start_ns) / tick_ns();
    uint32_t n = (uint32_t)ticks % (_arr + 1u);
    return format == MICROSEC_FORMAT ? (uint32_t)(n * tick_ns() / 1000.0) : n;
}

void HardwareTimer::setMode(uint32_t channel, TimerModes_t mode, uint32_t pin) {
    if (channel < 1 || channel > 4) return;
    _mode[channel - 1] = mode;
    if (pin != 0xFFFFFFFFu) _pin[channel - 1] = pin;
    apply_outputs();
}

void HardwareTimer::setCaptureCompare(uint32_t channel, uint32_t compare, TimerCompareFormat_t format) {
    if (channel < 1 || channel > 4) return;
    double top = (double)_arr + 1.0, ccr;
    switch (format) {
    case MICROSEC_COMPARE_FORMAT: ccr = compare * kClock / 1e6 / _psc; break;
    case HERTZ_COMPARE_FORMAT: ccr = compare ? kClock / compare / _psc : 0; break;
    case PERCENT_COMPARE_FORMAT: ccr = top * compare / 100.0; break;
    case TICK_COMPARE_FORMAT: ccr = compare; break;
    default: ccr = top * compare / (double)((1u << (int)format) - 1u); break;   /* RESOLUTION_nB: a value of n bits */
    }
    _ccr[channel - 1] = (uint32_t)ccr;
    apply_outputs();
}

uint32_t HardwareTimer::getCaptureCompare(uint32_t channel, TimerCompareFormat_t format) {
    if (channel < 1 || channel > 4) return 0;
    double ccr = _ccr[channel - 1], top = (double)_arr + 1.0;
    switch (format) {
    case PERCENT_COMPARE_FORMAT: return (uint32_t)(ccr * 100.0 / top + 0.5);
    case MICROSEC_COMPARE_FORMAT: return (uint32_t)(ccr * _psc * 1e6 / kClock + 0.5);
    default: return (uint32_t)ccr;
    }
}

void HardwareTimer::setPWM(uint32_t channel, uint32_t pin, uint32_t frequency, uint32_t dutycycle, callback_function_t PeriodCallback,
                           callback_function_t CompareCallback) {
    setMode(channel, TIMER_OUTPUT_COMPARE_PWM1, pin);
    setOverflow(frequency, HERTZ_FORMAT);
    setCaptureCompare(channel, dutycycle, PERCENT_COMPARE_FORMAT);
    if (PeriodCallback) attachInterrupt(PeriodCallback);
    if (CompareCallback) attachInterrupt(channel, CompareCallback);
    resume();
}

void HardwareTimer::attachInterrupt(callback_function_t callback) { _update = callback; }
void HardwareTimer::detachInterrupt() { _update = nullptr; }

void HardwareTimer::attachInterrupt(uint32_t channel, callback_function_t callback) {
    if (channel >= 1 && channel <= 4) _compare[channel - 1] = callback;
}

void HardwareTimer::detachInterrupt(uint32_t channel) {
    if (channel >= 1 && channel <= 4) _compare[channel - 1] = nullptr;
}

void HardwareTimer::refresh() {
    if (!_running) return;
    if (_event) rw::cancel_event(_event);
    _start_ns = rw::now_ns();
    _event = rw::schedule_event(_start_ns + (uint64_t)(tick_ns() * ((double)_arr + 1.0) + 0.5), overflow_event, this);
}

/* the channels' outputs on their pins: a PWM at the timer's rate with CCR / (ARR + 1) on (PWM2 the other way), a toggle at
   half the rate */
void HardwareTimer::apply_outputs() {
    double top = (double)_arr + 1.0, rate = kClock / ((double)_psc * top);
    for (int i = 0; i < 4; i++) {
        if (_pin[i] == 0xFFFFFFFFu) continue;
        int pin = (int)_pin[i];
        TimerModes_t m = _mode[i];
        if (!_running || m == TIMER_DISABLED || m == TIMER_OUTPUT_COMPARE) continue;
        double duty = _ccr[i] / top;
        if (duty > 1.0) duty = 1.0;
        if (m == TIMER_OUTPUT_COMPARE_PWM1) rw::hal_pwm_out(pin, rate, duty);
        else if (m == TIMER_OUTPUT_COMPARE_PWM2) rw::hal_pwm_out(pin, rate, 1.0 - duty);
        else if (m == TIMER_OUTPUT_COMPARE_TOGGLE) rw::hal_pwm_out(pin, rate / 2.0, 0.5);
        else if (m == TIMER_OUTPUT_COMPARE_FORCED_ACTIVE || m == TIMER_OUTPUT_COMPARE_ACTIVE) rw::hal_pwm_out(pin, rate, 1.0);
        else if (m == TIMER_OUTPUT_COMPARE_FORCED_INACTIVE || m == TIMER_OUTPUT_COMPARE_INACTIVE) rw::hal_pwm_out(pin, rate, 0.0);
    }
}
#endif
