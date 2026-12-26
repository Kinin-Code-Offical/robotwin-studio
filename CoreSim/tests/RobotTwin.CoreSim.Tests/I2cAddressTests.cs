using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[i2c-adres] Modules at one address on one bus: the lines are open drain, so all of them answer, and fault finding tells of it.</summary>
    public class I2cAddressTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        private sealed class Says : II2cDevice
        {
            private readonly byte _value;

            public Says(byte value) => _value = value;

            public byte Address => 0x40;
            public bool On { get; set; } = true;
            public List<byte> Took { get; } = new List<byte>();
            public int Stops { get; private set; }
            public bool Start(bool read) => On;
            public bool Write(byte value) { Took.Add(value); return value != 0xEE; }
            public byte Read(bool ack) => _value;
            public void Stop() => Stops++;
        }

        [Fact]
        public void ABitReadIsOneOnlyWhereEveryDeviceLetsTheLineGo()
        {
            var bus = new I2cBus();
            var a = new Says(0b1100_1010);
            var b = new Says(0b1010_1100);
            bus.Devices.AddRange(new[] { a, b });
            Assert.True(bus.BeginTransfer(0x40, false));
            Assert.True(bus.WriteByte(7));
            Assert.False(bus.WriteByte(0xEE));   // nobody takes it
            Assert.True(bus.BeginTransfer(0x40, true));
            Assert.Equal(0b1000_1000, bus.ReadByte(true));
            bus.EndTransfer();
            Assert.Equal(new byte[] { 7, 0xEE }, a.Took);
            Assert.Equal(a.Took, b.Took);
            Assert.Equal((2, 2), (a.Stops, b.Stops));

            a.On = false;   // without its supply it is not in the other's way
            Assert.True(bus.BeginTransfer(0x40, true));
            Assert.Equal(0b1010_1100, bus.ReadByte(false));
            b.On = false;
            Assert.False(bus.BeginTransfer(0x40, true));
            Assert.Equal(0xFF, bus.ReadByte(false));
            Assert.False(bus.BeginTransfer(0x41, false));
        }

        private static void Wire(Schematic sch, SchematicPart part, string pins)
        {
            foreach (var pair in pins.Split(' '))
            {
                var at = pair.Split(':');
                VehicleTemplates.Tie(sch, Lib, part, at[0], at[1]);
            }
        }

        private static (Schematic Sheet, SchematicPart Board, SchematicPart[] Modules) OnAnUno(params (string Preset, string More)[] modules)
        {
            var sch = new Schematic();
            var uno = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            Wire(sch, uno, "A4:SDA A5:SCL 5V:5V GND1:GND");
            var all = modules.Select((m, i) =>
            {
                var part = sch.AddPart(Lib, m.Preset, new GridPoint(400 + 200 * i, 0));
                Wire(sch, part, "SDA:SDA SCL:SCL GND:GND" + m.More);
                return part;
            }).ToArray();
            VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "GND");
            return (sch, uno, all);
        }

        private const string Fed = " VCC:5V";

        /// <summary>What is told of the drawing, and of the same circuit running.</summary>
        private static Diagnosis[] Told(Schematic sch, bool running)
        {
            if (!running) return CircuitDiagnostics.Analyze(sch, Lib).Where(d => d.Code == "I2C_ADDRESS_SHARED").ToArray();
            using var r = new CircuitRunner(sch);
            r.Step(0.05);
            return r.Diagnose().Where(d => d.Code == "I2C_ADDRESS_SHARED").ToArray();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoSensorsAtOneAddressAreToldOf(bool running)
        {
            var (sch, _, two) = OnAnUno(("gy-521", Fed), ("gy-521", Fed));
            var told = Assert.Single(Told(sch, running));
            Assert.Equal(DiagnosisSeverity.Warning, told.Severity);
            Assert.Equal(two.Select(p => p.RefDes), told.Parts);
            var english = told.InEnglish();
            Assert.Equal($"{two[0].RefDes}, {two[1].RefDes}: the same I²C address (0x68)", english.Title);
            Assert.Equal("They all answer at once, and the bytes that are read are mixed.", english.Detail);
            Assert.Equal($"{two[1].RefDes}: set its I²C address to 0x69.", english.Suggestion);

            two[1].Parameters["address"] = "0x69";
            Assert.Empty(Told(sch, running));
        }

        [Theory]
        [InlineData("AD0:5V", false)]
        [InlineData("AD0:5V", true)]
        [InlineData("AD0:GND", false)]
        [InlineData("AD0:GND", true)]
        public void AD0TellsThemApart(string ad0, bool running)
        {
            var (sch, _, _) = OnAnUno(("gy-521", Fed), ("gy-521", Fed + " " + ad0));
            Assert.Equal(ad0 == "AD0:GND" ? 1 : 0, Told(sch, running).Length);
        }

        /// <summary>A compass has only the one address; a barometer and a depth sensor share theirs.</summary>
        [Theory]
        [InlineData("gy-271", "gy-271", "connect one of them to another I²C bus")]
        [InlineData("gy-bmp280", "ms5837", "set its I²C address to 0x77")]
        [InlineData("gy-bmp280", "gy-271", null)]
        [InlineData("oled-128x64", "gy-521", null)]
        public void WhatToDoDependsOnTheParts(string one, string other, string? says)
        {
            var (sch, _, _) = OnAnUno((one, Fed), (other, Fed));
            var told = Told(sch, false);
            if (says == null) Assert.Empty(told);
            else Assert.Contains(says, Assert.Single(told).InEnglish().Suggestion, StringComparison.Ordinal);
        }

        /// <summary>Two displays at one address are a way to show the same twice.</summary>
        [Fact]
        public void TwoDisplaysShowTheSamePicture()
        {
            var (sch, uno, two) = OnAnUno(("oled-128x64", Fed), ("oled-128x64", Fed));
            var package = new ProjectPackage { Schematic = sch };
            package.Firmware.Add(new FirmwareSource
            {
                BoardRefDes = uno.RefDes, FileName = "I2cSsd1306.ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "I2cSsd1306.ino.hex"))
            });
            using var r = new CircuitRunner(sch, package, new RunnerOptions());
            for (int i = 0; i < 100; i++) r.Step(0.01);
            var shown = two.Select(p => (Ssd1306)r.I2cDevice(p.RefDes)!).Select(d => Enumerable.Range(0, 128 * 64).Select(k => d.GetPixel(k % 128, k / 128)).ToArray()).ToArray();
            Assert.Contains(true, shown[0]);
            Assert.Equal(shown[0], shown[1]);
            var told = Assert.Single(r.Diagnose(), d => d.Code == "I2C_ADDRESS_SHARED");
            Assert.Equal((DiagnosisSeverity.Info, "They all show the same picture."), (told.Severity, told.InEnglish().Detail));
        }

        /// <summary>One without its supply does not answer: the other is read, and nothing is mixed.</summary>
        [Fact]
        public void AModuleWithoutSupplyIsNotInTheWay()
        {
            var (sch, uno, two) = OnAnUno(("gy-521", ""), ("gy-521", Fed));
            var package = new ProjectPackage { Schematic = sch };
            package.Firmware.Add(new FirmwareSource
            {
                BoardRefDes = uno.RefDes, FileName = "I2cMpu6050.ino.hex", Hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "I2cMpu6050.ino.hex"))
            });
            using var r = new CircuitRunner(sch, package, new RunnerOptions());
            for (int i = 0; i < 20; i++) r.Step(0.01);
            Assert.Contains("WHO=68", string.Concat(r.ReadSerial(null, true).Values), StringComparison.Ordinal);
            Assert.DoesNotContain(r.Diagnose(), d => d.Code == "I2C_ADDRESS_SHARED");
        }

        /// <summary>On SPI the same two pins are the clock and the data in: two barometers there share them and have a select of their own.</summary>
        [Fact]
        public void TwoBarometersOnSpiAreNoneOfThis()
        {
            var sch = new Schematic();
            var uno = sch.AddPart(Lib, "arduino-uno", new GridPoint(0, 0));
            Wire(sch, uno, "D13:SCK D11:MOSI D12:MISO D10:CS0 D9:CS1 5V:5V GND1:GND");
            for (int i = 0; i < 2; i++) Wire(sch, sch.AddPart(Lib, "gy-bmp280", new GridPoint(400 + 200 * i, 0)), $"SCL:SCK SDA:MOSI SDO:MISO CSB:CS{i} VCC:5V GND:GND");
            VehicleTemplates.Tie(sch, Lib, sch.AddPart(Lib, "gnd", new GridPoint(0, 60)), "GND", "GND");
            Assert.Empty(Told(sch, false));
            Assert.Empty(Told(sch, true));
        }

        [Fact]
        public void InAWorldTheCablesMakeTheBus()
        {
            var w = new WorldDocument();
            var uno = w.AddComponent(Lib, "arduino-uno", new WorldPose { Z = 10 });
            uno.IsStatic = true;
            for (int i = 0; i < 2; i++)
            {
                var imu = w.AddComponent(Lib, "gy-521", new WorldPose { Y = 120, X = 80 * i, Z = 10 });
                imu.IsStatic = true;
                foreach (var (a, b) in new[] { ("5V", "VCC"), ("GND1", "GND"), ("A4", "SDA"), ("A5", "SCL") })
                    w.Connect(new CableEnd { ObjectId = uno.Id, Pin = a }, new CableEnd { ObjectId = imu.Id, Pin = b });
            }

            using var r = new WorldRunner(w, new RunnerOptions());
            r.Step(0.05);
            Assert.Equal(2, Assert.Single(r.Diagnose(), d => d.Code == "I2C_ADDRESS_SHARED").Parts.Count);
        }
    }
}
