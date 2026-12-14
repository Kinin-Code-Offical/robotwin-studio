using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bas-isik] The headless picture's real materials and light: no surface sends back more light than it gets, a matt one follows
    /// the cosine, a shadow's edge is as wide as the sun, and the same world gives the same picture on any number of cores.
    /// </summary>
    public class RealLookTests
    {
        private readonly ITestOutputHelper _out;

        public RealLookTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Request(ApiSession s, string method, string paramsJson) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static WorldRunner World(params (string Shape, string Material, string? Surface, double X)[] things)
        {
            var w = new WorldDocument { Title = "look" };
            foreach (var t in things)
            {
                var o = w.AddBody(t.Shape, 0.1, 0.1, 0.1, new WorldPose { X = t.X, Z = 0.5 }, t.Material);
                o.IsStatic = true;
                if (t.Surface != null) o.Parameters["surface"] = t.Surface;
            }

            return new WorldRunner(w, new RunnerOptions { Firmware = false });
        }

        private static RealLook Look(WorldRunner r, Vec3 sun, double pixel = 1e-6) => new RealLook(r, new List<VisualSurface>(), _ => true, null, sun.Normalized(), 50, pixel, 1);

        /// <summary>Under a sky as bright all round and no sun, nothing looks brighter than the sky, and glass, a mirror and white paint nearly as bright.</summary>
        [Theory]
        [InlineData("PLA", "parlak-boya")]
        [InlineData("steel", "parlatilmis")]
        [InlineData("steel", "fircalanmis")]
        [InlineData("wood", "ahsap")]
        [InlineData("brass", null)]
        public void NothingSendsBackMoreLightThanItGets(string material, string? surface)
        {
            using var r = World(("sphere", material, surface, 0));
            var look = Look(r, Vec3.UnitZ);
            look.Sun = default;
            look.EvenSky = new RealLook.Rgb(1, 1, 1);
            // rays across the ball's face, from straight on to grazing, from above so the ground is behind nothing
            const int n = 64;
            var light = look.Light(n, n, (u, v) => (new Vec3((u + 0.5 - n / 2) / n * 0.1, (v + 0.5 - n / 2) / n * 0.1, 1), -Vec3.UnitZ, 10, 0), false);
            var on = new List<double>();
            for (int v = 0; v < n; v++)
            for (int u = 0; u < n; u++)
                if (Math.Sqrt(Math.Pow((u + 0.5 - n / 2) / n, 2) + Math.Pow((v + 0.5 - n / 2) / n, 2)) < 0.46) on.Add(Math.Max(light[v * n + u].R, Math.Max(light[v * n + u].G, light[v * n + u].B)));
            _out.WriteLine($"{material} {surface}: brightest {on.Max():F3}, mean {on.Average():F3} of the sky");
            Assert.True(on.Max() <= 1.03, $"{on.Max():F3} times the light it gets");
        }

        /// <summary>A pane in front of a bright sky: what it does not mirror comes through, 4 % lost to nothing.</summary>
        [Fact]
        public void APaneLetsTheSkyThroughAndMirrorsTheRest()
        {
            using var r = World(("box", "glass", null, 0));
            var look = Look(r, Vec3.UnitZ);
            look.Sun = default;
            look.EvenSky = new RealLook.Rgb(1, 1, 1);
            var light = look.Light(8, 8, (u, v) => (new Vec3(-1, (u - 3.5) * 0.005, 0.55 + (v - 3.5) * 0.005), Vec3.UnitX, 10, 0), false);
            double mean = light.Average(c => c.G);
            _out.WriteLine($"through a 100 mm block of glass: {mean:F3} of the sky behind it");
            Assert.InRange(mean, 0.85, 1.01);
        }

        /// <summary>A matt plate turned from the sun dims by the cosine of the turn.</summary>
        [Fact]
        public void AMattFaceFollowsTheCosine()
        {
            using var r = World(("box", "concrete", "mat-boya", 0));
            double At(double deg)
            {
                double a = deg * Math.PI / 180;
                var look = Look(r, new Vec3(Math.Sin(a), 0, Math.Cos(a)));
                look.EvenSky = new RealLook.Rgb(0, 0, 0);
                look.Sun = new RealLook.Rgb(1, 1, 1);
                return look.Light(8, 8, (u, v) => (new Vec3((u - 3.5) * 0.005, (v - 3.5) * 0.005, 1), new Vec3(0, 0, -1), 10, 0), false).Average(c => c.G);
            }

            double square = At(0);
            foreach (double deg in new[] { 30.0, 45, 60, 75 })
            {
                double share = At(deg) / square;
                _out.WriteLine($"{deg} deg: {share:F3} (cos {Math.Cos(deg * Math.PI / 180):F3})");
                Assert.InRange(share, Math.Cos(deg * Math.PI / 180) * 0.93, Math.Cos(deg * Math.PI / 180) * 1.07);
            }
        }

        /// <summary>The edge of a shadow is as soft as the sun is wide: 0.53° over the 0.4 m to the ground, 3.7 mm.</summary>
        [Fact]
        public void AShadowsEdgeIsAsWideAsTheSun()
        {
            using var r = World(("box", "PLA", null, 0));
            var look = Look(r, new Vec3(0, 0, 1));
            look.EvenSky = new RealLook.Rgb(0, 0, 0);
            look.Sun = new RealLook.Rgb(1, 1, 1);
            // the ground under the box's edge (x = 50 mm), looked at from below the box's side, 0.1 mm a column, 400 rays a column
            const int w = 120, h = 400;
            var light = look.Light(w, h, (u, v) => (new Vec3(0.044 + u * 1e-4, (v - h / 2) * 1e-4, 0.3), -Vec3.UnitZ, 1, 0), false);
            var column = Enumerable.Range(0, w).Select(u => Enumerable.Range(0, h).Average(v => light[v * w + u].G)).ToArray();
            double full = column.Skip(w - 10).Average();
            int first = Array.FindIndex(column, c => c > 0.02 * full), last = Array.FindIndex(column, c => c > 0.98 * full);
            double wide = (last - first) * 1e-4, due = 2 * 0.5 * Math.Tan(0.53 / 2 * Math.PI / 180);
            _out.WriteLine($"from dark to light over {wide * 1000:F1} mm ({due * 1000:F1} mm by the sun's width from 0.5 m)");
            Assert.InRange(wide / due, 0.65, 1.1);
        }

        [Fact]
        public void TheSamePictureOnOneCoreAndOnAllAndTheFlatOneAsItWas()
        {
            string Frame(string extra)
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"surfaces\",\"world\":true}");
                return (string)Ok(s, "render.frame", "{\"width\":96,\"height\":64" + extra + "}")["data"]!;
            }

            string all = Frame(",\"style\":\"real\"");
            RayCamera.SingleCore = true;
            string one;
            try
            {
                one = Frame(",\"style\":\"real\"");
            }
            finally
            {
                RayCamera.SingleCore = false;
            }

            Assert.Equal(all, one);
            Assert.Equal(all, Frame(",\"style\":\"real\",\"seed\":1"));
            Assert.NotEqual(all, Frame(",\"style\":\"real\",\"seed\":2"));
            string flat = Frame(string.Empty);
            Assert.Equal(flat, Frame(",\"style\":\"flat\""));
            Assert.NotEqual(all, flat);
        }

        /// <summary>The style goes with a colour picture, a recording of the run and an analysis' frame; a wrong one is said.</summary>
        [Fact]
        public void TheStyleIsTakenWhereAPictureIsMade()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            Assert.Equal("invalid_param", (string)Request(s, "render.frame", "{\"width\":32,\"height\":24,\"style\":\"oil\"}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Request(s, "render.frame", "{\"width\":32,\"height\":24,\"style\":\"real\",\"output\":\"depth\"}")["error"]!["data"]!["reason"]!);
            Ok(s, "render.record", "{\"width\":48,\"height\":32,\"fps\":20,\"style\":\"real\"}");
            Ok(s, "sim.step", "{\"duration\":0.1}");
            Assert.True((int)Ok(s, "render.record_stop")["frames"]! >= 2);
            Ok(s, "analysis.run", "{\"duration\":0.2}");
            string flat = (string)Ok(s, "analysis.frame", "{\"time\":0.1,\"width\":48,\"height\":32}")["data"]!, real = (string)Ok(s, "analysis.frame", "{\"time\":0.1,\"width\":48,\"height\":32,\"style\":\"real\"}")["data"]!;
            Assert.NotEqual(flat, real);
        }
    }
}
