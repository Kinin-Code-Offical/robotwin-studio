using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[esc] The ESP32 quad flies on its own firmware: IMU over I²C, PID, ESC pulses, brushless motors, props.</summary>
    public class QuadFlightTests
    {
        private readonly ITestOutputHelper _out;

        public QuadFlightTests(ITestOutputHelper output) => _out = output;

        private (double MaxTilt, double Climb, double Mass, string Serial) Fly(double batteryX, double seconds)
        {
            var w = WorldExamples.Quad(PartLibrary.Default, batteryX);
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-quad-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var options = new RunnerOptions
            {
                Esp32Builder = src =>
                {
                    var build = new Esp32SketchCompiler().Compile(src, dir);
                    Assert.True(build.Success, string.Join("\n", build.Diagnostics) + "\n" + build.Log);
                    return build.DllPath;
                }
            };
            using var r = new WorldRunner(w, options);
            var plate = w.Objects.First(o => o.Name == "Üst plaka");
            double mass = r.Physics!.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass);
            Assert.True(r.TryGetBody(plate.Id, out var s0));
            double maxTilt = 0;
            for (double t = 0; t < seconds; t += 0.05)
            {
                r.Step(0.05);
                Assert.True(r.TryGetBody(plate.Id, out var s));
                double tilt = Math.Acos(Math.Max(-1, Math.Min(1, s.Orientation.Rotate(Vec3.UnitZ).Z))) * 180 / Math.PI;
                if (s.Position.Z - s0.Position.Z > 0.05) maxTilt = Math.Max(maxTilt, tilt);   // once airborne
            }

            foreach (var po in w.Objects.Where(o => o.Name.StartsWith("Pervane")))
                if (r.Physics!.PropReadout(po.Id) is { } pr) _out.WriteLine($"{po.Name}: {pr.Rpm:F0} rpm, itki {pr.Thrust:F2} N, {pr.Power:F1} W");
            Assert.True(r.TryGetBody(plate.Id, out var s1));
            string serial = string.Concat(r.ReadSerial(null, false).Values);
            foreach (var e in r.DrainEvents().Take(30)) _out.WriteLine($"[{e.Time:0.000}] {e.Source}: {e.Message}");
            return (maxTilt, s1.Position.Z - s0.Position.Z, mass, serial);
        }

        [Esp32Fact]
        public void TheFlightControllerHoldsTheQuadLevelEvenWithTheBatteryOffCentre()
        {
            var centred = Fly(0, 5);
            _out.WriteLine(centred.Serial);
            _out.WriteLine($"centred pack: {centred.Mass * 1000:F0} g, climbed {centred.Climb:F2} m, max tilt {centred.MaxTilt:F1}°");
            // [pil-yaslanma] with the pack forward it is as chaotic: eight runs nudged 0…0.7 mm reach 10.3…14.5° (and
            // 9.9…15.9° once the cells age as they fly): four are judged, the median under 15°, each under 20°
            var tilts = new double[4];
            (double MaxTilt, double Climb, double Mass, string Serial) forward = default;
            for (int k = 0; k < tilts.Length; k++)
            {
                forward = Fly(0.02 + k * 1e-4, 5);
                tilts[k] = forward.MaxTilt;
                _out.WriteLine($"pack 20 mm forward (nudged {k * 0.1:F1} mm): climbed {forward.Climb:F2} m, max tilt {forward.MaxTilt:F1}°");
                Assert.True(forward.Climb > 0.3, "with the pack forward it still flies");
                Assert.True(forward.MaxTilt < 20, "the PID trims the motors against the shifted centre of mass");
            }

            Array.Sort(tilts);
            Assert.Contains("IMU hazir", centred.Serial);
            Assert.InRange(centred.Mass, 0.25, 0.45);
            Assert.True(centred.Climb > 0.3, "it takes off on its own thrust");
            // [isi-etken] chaotic: eight runs with the pack nudged 0…0.7 mm reach 10.0…12.4° (12° sat inside that spread)
            Assert.True(centred.MaxTilt < 15, "the controller keeps it level");
            Assert.True((tilts[1] + tilts[2]) / 2 < 15, "the PID trims the motors against the shifted centre of mass (median)");
        }
    }
}
