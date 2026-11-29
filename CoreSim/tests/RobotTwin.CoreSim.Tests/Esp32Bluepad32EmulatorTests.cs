using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bp32-hci] Bluepad32 in the hardware-compatible mode: the firmware's own Bluepad32 on BTstack over the emulator's
    /// BR/EDR controller, with a DualShock 4 on the world's radio. It takes a real-chip build of the sketch made with
    /// Bluepad32's own core (RW_ESP32_BP32_ELF); without it the test is skipped.
    /// </summary>
    public class Esp32Bluepad32EmulatorTests
    {
        private readonly ITestOutputHelper _out;

        public Esp32Bluepad32EmulatorTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        public sealed class Bp32TheoryAttribute : TheoryAttribute
        {
            public Bp32TheoryAttribute()
            {
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RW_ESP32_BP32_ELF"))) Skip = "RW_ESP32_BP32_ELF verilmedi.";
            }
        }

        private static string Sketch(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Esp32Sketches", name, name + ".ino"));

        /// <summary>
        /// A controller in pairing mode: Bluepad32's periodic inquiry finds it (its class: a gamepad), the host reads its
        /// PnP record (Sony, the model's product ID), opens its HID channels and pairs (a DualSense answers its feature
        /// reports in turn before it is ready); the sketch's onConnected() lights it red and rumbles it; its sticks,
        /// triggers and buttons reach the sketch in Bluepad32's units. Switched off, it leaves; switched on again, it pages
        /// its host by itself and is back without pairing.
        /// </summary>
        [Bp32Theory]
        [InlineData("DualShock 4", "DualShock 4", "054c", "09cc", -508, 1020)]
        [InlineData("DualSense", "DualSense", "054c", "0ce6", -508, 1020)]
        [InlineData("Xbox Wireless", "XBox One", "045e", "02e0", -511, 1023)]   // 16-bit sticks and 10-bit triggers: finer than the Sony pads' 8 bits
        public void Bluepad32OnTheChipPairsWithAControllerAndReadsIt(string model, string name, string vendor, string product, int up, int full)
        {
            string elf = Environment.GetEnvironmentVariable("RW_ESP32_BP32_ELF")!;
            var w = new WorldDocument();
            var esp = w.AddComponent(Lib, Esp32Parts.DevKitCId, new WorldPose());
            esp.Firmware = new FirmwareSource { FileName = "bp32pad.ino", Source = Sketch("bp32pad") };
            esp.Parameters[Esp32Parts.ModeKey] = Esp32Parts.HardwareMode;
            var padObject = w.AddComponent(Lib, WirelessParts.GamepadId, new WorldPose { X = 0.8 });
            padObject.Parameters["model"] = model;
            var image = RobotTwin.CoreSim.Firmware.Esp32.Esp32FlashImage.FromBuild(elf);   // the 2.x core writes no merged image
            var options = new RunnerOptions { Esp32HardwareBuilder = _ => (File.ReadAllBytes(elf), image) };
            using var runner = new WorldRunner(w, options);
            var pad = runner.Radio!.Nodes.OfType<GamepadNode>().Single();
            runner.Step(1.0);
            runner.Radio.StartPairing(pad);
            for (int i = 0; i < 100 && !pad.Connected; i++) runner.Step(0.1);
            runner.Step(0.5);
            string Serial() => string.Concat(runner.ReadSerial(null, false).Values).Replace("\r", "");
            void Dump()
            {
                foreach (var e in runner.DrainEvents()) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
                _out.WriteLine(Serial());
            }

            Dump();
            Assert.True(pad.Connected, pad.Status);
            string text = Serial();
            Assert.Contains("BAGLANDI", text);
            Assert.Contains($"model={name} vid={vendor} pid={product}", text);
            if (vendor == "054c")
            {
                Assert.Equal(255, pad.Feedback.Red);   // setColorLED(255, 0, 0) in the host's output report (an Xbox controller has no lightbar)
                Assert.Equal(0, pad.Feedback.Green);
            }

            Assert.True(pad.Feedback.StrongMotor > 0 || pad.Feedback.WeakMotor > 0, "rumble");

            // the sticks and triggers in Bluepad32's units, as a DualShock 4's 8-bit values give them back
            pad.Input.AxisX = GamepadState.Axis(0.5);
            pad.Input.AxisY = GamepadState.Axis(-1.0);
            pad.Input.Throttle = 1023;
            pad.Input.Set(GamepadState.ButtonA, true);
            runner.Step(0.6);
            Dump();
            var last = Serial().Split('\n').Last(l => l.StartsWith("x=", StringComparison.Ordinal));
            _out.WriteLine(last);
            Assert.Contains($"x=256 y={up}", last);   // a Sony pad: 512·0.5 → 64 + 127 → (191 − 127)·4; −511 → 0 → −508
            Assert.Contains($"gaz={full}", last);     // 1023 → 255 → 1020 on 8 bits
            Assert.Contains("tus=0x0081", last);      // ✕ = A, and R2 pressed sets its digital bit too (as the pads do)

            // switched off it leaves; on again it pages the board and is back, bonded
            pad.PoweredOn = false;
            runner.Step(1.0);
            Assert.False(pad.Connected);
            pad.PoweredOn = true;
            for (int i = 0; i < 50 && !pad.Connected; i++) runner.Step(0.1);
            Dump();
            Assert.True(pad.Connected, pad.Status);
            Assert.Contains("AYRILDI", Serial());
            Assert.Equal(2, Serial().Split(new[] { "BAGLANDI" }, StringSplitOptions.None).Length - 1);
        }
    }
}
