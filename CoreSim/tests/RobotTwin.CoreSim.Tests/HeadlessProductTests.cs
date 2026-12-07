using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [basliksiz-uretim] A product made from its requirement without the app: a NEMA 17 motor's holder plate drawn from the
    /// motor's sizes as parameters (its plate bound to them), its boss pocket, four M3 clearance holes on the motor's 31 mm
    /// square and its corners filleted as features, its volume what the geometry says; the motor changed to a larger one
    /// and the part rebuilt; a collar placed on it by its faces and joined; then put into the project's assembly with the
    /// board's circuit and PCB, run in a world, and the project found clean.
    /// </summary>
    public sealed class HeadlessProductTests
    {
        private readonly ITestOutputHelper _out;

        public HeadlessProductTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, JsonNode args)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, JsonNode.Parse(args)!);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Q(string path) => JsonValue.Create(path)!.ToJsonString();

        /// <summary>A regular n-gon's area inside a circle of radius r (how the tools are tessellated).</summary>
        private static double Polygon(double r, int n) => n / 2.0 * r * r * Math.Sin(2 * Math.PI / n);

        /// <summary>What a fillet of radius r in n segments takes from a square corner: the corner square less the fan inside its arc.</summary>
        private static double Corner(double r, int n) => r * r - n / 2.0 * r * r * Math.Sin(Math.PI / 2 / n);

        [Fact]
        public void AMotorHolderIsDesignedBuiltAndCheckedWithoutTheApp()
        {
            using var s = new ApiSession();
            Ok(s, "model.new", "{\"title\":\"Motor tutucu\"}");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"name\":\"Plaka\",\"at\":[0,0,0]}]}");

            // the requirement: a NEMA 17 (42.3 mm square, 31 mm hole square, 22 mm boss), 5 mm walls, a 6 mm plate
            var c = Ok(s, "model.constrain", "{\"parameters\":{\"motor\":42.3,\"wall\":5,\"t\":6,\"hole_sq\":31},\"bind\":["
                + "{\"id\":\"Plaka\",\"param\":\"x\",\"formula\":\"motor + 2*wall\"},{\"id\":\"Plaka\",\"param\":\"y\",\"formula\":\"motor + 2*wall\"},"
                + "{\"id\":\"Plaka\",\"param\":\"z\",\"formula\":\"t\"}]}");
            var plate = ((JsonArray)c["objects"]!).Single(o => (string)o!["name"]! == "Plaka")!;
            Assert.Equal(52.3, (double)plate["size"]![0]!, 6);
            Assert.Equal(6, (double)plate["size"]![2]!, 6);
            double top = (double)plate["position"]![2]! + 3;
            string At(double x, double y) => "[" + x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + top.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "]";

            Ok(s, "model.feature", "{\"id\":\"Plaka\",\"kind\":\"pocket\",\"shape\":\"round\",\"diameter\":22.5,\"at\":" + At(0, 0) + "}");
            Ok(s, "model.feature", "{\"id\":\"Plaka\",\"kind\":\"hole\",\"size\":\"M3\",\"at\":[" + At(15.5, 15.5) + "," + At(-15.5, 15.5) + "," + At(-15.5, -15.5) + "," + At(15.5, -15.5) + "]}");
            var f = Ok(s, "model.feature", "{\"id\":\"Plaka\",\"kind\":\"fillet\",\"edges\":\"vertical\",\"radius\":4,\"segments\":6}");
            var features = (JsonArray)f["features"]!;
            _out.WriteLine(f.ToJsonString());
            Assert.Equal(6, features.Count);   // the pocket, four holes, the fillet
            Assert.All(features, x => Assert.Null(x!["note"]));   // each did its work
            Assert.Contains("4 kenar", (string)features[5]!["name"]!);

            // the volume as the geometry says: the plate, less the pocket, the four 3.4 mm holes (ISO 273 normal) and the corners
            double Expected(double side) => 6 * (side * side - Polygon(11.25, 96) - 4 * Polygon(1.7, 40) - 4 * Corner(4, 6));
            double v1 = (double)f["volume_mm3"]!;
            double round1 = 6 * (52.3 * 52.3 - Math.PI * 11.25 * 11.25 - 4 * Math.PI * 1.7 * 1.7 - 4 * (16 - 4 * Math.PI));
            _out.WriteLine($"volume {v1:F1} mm³: faceted geometry {Expected(52.3):F1}, true circles {round1:F1}");
            Assert.InRange(v1 / Expected(52.3), 0.999, 1.001);

            // a NEMA 23 (56.4 mm): the plate follows its parameter, its features are made again on it
            var bigger = Ok(s, "model.constrain", "{\"parameters\":{\"motor\":56.4}}");
            Assert.Equal(66.4, (double)((JsonArray)bigger["objects"]!).Single(o => (string)o!["name"]! == "Plaka")!["size"]![0]!, 6);
            Assert.Equal(56.4, (double)((JsonArray)bigger["parameters"]!).Single(x => (string)x!["name"]! == "motor")!["value"]!, 9);
            var f2 = Ok(s, "model.feature", "{\"id\":\"Plaka\",\"kind\":\"suppress\",\"index\":0}");
            var f3 = Ok(s, "model.feature", "{\"id\":\"Plaka\",\"kind\":\"unsuppress\",\"index\":0}");
            double v2 = (double)f3["volume_mm3"]!;
            _out.WriteLine($"NEMA 23 plate {v2:F1} mm³ (faceted {Expected(66.4):F1}); without its pocket {(double)f2["volume_mm3"]!:F1}");
            Assert.InRange(v2 / Expected(66.4), 0.999, 1.001);
            Assert.InRange((double)f2["volume_mm3"]! - v2, 6 * Polygon(11.25, 96) * 0.999, 6 * Polygon(11.25, 96) * 1.001);
            Assert.Equal("invalid_param", (string)Send(s, "model.constrain", JsonNode.Parse("{\"parameters\":{\"wall\":\"motor + yok\"}}")!)["error"]!["data"]!["reason"]!);

            // a collar placed on the plate by its faces, its middle on the plate's, and joined to it as a feature
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"cylinder\",\"name\":\"Burç\",\"params\":{\"d\":30,\"h\":8},\"at\":[40,40,0]}]}");
            var placed = Ok(s, "model.constrain", "{\"place\":[{\"id\":\"Burç\",\"face\":\"bottom\",\"to\":\"Plaka\",\"center\":[\"x\",\"y\"]}]}");
            var collar = ((JsonArray)placed["objects"]!).Single(o => (string)o!["name"]! == "Burç")!;
            Assert.Equal(top + 4, (double)collar["position"]![2]!, 6);   // its bottom on the plate's top
            Assert.Equal(0, (double)collar["position"]![0]!, 6);
            var joined = Ok(s, "model.feature", "{\"id\":\"Plaka\",\"kind\":\"boolean\",\"tools\":[\"Burç\"],\"mode\":\"join\"}");
            Assert.InRange(((double)joined["volume_mm3"]! - v2) / (8 * Polygon(15, 48)), 0.999, 1.001);   // the collar's own volume added

            // the product: its board, its assembly with the part, a run, and the project checked
            string dir = Path.Combine(Path.GetTempPath(), "rw-product-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string part = Path.Combine(dir, "tutucu.rwmodel"), proj = Path.Combine(dir, "urun.rwproj");
                Ok(s, "model.save", "{\"path\":" + Q(part) + "}");
                Ok(s, "circuit.new", "{\"title\":\"Urun\"}");
                Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\"}},"
                    + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\",\"net\":\"VBAT\"},"
                    + "{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"LED\"},{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}");
                Ok(s, "pcb.layout");
                Ok(s, "assembly.open");
                var ids = (JsonArray)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_model\",\"path\":" + Q(part) + ",\"name\":\"Tutucu\",\"position\":[0,0,0],\"material\":\"PLA\"},"
                    + "{\"op\":\"add_part\",\"part\":\"dc-motor\",\"name\":\"Motor\",\"position\":[0,0,0.03]},"
                    + "{\"op\":\"join\",\"a\":\"Motor\",\"b\":\"Tutucu\",\"fastening\":\"vida-somun\"}]}")["ids"]!;
                Assert.Equal(3, ids.Count);
                Assert.Equal(2, (int)Ok(s, "assembly.save")["objects"]!);
                Ok(s, "circuit.save", "{\"path\":" + Q(proj) + "}");

                // in a world: let go 5 cm up, it falls and comes to rest on the ground
                Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
                var id = (string)((JsonArray)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_model\",\"path\":" + Q(part) + ",\"name\":\"Tutucu\",\"position\":[0,0,0.05]}]}")["ids"]!)[0]!;
                Ok(s, "sim.step", "{\"dt\":0.002,\"steps\":1000}");
                var pose = Ok(s, "object.get_pose", "{\"id\":\"" + id + "\"}");
                _out.WriteLine(pose.ToJsonString());
                Assert.InRange((double)pose["position"]![2]!, -0.003, 0.012);
                Assert.InRange(Math.Abs((double)pose["linear_velocity"]![2]!), 0, 0.01);

                var check = Ok(s, "project.validate", "{\"path\":" + Q(dir) + "}");
                _out.WriteLine(check.ToJsonString());
                Assert.True((bool)check["clean"]!, check.ToJsonString());
                Assert.True((int)check["documents"]! >= 2);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
