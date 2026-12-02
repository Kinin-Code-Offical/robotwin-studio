using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Firmware;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d8-9] A running ATmega328P's insides through the API, as the Code page shows them: its core and peripheral registers
    /// (firmware.registers) and its data space, flash and EEPROM (firmware.memory). Reading does not touch the hardware: no
    /// byte is taken off the UART, no timer latched.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddMemoryMethods()
        {
            Add("firmware.registers", "{board?} → {board, pc, sp, sreg, flags, cycles, r[32], io{name: value}} (ATmega328P) | {board, chip: esp32, cores[{core, pc, a[16], sar, ps, windowbase, cycles}]} (ESP32 in the hardware-compatible mode) — the registers now", p =>
            {
                if (Esp32Chip(J.Str(p, "board")) is { } esp)
                {
                    JsonObject Core(string name, Firmware.Xtensa.XtensaCore c) => new JsonObject
                    {
                        ["core"] = name, ["pc"] = c.Pc, ["a"] = new JsonArray(Enumerable.Range(0, 16).Select(i => (JsonNode)c.A(i)).ToArray()),
                        ["sar"] = c.Sar, ["ps"] = c.Ps, ["windowbase"] = c.WindowBase, ["cycles"] = c.Cycles,
                    };
                    return new JsonObject { ["board"] = esp.Board.RefDes, ["chip"] = "esp32", ["cores"] = new JsonArray(Core("pro", esp.Soc.Pro), Core("app", esp.Soc.App)) };
                }

                var (b, mcu) = Avr(J.Str(p, "board"), "firmware.registers");
                var io = new JsonObject();
                foreach (var reg in AvrRegisters.Atmega328P) io[reg.Name] = mcu.Peek(reg.Address);
                return new JsonObject
                {
                    ["board"] = b.RefDes, ["pc"] = mcu.ProgramCounter, ["sp"] = mcu.StackPointer, ["sreg"] = mcu.StatusRegister,
                    ["flags"] = AvrRegisters.Flags(mcu.StatusRegister), ["cycles"] = mcu.Cycles,
                    ["r"] = new JsonArray(Enumerable.Range(0, 32).Select(i => (JsonNode)(int)mcu.Peek(i)).ToArray()),
                    ["io"] = io,
                };
            });
            Add("firmware.memory", "{board?, space=data|flash|eeprom, from=0, length=256 (≤ 4096)} → {board, space, size, from, length, hex, bytes[], sp, stack_bytes, program_bytes, eeprom_used} (ATmega328P) | {board, from (an address; the data RAM by default), length, hex, bytes[] (null outside RAM)} (ESP32 in the hardware-compatible mode) — the memory now", p =>
            {
                if (Esp32Chip(J.Str(p, "board")) is { } esp)
                {
                    long at = (long)J.Num(p, "from", Firmware.Xtensa.Esp32Soc.DramBase);
                    int n = (int)J.Num(p, "length", 256);
                    if (at < 0 || at > uint.MaxValue) throw ApiException.BadParam("from", "an address");
                    if (n < 1 || n > 4096) throw ApiException.BadParam("length", "1 … 4096");
                    var bytes = Enumerable.Range(0, n).Select(i => esp.Soc.Peek((uint)(at + i))).ToArray();
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < n; i++)
                    {
                        if (i % 16 == 0) sb.Append(i > 0 ? "\n" : "").Append(((uint)(at + i)).ToString("X8", System.Globalization.CultureInfo.InvariantCulture)).Append(':');
                        sb.Append(' ').Append(bytes[i] is byte v ? v.ToString("X2", System.Globalization.CultureInfo.InvariantCulture) : "--");
                    }

                    return new JsonObject
                    {
                        ["board"] = esp.Board.RefDes, ["chip"] = "esp32", ["from"] = at, ["length"] = n, ["hex"] = sb.ToString(),
                        ["bytes"] = new JsonArray(bytes.Select(v => v is byte x ? (JsonNode)(int)x : null).ToArray()),
                    };
                }

                var (b, mcu) = Avr(J.Str(p, "board"), "firmware.memory");
                string space = (J.Str(p, "space") ?? "data").ToLowerInvariant();
                int size = AvrMemory.Size(space);
                if (size < 0) throw ApiException.Missing("space", space, AvrMemory.Spaces);
                int from = (int)J.Num(p, "from", space == "data" ? AvrMemory.RamStart : 0);
                int length = (int)J.Num(p, "length", 256);
                if (from < 0 || from >= size) throw ApiException.BadParam("from", $"0 … {size - 1}");
                if (length < 1 || length > 4096) throw ApiException.BadParam("length", "1 … 4096");
                length = Math.Min(length, size - from);
                return new JsonObject
                {
                    ["board"] = b.RefDes, ["space"] = space, ["size"] = size, ["from"] = from, ["length"] = length,
                    ["hex"] = AvrMemory.Hex(mcu, space, from, length),
                    ["bytes"] = new JsonArray(Enumerable.Range(from, length).Select(a => (JsonNode)(int)AvrMemory.Read(mcu, space, a)).ToArray()),
                    ["sp"] = mcu.StackPointer, ["stack_bytes"] = AvrMemory.StackBytes(mcu),
                    ["program_bytes"] = AvrMemory.ProgramBytes(mcu), ["eeprom_used"] = AvrMemory.EepromUsed(mcu),
                };
            });
        }

        /// <summary>[d8-9] The board's ESP32 when it runs in the hardware-compatible mode (the emulated chip), else null.</summary>
        private (BoardInfo Board, Firmware.Xtensa.Esp32Soc Soc)? Esp32Chip(string? board)
        {
            var r = R;
            var b = board != null ? r.ResolveBoard(board) : r.Boards.FirstOrDefault(x => x.Avr != null) == null ? r.Boards.FirstOrDefault(x => x.Esp32 != null) : null;
            return b?.Esp32 is Firmware.Esp32.Esp32EmulatedBoard { Chip: { } soc } ? (b, soc) : ((BoardInfo, Firmware.Xtensa.Esp32Soc)?)null;
        }

        private (BoardInfo Board, Atmega328P Mcu) Avr(string? board, string method)
        {
            var r = R;
            var b = board != null ? r.ResolveBoard(board) : r.Boards.FirstOrDefault(x => x.Avr != null)
                ?? throw new ApiException(ApiException.Unsupported, method + ": no ATmega328P board is running (an Uno or a Nano with its firmware)");
            if (b.Avr == null)
                throw new ApiException(ApiException.Unsupported, method + $": {b.RefDes} has no emulated chip to look into: an Uno or a Nano, or an ESP32 in the hardware-compatible mode " +
                    "(the ESP32's fast mode, the Pico and the STM32 boards run the sketch built for this computer, so they have no registers or memory of their own)");
            return (b, b.Avr.Mcu);
        }
    }
}
