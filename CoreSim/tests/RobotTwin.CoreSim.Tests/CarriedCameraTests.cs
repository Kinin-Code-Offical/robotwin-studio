using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[arac-kamera] A camera module on a vehicle or on a bare circuit is the one a world has: a sketch gets its frames, and so does the API.</summary>
    public class CarriedCameraTests
    {
        private readonly ITestOutputHelper _out;

        public CarriedCameraTests(ITestOutputHelper output) => _out = output;

        private const double RoomX = 3.2, RoomY = 2.4, Wall = 0.3;

        private static Schematic Drawing(out SchematicPart camera, string? sketch = null, bool supplied = true, Action<SchematicPart>? set = null)
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            sch.Assembly = null;
            foreach (var p in sch.Parts)
                foreach (var key in p.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => kv.Key).ToList()) p.Parameters.Remove(key);
            camera = sch.AddPart(lib, "cam-ov2640", new GridPoint(200, 200));
            set?.Invoke(camera);
            var v = sch.AddPart(lib, "dc-source", new GridPoint(240, 200));
            v.Parameters["voltage"] = "3.3";
            if (supplied) VehicleTemplates.Tie(sch, lib, camera, "VCC", "CAM_V");
            VehicleTemplates.Tie(sch, lib, v, "+", "CAM_V");
            VehicleTemplates.Tie(sch, lib, camera, "GND", "GND");
            VehicleTemplates.Tie(sch, lib, v, "-", "GND");
            if (sketch == null) return sch;
            var esp = sch.AddPart(lib, Esp32Parts.DevKitCId, new GridPoint(300, 200));
            string file = Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "robotwin-arac-kamera-" + Guid.NewGuid().ToString("N").Substring(0, 8))).FullName, "kamera.ino");
            File.WriteAllText(file, sketch);
            esp.Parameters["firmware"] = file;
            VehicleTemplates.Tie(sch, lib, esp, "3V3", "CAM_V");
            VehicleTemplates.Tie(sch, lib, esp, "GND1", "GND");
            return sch;
        }

        private static Schematic Rover(Schematic sch, AssemblyDocument? doc = null)
        {
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, PartLibrary.Default, doc ?? new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = RoomX, Depth = RoomY, WallHeight = Wall };
            return sch;
        }

        private static RunnerOptions Options() => new RunnerOptions
        {
            Esp32Builder = src =>
            {
                var build = new Esp32SketchCompiler().Compile(src, Path.Combine(Path.GetTempPath(), "robotwin-arac-kamera-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
                Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                return build.DllPath;
            }
        };

        private static double[,] Grey(JsonObject picture)
        {
            int w = (int)picture["width"]!, h = (int)picture["height"]!;
            var rgb = Convert.FromBase64String((string)picture["data"]!);
            Assert.Equal(w * h * 3, rgb.Length);
            var g = new double[h, w];
            for (int v = 0; v < h; v++)
                for (int u = 0; u < w; u++) g[v, u] = rgb[(v * w + u) * 3] + rgb[(v * w + u) * 3 + 1] + rgb[(v * w + u) * 3 + 2];
            return g;
        }

        /// <summary>Where the brightness steps most between two pixels, within so many of an expected place.</summary>
        private static double Edge(Func<int, double> at, double expected, int within)
        {
            int around = (int)Math.Round(expected);
            return Enumerable.Range(around - within, 2 * within).OrderByDescending(i => Math.Abs(at(i + 1) - at(i))).First() + 0.5;
        }

        /// <summary>Where a point of the room is in a picture taken from there: column and row.</summary>
        private static (double U, double V) Pixel(JsonObject picture, Vec3 eye, Quat q, Vec3 point)
        {
            var local = q.InverseRotate(point - eye);
            double f = (double)picture["fx"]!;
            return ((double)picture["cx"]! - f * local.Y / local.X, (double)picture["cy"]! - f * local.Z / local.X);
        }

        [Fact]
        public void AVehicleSeesItsRoomWhereThePinholePutsIt()
        {
            var sch = Rover(Drawing(out var camera, set: c => { c.Parameters["noise"] = "false"; c.Parameters["framesize"] = "VGA"; }));
            using var r = new VehicleRunner(sch);
            r.Step(0.3);
            var told = r.Sensors.List().Select(x => x!.AsObject()).Single(x => (string?)x["name"] == camera.RefDes);
            Assert.Equal(("camera", "vehicle", SensingParts.CameraId, 640, 480), ((string?)told["type"], (string?)told["object"], (string?)told["module"], (int)told["width"]!, (int)told["height"]!));
            foreach (double yaw in new[] { 0.0, 180.0 })
            {
                r.Mechanics!.Body.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, yaw * Math.PI / 180);
                r.Step(0.2);
                var picture = r.Sensors.Read(camera.RefDes);
                var (eye, q) = r.LensOf(r.Carried!.Cameras.Single());
                double wall = yaw == 0 ? RoomX / 2 : -RoomX / 2;
                var g = Grey(picture);
                // the light comes over the far wall, at 0.35 along for 1 up: there the floor grows bright where that wall's shadow ends
                double bright = yaw == 0 ? wall : wall + 0.35 * Wall;
                double foot = Pixel(picture, eye, q, new Vec3(bright, eye.Y, 0)).V, top = Pixel(picture, eye, q, new Vec3(wall, eye.Y, Wall)).V;
                double sawFoot = Edge(v => g[v, 320], foot, 12), sawTop = Edge(v => g[v, 320], top, 12);
                _out.WriteLine($"yaw {yaw}: eye {eye.X:0.000},{eye.Z:0.000}, wall's foot {sawFoot} ({foot:0.0}), its top {sawTop} ({top:0.0})");
                Assert.InRange(sawFoot, foot - 1.5, foot + 1.5);
                Assert.InRange(sawTop, top - 1.5, top + 1.5);
            }

            // turned towards a corner: the wall to its left stands in the light's way, and its shadow on the other ends where the light passes its top
            const double high = 0.1;
            var shadow = new Vec3(RoomX / 2, RoomY / 2 - 0.45 * (Wall - high), high);
            foreach (double yaw in new[] { 30.0, 45.0 })
            {
                r.Mechanics!.Body.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, yaw * Math.PI / 180);
                r.Step(0.2);
                var picture = r.Sensors.Read(camera.RefDes);
                var (eye, q) = r.LensOf(r.Carried!.Cameras.Single());
                var (column, row) = Pixel(picture, eye, q, shadow);
                var g = Grey(picture);
                double saw = Edge(u => g[(int)Math.Round(row), u], column, 12);
                _out.WriteLine($"yaw {yaw}: the shadow by the corner at {saw} ({column:0.0})");
                Assert.InRange(saw, column - 1.5, column + 1.5);
            }
        }

        private const string Sketch = @"
