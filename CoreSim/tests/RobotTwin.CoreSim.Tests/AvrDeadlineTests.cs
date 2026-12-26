using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Firmware;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [avr-vade] The AVR core runs its program on by itself until something falls due in a peripheral: it goes through the very states of
    /// the core that looks at every peripheral and every interrupt after each instruction.
    /// </summary>
    public class AvrDeadlineTests
    {
        private readonly ITestOutputHelper _out;

        public AvrDeadlineTests(ITestOutputHelper output) => _out = output;

        private static string Of(Atmega328P chip) => StateDigest.Hex(StateDigest.Of(new object?[] { chip })[0]);

        private static readonly int[] Registers =
        {
            0x24, 0x25, 0x27, 0x28, 0x2A, 0x2B, 0x23, 0x35, 0x36, 0x37, 0x44, 0x45, 0x46, 0x47, 0x48, 0x4C, 0x4D, 0x4E, 0x5F, 0x60, 0x68, 0x69, 0x6B, 0x6C, 0x6D, 0x6E, 0x6F, 0x70, 0x7A, 0x7C, 0x80, 0x81, 0x84,
            0x85, 0x86, 0x87, 0x88, 0x89, 0x8A, 0x8B, 0xB0, 0xB1, 0xB2, 0xB3, 0xB4, 0xB8, 0xB9, 0xBB, 0xBC, 0xC0, 0xC1, 0xC2, 0xC4, 0xC6, 0x3F, 0x40, 0x41, 0x3D, 0x53
        };

        /// <summary>A program of any instructions and any register writes, with returning interrupts: few writes, so that the timers run through their modes between them.</summary>
        private static Atmega328P Chip(int seed)
        {
            var rnd = new Random(seed);
            var chip = new Atmega328P();
            var words = new List<ushort>();
            for (int i = 0; i < 0x34; i++) words.Add(i == 0 ? (ushort)0xC033 : (ushort)0x9518);
            double busy = rnd.NextDouble();
            while (words.Count < 1500)
            {
                double kind = rnd.NextDouble();
                if (kind < 0.02 + 0.1 * busy)
                {
                    int at = Registers[rnd.Next(Registers.Length)], v = rnd.Next(256);
                    if (at is 0x47 or 0x48 or 0xB3 or 0xB4 or 0x88 or 0x8A or 0x86 && rnd.Next(2) == 0) v = rnd.Next(4);   // tops and matches near the bottom
                    if (at is 0x45 or 0x81 or 0xB1 && rnd.Next(2) == 0) v = v & 0xF8 | rnd.Next(1, 4);
                    if (at is 0x89 or 0x8B or 0x87 or 0x85) v = rnd.Next(3);
                    if (at == 0xBC) v |= 0x84;
                    if (at == 0xC4) v = rnd.Next(12);
                    if (at == 0x7A) v = v & 0xF8 | rnd.Next(1, 5);
                    if (at == 0xB8) v = rnd.Next(8);
                    if (at == 0x60) v = rnd.Next(4) == 0 ? 0x48 : 0;
                    words.Add((ushort)(0xE000 | (v & 0xF0) << 4 | v & 0xF));
                    words.Add(0x9300);
                    words.Add((ushort)at);
                }
                else if (kind < 0.25)
                {
                    words.Add(0x9110);
                    words.Add((ushort)Registers[rnd.Next(Registers.Length)]);
                    words.Add(0x9310);
                    words.Add((ushort)(0x100 + rnd.Next(0x700)));
                }
                else if (kind < 0.28) words.Add(rnd.Next(3) == 0 ? (ushort)0x94F8 : (ushort)0x9478);                          // cli, sei
                else if (kind < 0.29) words.Add(rnd.Next(2) == 0 ? (ushort)0x9588 : (ushort)0x95A8);                          // sleep, wdr
                else if (kind < 0.36) words.Add((ushort)(0xF000 | rnd.Next(2) << 10 | rnd.Next(1, 4) << 3 | rnd.Next(8)));    // a short branch on any flag
                else if (kind < 0.42) words.Add((ushort)(0x9800 | rnd.Next(4) << 8 | new[] { 0x05, 0x0B, 0x15, 0x1D, 0x04, 0x03 }[rnd.Next(6)] << 3 | rnd.Next(8)));   // cbi, sbic, sbi, sbis
                else words.Add((ushort)rnd.Next(0x0C00, 0x3000));                                                            // arithmetic on any registers
            }

            words.Add((ushort)(0xC000 | (0x34 - words.Count - 1) & 0xFFF));
            chip.LoadProgram(words.ToArray());
            for (int i = 0; i < 20; i++) chip.SetPinInput(i, rnd.Next(2) == 0);
            for (int i = 0; i < 8; i++) chip.SetAnalogInput(i, rnd.NextDouble() * 5);
            chip.WriteSerial("typed at the monitor " + seed);
            for (int i = 0; i < 60; i++) chip.QueuePinInput(rnd.Next(20), rnd.Next(2) == 0, (ulong)rnd.Next(200000));
            chip.RecordPortWrites = true;
            return chip;
        }

        [Fact]
        public void AnyProgramGoesThroughTheSameStatesFromDeadlineToDeadline()
        {
            int slices = 0, sent = 0, slept = 0, matched = 0;
            for (int seed = 0; seed < 400; seed++)
            {
                Atmega328P free = Chip(seed), judge = Chip(seed);
                var rnd = new Random(seed);
                for (int k = 0; k < 40; k++, slices++)
                {
                    int cycles = rnd.Next(1, 12000);
                    free.RunCycles(cycles);
                    Atmega328P.OneByOne = true;
                    judge.RunCycles(cycles);
                    Atmega328P.OneByOne = false;
                    Assert.Equal(judge.Cycles, free.Cycles);
                    if (Of(judge) != Of(free)) Assert.Fail($"seed {seed}, slice {k}: " + StateDiff.Of(judge, free, "chip", 0).FirstKey);
                    slept += judge.IsSleeping ? 1 : 0;
                    for (int at = 0x35; at <= 0x37; at++) matched |= judge.ReadData(at) << (8 * (at - 0x35));
                }

                sent += judge.ReadSerial().Length;
            }

            _out.WriteLine($"{slices} slices, {sent} characters sent, asleep at the end of {slept}, timer flags seen {matched:X6}");
            Assert.True(sent > 100 && slept > 100 && (matched & 0x070707) == 0x070707);
        }

        /// <summary>The library's own sketches: what each sends, where it stands and all its registers after a second.</summary>
        [Theory]
        [InlineData("servo-sweep.hex")]
        [InlineData("z-axis-stepper.hex")]
        [InlineData("line-follower.hex")]
        [InlineData("obstacle-avoider.hex")]
        [InlineData("i2c-displays.hex")]
        [InlineData("blink-serial.hex")]
        public void ASketchRunsTheSame(string program)
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "Studio", "RobotWin.Studio", "Firmware"))) d = d.Parent;
            string hex = File.ReadAllText(Path.Combine(d!.FullName, "Studio", "RobotWin.Studio", "Firmware", program));
            var took = new double[2];
            var ends = new string[2];
            for (int way = 0; way < 2; way++)
            {
                var chip = new Atmega328P();
                chip.LoadHex(hex);
                Atmega328P.OneByOne = way == 0;
                var clock = Stopwatch.StartNew();
                for (int k = 0; k < 20000; k++) chip.RunCycles(800);
                took[way] = clock.Elapsed.TotalMilliseconds;
                Atmega328P.OneByOne = false;
                ends[way] = Of(chip) + chip.ReadSerial();
            }

            _out.WriteLine($"{program}: a second took {took[0]:F0} ms looking after each instruction, {took[1]:F0} ms from deadline to deadline");
            Assert.Equal(ends[0], ends[1]);
        }
    }
}
