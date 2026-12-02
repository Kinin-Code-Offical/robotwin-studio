using System;
using System.Globalization;
using System.Text;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// [d8-9] An ATmega328P's three memories as a debugger shows them: the data space (the 32 registers, the I/O and extended
    /// I/O registers, then 2 KB of SRAM: the program's variables from 0x100 up, the stack from RAMEND 0x8FF down), the
    /// program flash (32 KB) and the EEPROM (1 KB). Read without side effects (an I/O register as <see cref="Atmega328P.Peek"/>
    /// reads it); the API's firmware.memory and the Code page's Memory tab both read through here.
    /// </summary>
    public static class AvrMemory
    {
        public const int RamStart = 0x100, RamEnd = 0x8FF;

        public static readonly string[] Spaces = { "data", "flash", "eeprom" };

        /// <summary>The size of a space in bytes, or -1 for one not known.</summary>
        public static int Size(string space) => space switch
        {
            "data" => Atmega328P.DataSize,
            "flash" => Atmega328P.FlashWords * 2,
            "eeprom" => Atmega328P.EepromSize,
            _ => -1
        };

        /// <summary>A byte of a space (flash little-endian within its words).</summary>
        public static byte Read(Atmega328P mcu, string space, int address) => space switch
        {
            "data" => mcu.Peek(address),
            "flash" => mcu.ReadFlashByte(address),
            "eeprom" => address >= 0 && address < Atmega328P.EepromSize ? mcu.Eeprom[address] : (byte)0xFF,
            _ => 0
        };

        /// <summary>What part of the data space an address is in.</summary>
        public static string RegionOf(int address) => address < 0x20 ? "registers" : address < 0x60 ? "io" : address < RamStart ? "extended_io" : "sram";

        /// <summary>The stack's bytes now: from the stack pointer (exclusive) up to RAMEND.</summary>
        public static int StackBytes(Atmega328P mcu) => Math.Max(0, RamEnd - mcu.StackPointer);

        /// <summary>The program's size in flash: up to the last word that is not erased (0xFFFF).</summary>
        public static int ProgramBytes(Atmega328P mcu)
        {
            for (int w = Atmega328P.FlashWords - 1; w >= 0; w--)
                if (mcu.ReadFlashWord(w) != 0xFFFF) return (w + 1) * 2;
            return 0;
        }

        /// <summary>The EEPROM bytes written (not the erased 0xFF).</summary>
        public static int EepromUsed(Atmega328P mcu)
        {
            int n = 0;
            foreach (byte b in mcu.Eeprom)
                if (b != 0xFF) n++;
            return n;
        }

        /// <summary>A run of a space as hex pairs, sixteen to a line ("0100: 42 00 …").</summary>
        public static string Hex(Atmega328P mcu, string space, int from, int length)
        {
            var sb = new StringBuilder();
            for (int a = from; a < from + length; a++)
            {
                if ((a - from) % 16 == 0)
                {
                    if (a > from) sb.Append('\n');
                    sb.Append(a.ToString("X4", CultureInfo.InvariantCulture)).Append(':');
                }

                sb.Append(' ').Append(Read(mcu, space, a).ToString("X2", CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }
    }
}
