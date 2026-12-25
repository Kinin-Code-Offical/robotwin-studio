using System;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    /// <summary>
    /// [esp32emu] The capacitive touch sensor as IDF's touch driver reads it: each pad's count of charge cycles in the
    /// measurement window in SENS_SAR_TOUCH_OUT1–5 (pads 2n and 2n+1 in one word: the even one in bits 31:16, the odd one in
    /// 15:0), which falls when a finger adds capacitance (as fast mode's touchRead: about 75 untouched, under 20 touched).
    /// The values come from the board (<see cref="TouchValue"/>). A measurement takes all the pads at once and lasts its power-on wait
    /// and its charge window (CTRL1, in cycles of the 8 MHz oscillator); one that software starts shows its end in CTRL2's MEAS_DONE.
    /// [dokunma-kesmesi] While its timer runs (RTC_CNTL_STATE0's TOUCH_SLP_TIMER_EN), every SLEEP_CYCLES of the slow clock the pads
    /// enabled in WORKEN and OUTEN1 are held against their thresholds; the ones past theirs show in CTRL2's TOUCH_MEAS_EN and raise
    /// RTC_CNTL's touch interrupt (source 46), again at each measurement while the finger is there.
    /// </summary>
    public sealed partial class Esp32Soc
    {
        private const uint TouchOut1 = 0x3FF48870, TouchCtrl2 = 0x3FF48884;

        // The GPIO of each pad as the registers number them: T0–T9, but for T8 (GPIO33) and T9 (GPIO32), which the silicon has the
        // other way round in every one of the sensor's registers (ESP-IDF turns them back).
        private static readonly int[] TouchPadGpio = { 4, 0, 2, 15, 13, 12, 14, 27, 32, 33 };

        private const uint TouchCtrl1 = 0x3FF48858, TouchThreshold1 = 0x3FF4885C, TouchEnable = 0x3FF4888C;
        private const uint RtcIntEna = 0x3FF4803C, RtcIntSt = 0x3FF48044, TouchInt = 1u << 6;
        private uint _touchTriggered;
        private double _touchNext = double.PositiveInfinity, _touchDoneAt;
        private bool _touchStart;

        /// <summary>The internal 8 MHz oscillator (RC_FAST), as ESP-IDF's nominal value.</summary>
        private const double FastOscillatorHz = 8.5e6;

        /// <summary>The pad is measured and its first set decides (WORKEN, OUTEN1).</summary>
        private bool TouchCounts(int pad) => (Reg(TouchEnable) >> pad & 1) != 0 && (Reg(TouchEnable) >> 20 >> pad & 1) != 0;

        private int TouchThreshold(int pad) => (int)(Reg(TouchThreshold1 + (uint)(pad / 2) * 4) >> (pad % 2 == 0 ? 16 : 0) & 0xFFFF);

        private void WriteTouchRegister(uint register, uint value)
        {
            if (register == TouchCtrl2 && (value & (1u << 30)) != 0) _touchTriggered = 0;   // TOUCH_MEAS_EN_CLR
            if (register != TouchCtrl2 && register != RtcState0) return;
            uint state = register == RtcState0 ? value : Reg(RtcState0), control = register == TouchCtrl2 ? value : Reg(TouchCtrl2);
            bool on = (state & (1u << 23)) != 0 && (control & (1u << 13)) == 0;
            bool start = (control & (3u << 12)) == 3u << 12;   // TOUCH_START_EN under TOUCH_START_FORCE: once, now
            if (start && !_touchStart) _touchDoneAt = Seconds + TouchMeasurement();
            _touchStart = start;
            if (!on) _touchNext = double.PositiveInfinity;
            else if (double.IsPositiveInfinity(_touchNext)) _touchNext = Seconds + TouchPeriod();
        }

        // TOUCH_XPD_WAIT and TOUCH_MEAS_DELAY.
        private double TouchMeasurement() => ((Reg(TouchCtrl1) >> 16 & 0xFF) + (Reg(TouchCtrl1) & 0xFFFF)) / FastOscillatorHz;

        // ... after SLEEP_CYCLES of the 150 kHz clock.
        private double TouchPeriod() => Math.Max(1e-4, (Reg(TouchCtrl2) >> 14 & 0xFFFF) / 150_000.0 + TouchMeasurement());

        private void ServiceTouch()
        {
            if (Seconds < _touchNext) return;
            _touchNext = Seconds + TouchPeriod();
            bool above = (Reg(TouchCtrl1) & (1u << 24)) != 0;   // TOUCH_OUT_SEL: past the threshold is over it
            uint now = 0;
            for (int pad = 0; pad < TouchPadGpio.Length; pad++)
            {
                if (!TouchCounts(pad)) continue;
                int count = TouchValue?.Invoke(TouchPadGpio[pad]) ?? 75;
                if (above ? count > TouchThreshold(pad) : count < TouchThreshold(pad)) now |= 1u << pad;
            }

            if (now == 0) return;
            _touchTriggered |= now;
            _registers[RtcIntRaw] = Reg(RtcIntRaw) | TouchInt;
            UpdateRtcLine();
        }

        private void UpdateRtcLine(uint? enable = null) => SetPeripheralLevel(46, (Reg(RtcIntRaw) & (enable ?? Reg(RtcIntEna))) != 0);

        /// <summary>A pad's count by its GPIO (null: 75, an untouched pad).</summary>
        public Func<int, int>? TouchValue { get; set; }

        private bool ReadTouchRegister(uint register, out uint value)
        {
            value = 0;
            if (register >= TouchOut1 && register < TouchOut1 + 5 * 4)
            {
                int pair = (int)((register - TouchOut1) / 4);
                value = (uint)Count(2 * pair) << 16 | (uint)Count(2 * pair + 1);
                return true;
            }

            if (register == TouchCtrl2)
            {
                value = (Reg(register) & ~0x400007FFu) | (Seconds >= _touchDoneAt ? 1u << 10 : 0) | _touchTriggered;   // TOUCH_MEAS_DONE, TOUCH_MEAS_EN
                return true;
            }

            if (register == RtcIntSt)
            {
                value = Reg(RtcIntRaw) & Reg(RtcIntEna);
                return true;
            }

            return false;

            int Count(int pad) => Math.Clamp(TouchValue?.Invoke(TouchPadGpio[pad]) ?? 75, 0, 0xFFFF);
        }
    }
}
