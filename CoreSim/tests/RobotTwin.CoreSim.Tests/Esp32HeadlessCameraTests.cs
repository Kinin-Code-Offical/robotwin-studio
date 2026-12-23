using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// <summary>
    /// [esp-kamera] An ESP32's camera in a run without a window: its sketch asked for a picture and never got one, and the tape
    /// it looks for was not in any picture drawn there.
    /// </summary>
    [Trait("Category", "Firmware")]
    public class Esp32HeadlessCameraTests
    {
        private readonly ITestOutputHelper _out;

        public Esp32HeadlessCameraTests(ITestOutputHelper output) => _out = output;

        private static string Root()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "CHANGELOG.md"))) d = d.Parent;
            return d!.FullName;
        }

        private static WorldRunner Run(WorldDocument world, string? sketch = null)
        {
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(sketch ?? src, Path.Combine(Path.GetTempPath(), "robotwin-esp32-hcam-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            options.FirmwareSearchPath.Add(Path.Combine(Root(), "Studio", "RobotWin.Studio", "Firmware"));
            var run = new WorldRunner(world, options);
            run.Reset(1);
            return run;
        }

        /// <summary>The template: the sketch finds the tape where the lens's own geometry says it is.</summary>
        [Esp32Fact]
        public void TheSketchFindsTheTapeWhereItLies()
        {
            using var run = Run(WorldExamples.CameraLine(PartLibrary.Default));
            run.Step(1.5);
            string serial = string.Concat(run.ReadSerial(null, false).Values);
            var events = run.DrainEvents();
            _out.WriteLine(serial);
            foreach (var e in events) _out.WriteLine($"{e.Time:0.000} {e.Source} {e.Code}: {e.English}");
            _out.WriteLine(run.CameraFrames + " frames drawn");
            var seen = Regex.Matches(serial, @"bant x=(\d+)  kontrast (\d+)  BANT VAR").Select(m => (X: int.Parse(m.Groups[1].Value), Contrast: int.Parse(m.Groups[2].Value))).ToList();
            Assert.True(seen.Count >= 4, "the sketch saw the tape " + seen.Count + " times");
            Assert.InRange(run.CameraFrames, seen.Count, seen.Count + 2);   // none is drawn that the sketch does not take
            Assert.InRange(seen[0].Contrast, seen[^1].Contrast - 10, seen[^1].Contrast + 10);   // and the exposure had settled before the first
            Assert.Contains(events, e => e.Code == EventCodes.FirmwareLog && e.English!.StartsWith("esp_camera_init done (160×120 Grayscale", StringComparison.Ordinal));

            // By hand: the darkest column of the picture's last 30 rows, each pixel's ray followed to the floor.
            var cam = run.Sensing!.Cameras.Single();
            var (eye, forward, up, _) = run.Sensing.CameraFrame(cam);
            var right = forward.Cross(up);
            double f = 80 / Math.Tan(cam.HorizontalFovDeg * Math.PI / 360);
            var light = Enumerable.Range(0, 160).Select(u => Enumerable.Range(90, 30).Average(v =>
            {
                var ray = forward * f + right * (u + 0.5 - 80) + up * (60 - v - 0.5);
                double t = -eye.Z / ray.Z;
                return run.Sensing.Floor.At(eye.X + ray.X * t, eye.Y + ray.Y * t).Diffuse;
            })).ToList();
            int darkest = light.IndexOf(light.Min());
            _out.WriteLine($"by hand x={darkest} ({light.Min():0.00} against {light.Average():0.00})");
            Assert.All(seen, s => Assert.InRange(s.X, darkest - 6, darkest + 6));
        }

        /// <summary>A JPEG frame is a file a decoder reads; a camera without its supply is an error the sketch and the events tell.</summary>
        [Esp32Fact]
        public void AJpegFrameIsAWholePictureAndACameraWithoutSupplyDoesNotStart()
        {
            const string Sketch = @"
#include ""esp_camera.h""
void setup() {
  Serial.begin(921600);
  camera_config_t c = {};
  c.pin_pwdn = 32; c.pin_reset = -1; c.pin_sccb_sda = 26; c.pin_sccb_scl = 27;
  c.xclk_freq_hz = 20000000; c.pixel_format = PIXFORMAT_JPEG; c.frame_size = FRAMESIZE_QQVGA;
  c.jpeg_quality = 10; c.fb_count = 1;
  esp_err_t err = esp_camera_init(&c);
  Serial.printf(""init 0x%x\n"", err);
  if (err != ESP_OK) return;
  delay(300);
  camera_fb_t* fb = esp_camera_fb_get();
  if (!fb) { Serial.println(""no frame""); return; }
  Serial.printf(""jpeg %d "", (int)fb->len);
  for (size_t i = 0; i < fb->len; i++) Serial.printf(""%02x"", fb->buf[i]);
  Serial.println("" end"");
  esp_camera_fb_return(fb);
}
void loop() { delay(100); }
";
            var world = WorldExamples.CameraLine(PartLibrary.Default);
            using (var run = Run(world, Sketch))
            {
                run.Step(1.5);
                string serial = string.Concat(run.ReadSerial(null, false).Values);
                var m = Regex.Match(serial, @"jpeg (\d+) ([0-9a-f]+) end");
                Assert.True(m.Success, serial.Length > 400 ? serial.Substring(0, 400) : serial);
                var file = Enumerable.Range(0, m.Groups[2].Length / 2).Select(i => Convert.ToByte(m.Groups[2].Value.Substring(i * 2, 2), 16)).ToArray();
                Assert.Equal(int.Parse(m.Groups[1].Value), file.Length);
                var (w, h, rgb) = JpegImageTests.Decode(file);
                Assert.Equal((160, 120), (w, h));
                var grey = Enumerable.Range(0, w * h).Select(i => (rgb[i * 3] + rgb[i * 3 + 1] + rgb[i * 3 + 2]) / 3).ToList();
                _out.WriteLine($"{file.Length} bytes, from {grey.Min()} to {grey.Max()}, mean {grey.Average():0}");
                Assert.True(grey.Count(g => g < grey.Average() / 2) > w * h / 100, "the black tape is in it");
            }

            var cam = world.Objects.Single(o => o.Name.StartsWith("OV2640", StringComparison.Ordinal));
            Assert.Equal(1, world.Cables.RemoveAll(c => c.B.ObjectId == cam.Id && c.B.Pin == "VCC"));
            using (var run = Run(world, Sketch))
            {
                run.Step(0.6);
                string serial = string.Concat(run.ReadSerial(null, false).Values);
                Assert.Matches("init 0x[1-9a-f]", serial);
                Assert.Contains(run.DrainEvents(), e => e.Kind == RunnerEventKind.Warning && e.Code == EventCodes.FirmwareLog && e.English == "esp_camera_init failed (the camera has no supply)");
                Assert.Equal(0, run.CameraFrames);
            }
        }

        /// <summary>[zemin-bant] The tapes are in the pictures and under the line sensors of a program, as the world's own sensors see them.</summary>
        [Fact]
        public void TheTapesAreInThePicturesAndUnderTheLineSensors()
        {
            var world = WorldExamples.CameraLine(PartLibrary.Default);
            using var run = new WorldRunner(world);
            run.Reset(1);
            var tape = world.Environment.Sensing!.Tapes.First(t => t.Finish == TapeFinish.Matte);
            int k = tape.Points.Count / 2;
            double x = (tape.Points[k - 1][0] + tape.Points[k][0]) / 2, y = (tape.Points[k - 1][1] + tape.Points[k][1]) / 2;
            Assert.InRange(run.Floor!.Reflectance(x, y), 0, 0.15);
            Assert.InRange(run.Floor.Reflectance(0, 0), 0.8, 0.9);   // the bare floor inside the oval

            foreach (int? style in new int?[] { null, 1 })
            {
                // straight down from a metre over the tape: dark in the middle, light a hand away
                var picture = RayCamera.Render(run, new Vec3(x, y, 1), Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2), 81, 81, 40, 30, CameraOutput.Rgb, null, "test", real: style);
                var rgb = Convert.FromBase64String(picture["data"]!.GetValue<string>());
                double Grey(int u, int v) => rgb[(v * 81 + u) * 3 + 1];
                double middle = Grey(40, 40), corners = new[] { Grey(2, 2), Grey(78, 2), Grey(2, 78), Grey(78, 78) }.Max();
                _out.WriteLine($"{(style == null ? "flat" : "real")}: tape {middle}, floor {corners}");
                Assert.True(middle < corners * 0.5, "the tape is dark in the picture");
            }

            using var plain = new WorldRunner(new WorldDocument());
            plain.Reset(1);
            Assert.Null(plain.Floor);
        }
    }
}
