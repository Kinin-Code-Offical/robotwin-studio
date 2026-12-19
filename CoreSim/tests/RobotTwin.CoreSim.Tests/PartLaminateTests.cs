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

        private static string Error(ApiSession s, string method, string args)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] != null, method + " answered " + r["result"]?.ToJsonString());
            return r["error"]!["message"]!.GetValue<string>();
        }

        /// <summary>
        /// [kompozit-2] part.laminate's panel: a simply supported square [0/90/90/0] plate of T300/5208 (200 mm, 0.5 mm thick)
        /// under a uniform pressure bends at its middle as Navier's double series of classical lamination theory gives with the
        /// laminate's own D; strips clamped at one end or simply supported at both bend as beams of the laminate's d11; the first
        /// ply's load factor is where that ply's Tsai–Wu index reaches one; a panel held by fewer
        /// than one clamped or two simply supported edges, or with no load, is turned away saying why.
        /// </summary>
        [Fact]
        public void APanelBendsAsNaviersSeriesAndItsFirstPlyFailsAtItsFactor()
        {
            using var s = new ApiSession();
            const string plies = "[{\"material\":\"T300/5208\",\"angle_deg\":0},{\"material\":\"T300/5208\",\"angle_deg\":90},{\"material\":\"T300/5208\",\"angle_deg\":90},{\"material\":\"T300/5208\",\"angle_deg\":0}]";
            const double q = 100, side = 0.2;
            var r = Ok(s, "part.laminate", "{\"plies\":" + plies + ",\"panel\":{\"width_mm\":200,\"height_mm\":200,\"edges\":\"simple\",\"pressure_pa\":100}}");
            var d = r["abd"]!["d"]!.AsArray();
            double D(int i, int j) => (double)d[i]![j]! * 1e-3;   // N·mm → N·m
            double navier = 0;
            for (int m = 1; m < 200; m += 2)
                for (int n = 1; n < 200; n += 2)
                {
                    double am = m * Math.PI / side, bn = n * Math.PI / side;
                    double sign = ((m - 1) / 2 + (n - 1) / 2) % 2 == 0 ? 1 : -1;
                    navier += sign * 16 * q / (Math.PI * Math.PI * m * n) / (D(0, 0) * Math.Pow(am, 4) + 2 * (D(0, 1) + 2 * D(2, 2)) * am * am * bn * bn + D(1, 1) * Math.Pow(bn, 4));
                }

            var panel = r["panel"]!;
            double centre = (double)panel["deflection_centre_mm"]! * 1e-3, deepest = (double)panel["deflection_max_mm"]! * 1e-3;
            _out.WriteLine($"centre {centre * 1e3:F4} mm (Navier {navier * 1e3:F4}, {centre / navier - 1:P2}), deepest {deepest * 1e3:F4} mm at {panel["at_mm"]!.ToJsonString()}; {panel["elements"]!.ToJsonString()} elements in {(double)panel["seconds"]!:F2} s");
            Assert.InRange(centre / navier, 0.99, 1.01);
            Assert.InRange(deepest / centre, 0.999, 1.001);

            var first = panel["first_ply"]!;
            int ply = (int)first["ply"]!;
            double factor = (double)first["factor"]!;
            var atFailure = Ok(s, "part.laminate", "{\"plies\":" + plies + ",\"panel\":{\"width_mm\":200,\"height_mm\":200,\"edges\":\"simple\",\"pressure_pa\":" + (q * factor).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "}}")["panel"]!;
            double index = (double)atFailure["plies"]![ply]!["tsai_wu"]!;
            _out.WriteLine($"first ply {ply} at {factor:F1} times the pressure, at {first["at_mm"]!.ToJsonString()} mm: there its Tsai–Wu index {index:F6}");
            Assert.InRange(index, 0.9999, 1.0001);

            string loose = Error(s, "part.laminate", "{\"plies\":" + plies + ",\"panel\":{\"width_mm\":200,\"height_mm\":100,\"edges\":{\"left\":\"simple\",\"right\":\"free\",\"bottom\":\"free\",\"top\":\"free\"},\"pressure_pa\":100}}");
            string bare = Error(s, "part.laminate", "{\"plies\":" + plies + ",\"panel\":{\"width_mm\":200,\"height_mm\":100}}");
            _out.WriteLine($"one simple edge: {loose}; no load: {bare}");
            Assert.Contains("not held", loose);
            Assert.Contains("load", bare);

            // a strip clamped at one end, a force at its free end's middle: within a few per cent of the beam's F·L³/(3·b) d11
            var strip = Ok(s, "part.laminate", "{\"plies\":" + plies + ",\"panel\":{\"width_mm\":200,\"height_mm\":20,\"edges\":{\"left\":\"clamped\",\"right\":\"free\",\"bottom\":\"free\",\"top\":\"free\"},\"force\":{\"x_mm\":200,\"y_mm\":10,\"n\":0.01},\"elements\":40}}")["panel"]!;
            var dm = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) dm[i, j] = D(i, j);
            double d11 = (dm[1, 1] * dm[2, 2] - dm[1, 2] * dm[2, 1]) / (dm[0, 0] * (dm[1, 1] * dm[2, 2] - dm[1, 2] * dm[2, 1]) - dm[0, 1] * (dm[1, 0] * dm[2, 2] - dm[1, 2] * dm[2, 0]) + dm[0, 2] * (dm[1, 0] * dm[2, 1] - dm[1, 1] * dm[2, 0]));
            double beam = 0.01 * Math.Pow(0.2, 3) * d11 / (3 * 0.02), tip = (double)strip["deflection_max_mm"]! * 1e-3;
            _out.WriteLine($"strip: tip {tip * 1e3:F4} mm, the beam (D⁻¹'s d11) {beam * 1e3:F4} mm ({tip / beam - 1:P2})");
            Assert.InRange(tip / beam, 0.97, 1.05);

            // simply supported at its two ends only (free to slide along them: the weak in-plane springs hold it): 5·q·L⁴/384 · d11
            var span = Ok(s, "part.laminate", "{\"plies\":" + plies + ",\"panel\":{\"width_mm\":200,\"height_mm\":20,\"edges\":{\"left\":\"simple\",\"right\":\"simple\",\"bottom\":\"free\",\"top\":\"free\"},\"pressure_pa\":100,\"elements\":40}}")["panel"]!;
            double middle = (double)span["deflection_centre_mm"]! * 1e-3, simply = 5 * q * Math.Pow(0.2, 4) * d11 / 384;
            _out.WriteLine($"simply supported strip: middle {middle * 1e3:F4} mm, the beam {simply * 1e3:F4} mm ({middle / simply - 1:P2})");
            Assert.InRange(middle / simply, 0.97, 1.03);
        }
    }
}
