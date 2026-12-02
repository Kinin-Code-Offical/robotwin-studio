using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d20-9] Glass is clear to light and solid to sound. A LiDAR's or an IR range finder's beam goes through a pane at an
    /// angle and measures the wall behind it, a pane square on sends it back (within 3°: the way scanners see glass, and why
    /// robots drive into glass doors); an ultrasonic echo comes off the pane at any angle; a camera sees what is behind the
    /// glass, dimmed by its 8 %. A part's "transmittance" setting makes it clear or opaque whatever its material.
    /// </summary>
    public class TransparencyTests
    {
        private readonly ITestOutputHelper _out;

        public TransparencyTests(ITestOutputHelper output) => _out = output;

        /// <summary>A sensor mount at the origin, a 6 mm pane 1 m ahead (turned by <paramref name="yaw"/>°), a red wall 2 m ahead.</summary>
        private static WorldRunner Scene(double yaw, string paneMaterial = "CAM", string? transmittance = null)
        {
            var w = new WorldDocument();
            var mount = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.35 }, "PLA");
            mount.IsStatic = true;
            var pane = w.AddBody("box", 0.006, 1.0, 0.6, new WorldPose { X = 1.0, Z = 0.3, Yaw = yaw }, paneMaterial);
            pane.IsStatic = true;
            pane.Color = "#8899AA";
            if (transmittance != null) pane.Parameters["transmittance"] = transmittance;
            var wall = w.AddBody("box", 0.1, 2.0, 1.0, new WorldPose { X = 2.0, Z = 0.3 }, "PLA");
            wall.IsStatic = true;
            wall.Color = "#E02020";
            var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var spec = new JsonObject { ["range_max"] = 4.0 };
            r.Sensors.Add(new SensorSpec { Name = "ir", Type = "range", Object = mount.Id, Offset = new Vec3(0.03, 0, 0), Params = spec });
            r.Sensors.Add(new SensorSpec { Name = "sonar", Type = "range", Object = mount.Id, Offset = new Vec3(0.03, 0, 0), Params = new JsonObject { ["range_max"] = 4.0, ["sound"] = true } });
            r.Sensors.Add(new SensorSpec { Name = "scan", Type = "lidar", Object = mount.Id, Offset = new Vec3(0.03, 0, 0), Params = new JsonObject { ["samples"] = 8, ["range_max"] = 4.0 } });
            r.Sensors.Add(new SensorSpec { Name = "cam", Type = "camera", Object = mount.Id, Offset = new Vec3(0.03, 0, 0), Params = new JsonObject { ["width"] = 9, ["height"] = 9 } });
            return r;
        }

        private static double Range(WorldRunner r, string name) => (double?)r.Sensors.Read(name)["range"] ?? double.NaN;

        private static double Ahead(WorldRunner r) => J.Item((JsonArray)r.Sensors.Read("scan")["ranges"]!, 4);   // beam 4 of 8 over [−π, π): straight ahead

        private static (double R, double G, double B) Centre(WorldRunner r)
        {
            var data = Convert.FromBase64String((string)r.Sensors.Read("cam")["data"]!);
            int k = (4 * 9 + 4) * 3;
            return (data[k] / 255.0, data[k + 1] / 255.0, data[k + 2] / 255.0);
        }

        [Fact]
        public void LightGoesThroughAPaneAtAnAngleAndComesBackFromOneSquareOn()
        {
            using var square = Scene(0);
            using var turned = Scene(20);
            double irSquare = Range(square, "ir"), irTurned = Range(turned, "ir"), sonarTurned = Range(turned, "sonar");
            double scanSquare = Ahead(square), scanTurned = Ahead(turned);
            _out.WriteLine($"pane square on: IR {irSquare:F3} m, LiDAR {scanSquare:F3} m; turned 20°: IR {irTurned:F3} m, LiDAR {scanTurned:F3} m, ultrasonic {sonarTurned:F3} m");
            Assert.InRange(irSquare, 0.9, 1.05);      // the pane sends the beam back
            Assert.InRange(scanSquare, 0.9, 1.05);
            Assert.InRange(irTurned, 1.85, 2.0);      // through it, to the wall
            Assert.InRange(scanTurned, 1.85, 2.0);
            Assert.InRange(sonarTurned, 0.85, 1.05);  // sound comes off the glass
        }

        [Fact]
        public void ACameraSeesWhatIsBehindTheGlass()
        {
            using var glass = Scene(20);
            using var opaque = Scene(20, "PLA");
            using var none = Scene(20, "CAM", "0");   // the same glass set opaque
            var (gr, gg, gb) = Centre(glass);
            var (pr, pg, pb) = Centre(opaque);
            var (nr, ng, nb) = Centre(none);
            _out.WriteLine($"centre pixel through glass ({gr:F2}, {gg:F2}, {gb:F2}); behind an opaque pane ({pr:F2}, {pg:F2}, {pb:F2}); the glass set opaque ({nr:F2}, {ng:F2}, {nb:F2})");
            Assert.True(gr > gg + 0.3 && gr > gb + 0.3, "the red wall shows through the glass");
            Assert.True(Math.Abs(pr - pg) < 0.1 && Math.Abs(pg - pb) < 0.15, "an opaque pane hides it");
            Assert.True(Math.Abs(nr - pr) < 0.02 && Math.Abs(ng - pg) < 0.02, "transmittance 0 is opaque");
            Assert.InRange(Range(none, "ir"), 0.85, 1.05);   // and the IR beam stops on it too
        }

        [Fact]
        public void MaterialsKnowTheirClarity()
        {
            Assert.Equal(0.92, Optics.Transmittance("CAM"), 9);
            Assert.Equal(0.92, Optics.Transmittance("acrylic"), 9);
            Assert.Equal(0, Optics.Transmittance("PLA"), 9);
            Assert.Equal(0, Optics.Transmittance("steel"), 9);
        }
    }
}
