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
            Add("firmware.registers", "{board?} → {board, pc, sp, sreg, flags, cycles, r[32], io{name: value}} — an ATmega328P's registers as the program would read them now", p =>
            {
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
            Add("firmware.memory", "{board?, space=data|flash|eeprom, from=0, length=256 (≤ 4096)} → {board, space, size, from, length, hex, bytes[], sp, stack_bytes, program_bytes, eeprom_used} — an ATmega328P's memory now", p =>
            {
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

        private (BoardInfo Board, Atmega328P Mcu) Avr(string? board, string method)
        {
            var r = R;
            var b = board != null ? r.ResolveBoard(board) : r.Boards.FirstOrDefault(x => x.Avr != null)
                ?? throw new ApiException(ApiException.Unsupported, method + ": no ATmega328P board is running (an Uno or a Nano with its firmware)");
            if (b.Avr == null) throw new ApiException(ApiException.Unsupported, method + $": {b.RefDes} is not a running ATmega328P (only the Uno's and the Nano's insides are shown)");
            return (b, b.Avr.Mcu);
        }
    }
}
