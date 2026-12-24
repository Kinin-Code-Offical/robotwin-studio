using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ekran-besleme] A module that loses its supply forgets what it was told: a display goes dark, a sensor's settings are gone.</summary>
    public class DisplaySupplyTests
    {
        private static JsonObject Ask(ApiSession s, string method, string parameters = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + parameters + "}")!)!;
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            return (JsonObject)r["result"]!;
        }

        [Fact]
        public void ADisplayWithoutItsSupplyIsDarkAndForgetsItsPicture()
        {
            var host = new ApiHostOptions();
            host.FirmwareSearchPath.Add(AvrHeadlessBuildTests.FirmwareFolder());
            using var api = new ApiSession(host);
            Ask(api, "world.load", "{\"example\":\"displays\"}");
            var run = (WorldRunner)api.Runner!;
            var world = run.World;
            string lcd = world.Objects.Single(o => o.PresetId == "lcd1602-i2c").Id, oled = world.Objects.Single(o => o.PresetId == "oled-128x64").Id;
            JsonNode Read(string id) => Assert.Single(Ask(api, "display.read", "{\"display\":\"" + id + "\",\"rows\":true}")["displays"]!.AsArray())!;
            Assert.All(Ask(api, "display.read")["displays"]!.AsArray(), d => Assert.False((bool)d!["powered"]!));   // (nothing has run yet)

            run.Step(1.0);
            var text = Read(lcd);
            Assert.True((bool)text["powered"]!);
            Assert.Equal(1.0, (double)text["light"]!);
            Assert.Equal(2, text["text"]!.AsArray().Count);
            Assert.NotEqual(string.Empty, (string)text["text"]![0]!);
            var picture = Read(oled);
            Assert.Equal(64, picture["rows"]!.AsArray().Count);
            Assert.Equal((int)picture["lit"]!, picture["rows"]!.AsArray().Sum(r => ((string)r!).Count(c => c == '#')));
            Assert.True((int)picture["lit"]! > 200);

            // a picture without a window shows the glass as it is: how much of the view from above is the backlight's blue
            var at = run.Physics.PoseOf(lcd)!.Value.Position;
            int Blue()
            {
                var shot = Ask(api, "render.frame", FormattableString.Invariant($"{{\"eye\":[{at.X},{at.Y - 0.001},{at.Z + 0.2}],\"target\":[{at.X},{at.Y},{at.Z}],\"width\":120,\"height\":80,\"fov_deg\":50,\"samples\":1}}"));
                byte[] rgb = Convert.FromBase64String((string)shot["data"]!);
                return Enumerable.Range(0, rgb.Length / 3).Count(i => rgb[3 * i + 2] > 140 && rgb[3 * i + 2] > rgb[3 * i] + 25);
            }

            int lit = Blue();

            // its supply wire comes out: the other display goes on
            var wire = run.Circuit!.CableDevices[world.Cables.Single(c => c.B.ObjectId == lcd && c.B.Pin == "VCC").Id];
            double joined = wire.Resistance;
            wire.Resistance = 1e12;
            run.Step(0.01);
            var dark = Read(lcd);
            Assert.False((bool)dark["powered"]!);
            Assert.Equal((0, 0.0), ((int)dark["lit"]!, (double)dark["light"]!));
            Assert.All(dark["text"]!.AsArray(), line => Assert.Equal(string.Empty, (string)line!));
            Assert.True((int)Read(oled)["lit"]! > 200);

            int off = Blue();
            Assert.True(lit > 150 && off < 0.2 * lit, $"{lit} blue pixels lit, {off} off");

            // and goes back in: nobody has told the display to start again
            wire.Resistance = joined;
            run.Step(0.002);
            Assert.True((bool)Read(lcd)["powered"]!);
            Assert.NotEqual((string)text["text"]![0]!, (string)Read(lcd)["text"]![0]!);
        }

        [Fact]
        public void ASensorForgetsItsRegistersWithItsSupply()
        {
            bool on = true;
            var imu = new Mpu6050();
            var air = new Bmp280(0x76, () => 101325, () => 20);
            var can = new Mcp2515(null, () => 0);
            var watch = new SupplyWatch();
            foreach (var chip in new object[] { imu, air, can, new object() }) watch.Add(chip, () => on);
            Assert.False(imu.Supplied);
            watch.Look();
            Assert.True(imu.Supplied && air.Supplied && can.Supplied);

            imu.Start(false);
            imu.Write(Mpu6050.PwrMgmt1);
            imu.Write(0);   // out of its sleep
            imu.Stop();
            can.Select(true);
            foreach (byte b in new byte[] { 0x02, Mcp2515.CanCtrl, 0x00 }) can.Transfer(b);   // WRITE CANCTRL: normal mode
            can.Select(false);
            watch.Look();
            Assert.Equal((0, 0), ((int)imu.PeekRegister(Mpu6050.PwrMgmt1), can.Mode));

            on = false;
            watch.Look();
            on = true;
            watch.Look();
            Assert.Equal((0x40, 4), ((int)imu.PeekRegister(Mpu6050.PwrMgmt1), can.Mode));   // asleep, and in its configuration mode
        }
    }
}
