using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [pio] pioasm writes a program's struct with designated initializers (<c>.instructions = …, .length = …, .origin = …,
    /// .pio_version = …</c>), which GCC takes in C++17 and MSVC's C++17 does not (C7555). For the Pico's build each such
    /// initializer becomes positional, in pio_program's order; the <c>#if PICO_PIO_VERSION &gt; 0</c> part (RP2350's
    /// used_gpio_ranges) drops out, as the RP2040's PIO is version 0. And the pico-examples' way of reading a FIFO entry's
    /// top byte, <c>io_rw_8 *p = (io_rw_8*)&amp;pio-&gt;rxf[sm] + 3;</c> then <c>*p</c>, becomes a view whose <c>*</c> pops the
    /// entry as the chip's read does (a plain byte pointer into the registers could not). Line numbers stay as they were.
    /// </summary>
    public static class PioProgramRewrite
    {
        private static readonly Regex Program = new Regex(
            @"(?<head>\b(?:struct\s+pio_program|pio_program_t)\s+\w+\s*=\s*)\{(?<body>[^{}]*\.instructions\s*=[^{}]*)\}",
            RegexOptions.Compiled);

        private static readonly Regex Field = new Regex(@"\.(?<name>\w+)\s*=\s*(?<value>[^,\r\n]+?)\s*(?:,|$)", RegexOptions.Compiled | RegexOptions.Multiline);

        private static readonly Regex FifoView = new Regex(
            @"\bio_r[ow]_(?<bits>8|16|32)\s*\*\s*(?<name>\w+)\s*=\s*\(\s*io_r[ow]_\k<bits>\s*\*\s*\)\s*&\s*(?<pio>[\w.]+(?:->|\.)?)\s*rxf\s*\[(?<sm>[^\]]+)\]\s*(?:\+\s*(?<off>\d+))?\s*;",
            RegexOptions.Compiled);

        public static bool Applies(string text) =>
            text != null && ((text.IndexOf(".instructions", StringComparison.Ordinal) >= 0 && text.IndexOf("pio_program", StringComparison.Ordinal) >= 0) ||
                             text.IndexOf("rxf[", StringComparison.Ordinal) >= 0);

        public static string Apply(string text)
        {
            if (!Applies(text)) return text;
            text = FifoView.Replace(text, m =>
            {
                string pio = m.Groups["pio"].Value;
                if (pio.EndsWith("->", StringComparison.Ordinal)) pio = pio.Substring(0, pio.Length - 2);
                else if (pio.EndsWith(".", StringComparison.Ordinal)) pio = "&" + pio.Substring(0, pio.Length - 1);
                string off = m.Groups["off"].Success ? m.Groups["off"].Value : "0";
                return "rw_pio_rxf_view<" + m.Groups["bits"].Value + "> " + m.Groups["name"].Value + "(" + pio + ", " + m.Groups["sm"].Value + ", " + off + ");";
            });
            return Program.Replace(text, m =>
            {
                string body = m.Groups["body"].Value;
                int lines = body.Count(c => c == '\n');
                string kept = string.Join("\n", body.Split('\n').Where(l => !l.TrimStart().StartsWith("#", StringComparison.Ordinal)));
                var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (Match f in Field.Matches(kept)) fields[f.Groups["name"].Value] = f.Groups["value"].Value.Trim();
                string Get(string name, string fallback) => fields.TryGetValue(name, out var v) ? v : fallback;
                return m.Groups["head"].Value + "{ " + Get("instructions", "0") + ", " + Get("length", "0") + ", " + Get("origin", "-1") + ", " +
                       Get("pio_version", "0") + " }" + new string('\n', lines);
            });
        }
    }
}
