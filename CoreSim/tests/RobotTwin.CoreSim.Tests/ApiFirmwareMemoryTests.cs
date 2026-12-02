using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Firmware;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d8-9] A running ATmega328P's registers and memories through the API: a three-instruction program (LDI r16, 0x42;
    /// STS 0x0100, r16; RJMP .-2) leaves 0x42 in r16 and at the first SRAM byte, takes 8 bytes of flash and no stack.
    /// </summary>
    public class ApiFirmwareMemoryTests
    {
        private const string Program = ":0800000002E400930001FFCFB0\n:00000001FF\n";

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void TheProgramsWritesAreInItsRegistersAndMemory()
        {
            using var s = ApiSnapshotTests.WithFirmware();
            Ok(s, "world.load", "{\"example\":\"servo-arm\"}");
            Ok(s, "firmware.set", "{\"board\":\"O1/U1\",\"hex\":" + JsonValue.Create(Program)!.ToJsonString() + "}");
            Ok(s, "world.reset");
            Ok(s, "sim.step", "{\"dt\":0.001}");

            var regs = Ok(s, "firmware.registers", "{\"board\":\"O1/U1\"}");
            Assert.Equal(0x42, (int)regs["r"]![16]!);
            Assert.Equal(AvrMemory.RamEnd, (int)regs["sp"]!);   // nothing pushed
            Assert.True((long)regs["cycles"]! > 1000);
            Assert.NotNull(regs["io"]!["PORTB"]);

            var sram = Ok(s, "firmware.memory", "{\"board\":\"O1/U1\",\"space\":\"data\",\"from\":256,\"length\":16}");
            Assert.Equal(0x42, (int)sram["bytes"]![0]!);
            Assert.StartsWith("0100: 42", (string)sram["hex"]!);
            Assert.Equal(0, (int)sram["stack_bytes"]!);
            Assert.Equal(8, (int)sram["program_bytes"]!);
            Assert.Equal(0, (int)sram["eeprom_used"]!);

            var flash = Ok(s, "firmware.memory", "{\"space\":\"flash\",\"from\":0,\"length\":8}");
            Assert.Equal(new[] { 0x02, 0xE4, 0x00, 0x93, 0x00, 0x01, 0xFF, 0xCF }, ((JsonArray)flash["bytes"]!).Select(x => (int)x!).ToArray());
            var eeprom = Ok(s, "firmware.memory", "{\"space\":\"eeprom\",\"length\":4}");
            Assert.All((JsonArray)eeprom["bytes"]!, x => Assert.Equal(0xFF, (int)x!));   // erased

            // a space that is not one, an address past the end
            var bad = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"firmware.memory\",\"params\":{\"space\":\"sdram\"}}"))!;
            Assert.NotNull(bad["error"]);
            bad = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"firmware.memory\",\"params\":{\"space\":\"eeprom\",\"from\":1024}}"))!;
            Assert.NotNull(bad["error"]);
        }

        /// <summary>An ESP32 in the hardware-compatible mode is read from its RAM; a peripheral or the flash is not touched.</summary>
        [Fact]
        public void AnEsp32ChipsRamIsReadAndItsPeripheralsAreLeftAlone()
        {
            var soc = new RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc();
            uint at = RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc.DramBase + 0x100;
            soc.Write8(at, 0x5A);
            Assert.Equal((byte)0x5A, soc.Peek(at));
            Assert.Equal((byte)0, soc.Peek(RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc.IramBase));
            Assert.Null(soc.Peek(RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc.PeripheralBase + 0x40000));   // UART0: a read would take a byte
            Assert.Null(soc.Peek(RobotTwin.CoreSim.Firmware.Xtensa.Esp32Soc.DromBase));   // the flash, through the cache
        }

        /// <summary>A board run as a sketch built for this computer (ESP32's fast mode, the Pico, the STM32 boards) has no chip to look into, and says so.</summary>
        [Fact]
        public void ABoardWithoutAnEmulatedChipSaysWhy()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"esp32-quad\",\"firmware\":false}");
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"firmware.memory\",\"params\":{}}"))!;
            Assert.NotNull(r["error"]);
            Assert.Contains("ATmega328P", (string)r["error"]!["message"]!);
        }
    }
}
