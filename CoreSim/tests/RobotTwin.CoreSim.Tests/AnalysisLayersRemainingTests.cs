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
    }
}
