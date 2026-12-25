using System;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [uyku-bellegi] The chip's RTC memory in the fast mode, where every start is a new process: what the sketch's RTC_DATA_ATTR and
    /// RTC_NOINIT_ATTR variables held as it slept, restarted or crashed, for the start that finds it still there. Deep sleep keeps both;
    /// a restart, a crash and a watchdog reset keep what no start sets; a power-on and a brown-out keep nothing.
    /// </summary>
    internal sealed class Esp32RtcMemory
    {
        /// <summary>The environment variable a start reads it from (native/esp32hal/rw_rtc.cpp).</summary>
        public const string Variable = "RW_RTC";

        /// <summary>The chip's two RTC memories, 8 KB each: no sketch that fits the chip has more.</summary>
        private const int Most = 16 * 1024;

        private byte[] _data = Array.Empty<byte>(), _noinit = Array.Empty<byte>();

        public int Save(IntPtr input, int length)
        {
            if (input == IntPtr.Zero || length < 8) return -1;
            int data = Marshal.ReadInt32(input), noinit = Marshal.ReadInt32(input, 4);
            if (data < 0 || noinit < 0 || data > Most || noinit > Most || 8 + data + noinit > length || data + noinit > Most) return -1;
            _data = new byte[data];
            _noinit = new byte[noinit];
            Marshal.Copy(IntPtr.Add(input, 8), _data, 0, data);
            Marshal.Copy(IntPtr.Add(input, 8 + data), _noinit, 0, noinit);
            return 0;
        }

        /// <summary>What a start after this reset finds (esp_reset_reason_t), or null for nothing.</summary>
        public string? ForStart(int resetReason)
        {
            bool asleep = resetReason == 8;
            if (!asleep && (resetReason < 3 || resetReason > 7))
            {
                _data = _noinit = Array.Empty<byte>();
                return null;
            }

            return (asleep ? Convert.ToBase64String(_data) : string.Empty) + "," + Convert.ToBase64String(_noinit);
        }
    }
}
