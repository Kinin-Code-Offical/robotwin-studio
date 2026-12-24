using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Firmware.Debug;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[esp-elf] A program built outside reaches a world's ESP32, and one that cannot run there is refused with its reason.</summary>
    public class Esp32ProgramFileTests
    {
        private static readonly string Root = Path.Combine(TestTempFolder.Run, "esp-elf");

        private static JsonObject Request(ApiSession s, string method, string p = "{}")
        {
            bool auth = false;
            return (JsonObject)JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}", ref auth)!)!;
        }

        private static JsonNode? Ok(ApiSession s, string method, string p = "{}")
        {
            var r = Request(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"];
        }

        private static ApiSession World(string example)
        {
            Directory.CreateDirectory(Root);
            var s = new ApiSession(new ApiHostOptions { Workspace = Root });
            Ok(s, "world.load", "{\"example\":\"" + example + "\",\"world\":true,\"seed\":3}");
            return s;
        }

        private static string Board(ApiSession s) => (string)Ok(s, "sim.status")!["boards"]![0]!["refdes"]!;

        /// <summary>A small 32-bit ELF: one segment holding <paramref name="code"/> at <paramref name="address"/>, where it starts.</summary>
        private static byte[] Elf(ushort machine, uint address, byte[] code, uint? memory = null)
        {
            const int At = 52 + 32;
            var d = new byte[At + code.Length + 2 * 40];
            void P(int o, uint v) => BitConverter.GetBytes(v).CopyTo(d, o);
            void H(int o, ushort v) => BitConverter.GetBytes(v).CopyTo(d, o);
            new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 1, 1, 1 }.CopyTo(d, 0);
            H(16, 2);
            H(18, machine);
            P(24, address);
            P(28, 52);
            P(32, (uint)(At + code.Length));
            H(42, 32);
            H(44, 1);
            H(46, 40);
            H(48, 2);
            P(52, 1);
            P(56, At);
            P(60, address);
            P(68, (uint)code.Length);
            P(72, memory ?? (uint)code.Length);
            code.CopyTo(d, At);
            return d;
        }

        /// <summary>Goes round on the spot (j .).</summary>
        private static readonly byte[] Loop = { 0x06, 0xFF, 0xFF, 0, 0, 0, 0, 0 };

        private static string Written(string name, byte[] bytes)
        {
            Directory.CreateDirectory(Root);
            File.WriteAllBytes(Path.Combine(Root, name), bytes);
            return name;
        }

        /// <summary>The program given to a world's ESP32 runs on it: only a vehicle's board took one, a world's ran its old sketch on.</summary>
        [Fact]
        public void AWorldsBoardRunsTheProgramItIsGiven()
        {
            using var s = World("esp32-neopixel");
            string board = Board(s);
            Ok(s, "firmware.set", "{\"board\":\"" + board + "\",\"path\":\"" + Written("loop.elf", Elf(94, 0x40080000, Loop)) + "\"}");
            Ok(s, "world.reset");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            var now = Ok(s, "sim.status")!["boards"]![0]!;
            Assert.Equal("loop.elf", (string)now["firmware"]!);
            Assert.True((bool)now["running"]!, now.ToJsonString());
        }

        [Theory]
        [InlineData("riscv.elf", "RISC-V")]
        [InlineData("avr.elf", "AVR")]
        [InlineData("s3.elf", "ESP32-S2, S3")]
        [InlineData("huge.elf", "damaged")]
        [InlineData("cut.elf", "damaged")]
        [InlineData("text.elf", "Not an ELF file")]
        public void AProgramThatCannotRunIsRefusedWithItsReason(string name, string says)
        {
            var bytes = name switch
            {
                "riscv.elf" => Elf(243, 0x40380000, Loop),
                "avr.elf" => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "servo-arm-debug.elf")),
                "s3.elf" => Elf(94, 0x40374000, Loop),
                "huge.elf" => Elf(94, 0x40080000, Loop, 0xFFFFFFFF),
                "cut.elf" => Elf(94, 0x40080000, Loop)[..100],
                _ => new byte[500],
            };
            using var s = World("esp32-neopixel");
            string board = Board(s);
            var refused = Request(s, "firmware.set", "{\"board\":\"" + board + "\",\"path\":\"" + Written(name, bytes) + "\"}")["error"];
            Assert.NotNull(refused);
            Assert.Contains(says, (string)refused!["message"]!);

            // the same program in the board's own setting: the board does not start and says why, the run goes on
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"" + board.Split('/')[0] + "\",\"params\":{\"firmware\":\"" + name + "\"}}]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":2}");
            Assert.False((bool)Ok(s, "sim.status")!["boards"]![0]!["running"]!);
            Assert.Contains(says, ((JsonArray)Ok(s, "events.poll")!).Where(e => (string?)e!["code"] == EventCodes.FirmwareStartFailed).Select(e => (string)e!["message"]!).FirstOrDefault() ?? "no event");
        }

        /// <summary>A HEX is an Uno's, an ESP-IDF program an ESP32's: the wrong one was kept and never ran.</summary>
        [Fact]
        public void EachBoardTakesItsOwnKindOfProgram()
        {
            using var esp = World("esp32-neopixel");
            string hex = Request(esp, "firmware.set", "{\"board\":\"" + Board(esp) + "\",\"hex\":\":00000001FF\"}")["error"]!.ToJsonString();
            Assert.Contains("firmware.build", hex);
            using var uno = World("line-follower");
            string elf = Request(uno, "firmware.set", "{\"board\":\"" + Board(uno) + "\",\"path\":\"" + Written("loop.elf", Elf(94, 0x40080000, Loop)) + "\"}")["error"]!.ToJsonString();
            Assert.Contains("ESP32", elf);
        }

        /// <summary>A damaged program's debug information is refused as damaged, whatever is wrong in it, and takes no more memory than its file is worth.</summary>
        [Fact]
        public void ADamagedElfIsRefusedNotFollowed()
        {
            var good = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "servo-arm-debug.elf"));
            Assert.NotEmpty(FirmwareDebugInfo.FromElf(good).Functions);
            uint[] ends = { 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 0xFFFFFFF0, (uint)good.Length - 1 };
            int read = 0, refused = 0;
            void Try(byte[] d)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                try
                {
                    FirmwareDebugInfo.FromElf(d);
                    read++;
                }
                catch (InvalidDataException)
                {
                    refused++;
                }

                Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 64L << 20);
            }

            for (int o = 16; o < 52; o += 2)
                foreach (uint end in ends)
                {
                    var d = (byte[])good.Clone();
                    BitConverter.GetBytes(end).CopyTo(d, o);
                    Try(d);
                }

            var r = new Random(7);
            for (int i = 0; i < 600; i++)
            {
                var d = (byte[])good.Clone();
                if (i % 3 == 0) d = d[..r.Next(good.Length)];
                else if (i % 3 == 1) for (int k = r.Next(1, 12); k > 0; k--) d[r.Next(d.Length)] = (byte)r.Next(256);
                else BitConverter.GetBytes(ends[r.Next(ends.Length)]).CopyTo(d, r.Next(d.Length - 4));
                Try(d);
            }

            Assert.True(read > 100 && refused > 100, read + " read, " + refused + " refused");
        }

        /// <summary>Many segments that each say they are the whole file: refused instead of copied one after the other (64 000 × the file).</summary>
        [Fact]
        public void SegmentsAreNoMoreThanTheirFile()
        {
            var d = new byte[200_000];
            Elf(94, 0x40080000, Loop).CopyTo(d, 0);
            BitConverter.GetBytes((ushort)5000).CopyTo(d, 44);
            for (int i = 0; i < 5000; i++)
            {
                BitConverter.GetBytes(1u).CopyTo(d, 52 + i * 32);
                BitConverter.GetBytes(0u).CopyTo(d, 52 + i * 32 + 4);
                BitConverter.GetBytes(0x40080000u).CopyTo(d, 52 + i * 32 + 8);
                BitConverter.GetBytes((uint)d.Length).CopyTo(d, 52 + i * 32 + 16);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Throws<InvalidDataException>(() => ElfImage.Read(d));
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 8L << 20);
        }
    }
}
