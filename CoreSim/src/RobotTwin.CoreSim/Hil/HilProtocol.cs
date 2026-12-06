using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RobotTwin.CoreSim.Hil
{
    /// <summary>
    /// [hil-seri] One line of the RWHIL/1 serial protocol between a real board and the simulated world:
    /// <c>&lt;type&gt;&lt;pin&gt;=&lt;value&gt;*&lt;crc&gt;</c> or <c>&lt;type&gt;&lt;text&gt;*&lt;crc&gt;</c>, ended by a newline. The CRC-8
    /// (polynomial 0x07, start 0) covers every character before the '*', written as two hex digits. Text lines keep the
    /// protocol readable in a serial monitor and easy to write from a sketch.
    /// </summary>
    public readonly struct HilFrame
    {
        public HilFrame(char type, int pin, long value, string text)
        {
            Type = type;
            Pin = pin;
            Value = value;
            Text = text;
        }

        /// <summary>H hello, D digital out, P PWM (0–255), S servo (µs), A analog in (mV), I digital in, T echo.</summary>
        public char Type { get; }

        public int Pin { get; }
        public long Value { get; }

        /// <summary>The hello's text, the echo's sequence number as text.</summary>
        public string Text { get; }

        public override string ToString() => HilProtocol.Body(this);
    }

    public static class HilProtocol
    {
        public const string Version = "RWHIL/1";

        public static byte Crc8(string s)
        {
            int crc = 0;
            foreach (char ch in s)
            {
                crc ^= ch & 0xFF;
                for (int i = 0; i < 8; i++) crc = (crc & 0x80) != 0 ? ((crc << 1) ^ 0x07) & 0xFF : (crc << 1) & 0xFF;
            }

            return (byte)crc;
        }

        public static string Body(HilFrame f) => f.Type is 'H' or 'T'
            ? f.Type + f.Text
            : f.Type + f.Pin.ToString(CultureInfo.InvariantCulture) + "=" + f.Value.ToString(CultureInfo.InvariantCulture);

        /// <summary>The line on the wire, newline included.</summary>
        public static string Line(HilFrame f)
        {
            string body = Body(f);
            return body + "*" + Crc8(body).ToString("X2", CultureInfo.InvariantCulture) + "\n";
        }

        public static string Line(char type, int pin, long value) => Line(new HilFrame(type, pin, value, string.Empty));

        public static string Line(char type, string text) => Line(new HilFrame(type, 0, 0, text));

        /// <summary>A received line (without its newline) as a frame; false for a bad checksum or form.</summary>
        public static bool TryParse(string line, out HilFrame frame, out bool badCrc)
        {
            frame = default;
            badCrc = false;
            line = line.TrimEnd('\r');
            int star = line.LastIndexOf('*');
            if (star < 1 || star != line.Length - 3) return false;
            string body = line.Substring(0, star);
            if (!byte.TryParse(line.Substring(star + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte crc)) return false;
            if (crc != Crc8(body))
            {
                badCrc = true;
                return false;
            }

            char type = body[0];
            if (type is 'H' or 'T')
            {
                frame = new HilFrame(type, 0, 0, body.Substring(1));
                return true;
            }

            if ("DPSAI".IndexOf(type) < 0) return false;
            int eq = body.IndexOf('=');
            if (eq < 2) return false;
            if (!int.TryParse(body.Substring(1, eq - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pin) || pin < 0 || pin > 255) return false;
            if (!long.TryParse(body.Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value)) return false;
            frame = new HilFrame(type, pin, value, string.Empty);
            return true;
        }
    }

    /// <summary>[hil-seri] Bytes in, frames out: lines are cut at newlines; noise and torn lines are counted, not thrown.</summary>
    public sealed class HilLineReader
    {
        private const int MaxLine = 96;
        private readonly StringBuilder _line = new StringBuilder();

        public long Frames { get; private set; }
        public long CrcErrors { get; private set; }

        /// <summary>Lines that were neither a frame nor a bad checksum (noise, a boot message, a torn line).</summary>
        public long Garbage { get; private set; }

        public void Feed(byte[] data, int count, List<HilFrame> into)
        {
            for (int i = 0; i < count; i++)
            {
                char ch = (char)data[i];
                if (ch == '\n')
                {
                    Finish(into);
                    continue;
                }

                if (_line.Length >= MaxLine)
                {
                    Garbage++;
                    _line.Clear();
                }

                _line.Append(ch);
            }
        }

        private void Finish(List<HilFrame> into)
        {
            if (_line.Length == 0) return;
            string line = _line.ToString();
            _line.Clear();
            if (HilProtocol.TryParse(line, out var f, out bool badCrc))
            {
                Frames++;
                into.Add(f);
            }
            else if (badCrc) CrcErrors++;
            else if (line.Trim().Length > 0) Garbage++;
        }
    }
}
