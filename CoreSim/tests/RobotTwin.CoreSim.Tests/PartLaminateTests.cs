using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kompozit] part.laminate: a symmetric cross-ply's A and D are the plies' Q summed over their thicknesses and its B is
    /// nothing; a unidirectional laminate pulled along its fibres fails at its plies' X_t (Tsai–Wu's root there, whatever
    /// X_c is) with Hashin's fibre-tension index one; a ply given by its values works as a library one.
    /// </summary>
    public sealed class PartLaminateTests
    {
        private readonly ITestOutputHelper _out;

        public PartLaminateTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ACrossPlyAndAUnidirectionalLaminateAreAsTheTheorySays()
        {
            using var s = new ApiSession();
            var cross = Ok(s, "part.laminate", "{\"plies\":[{\"material\":\"T300/5208\",\"angle_deg\":0},{\"material\":\"T300/5208\",\"angle_deg\":90},{\"material\":\"T300/5208\",\"angle_deg\":90},{\"material\":\"T300/5208\",\"angle_deg\":0}]}");
            var ply = Lamina.Library["T300/5208"];
            var (q11, q12, q22, q66) = ply.Reduced;
            double t = 0.125e-3, h = 4 * t;
            double a11 = 2 * (q11 + q22) * t, a12 = 4 * q12 * t, a66 = 4 * q66 * t;
            // D: the 0° plies outside (z from h/4 to h/2 either side), the 90° inside
            double outer = 2 * (Math.Pow(h / 2, 3) - Math.Pow(h / 4, 3)) / 3, inner = 2 * Math.Pow(h / 4, 3) / 3;
            double d11 = q11 * outer + q22 * inner, d22 = q22 * outer + q11 * inner;
            var a = cross["abd"]!["a"]!;
            var b = cross["abd"]!["b"]!;
            var d = cross["abd"]!["d"]!;
            _out.WriteLine($"A11 {(double)a[0]![0]!:F1} N/mm (theory {a11 * 1e-3:F1}), A12 {(double)a[0]![1]!:F2} ({a12 * 1e-3:F2}), A66 {(double)a[2]![2]!:F2} ({a66 * 1e-3:F2}); D11 {(double)d[0]![0]!:F1} N·mm ({d11 * 1e3:F1}), D22 {(double)d[1]![1]!:F1} ({d22 * 1e3:F1})");
            Assert.Equal(a11 * 1e-3, (double)a[0]![0]!, 6);
            Assert.Equal(a11 * 1e-3, (double)a[1]![1]!, 6);
            Assert.Equal(a12 * 1e-3, (double)a[0]![1]!, 6);
            Assert.Equal(a66 * 1e-3, (double)a[2]![2]!, 6);
            Assert.Equal(d11 * 1e3, (double)d[0]![0]!, 6);
            Assert.Equal(d22 * 1e3, (double)d[1]![1]!, 6);
            Assert.All(((JsonArray)b).SelectMany(r => (JsonArray)r!), x => Assert.True(Math.Abs((double)x!) < 1e-6, "a symmetric laminate has no B"));
            Assert.Equal(0.5, (double)cross["thickness_mm"]!, 9);

            // four Scotchply plies along x pulled with 100 N/mm: the plies fail at X_t = 1062 MPa (X_c 610 does not count)
            var uni = Ok(s, "part.laminate", "{\"plies\":[{\"material\":\"Scotchply 1002\",\"angle_deg\":0},{\"material\":\"Scotchply 1002\",\"angle_deg\":0},{\"material\":\"Scotchply 1002\",\"angle_deg\":0},{\"material\":\"Scotchply 1002\",\"angle_deg\":0}],\"n\":[100,0,0]}");
            double factor = (double)uni["first_ply"]!["factor"]!;
            double expected = 1062e6 * 4 * t / 100e3;
            _out.WriteLine($"first ply at {factor:F4} × the load ({expected:F4} from X_t), Nx {(double)uni["first_ply"]!["n"]![0]!:F1} N/mm");
            Assert.Equal(expected, factor, 6);
            var p0 = ((JsonArray)uni["plies"]!)[0]!;
            Assert.Equal(100e3 / (4 * t) / 1e6, (double)p0["s1"]!, 3);   // each ply carries the load alike along its fibres
            double hashinAtFailure = Math.Pow((double)p0["s1"]! * factor / 1062, 2);
            Assert.Equal(1, hashinAtFailure, 6);
            Assert.Equal("fibre tension", (string)p0["mode"]!);

            // a ply given by its values gives what the library's does
            var given = Ok(s, "part.laminate", "{\"plies\":[{\"material\":{\"e1\":38.6,\"e2\":8.27,\"g12\":4.14,\"nu12\":0.26,\"xt\":1062,\"xc\":610,\"yt\":31,\"yc\":118,\"s\":72},\"angle_deg\":0,\"thickness_mm\":0.5}],\"n\":[100,0,0]}");
            Assert.Equal(expected, (double)given["first_ply"]!["factor"]!, 6);
        }
    }
}
