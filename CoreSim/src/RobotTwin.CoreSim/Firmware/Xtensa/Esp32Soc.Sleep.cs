using System;
using RobotTwin.CoreSim.Firmware.Debug;
using RobotTwin.CoreSim.Firmware.Esp32;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    /// <summary>
    /// [esp32emu] Light sleep as IDF enters it (rtc_sleep_start): SLEEP_EN with the digital domain kept powered halts both
    /// cores and the APB clock (the timer groups, the interrupt watchdog and LEDC stop; the RTC time goes on) until an
    /// enabled source wakes the chip: the RTC timer, EXT0 (an RTC pad at its level), EXT1, the touch pads or a GPIO's light-sleep wake level
    /// (GPIO_PINn's WAKEUP_ENABLE with a low or high level type). It then sets SLP_WAKEUP in RTC_CNTL_INT_RAW and the cause
    /// in WAKEUP_STATE; the firmware, spinning on INT_RAW, carries on and IDF advances esp_timer by the time it slept.
    /// </summary>
    public sealed partial class Esp32Soc
    {
        private const uint RtcIntRaw = 0x3FF48040, RtcIntClr = 0x3FF48048;
        private bool _lightSleep;
        private double _lightSleepWakeAt;
        private uint _lightSleepSources;
        private Esp32SleepWake _lightSleepWake = new Esp32SleepWake();

        /// <summary>The chip is in light sleep: both cores and the APB clock halted until a wake source fires.</summary>
        public bool LightSleeping => _lightSleep;

        /// <summary>Light sleeps so far (for readouts and tests).</summary>
        public int LightSleeps { get; private set; }

        private void EnterLightSleep()
        {
            // WAKEUP_STATE: the sources enabled in bits 21:11 (0 EXT0, 1 EXT1, 2 GPIO, 3 the RTC timer, 8 the touch pads).
            _lightSleepSources = (Reg(RtcWakeupState) >> 11) & 0x7FF;
            _lightSleepWake = WakeSources(_lightSleepSources);
            _lightSleepWakeAt = double.PositiveInfinity;
            if ((_lightSleepSources & 8) != 0)
            {
                ulong alarm = (ulong)(Reg(RtcSlpTimer1) & 0xFFFF) << 32 | Reg(RtcSlpTimer0);
                ulong now = RtcTicks;
                _lightSleepWakeAt = Seconds + (alarm > now ? (alarm - now) / 150_000.0 : 0);
            }

            _lightSleep = true;
            LightSleeps++;
            ServiceLightSleep();   // a wake level already there wakes it at once
        }

        /// <summary>Each turn while asleep: the first enabled source that fires wakes the chip.</summary>
        private void ServiceLightSleep()
        {
            if (!_lightSleep) return;
            uint cause = 0;
            if ((_lightSleepSources & 8) != 0 && Seconds >= _lightSleepWakeAt) cause |= 8;
            if ((_lightSleepSources & 0x103) != 0)
            {
                cause |= CauseBit(_lightSleepWake.Cause(false, gpio => (_gpioInput >> gpio & 1) != 0, gpio => TouchValue?.Invoke(gpio) ?? 75));
                if ((cause & 0x102) != 0) KeepWoken(_lightSleepWake);
            }

            if ((_lightSleepSources & 4) != 0)
            {
                for (int gpio = 0; gpio < 40; gpio++)
                {
                    uint pin = _gpioPin[gpio];
                    if ((pin & (1u << 10)) == 0) continue;   // WAKEUP_ENABLE
                    int type = (int)((pin >> 7) & 7);
                    bool high = (_gpioInput >> gpio & 1) != 0;
                    if ((type == 4 && !high) || (type == 5 && high)) cause |= 4;
                }
            }

            if (cause == 0) return;
            _lightSleep = false;
            _registers[RtcIntRaw] = Reg(RtcIntRaw) | 1u;                              // SLP_WAKEUP
            _registers[RtcWakeupState] = (Reg(RtcWakeupState) & ~0x7FFu) | cause;
        }

        /// <summary>CPU cycles until the RTC timer wakes the sleeping chip (the run loop's turn while asleep).</summary>
        private long CyclesToWake() =>
            double.IsPositiveInfinity(_lightSleepWakeAt) ? long.MaxValue : Math.Max(1, (long)Math.Ceiling((_lightSleepWakeAt - Seconds) * CpuHz));
    }

    /// <summary>
    /// [esp32emu] Deep sleep as IDF enters it: RTC_CNTL_STATE0's SLEEP_EN with the digital domain powered down
    /// (RTC_CNTL_DIG_PWC's DG_WRAP_PD_EN) stops the chip (<see cref="DeepSleepRequested"/>). What wakes it is read from the
    /// registers as the RTC controller reads them: the RTC timer (WAKEUP_ENA's timer bit, SLP_TIMER0/1's time in ticks of
    /// the 150 kHz slow clock), EXT0 (an RTC pad at a level, RTC_IO_EXT_WAKEUP0 and EXT_WAKEUP0_LV), EXT1 (EXT_WAKEUP1_SEL's pads and
    /// EXT_WAKEUP1_LV) and the touch pads (SENS_SAR_TOUCH_THRES and their enables). RTC memory (the
    /// sketch's RTC_DATA_ATTR variables) outlives the sleep: the board keeps it (<see cref="SaveRtcMemory"/>) for the next
    /// start, which the ROM reports as DEEPSLEEP_RESET with its cause in WAKEUP_STATE.
    /// </summary>
    public sealed partial class Esp32Soc
    {
        private const uint RtcState0 = 0x3FF48018, RtcDigPwc = 0x3FF48084, RtcWakeupState = 0x3FF48038;
        private const uint RtcSlpTimer0 = 0x3FF48004, RtcSlpTimer1 = 0x3FF48008, RtcExtWakeupConf = 0x3FF48060, RtcIoExtWakeup0 = 0x3FF484BC;

        // The GPIO of each RTC pad number (RTC_GPIO0–17).
        private static readonly int[] RtcPadGpio = { 36, 37, 38, 39, 34, 35, 25, 26, 33, 32, 4, 0, 2, 15, 13, 12, 14, 27 };

        /// <summary>The firmware put the chip into deep sleep; it has stopped.</summary>
        public bool DeepSleepRequested { get; private set; }

        /// <summary>When the RTC timer wakes it, in seconds from the moment it slept (null: the timer does not wake it).</summary>
        public double? WakeAfterSeconds { get; private set; }

        /// <summary>The pads that wake it and how (EXT0, EXT1, touch).</summary>
        internal Esp32SleepWake SleepWake { get; private set; } = new Esp32SleepWake();

        /// <summary>The pad EXT0 wakes it on and the level it waits for (gpio -1: EXT0 does not wake it).</summary>
        public (int Gpio, bool Level) Ext0Wake => (SleepWake.Ext0Gpio, SleepWake.Ext0Level);

        private const uint RtcExtWakeup1 = 0x3FF480CC, RtcExtWakeup1Status = 0x3FF480D0;

        /// <summary>The pads the registers name for the sources enabled (WAKEUP_ENA's bits: 0 EXT0, 1 EXT1, 8 touch).</summary>
        private Esp32SleepWake WakeSources(uint enable)
        {
            var wake = new Esp32SleepWake();
            if ((enable & 1) != 0)
            {
                int pad = (int)(Reg(RtcIoExtWakeup0) >> 27);
                wake.Ext0Gpio = pad < RtcPadGpio.Length ? RtcPadGpio[pad] : -1;
                wake.Ext0Level = (Reg(RtcExtWakeupConf) & (1u << 30)) != 0;
            }

            if ((enable & 2) != 0)
            {
                uint pads = Reg(RtcExtWakeup1);
                for (int pad = 0; pad < RtcPadGpio.Length; pad++)
                    if ((pads >> pad & 1) != 0) wake.Ext1Pads |= 1UL << RtcPadGpio[pad];
                wake.Ext1AnyHigh = (Reg(RtcExtWakeupConf) & (1u << 31)) != 0;
            }

            if ((enable & 0x100) != 0)
            {
                for (int pad = 0; pad < TouchPadGpio.Length; pad++)
                    if (TouchCounts(pad)) wake.TouchBelow[Array.IndexOf(Esp32SleepWake.TouchGpio, TouchPadGpio[pad])] = TouchThreshold(pad);
            }

            return wake;
        }

        /// <summary>WAKEUP_CAUSE's bit of a cause.</summary>
        private static uint CauseBit(int cause) => cause switch
        {
            Esp32SleepWake.CauseExt0 => 1,
            Esp32SleepWake.CauseExt1 => 2,
            Esp32SleepWake.CauseTimer => 8,
            Esp32SleepWake.CauseTouch => 0x100,
            _ => 0,
        };

        /// <summary>The pads that woke it, where the firmware reads them: EXT_WAKEUP1_STATUS and the touch sensor's TOUCH_MEAS_EN.</summary>
        private void KeepWoken(Esp32SleepWake wake)
        {
            uint seen = 0;
            for (int pad = 0; pad < RtcPadGpio.Length; pad++)
                if ((wake.Ext1Seen >> RtcPadGpio[pad] & 1) != 0) seen |= 1u << pad;
            _registers[RtcExtWakeup1Status] = seen;
            for (int t = 0; t < 10; t++)
                if ((wake.TouchSeen >> t & 1) != 0) _touchTriggered |= 1u << Array.IndexOf(TouchPadGpio, Esp32SleepWake.TouchGpio[t]);
        }

        /// <summary>SLEEP_EN: deep sleep when the digital domain powers down with it, light sleep when it stays on.</summary>
        private bool WriteSleepRegister(uint register, uint value)
        {
            if (register == RtcIntClr)
            {
                _registers[RtcIntRaw] = Reg(RtcIntRaw) & ~value;   // SLP_WAKEUP / SLP_REJECT handled
                UpdateRtcLine();
                return false;
            }

            if (register == RtcIntEna) UpdateRtcLine(value);
            if (register == RtcExtWakeup1 && (value & (1u << 18)) != 0) _registers[RtcExtWakeup1Status] = 0;   // STATUS_CLR

            if (register != RtcState0 || (value & (1u << 31)) == 0) return false;
            if ((Reg(RtcDigPwc) & (1u << 31)) == 0)
            {
                EnterLightSleep();
                return false;
            }

            // WAKEUP_STATE: the sources enabled in bits 21:11 (bit 3 of them the RTC timer, bit 0 EXT0), the cause in 10:0.
            uint enable = (Reg(RtcWakeupState) >> 11) & 0x7FF;
            if ((enable & 8) != 0)
            {
                ulong alarm = (ulong)(Reg(RtcSlpTimer1) & 0xFFFF) << 32 | Reg(RtcSlpTimer0);
                ulong now = RtcTicks;
                WakeAfterSeconds = alarm > now ? (alarm - now) / 150_000.0 : 0;
            }

            SleepWake = WakeSources(enable);
            DeepSleepRequested = true;
            return false;
        }

        // RTC_CNTL_STORE0–7: eight words that only a power-on clears (IDF keeps the clock's calibration and its boot time there).
        private static readonly uint[] RtcStore = { 0x3FF4804C, 0x3FF48050, 0x3FF48054, 0x3FF48058, 0x3FF480B0, 0x3FF480B4, 0x3FF480B8, 0x3FF480BC };

        /// <summary>
        /// [rtc-saati] What the RTC's 48-bit counter had, in seconds, as the cores started: it counts from the power-on, on
        /// through deep sleep and every reset, and the firmware's clock goes by it.
        /// </summary>
        public double RtcOrigin { get; set; }

        private ulong RtcTicks => (ulong)((RtcOrigin + Seconds) * 150_000.0);

        /// <summary>What the RTC domain holds: the slow memory, the fast one and the store registers.</summary>
        public byte[] SaveRtcMemory()
        {
            var data = new byte[_rtcSlow.Length + _rtcFast.Length + 4 * RtcStore.Length];
            Array.Copy(_rtcSlow, data, _rtcSlow.Length);
            Array.Copy(_rtcFast, 0, data, _rtcSlow.Length, _rtcFast.Length);
            for (int i = 0; i < RtcStore.Length; i++)
                BitConverter.GetBytes(Reg(RtcStore[i])).CopyTo(data, _rtcSlow.Length + _rtcFast.Length + 4 * i);
            return data;
        }

        /// <summary>
        /// [rtc-saati] Starts with the RTC domain as it was, after <see cref="Load"/>: every start but a power-on's. Out of deep
        /// sleep (<paramref name="wakeCause"/> set, by <paramref name="woken"/>'s pads) the bootloader leaves the RTC memory alone; after any
        /// other reset it loads the program's initial values there again, and only what the program does not set
        /// (RTC_NOINIT_ATTR) is left as it was.
        /// </summary>
        internal void KeepRtc(byte[] kept, byte[] elfBytes, int wakeCause, Esp32SleepWake woken)
        {
            int memory = _rtcSlow.Length + _rtcFast.Length;
            if (kept == null || kept.Length != memory + 4 * RtcStore.Length) return;
            Array.Copy(kept, _rtcSlow, _rtcSlow.Length);
            Array.Copy(kept, _rtcSlow.Length, _rtcFast, 0, _rtcFast.Length);
            for (int i = 0; i < RtcStore.Length; i++) _registers[RtcStore[i]] = BitConverter.ToUInt32(kept, memory + 4 * i);
            if (wakeCause != 0)
            {
                _registers[RtcWakeupState] = CauseBit(wakeCause);
                if (wakeCause != Esp32SleepWake.CauseTimer) KeepWoken(woken);
                return;
            }

            var elf = ElfImage.Read(elfBytes);
            foreach (var (start, size) in new[] { (RtcSlowBase, RtcSlowSize), (RtcFastBase, RtcFastSize), (RtcFastIBase, RtcFastSize) })
                foreach (var (address, bytes) in elf.LoadedIn(start, size))
                    for (uint i = 0; i < bytes.Length; i++) Poke(address + i, bytes[i]);
        }
    }
}
