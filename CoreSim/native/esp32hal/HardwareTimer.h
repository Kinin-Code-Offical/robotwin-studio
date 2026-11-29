/* [stm32] STM32duino's HardwareTimer on RobotWin's STM32 model (rw_stm32.cpp): a general-purpose timer counting the timer
   clock through its prescaler up to its overflow (ARR), its update interrupt on time, and its channels' PWM on their
   pins. On the F103C8 TIM1 (APB2) and TIM2-TIM4 (APB1 ×2) all count 72 MHz; on the F401RE TIM1, TIM9-TIM11 (APB2) and
   TIM2-TIM5 (APB1 ×2) all count 84 MHz. */
#ifndef RW_HARDWARE_TIMER_H
#define RW_HARDWARE_TIMER_H
#ifdef __cplusplus
#include <stdint.h>
#include <functional>

typedef std::function<void(void)> callback_function_t;

#if defined(ROBOTWIN_NUCLEO_F401RE)
#define TIM1 ((void*)(uintptr_t)0x40010000u)
#define TIM5 ((void*)(uintptr_t)0x40000C00u)
#define TIM9 ((void*)(uintptr_t)0x40014000u)
#define TIM10 ((void*)(uintptr_t)0x40014400u)
#define TIM11 ((void*)(uintptr_t)0x40014800u)
#define RW_STM32_TIMER_CLOCK 84000000u
#else
#define TIM1 ((void*)(uintptr_t)0x40012C00u)
#define RW_STM32_TIMER_CLOCK 72000000u
#endif
#define TIM2 ((void*)(uintptr_t)0x40000000u)
#define TIM3 ((void*)(uintptr_t)0x40000400u)
#define TIM4 ((void*)(uintptr_t)0x40000800u)
typedef void TIM_TypeDef;

typedef enum { TICK_FORMAT, MICROSEC_FORMAT, HERTZ_FORMAT } TimerFormat_t;
typedef enum {
    TICK_COMPARE_FORMAT = 0x80, MICROSEC_COMPARE_FORMAT, HERTZ_COMPARE_FORMAT, PERCENT_COMPARE_FORMAT, RESOLUTION_1B_COMPARE_FORMAT = 1, RESOLUTION_8B_COMPARE_FORMAT = 8, RESOLUTION_10B_COMPARE_FORMAT = 10,
    RESOLUTION_12B_COMPARE_FORMAT = 12, RESOLUTION_16B_COMPARE_FORMAT = 16
} TimerCompareFormat_t;
typedef enum {
    TIMER_DISABLED, TIMER_OUTPUT_COMPARE, TIMER_OUTPUT_COMPARE_ACTIVE, TIMER_OUTPUT_COMPARE_INACTIVE, TIMER_OUTPUT_COMPARE_TOGGLE,
    TIMER_OUTPUT_COMPARE_PWM1, TIMER_OUTPUT_COMPARE_PWM2, TIMER_OUTPUT_COMPARE_FORCED_ACTIVE, TIMER_OUTPUT_COMPARE_FORCED_INACTIVE,
    TIMER_INPUT_CAPTURE_RISING, TIMER_INPUT_CAPTURE_FALLING, TIMER_INPUT_CAPTURE_BOTHEDGE, TIMER_NOT_USED = 0xFFFF
} TimerModes_t;
#define TIMER_OUTPUT_COMPARE_TIMING TIMER_OUTPUT_COMPARE
#define TIMER_CHANNELS 4

class HardwareTimer {
public:
    explicit HardwareTimer(TIM_TypeDef* instance);
    HardwareTimer();
    ~HardwareTimer();
    void setup(TIM_TypeDef* instance) { _instance = instance; }

    void pause();
    void pauseChannel(uint32_t channel);
    void resume();
    void resumeChannel(uint32_t channel);

    void setPrescaleFactor(uint32_t prescaler);
    uint32_t getPrescaleFactor();
    void setOverflow(uint32_t val, TimerFormat_t format = TICK_FORMAT);
    uint32_t getOverflow(TimerFormat_t format = TICK_FORMAT);
    void setCount(uint32_t val, TimerFormat_t format = TICK_FORMAT);
    uint32_t getCount(TimerFormat_t format = TICK_FORMAT);

    void setMode(uint32_t channel, TimerModes_t mode, uint32_t pin = 0xFFFFFFFFu);
    TimerModes_t getMode(uint32_t channel) { return channel >= 1 && channel <= 4 ? _mode[channel - 1] : TIMER_DISABLED; }
    void setCaptureCompare(uint32_t channel, uint32_t compare, TimerCompareFormat_t format = TICK_COMPARE_FORMAT);
    uint32_t getCaptureCompare(uint32_t channel, TimerCompareFormat_t format = TICK_COMPARE_FORMAT);
    void setPWM(uint32_t channel, uint32_t pin, uint32_t frequency, uint32_t dutycycle, callback_function_t PeriodCallback = nullptr,
                callback_function_t CompareCallback = nullptr);

    void attachInterrupt(callback_function_t callback);
    void detachInterrupt();
    bool hasInterrupt() { return (bool)_update; }
    void attachInterrupt(uint32_t channel, callback_function_t callback);
    void detachInterrupt(uint32_t channel);
    bool hasInterrupt(uint32_t channel) { return channel >= 1 && channel <= 4 && (bool)_compare[channel - 1]; }
    void refresh();
    uint32_t getTimerClkFreq() { return RW_STM32_TIMER_CLOCK; }
    bool isRunning() { return _running; }

    /* the model's: one overflow (the ISR task) */
    void rwOverflow();

private:
    TIM_TypeDef* _instance;
    uint32_t _psc;            /* divides the timer clock by this */
    uint32_t _arr;            /* counts 0 … _arr: an overflow every _arr + 1 ticks */
    bool _running;
    uint64_t _start_ns;       /* the counter's last overflow */
    int _event;
    callback_function_t _update;
    callback_function_t _compare[4];
    TimerModes_t _mode[4];
    uint32_t _pin[4];
    uint32_t _ccr[4];
    double tick_ns() const;
    void apply_outputs();
};

#endif
#endif
