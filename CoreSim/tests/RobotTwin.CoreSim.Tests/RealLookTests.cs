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

        /// <summary>A big matt slab for a floor, a lamp hanging over it if asked (a scene light on a small ball), the room's daylight as asked.</summary>
        private static WorldRunner Room(double roomLight, string? light, double height = 0.5, params (string Key, string Value)[] settings)
        {
            var w = new WorldDocument { Title = "room", RoomLight = roomLight };
            var slab = w.AddBody("box", 4, 4, 0.02, new WorldPose { Z = 0.01 }, "concrete");
            slab.IsStatic = true;
            slab.Parameters["surface"] = "mat-boya";
            if (light != null)
            {
                var lamp = w.AddBody("sphere", 0.01, 0.01, 0.01, new WorldPose { Z = 0.02 + height }, "PLA");
                lamp.IsStatic = true;
                lamp.Parameters["light"] = light;
                foreach (var (key, value) in settings) lamp.Parameters[key] = value;
            }

            return new WorldRunner(w, new RunnerOptions { Firmware = false });
        }

        /// <summary>The slab's light at a point seen from straight above: the mean of 8 × 8 rays over 2 cm.</summary>
        private static double FloorAt(RealLook look, double x, double y = 0) =>
            look.Light(8, 8, (u, v) => (new Vec3(x + (u - 3.5) * 0.0025, y + (v - 3.5) * 0.0025, 0.3), -Vec3.UnitZ, 1, 0), false).Average(c => c.Light);

        /// <summary>
        /// [bas-isik] A dark room, one 800 lm bulb (6500 K, no reach) 0.5 m over the floor: the floor under it gets I/h² = 254.6 lx, which
        /// is 0.637 of the 400 lx the room's daylight gives it; away from it the light falls as cos³θ.
        /// </summary>
        [Fact]
        public void ABulbLightsTheFloorByTheInverseSquareAndItsCosine()
        {
            using var lit = Room(0, "point", 0.5, ("light.lm", "800"), ("light.k", "6500"), ("light.range", "0"));
            using var day = Room(1, null);
            var sun = new Vec3(0.3, 0.2, 1).Normalized();
            double under = FloorAt(Look(lit, sun), 0.3), daylight = FloorAt(Look(day, sun), 0.3);
            // (0.3 m off the bulb: its cos³θ there)
            double cos = 0.5 / Math.Sqrt(0.25 + 0.09), expected = 800 / (4 * Math.PI) / 0.25 * cos * cos * cos / 400;
            _out.WriteLine($"0.3 m off the bulb: {under / daylight:F4} of the daylight ({expected:F4} by its lux)");
            Assert.InRange(under / daylight, expected * 0.93, expected * 1.07);
            double at0 = FloorAt(Look(lit, sun), 0.05);
            foreach (double x in new[] { 0.25, 0.5, 0.8 })
            {
                double c0 = 0.5 / Math.Sqrt(0.25 + 0.0025), c = 0.5 / Math.Sqrt(0.25 + x * x), law = Math.Pow(c / c0, 3), share = FloorAt(Look(lit, sun), x) / at0;
                _out.WriteLine($"{x} m out: {share:F3} of the light by it (cos³θ {law:F3})");
                Assert.InRange(share, law * 0.93, law * 1.07);
            }
        }

        /// <summary>[bas-isik] A spot of 40° pointing down from 0.5 m lights the floor within its cone (0.18 m round) and none beyond it.</summary>
        [Fact]
        public void ASpotLightsItsConeAndNothingOutside()
        {
            using var lit = Room(0, "spot", 0.5, ("light.angle", "40"), ("light.inner", "70"));
            var look = Look(lit, Vec3.UnitZ);
            double inside = FloorAt(look, 0.05), outside = FloorAt(look, 0.25);
            _out.WriteLine($"inside the cone {inside:E3}, outside {outside:E3}");
            Assert.True(inside > 0.01, $"{inside}");
            Assert.True(outside < 1e-3 * inside, $"{outside}");
        }

        /// <summary>[bas-isik] A room dimmed to half its daylight is half as bright; dark, it is black.</summary>
        [Fact]
        public void ADimmedRoomDimsTheDaylight()
        {
            var sun = new Vec3(0.3, 0.2, 1).Normalized();
            using var full = Room(1, null);
            using var half = Room(0.5, null);
            using var dark = Room(0, null);
            double f = FloorAt(Look(full, sun), 0.3), h = FloorAt(Look(half, sun), 0.3), d = FloorAt(Look(dark, sun), 0.3);
            _out.WriteLine($"full {f:F4}, half {h:F4}, dark {d:E2}");
            Assert.InRange(h / f, 0.49, 0.51);
            Assert.Equal(0, d, 12);
        }

        /// <summary>
        /// [bas-isik] The dark room of LEDs and bulbs (its room light 6 % of 400 lx), run 0.3 s (a bulb's filament warms in tens of
        /// milliseconds): the floor 6 cm from the lit bulb is brighter than the floor far from all of them by what the lights give
        /// it over what the room does, (24 lx + E) / 24 lx, E the lights' I·cos φ / d² there.
        /// </summary>
        [Fact]
        public void TheLitPartsOfADarkRoomLightIt()
        {
            using var r = new WorldRunner(WorldExamples.Lights(RobotTwin.CoreSim.Design.PartLibrary.Default), new RunnerOptions { Firmware = false });
            for (int i = 0; i < 300; i++) r.Step(1e-3);
            var look = Look(r, new Vec3(-0.35, 0.45, 1).Normalized());
            var at = new Vec3(0.26, -0.09, 0);
            double near = look.Light(8, 8, (u, v) => (new Vec3(at.X + (u - 3.5) * 0.002, at.Y + (v - 3.5) * 0.002, 0.3), -Vec3.UnitZ, 1, 0), false).Average(c => c.Light);
            double far = look.Light(8, 8, (u, v) => (new Vec3(0.9 + (u - 3.5) * 0.002, 0.9 + (v - 3.5) * 0.002, 0.3), -Vec3.UnitZ, 1, 0), false).Average(c => c.Light);
            double lux = 0;
            foreach (var (e, from, axis, _, _) in r.Sensing!.LightsNow())
            {
                var to = from - at;
                double d = to.Length, cos = to.Z / d;
                if (cos > 0) lux += e.Flux * e.IntensityPerLumen(-(to / d).Dot(axis)) * cos / Math.Max(d * d, 2.5e-5) * e.Window(d);
            }

            double room = r.Sensing.Environment.AmbientLux * r.World.RoomLight, expected = (room + lux) / room;
            _out.WriteLine($"by the bulb {near / far:F3} times the floor far off ({expected:F3} by {lux:F1} lx over the room's {room:F0})");
            Assert.InRange(near / far, expected * 0.85, expected * 1.15);
        }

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
        public void TheSamePictureOnOneCoreAndOnAll()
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
            Assert.Equal(all, Frame(string.Empty));   // unasked, a picture shows what the parts look like
            Assert.NotEqual(all, Frame(",\"style\":\"flat\""));
        }

        /// <summary>The style goes with a colour picture, a recording of the run and an analysis' frame; a wrong one is said.</summary>
        [Fact]
        public void TheFloorIsDrawnAsItsMaterialAndItsTapeStaysBlack()
        {
            RealLook Floor(string? material, bool endless = false, bool line = false, double pixel = 1e-6)
            {
                var w = new WorldDocument { Title = "floor" };
                w.Environment.Width = 3;
                w.Environment.Depth = 2;
                w.Environment.FloorMaterial = material;
                w.Environment.Endless = endless;
                w.Environment.Track = line ? "custom" : "none";
                if (line) w.Environment.Lines.Add(new List<double[]> { new[] { -1.0, 0.0 }, new[] { 1.0, 0.0 } });
                return new RealLook(new WorldRunner(w, new RunnerOptions { Firmware = false }), new List<VisualSurface>(), _ => true, null, new Vec3(0.2, 0.1, 1).Normalized(), 50, pixel, 1);
            }

            (double R, double G, double B) At(RealLook look, double x, double y)
            {
                var c = look.GroundAt(x, y, 1);
                return (c.R, c.G, c.B);
            }

            var grass = At(Floor("grass", pixel: 0.2), 0.3, 0.4);
            var asphalt = At(Floor("asphalt", pixel: 0.2), 0.3, 0.4);
            var bare = At(Floor(null), 0.3, 0.4);
            _out.WriteLine($"grass {grass}, asphalt {asphalt}, bare {bare}");
            Assert.True(grass.G > 1.5 * grass.R && grass.G > 2 * grass.B);
            Assert.True(asphalt.G < 0.08 && Math.Abs(asphalt.R - asphalt.B) < 0.02);

            // limited, it ends at its edge; endless, it goes on
            Assert.Equal(At(Floor(null), 7.3, 0.4), At(Floor("asphalt"), 7.3, 0.4));
            Assert.InRange(At(Floor("asphalt", endless: true, pixel: 0.2), 7.3, 0.4).G, 0, 0.08);

            // tape on the material, and the material beside it
            var track = Floor("wood", line: true);
            Assert.True(At(track, 0.2, 0).G < 0.02);
            Assert.True(At(track, 0.2, 0.3).R > 1.3 * At(track, 0.2, 0.3).B);

            // from afar a point is the mean of what its pixel covers
            var near = Floor("concrete");
            double sum = 0;
            for (int i = 0; i < 40; i++)
                for (int j = 0; j < 40; j++) sum += At(near, -0.5 + i / 40.0, -0.5 + j / 40.0).G / 1600;
            Assert.InRange(At(Floor("concrete", pixel: 1), 0, 0).G / sum, 0.85, 1.15);
        }

        /// <summary>
        /// [duvar-gok] What a face gets from the whole open sky before it: the mean of the sky over its half, weighed by the cosine. A wall used to be
        /// given the horizon's light alone, twice what comes to it.
        /// </summary>
        [Fact]
        public void AFaceGetsTheSkysMeanOverItsHalf()
        {
            using var r = World(("box", "PLA", null, 0));
            var look = Look(r, new Vec3(0.3, 0.2, 1));
            foreach (double nz in new[] { 1, 0.8, 0.5, 0.2, 0, -0.2, -0.5, -0.8, -1 })
            {
                var n = new Vec3(Math.Sqrt(1 - nz * nz), 0, nz);
                Vec3 t = n.AnyPerpendicular(), b = n.Cross(t);
                double red = 0, blue = 0;
                const int rays = 40000;
                for (int i = 0; i < rays; i++)
                {
                    double u = (i + 0.5) / rays, phi = 2 * Math.PI * (i * 0.6180339887498949 % 1), s = Math.Sqrt(u);
                    var got = look.Sky(t * (s * Math.Cos(phi)) + b * (s * Math.Sin(phi)) + n * Math.Sqrt(1 - u));
                    (red, blue) = (red + got.R / rays, blue + got.B / rays);
                }

                var said = look.SkyOn(n);
                _out.WriteLine($"{nz,4}: red {red:F4} / {said.R:F4}, blue {blue:F4} / {said.B:F4}");
                Assert.InRange(said.R / red, 0.98, 1.02);
                Assert.InRange(said.B / blue, 0.98, 1.02);
            }

            for (double z = 0; z <= 1; z += 0.00037) Assert.InRange(RealLook.Paling(z) - Math.Pow(z, 0.55), -1e-6, 1e-6);
            Assert.Equal(1, RealLook.Paling(1), 12);
        }

        /// <summary>[bas-gpu] Where a picture is drawn: asked of the CPU it is drawn there and says so, asked of a card where there is none it is refused.</summary>
        [Fact]
        public void APictureSaysWhatDrewIt()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"surfaces\",\"world\":true}");
            var auto = Ok(s, "render.frame", "{\"width\":64,\"height\":48}");
            var cpu = Ok(s, "render.frame", "{\"width\":64,\"height\":48,\"device\":\"cpu\"}");
            Assert.Equal("cpu", (string)cpu["device"]!);
            Assert.Equal((string)auto["data"]!, (string)cpu["data"]!);
            foreach (var wrong in new[] { "gpu", "tpu" })
            {
                var no = Request(s, "render.frame", "{\"width\":64,\"height\":48,\"device\":\"" + wrong + "\"}");
                Assert.Contains("device", no["error"]!.ToJsonString());
            }
        }

        /// <summary>
        /// [resim-hizi] What a ray to a surface's sky meets sends on its mean colour, not the grain or the letter it met: over the thing the two are the same light. A print with a hole in it is
        /// known for one, so a shadow ray still asks it where the hole is.
        /// </summary>
        [Fact]
        public void WhatAMeanColourLeavesOutIsOnlyTheGrain()
        {
            foreach (var floor in new[] { "wood", "concrete", "asphalt", "tile", "steel" })
            {
                string name = FloorPattern.Name(floor)!;
                double fine = 0, mean = 0;
                for (int i = 0; i < 40000; i++)
                {
                    double x = i * 0.7548776662466927 % 1 * 4 - 2, y = i * 0.5698402909980532 % 1 * 4 - 2;   // (spread evenly, on no grid the pattern could lie on)
                    fine += FloorPattern.At(name, x, y, 4, 4, 1e-4).G;
                    mean += FloorPattern.MeanAt(name, x, y, 4, 4).G;
                }

                _out.WriteLine($"{floor}: {mean / fine:F4} of its light in the mean");
                Assert.InRange(mean / fine, 0.98, 1.02);
            }

            // white letters on black, a quarter of it: a quarter of the light of white
            const int n = 128;
            byte[] Print(byte alpha)
            {
                var px = new byte[4 * n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        byte c = x % 2 == 0 && y % 2 == 0 ? (byte)255 : (byte)0;
                        int k = 4 * (y * n + x);
                        (px[k], px[k + 1], px[k + 2], px[k + 3]) = (c, c, c, 255);
                    }

                px[4 * 77 + 3] = alpha;
                return px;
            }

            var picture = new RobotTwin.CoreSim.Models3D.PaintedPicture(n, n, Print(255));
            Assert.False(picture.Clear);
            Assert.True(new RobotTwin.CoreSim.Models3D.PaintedPicture(n, n, Print(40)).Clear);
            for (int i = 0; i < 20; i++) Assert.InRange(picture.MeanAt(i / 19.0, 1 - i / 19.0).G, 0.24, 0.26);
        }

        [Fact]
        public void TheStyleIsTakenWhereAPictureIsMade()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            Assert.Equal("invalid_param", (string)Request(s, "render.frame", "{\"width\":32,\"height\":24,\"style\":\"oil\"}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Request(s, "render.frame", "{\"width\":32,\"height\":24,\"style\":\"real\",\"output\":\"material\"}")["error"]!["data"]!["reason"]!);
            Assert.True((bool)Ok(s, "render.frame", "{\"width\":32,\"height\":24,\"style\":\"real\",\"output\":\"depth\"}")["valid"]!);   // [arac-resmi] of the shapes in the picture
            Ok(s, "render.record", "{\"width\":48,\"height\":32,\"fps\":20,\"style\":\"real\"}");
            Ok(s, "sim.step", "{\"duration\":0.1}");
            Assert.True((int)Ok(s, "render.record_stop")["frames"]! >= 2);
            Ok(s, "analysis.run", "{\"seconds\":0.2}");
            string Style(string method, string more) => (string)Ok(s, method, "{\"width\":48,\"height\":32" + more + "}")["style"]!;
            Assert.Equal("real", Style("render.frame", string.Empty));
            Assert.Equal("real", Style("analysis.frame", ",\"time\":0.1"));
            Assert.Equal("flat", Style("analysis.frame", ",\"time\":0.1,\"style\":\"flat\""));
            Assert.Equal("flat", Style("render.frame", ",\"overlay\":\"temperature\""));   // its colours are temperatures
            Assert.Equal("flat", Style("analysis.frame", ",\"time\":0.1,\"overlay\":\"speed\""));
            Assert.Equal("flat", Style("render.frame", ",\"colour_seed\":3"));   // a dataset's
            Assert.Equal("real", Style("render.frame", ",\"overlay\":\"temperature\",\"style\":\"real\""));
            Assert.Null(Ok(s, "render.frame", "{\"width\":48,\"height\":32,\"output\":\"depth\"}")["style"]);
        }
    }
}
