using System;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Firmware.Xtensa;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;
using ScriptedHost = RobotTwin.CoreSim.Tests.BtClassicControllerTests.Host;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bp32-hci] The emulated controller standing in for a DualShock 4, with the test as the host (as Bluepad32 on BTstack
    /// drives it): the inquiry filter on the gamepad class, the PnP record, the HID channels, the basic report until a
    /// feature read, the full 0x11 report with its CRC-32, the calibration feature report and the output report's lightbar
    /// and motors.
    /// </summary>
    public class BtGamepadControllerTests
    {
        private static readonly byte[] Espressif = { 0x24, 0x0A, 0xC4 };

        private static uint Crc32(byte[] data)
        {
            uint c = 0xFFFFFFFFu;
            foreach (byte b in data)
            {
                c ^= b;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
            }

            return ~c;
        }

        [Fact]
        public void ADualShock4AnswersAsBluepad32ExpectsIt()
        {
            var m = new RadioMedium();
            var board = m.Add(new Esp32RadioNode("b", "b", WorldRadio.MacFor("b", Espressif)));
            var slave = m.Add(new Esp32RadioNode("s", "s", WorldRadio.MacFor("s", Espressif)));
            slave.Position = () => new Vec3(1.0, 0, 0);
            m.SppBegin(slave, false, "Seri", 0);   // a serial slave nearby: not a gamepad, the filter keeps it out
            var pad = m.Add(new GamepadNode("p", "Kumanda", new byte[] { 0xA0, 0xAB, 0x51, 1, 2, 3 }, GamepadModel.DualShock4));
            pad.Position = () => new Vec3(0.8, 0, 0);
            m.StartPairing(pad);
            var h = new ScriptedHost(new Esp32HciController(new MediumWifiNetwork(m, board))) { Tick = t => m.Advance(t, 0.0005) };   // the links' upkeep: the reports' delivery
            var bd = BtClassicControllerTests.Bd(pad.Mac);
            h.Cmd(0x0C45, 2);
            h.Cmd(0x0C56, 1);
            h.Cmd(0x0C05, 0x01, 0x01, 0x00, 0x05, 0x00, 0x00, 0x1F, 0x00);   // inquiry results: peripherals only (Bluepad32's filter)

            h.Cmd(0x0401, 0x33, 0x8B, 0x9E, 3, 0);
            h.Run(1.3);
            var found = h.Event(0x2F);
            Assert.Equal(bd, found.Skip(1).Take(6).ToArray());
            Assert.Equal(new byte[] { 0x08, 0x25, 0x00 }, found.Skip(9).Take(3).ToArray());   // a peripheral, a gamepad
            Assert.Equal("Wireless Controller", Encoding.ASCII.GetString(found, 17, found[15] - 1));
            Assert.False(h.Has(0x2F));   // the serial slave was filtered out

            h.Cmd(0x0405, bd.Concat(new byte[] { 0x18, 0xCC, 1, 0, 0, 0, 1 }).ToArray());
            h.Run(0.2);
            var cc = h.Event(0x03);
            Assert.Equal(0, cc[0]);
            int handle = cc[1] | cc[2] << 8;

            // the PnP record: Sony's vendor ID, the DualShock 4's product ID
            int sdp = BtClassicControllerTests.Channel(h, handle, 1, 0x40);
            h.Acl(handle, sdp, 0x06, 0, 1, 0, 15, 0x35, 3, 0x19, 0x12, 0x00, 0x01, 0x00, 0x35, 5, 0x0A, 0, 0, 0xFF, 0xFF, 0);
            h.Run(0.01);
            var pnp = BitConverter.ToString(h.Frames(0x40).Single());
            Assert.Contains("09-02-01-09-05-4C", pnp);
            Assert.Contains("09-02-02-09-09-CC", pnp);

            // the HID channels: with both open the pad takes the board's slot and reports, the basic report first
            int control = BtClassicControllerTests.Channel(h, handle, 0x11, 0x41);
            Assert.False(pad.Connected);
            int interrupt = BtClassicControllerTests.Channel(h, handle, 0x13, 0x42);
            Assert.True(pad.Connected);
            Assert.Equal(board.BluetoothMacText, pad.BondedHost);
            pad.Input.AxisX = 512;
            pad.Input.Throttle = 1023;
            pad.Input.Set(GamepadState.ButtonY, true);
            h.Run(0.05);
            var basic = h.Frames(0x42).Last();
            Assert.Equal(new byte[] { 0xA1, 0x01, 255, 127, 127, 127 }, basic.Take(6).ToArray());
            Assert.Equal(0x88, basic[6]);   // hat centred, triangle
            Assert.Equal(255, basic[10]);   // R2

            // a feature read (the calibration) turns it to the full report
            h.Acl(handle, control, 0x43, 0x02);
            h.Run(0.01);
            var calibration = h.Frames(0x41).Single();
            Assert.Equal(38, calibration.Length);   // 0xA3 and the 37-octet report
            Assert.Equal(new byte[] { 0xA3, 0x02 }, calibration.Take(2).ToArray());
            Assert.Equal(540, BitConverter.ToInt16(calibration, 20));   // gyro speed plus
            Assert.Equal(8192, BitConverter.ToInt16(calibration, 24));  // accel X plus
            h.Run(0.02);
            var full = h.Frames(0x42).Last();
            Assert.Equal(79, full.Length);
            Assert.Equal(new byte[] { 0xA1, 0x11, 0xC0 }, full.Take(3).ToArray());
            Assert.Equal(255, full[4]);   // LX
            Assert.Equal(255, full[12]);  // R2
            Assert.Equal(0x08, full[9] & 0x08);   // R2's digital bit
            Assert.Equal(Crc32(full.Take(75).ToArray()), BitConverter.ToUInt32(full, 75));   // over 0xA1 and the report

            // the host's output report: lightbar and motors
            var output = new byte[79];
            output[0] = 0xA2;
            output[1] = 0x11;
            output[2] = 0xC4;
            output[4] = 0x07;
            output[7] = 0x40;
            output[8] = 0x80;
            output[9] = 255;
            h.Acl(handle, interrupt, output);
            h.Run(0.01);
            Assert.Equal(255, pad.Feedback.Red);
            Assert.Equal(0, pad.Feedback.Green);
            Assert.Equal(0x40, pad.Feedback.WeakMotor);
            Assert.Equal(0x80, pad.Feedback.StrongMotor);

            // the host disconnects: the pad leaves the slot
            h.Cmd(0x0406, (byte)handle, (byte)(handle >> 8), 0x13);
            h.Run(0.01);
            Assert.False(pad.Connected);
        }
    }
}
