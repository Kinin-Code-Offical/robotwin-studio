using System;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [uyku-uyandirma] What wakes an ESP32 out of deep sleep beside the RTC timer, the same for both modes: EXT0 (one RTC pad at a
    /// level), EXT1 (a set of RTC pads: all of them low, or any of them high) and the touch pads (one counting under its threshold);
    /// and which pads keep their pulls meanwhile. The RTC pads' pulls stay on where the RTC peripherals do, which is with EXT0; EXT1's
    /// own pads are held as they were; the others are let go.
    /// </summary>
    internal sealed class Esp32SleepWake
    {
        /// <summary>The causes as esp_sleep_get_wakeup_cause() gives them.</summary>
        public const int CauseExt0 = 2, CauseExt1 = 3, CauseTimer = 4, CauseTouch = 5;

        /// <summary>The GPIO of each touch pad T0–T9.</summary>
        public static readonly int[] TouchGpio = { 4, 0, 2, 15, 13, 12, 14, 27, 33, 32 };

        public int Ext0Gpio { get; set; } = -1;
        public bool Ext0Level { get; set; }

        /// <summary>EXT1's pads, a bit per GPIO.</summary>
        public ulong Ext1Pads { get; set; }

        /// <summary>EXT1 waits for any of its pads high (false: for all of them low).</summary>
        public bool Ext1AnyHigh { get; set; }

        /// <summary>Each touch pad's threshold (0: it does not wake the chip).</summary>
        public int[] TouchBelow { get; } = new int[10];

        /// <summary>After <see cref="Cause"/>: the pads EXT1 saw at its level, and the touch pads under their thresholds.</summary>
        public ulong Ext1Seen { get; private set; }

        public int TouchSeen { get; private set; }

        /// <summary>What wakes the chip now (0: nothing), in the order the firmware is told of them.</summary>
        public int Cause(bool timer, Func<int, bool> level, Func<int, int> touch)
        {
            Ext1Seen = 0;
            TouchSeen = 0;
            for (int g = 0; g < 40; g++)
                if ((Ext1Pads >> g & 1) != 0 && level(g) == Ext1AnyHigh) Ext1Seen |= 1UL << g;
            for (int t = 0; t < TouchBelow.Length; t++)
                if (TouchBelow[t] > 0 && touch(TouchGpio[t]) < TouchBelow[t]) TouchSeen |= 1 << t;
            if (Ext0Gpio >= 0 && level(Ext0Gpio) == Ext0Level) return CauseExt0;
            if (Ext1Pads != 0 && (Ext1AnyHigh ? Ext1Seen != 0 : Ext1Seen == Ext1Pads)) return CauseExt1;
            if (timer) return CauseTimer;
            return TouchSeen != 0 ? CauseTouch : 0;
        }

        /// <summary>Whether <paramref name="gpio"/>'s pull stays on while the chip sleeps.</summary>
        public bool KeepsPull(int gpio) =>
            (Ext1Pads >> gpio & 1) != 0 || (Ext0Gpio >= 0 && (gpio is 0 or 2 or 4 or (>= 12 and <= 15) or (>= 25 and <= 27) or 32 or 33));
    }
}
