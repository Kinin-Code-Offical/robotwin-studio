using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [topoloji] SIMP topology optimisation against Andreassen et al.'s 88-line code (2011, Fig. 3): the MBB beam's half on
    /// 60 × 20 elements at half the volume, p 3, r_min 2.4, ends at compliance 216.81 with the sensitivity filter and 233.71
    /// with the density filter. A full grid of solid elements bends as the element's own stiffness says.
    /// </summary>
    public class TopologyTests
    {
        private readonly ITestOutputHelper _out;

        public TopologyTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(false, 216.81)]
        [InlineData(true, 233.71)]
        public void TheMbbBeamEndsAtThe88LineCodesCompliance(bool densityFilter, double published)
        {
            var simp = new Simp2D(60, 20, 0.5, 3, 2.4, densityFilter).Mbb();
            simp.Optimise();
            double volume = simp.Physical.Average();
            int grey = simp.Physical.Count(x => x > 0.1 && x < 0.9);
            _out.WriteLine($"{(densityFilter ? "density" : "sensitivity")} filter: c {simp.Compliance:0.00} (published {published}), {simp.Iterations} iterations, volume {volume:0.0000}, {grey} grey elements of 1200");
            Assert.InRange(simp.Compliance, published * 0.99, published * 1.01);
            Assert.InRange(volume, 0.499, 0.501);
        }

        [Fact]
        public void TheElementStiffnessIsSymmetricAndRigidMotionsAreFree()
        {
            var k = Simp2D.ElementStiffness(0.3);
            for (int i = 0; i < 8; i++)
                for (int j = 0; j < 8; j++) Assert.Equal(k[i, j], k[j, i], 12);
            // a translation along x and one along y move it without strain: K·u = 0
            foreach (var u in new[] { new double[] { 1, 0, 1, 0, 1, 0, 1, 0 }, new double[] { 0, 1, 0, 1, 0, 1, 0, 1 } })
                for (int i = 0; i < 8; i++) Assert.Equal(0, Enumerable.Range(0, 8).Sum(j => k[i, j] * u[j]), 12);
        }

        [Fact]
        public void TheApiLaysOutACantilever()
        {
            using var s = new Automation.ApiSession();
            // a cantilever 40 × 20: the left edge held, a load down at the middle of the right edge
            string supports = string.Join(",", Enumerable.Range(0, 21).Select(y => "{\"x\":0,\"y\":" + y + ",\"fix\":\"xy\"}"));
            var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"analysis.topology\",\"params\":{\"nelx\":40,\"nely\":20,\"volume\":0.4,\"loads\":[{\"x\":40,\"y\":10,\"fy\":-1}],\"supports\":[" + supports + "]}}")!)!;
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            var res = r["result"]!;
            var d = ((System.Text.Json.Nodes.JsonArray)res["densities"]!).Select(x => (double)x!).ToArray();
            _out.WriteLine($"cantilever: c {(double)res["compliance"]!:0.00} after {(int)res["iterations"]!} iterations, volume {(double)res["volume"]!:0.000}");
            Assert.Equal(800, d.Length);
            Assert.InRange((double)res["volume"]!, 0.399, 0.401);
            // the layout is mirror-symmetric about the load's line, as the problem is
            double asym = 0;
            for (int y = 0; y < 10; y++)
                for (int x = 0; x < 40; x++) asym = Math.Max(asym, Math.Abs(d[y * 40 + x] - d[(19 - y) * 40 + x]));
            Assert.True(asym < 0.05, asym.ToString());
        }

        /// <summary>[topoloji] The API in 3D: the MBB beam's half through a depth of two elements, its layers alike, at its volume.</summary>
        [Fact]
        public void TheApiLaysOutABoxToo()
        {
            using var s = new Automation.ApiSession();
            var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"analysis.topology\",\"params\":{\"nelx\":30,\"nely\":10,\"nelz\":2,\"volume\":0.5,\"radius\":1.5,\"preset\":\"mbb\"}}")!)!;
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            var res = r["result"]!;
            var d = ((System.Text.Json.Nodes.JsonArray)res["densities"]!).Select(x => (double)x!).ToArray();
            _out.WriteLine($"MBB box: c {(double)res["compliance"]!:0.00} after {(int)res["iterations"]!} iterations, volume {(double)res["volume"]!:0.000}");
            Assert.Equal(600, d.Length);
            Assert.InRange((double)res["volume"]!, 0.499, 0.501);
            double apart = 0;
            for (int k = 0; k < 300; k++) apart = Math.Max(apart, Math.Abs(d[k] - d[300 + k]));
            Assert.True(apart < 0.02, apart.ToString());
        }
    }
}
