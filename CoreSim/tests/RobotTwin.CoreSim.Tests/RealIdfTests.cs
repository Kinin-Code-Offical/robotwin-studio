using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d8-3] A program built with ESP-IDF itself (tools/espidf/hello: app_main, gpio_set_level, vTaskDelay, printf; CI's
    /// espidf job builds it with idf.py in Espressif's image and gives its project folder in RW_ESP32_IDF_PROJECT) runs on an
    /// ESP32 board of a circuit as the real chip would: its console comes out of UART0 and its GPIO2 blinks every 100 ms.
    /// Without the variable it says so and checks nothing; finding the .elf in a project folder is checked either way.
    /// </summary>
    public class RealIdfTests
    {
        private readonly ITestOutputHelper _out;

        public RealIdfTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void AProjectsElfIsFoundByItsFolderItsDescriptionOrItself()
        {
            string root = Path.Combine(Path.GetTempPath(), "rw-idf-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string build = Path.Combine(root, "build");
            Directory.CreateDirectory(build);
            try
            {
                File.WriteAllText(Path.Combine(root, "CMakeLists.txt"), "cmake_minimum_required(VERSION 3.16)\ninclude($ENV{IDF_PATH}/tools/cmake/project.cmake)\nproject(blink)\n");
                File.WriteAllBytes(Path.Combine(build, "blink.elf"), new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F' });
                File.WriteAllBytes(Path.Combine(build, "bootloader.elf"), new byte[] { 0x7F });
                Assert.True(EspIdfProject.IsProject(root));
                Assert.EndsWith("blink.elf", EspIdfProject.Find(root)!.Value.Elf);   // the folder: its one application .elf
                File.WriteAllText(Path.Combine(build, "project_description.json"), "{\"app_elf\": \"blink.elf\", \"build_dir\": \"/somewhere/else\"}");
                Assert.EndsWith("blink.elf", EspIdfProject.Find(root)!.Value.Elf);   // the description, its build folder moved
                Assert.Null(EspIdfProject.Find(root)!.Value.Image);
                File.WriteAllBytes(Path.Combine(build, "flash_image.bin"), new byte[] { 0xE9 });
                Assert.EndsWith("flash_image.bin", EspIdfProject.Find("elf:" + Path.Combine(build, "blink.elf"))!.Value.Image);
                Assert.Null(EspIdfProject.Find(Path.Combine(root, "nothing.hex")));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void AnEspIdfProgramRunsOnTheEmulatedChip()
        {
            string? project = Environment.GetEnvironmentVariable("RW_ESP32_IDF_PROJECT");
            if (string.IsNullOrEmpty(project))
            {
                _out.WriteLine("RW_ESP32_IDF_PROJECT is not set: no ESP-IDF build here (CI's espidf job makes one)");
                return;
            }

            var lib = PartLibrary.Default;
            var s = new Schematic { Title = "ESP-IDF hello" };
            var board = s.AddPart(lib, Esp32Parts.DevKitCId, new GridPoint(0, 0));
            board.Parameters["firmware"] = project;
            using var r = new CircuitRunner(s);
            Assert.Contains(r.Boards, b => b.Running && b.Firmware.EndsWith(".elf", StringComparison.OrdinalIgnoreCase));
            int edges = 0;
            bool? last = null;
            for (int i = 0; i < 150; i++)   // 1.5 s, sampled every 10 ms
            {
                r.Step(0.01);
                bool high = r.Compiled!.PinVoltage(r.Simulator!, board.RefDes, "IO2") > 1.65;
                if (last != null && high != last) edges++;
                last = high;
            }

            string console = string.Join("", r.ReadSerial(null, false).Values);
            _out.WriteLine($"GPIO2 changed {edges} times in 1.5 s; console: {console.Replace("\n", " | ")}");
            Assert.Contains("rw idf hello: app_main", console);
            Assert.Contains("blink 5", console);
            Assert.InRange(edges, 10, 16);   // every 100 ms, after the boot
        }
    }
}
