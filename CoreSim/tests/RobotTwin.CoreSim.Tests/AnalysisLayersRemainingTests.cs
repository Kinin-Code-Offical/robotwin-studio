using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [analiz-katmanlari-kalan] The layers left from 0.13: a tetrahedron stretched by a known strain gives that strain and
    /// Hooke's principal stress back at its nodes; strain, principal stress, the first mode shape, the heat flux and the
    /// liquid's pressure colour a replay picture; a contact arrow behind a body is hidden unless occlude is off.
    /// </summary>
    public sealed class AnalysisLayersRemainingTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void AStretchedTetrahedronGivesItsStrainAndStressBack()
        {
            const double e0 = 1e-3;
            var s = new StressResult { Method = "tet", Order = 1, Material = "PLA", Nodes = new float[] { 0, 0, 0, 0.01f, 0, 0, 0, 0.01f, 0, 0, 0, 0.01f }, Elements = new[] { 0, 1, 2, 3 } };
            var f = new StressFrame { Displacement = new float[12] };
            for (int n = 0; n < 4; n++) f.Displacement[3 * n] = (float)(e0 * s.Nodes[3 * n]);   // u = ε0 x: stretched along x only
            var fields = NodalFields.Of(s, f);
            var m = StructuralMaterial.For("PLA");
            double lambda = m.E * m.Nu / ((1 + m.Nu) * (1 - 2 * m.Nu)), mu = m.E / (2 * (1 + m.Nu));
            for (int n = 0; n < 4; n++)
            {
                Assert.Equal(2.0 / 3 * e0, fields.EquivalentStrain[n], 6);
                Assert.Equal(1, fields.Principal1[n] / ((lambda + 2 * mu) * e0), 6);   // σxx
                Assert.Equal(1, fields.Principal3[n] / (lambda * e0), 6);   // σyy = σzz
            }

            var (a, b, c) = NodalFields.Principal(3, 1, 2, 0.5, 0, 0);
            Assert.Equal(2 + Math.Sqrt(1.25), a, 9);   // the 2 × 2 block's eigenvalues and the third axis's
            Assert.Equal(2, b, 9);
            Assert.Equal(2 - Math.Sqrt(1.25), c, 9);
        }

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void TheRemainingLayersColourAReplay()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            string box = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.2],\"name\":\"Kutu\",\"material\":\"PLA\",\"params\":{\"temperature\":\"70\"}}]}")["ids"]![0]!;
            Ok(s, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":100,\"thermal\":true,\"stress\":[\"" + box + "\"],\"fem\":{\"instants\":2,\"modal\":true}}");
            foreach (var (overlay, unit) in new[] { ("strain", "m/m"), ("principal_stress", "Pa"), ("mode_shape", ""), ("heat_flux", "W/m²") })
            {
                var frame = Ok(s, "analysis.frame", "{\"time\":0.3,\"width\":64,\"height\":48,\"object\":\"Kutu\",\"overlay\":\"" + overlay + "\",\"deform_scale\":" + (overlay == "mode_shape" ? "0.005" : "0") + "}");
                var legend = frame["legend"] as JsonArray ?? (JsonArray)frame["overlays"]!;
                var layer = legend.First(x => (string)x!["kind"]! == overlay)!;
                Assert.Equal(unit, (string)layer["unit"]!);
                Assert.True((double)layer["max"]! >= (double)layer["min"]!, frame["legend"]!.ToJsonString());
                if (overlay != "heat_flux") Assert.True((bool)layer["per_node"]!, overlay + " is drawn node by node");
            }

            using var w = new ApiSession();
            Ok(w, "world.load", "{\"example\":\"su-bardagi\",\"world\":true,\"firmware\":false}");
            Ok(w, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":60}");
            var p = Ok(w, "analysis.frame", "{\"time\":0.3,\"width\":64,\"height\":48,\"overlay\":\"pressure\"}");
            var pl = ((JsonArray)p["legend"]!).First(x => (string)x!["kind"]! == "pressure")!;
            Assert.Equal("Pa", (string)pl["unit"]!);
            Assert.True((double)pl["max"]! > 0, "the water presses on its glass");
        }

        [Fact]
        public void ALineBehindABodyIsHidden()
        {
            // a camera at the origin looking along +x; a wall 1 m away fills the right half of the picture
            const int w = 40, h = 20;
            var depth = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) depth[y * w + x] = x >= w / 2 ? 1f : float.PositiveInfinity;
            JsonObject Picture() => new JsonObject { ["data"] = Convert.ToBase64String(new byte[w * h * 3]) };
            // a line across the picture 2 m away: behind the wall on its right half
            var line = new[] { (new RobotTwin.CoreSim.Mechanics.Vec3(2, 0.8, 0), new RobotTwin.CoreSim.Mechanics.Vec3(2, -0.8, 0), (1.0, 1.0, 1.0)) };
            var seen = Picture();
            ApiSession.DrawLines(seen, RobotTwin.CoreSim.Mechanics.Vec3.Zero, RobotTwin.CoreSim.Mechanics.Quat.Identity, w, h, 60, line, depth);
            var all = Picture();
            ApiSession.DrawLines(all, RobotTwin.CoreSim.Mechanics.Vec3.Zero, RobotTwin.CoreSim.Mechanics.Quat.Identity, w, h, 60, line);
            int Lit(JsonObject pic, bool right)
            {
                var px = Convert.FromBase64String((string)pic["data"]!);
                int n = 0;
                for (int i = 0; i < w * h; i++)
                    if (px[3 * i] > 0 && (i % w >= w / 2) == right) n++;
                return n;
            }

            Assert.True(Lit(all, false) > 0 && Lit(all, true) > 0, "the line crosses the picture");
            Assert.Equal(Lit(all, false), Lit(seen, false));   // in front of nothing: drawn
            Assert.Equal(0, Lit(seen, true));   // behind the wall: hidden
        }

        /// <summary>
        /// The glowing wire's three cables in series (two of 14 AWG, one of 36 AWG) carry one current; its density in each is
        /// that current over the gauge's cross-section, so the thin one's is the layer's largest; each cable drops its share of
        /// the voltage, and both layers draw the cables.
        /// </summary>
        [Fact]
        public void TheCablesCarryTheirCurrentDensityAndDropTheirVoltage()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"kizaran-tel\",\"world\":true,\"firmware\":false}");
            Ok(s, "analysis.run", "{\"seconds\":0.2,\"accuracy\":\"fast\",\"rate\":50}");
            var data = Ok(s, "analysis.data", "{\"path\":" + JsonValue.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-cables-" + Guid.NewGuid().ToString("N") + ".json"))!.ToJsonString() + ",\"level\":\"summary\",\"channels\":[\"cable/\"]}");
            var file = JsonNode.Parse(System.IO.File.ReadAllText((string)data["path"]!))!;
            System.IO.File.Delete((string)data["path"]!);
            var columns = file["columns"]!.AsObject();
            var currents = columns.Where(c => c.Key.EndsWith("/current")).Select(c => Math.Abs((double)c.Value![2]!)).ToList();   // the final values
            Assert.Equal(3, currents.Count);
            double current = currents.Average();
            foreach (double i in currents) Assert.InRange(i / current, 0.99, 1.01);   // in series: one current

            var frame = Ok(s, "analysis.frame", "{\"time\":0.2,\"width\":96,\"height\":72,\"overlay\":\"current_density\"}");
            var layer = ((JsonArray)frame["legend"]!).First(x => (string)x!["kind"]! == "current_density")!;
            double thin = current / (RobotTwin.CoreSim.Sandbox.WorldCable.CrossSection(36) * 1e6);
            Assert.Equal("A/mm²", (string)layer["unit"]!);
            Assert.True((int)layer["lines"]! >= 3, layer.ToJsonString());
            Assert.InRange((double)layer["max"]! / thin, 0.98, 1.1);   // the thin cable's, at most a little more while it warmed up

            var drop = Ok(s, "analysis.frame", "{\"time\":0.2,\"width\":96,\"height\":72,\"overlay\":\"voltage_drop\"}");
            var dl = ((JsonArray)drop["legend"]!).First(x => (string)x!["kind"]! == "voltage_drop")!;
            Assert.Equal("V", (string)dl["unit"]!);
            var drops = columns.Where(c => c.Key.EndsWith("/drop")).Select(c => Math.Abs((double)c.Value![2]!)).OrderBy(x => x).ToList();
            Assert.InRange(drops[2] / drops[1], 50, 1e6);   // the 36 AWG cable drops far more than the 14 AWG ones (its resistance is 300 times theirs)
        }

        /// <summary>
        /// A straight, untwisted, symmetric wing thrown forward: its centre of lift is on its quarter chord, halfway along its span
        /// (every strip lifts alike), and the layer draws it as a cross with its lift's arrow. Looked at just after the throw:
        /// on its own its section's moment soon pitches it nose down and over, as a wing without a tail does.
        /// </summary>
        [Fact]
        public void AStraightWingLiftsAtItsQuarterChordMidSpan()
        {
            using var s = new ApiSession();
            var doc = new RobotTwin.CoreSim.Sandbox.WorldDocument();
            var w = doc.AddBody("wing", 0.12, 0.8, 0.01, new RobotTwin.CoreSim.Sandbox.WorldPose { Z = 3, Pitch = -4 });   // chord, span, thickness; nose up
            w.Name = "Kanat";
            w.Parameters["launch"] = "12";   // thrown forward along its +x
            string wing = w.Id;
            Ok(s, "world.load", new JsonObject { ["world_json"] = doc.ToJson(), ["firmware"] = false }.ToJsonString());
            Ok(s, "analysis.run", "{\"seconds\":0.04,\"accuracy\":\"fast\",\"rate\":50}");
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-wing-" + Guid.NewGuid().ToString("N") + ".json");
            Ok(s, "analysis.data", "{\"path\":" + JsonValue.Create(path)!.ToJsonString() + ",\"level\":\"summary\",\"channels\":[\"aero/" + wing + "/col-\",\"aero/" + wing + "/lift\"]}");
            var columns = JsonNode.Parse(System.IO.File.ReadAllText(path))!["columns"]!.AsObject();
            System.IO.File.Delete(path);
            double Final(string key) => (double)columns["aero/" + wing + "/" + key]![2]!;
            Assert.Equal(0.12 / 4, Final("col-x"), 9);
            Assert.Equal(0, Final("col-y"), 9);
            Assert.Equal(0.01 / 2, Final("col-z"), 9);
            Assert.True(Final("lift") > 0, "thrown forward nose up, it lifts");

            var frame = Ok(s, "analysis.frame", "{\"time\":0.04,\"width\":96,\"height\":72,\"overlay\":\"center_of_lift\"}");
            var layer = ((JsonArray)frame["legend"]!).First(x => (string)x!["kind"]! == "center_of_lift")!;
            Assert.Equal("N", (string)layer["unit"]!);
            Assert.Equal(5, (int)layer["lines"]!);   // the arrow, its head and the cross
        }
    }
}