#include ""esp_camera.h""
void setup() {
  Serial.begin(921600);
  camera_config_t c = {};
  c.pin_pwdn = 32; c.pin_reset = -1; c.pin_sccb_sda = 26; c.pin_sccb_scl = 27;
  c.xclk_freq_hz = 20000000; c.pixel_format = PIXFORMAT_GRAYSCALE; c.frame_size = FRAMESIZE_QQVGA;
  c.jpeg_quality = 12; c.fb_count = 1;
  Serial.printf(""init 0x%x\n"", esp_camera_init(&c));
}
void loop() {
  camera_fb_t* fb = esp_camera_fb_get();
  if (!fb) { Serial.println(""no frame""); delay(100); return; }
  unsigned long sky = 0, floor = 0;
  for (int u = 0; u < fb->width; u++) { sky += fb->buf[u]; floor += fb->buf[(fb->height - 1) * fb->width + u]; }
  Serial.printf(""frame %dx%d sky=%lu floor=%lu\n"", (int)fb->width, (int)fb->height, sky / fb->width, floor / fb->width);
  esp_camera_fb_return(fb);
  delay(50);
}
";

        /// <summary>The sketch of an ESP32 on the vehicle, and on a circuit of its own, gets its frames; reading them from outside changes nothing.</summary>
        [Esp32Theory]
        [InlineData(true)]
        [InlineData(false)]
        [Trait("Category", "Firmware")]
        public void ASketchGetsItsFrames(bool vehicle)
        {
            string Run(bool watched, out long frames)
            {
                var sch = Drawing(out var camera, Sketch);
                using SimRunner r = vehicle ? new VehicleRunner(Rover(sch), options: Options()) : new CircuitRunner(sch, options: Options());
                string serial = string.Empty;
                for (int k = 0; k < 40; k++)
                {
                    r.Step(0.02);
                    if (watched && k > 25)
                    {
                        var seen = r.Sensors.Read(camera.RefDes);
                        Assert.Equal((true, 160, 120, "grayscale"), ((bool)seen["valid"]!, (int)seen["width"]!, (int)seen["height"]!, (string)seen["format"]!));
                    }
                }

                serial = string.Concat(r.ReadSerial(null, false).Values);
                frames = r is VehicleRunner v ? v.Pictures.Frames : ((CircuitRunner)r).Pictures.Frames;
                Assert.Contains(r.DrainEvents(), e => e.Code == EventCodes.FirmwareLog && e.English!.StartsWith("esp_camera_init done (160×120 Grayscale", StringComparison.Ordinal));
                return serial;
            }

            string alone = Run(false, out long drawn);
            _out.WriteLine(drawn + " frames drawn\n" + alone);
            Assert.Contains("init 0x0", alone);
            var lines = Regex.Matches(alone, @"frame 160x120 sky=(\d+) floor=(\d+)");
            Assert.True(lines.Count >= 5, "frames: " + lines.Count);
            Assert.InRange(drawn, lines.Count, lines.Count + 2);
            Assert.Equal(alone, Run(true, out long watched));
            Assert.Equal(drawn, watched);
        }

        [Esp32Fact]
        [Trait("Category", "Firmware")]
        public void WithoutItsSupplyItDoesNotStart()
        {
            using var r = new VehicleRunner(Rover(Drawing(out var camera, Sketch, supplied: false)), options: Options());
            r.Step(0.6);
            Assert.Matches("init 0x[1-9a-f]", string.Concat(r.ReadSerial(null, false).Values));
            var read = r.Sensors.Read(camera.RefDes);
            Assert.False((bool)read["valid"]!);
            Assert.False((bool)read["powered"]!);
        }

        /// <summary>With no sketch the reader is the API, as a Pi is: a new frame as often as the camera makes one, none in between.</summary>
        [Fact]
        public void ReadFromOutsideItGivesFramesAtItsOwnRate()
        {
            using var r = new VehicleRunner(Rover(Drawing(out var camera, set: c => { c.Parameters["framesize"] = "QQVGA"; c.Parameters["fps"] = "20"; })));
            r.Step(0.1);
            var first = (long)r.Sensors.Read(camera.RefDes)["frame_number"]!;
            for (int k = 0; k < 100; k++)
            {
                r.Step(0.01);
                r.Sensors.Read(camera.RefDes);
            }

            var last = r.Sensors.Read(camera.RefDes);
            _out.WriteLine($"frames {first} … {last["frame_number"]}, {last["fps"]} fps, {last["exposure_ms"]} ms");
            Assert.InRange((long)last["frame_number"]! - first, 19, 21);
            Assert.InRange((double)last["fps"]!, 19, 21);
        }

        /// <summary>Where it sits: at the front, over the ranger; one an older file has among its modules stays there; in a world on a post as high.</summary>
        [Fact]
        public void ItSitsAtTheFrontAndTakenIntoAWorldAsHigh()
        {
            var sch = Rover(Drawing(out var camera));
            var mount = sch.Assembly!.Sensors.Single(s => s.RefDes == camera.RefDes);
            Assert.Equal((SensorKind.Camera, 0.0, 0.05, 0.0), (mount.Kind, mount.Y, mount.Z, mount.Yaw));
            Assert.InRange(mount.X, 0.02, sch.Assembly.Length / 2);

            var old = Drawing(out var there);
            var doc = new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" };
            doc.Modules.Add(new ModuleMount { RefDes = there.RefDes, X = 0.02, Y = -0.01, Rotation = 90 });
            Rover(old, doc);
            Assert.DoesNotContain(old.Assembly!.Sensors, s => s.RefDes == there.RefDes);
            using (var r = new VehicleRunner(old))
            {
                var (_, q) = r.LensOf(r.Carried!.Cameras.Single());
                Assert.InRange(q.Rotate(Vec3.UnitX).Dot(Vec3.UnitY), 0.999, 1.001);
            }

            var w = ProjectAssembly.Build(new RobotTwin.CoreSim.Formats.ProjectPackage { Schematic = sch }, PartLibrary.Default);
            var part = w.Objects.Single(o => o.PartId == SensingParts.CameraId);
            var post = w.Objects.Single(o => o.ProjectRef != null && o.ProjectRef.EndsWith("sensör-ayağı-" + camera.RefDes, StringComparison.Ordinal));
            Assert.Equal(part.Pose.Z, post.Pose.Z + 0.05, 6);
            using var world = new WorldRunner(w);
            world.Step(0.1);
            var seen = world.Sensors.Read(part.Id + ".camera");
            Assert.True((bool)seen["valid"]!);
            Assert.Equal((640, 480), ((int)seen["width"]!, (int)seen["height"]!));
        }
    }
}
