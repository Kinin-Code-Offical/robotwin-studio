using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[nucleo-uc] A module may be on any pin that a board's program numbers: a Nucleo's A2–A5 are its D48–D51.</summary>
    public class BoardPinReachTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        [Theory]
        [InlineData("stm32-nucleo-f401re", 45)]
        [InlineData("stm32-bluepill", 30)]
        [InlineData("esp32-devkitc", 20)]
        [InlineData("rpi-pico", 22)]
        public void AModuleAndALedStripAnswerOnEveryPin(string preset, int atLeast)
        {
            var stm = Stm32Parts.Board(preset);
            string? Name(int g) => stm != null ? stm.PinName(g) : (preset == "rpi-pico" ? "GP" : "IO") + g;
            var has = new HashSet<string>(Lib.Get(Lib.Presets.First(p => p.Id == preset).PartId).Pins.Select(p => p.Name));
            var pins = Enumerable.Range(0, stm?.Digital.Count ?? 48).Where(g => Name(g) is { } n && has.Contains(n)).ToList();
            Assert.True(pins.Count >= atLeast, $"{pins.Count} pins");
            foreach (int at in pins)
            {
                var bus = pins.Where(g => g != at).Take(3).ToList();
                var sch = new Schematic();
                var board = sch.AddPart(Lib, preset, new GridPoint(0, 0));
                var adc = sch.AddPart(Lib, "mcp3008", new GridPoint(400, 0));
                var strip = sch.AddPart(Lib, "ws2812-8", new GridPoint(400, 400));
                foreach (var (part, pin, g) in new[] { (adc, "CLK", bus[0]), (adc, "DIN", bus[1]), (adc, "DOUT", bus[2]), (adc, "CS", at), (strip, "DIN", at) })
                {
                    VehicleTemplates.Tie(sch, Lib, board, Name(g)!, "G" + g);
                    VehicleTemplates.Tie(sch, Lib, part, pin, "G" + g);
                }

                var c = CircuitCompiler.Compile(sch, Lib);
                int Node(int g) => Name(g) is { } n && has.Contains(n) ? c.PinNode(board.RefDes, n) : -1;
                var parts = sch.Parts.Select(p => (p.RefDes, Lib.Get(p.PartId), (IReadOnlyDictionary<string, string>)new Dictionary<string, string>())).ToList();
                var slave = Assert.Single(SpiWiring.Attach(parts, c.PinNode, Node, n => new HashSet<int> { n }, _ => true, new SpiWiring.Context()));
                Assert.Equal((bus[0], bus[1], bus[2], at), (slave.Sck, slave.Mosi, slave.Miso, slave.Cs));
                var led = Assert.Single(LedStripWiring.Attach(parts.Select(p => (p.RefDes, p.Item2)), c.PinNode, Node, n => new HashSet<int> { n },
                    id => c.Circuit.Devices.OfType<Ws2812Load>().FirstOrDefault(d => c.PartOf(d) == id)));
                Assert.Equal(at, led.Gpio);
            }
        }
    }
}
