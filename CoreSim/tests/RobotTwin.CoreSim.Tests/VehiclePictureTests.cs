using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [arac-resmi] A vehicle in a picture: put together of its parts where the run has them, by the name every other method knows it by,
    /// whole in a picture nobody gave a place (docs/gelistirici/tasarim/arac-resmi.md). It was a dark box called "gövde".
    /// </summary>
    public class VehiclePictureTests
    {
        private readonly ITestOutputHelper _out;

        public VehiclePictureTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args.Replace('\'', '"') + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static ApiSession Loaded(string example)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':false,'firmware':false}");
            return s;
        }

        private static VehicleRunner Running(Func<PartLibrary, Schematic> template)
        {
            var v = new VehicleRunner(template(PartLibrary.Default), null, new RunnerOptions { Firmware = false });
            v.Step(0.05);
            return v;
        }

        /// <summary>The first thing a ray meets of what a realistic picture draws, and how far; null for nothing.</summary>
        private static (VisualSurface Surface, double Distance)? Seen(VehicleRunner v, Vec3 from, Vec3 way)
        {
            (VisualSurface, double)? near = null;
            foreach (var s in v.VisualSurfaces(true))
                if (s.Raycast(from, way.Normalized(), near?.Item2 ?? 10, out var hit)) near = (s, hit.Distance);
            return near;
        }

        private static Vec3 On(VehicleRunner v, double x, double y, double z) => v.Mechanics!.World.VehicleBody.ToWorld(new Vec3(x, y, z) - v.Mechanics.CenterOfMass);

        private static List<string> Objects(JsonNode picture) => picture["instances"]!.AsArray().Select(i => (string)i!["object"]!).ToList();

        /// <summary>A picture's numbers name what object.list names, and what is hidden is not in it.</summary>
        [Fact]
        public void APictureKnowsTheVehicleByItsName()
        {
            using var s = Loaded("obstacle-avoider");
            var listed = Ok(s, "object.list").AsArray().Select(o => (string)o!["id"]!).ToList();
            var seen = Objects(Ok(s, "render.frame", "{'object':'vehicle','output':'instance','width':160,'height':120}"));
            _out.WriteLine(string.Join(" ", listed) + " | " + string.Join(" ", seen));
            Assert.Contains("vehicle", listed);
            Assert.Contains("vehicle", seen);
            Assert.All(seen, o => Assert.DoesNotMatch("gövde|duvar|engel", o));
            Assert.DoesNotContain("vehicle", Objects(Ok(s, "render.frame", "{'object':'vehicle','output':'instance','width':160,'height':120,'hide':['vehicle']}")));
        }

        /// <summary>A ray, a range sensor and a picture call the same wall by one name.</summary>
        [Fact]
        public void EveryAnswerNamesTheArenaAlike()
        {
            using var s = Loaded("obstacle-avoider");
            var at = Ok(s, "object.get_pose", "{'id':'vehicle'}")["position"]!.AsArray().Select(x => (double)x!).ToArray();
            string from = FormattableString.Invariant($"[{at[0]}, {at[1]}, {at[2] + 0.01}]");
            string way = "'eye':" + from + ",'target':" + FormattableString.Invariant($"[{at[0] - 1}, {at[1]}, {at[2] + 0.01}]") + ",'width':16,'height':16,'fov_deg':10,'hide':['vehicle']";
            string ray = (string)Ok(s, "render.pick", "{" + way + ",'x':8,'y':8}")["object"]!;
            Assert.Equal(ray, (string)Ok(s, "geometry.raycast", "{'from':" + from + ",'direction':[-1,0,0],'ignore':'vehicle'}")["object"]!);
            Ok(s, "sensor.add", "{'name':'far','type':'range','offset':[0,0,0.05],'rotation':[0,0,1,0],'params':{'range_max':10}}");
            var read = Ok(s, "sensor.read", "{'name':'far'}");
            string seen = Objects(Ok(s, "render.frame", "{" + way + ",'output':'instance'}")).Single();
            _out.WriteLine(ray + " | " + read.ToJsonString() + " | " + seen);
            Assert.StartsWith("wall", ray);
            Assert.Equal(ray, seen);
            Assert.Contains("\"" + ray + "\"", read.ToJsonString());
        }

        /// <summary>
        /// A mask is of the picture: a clear background leaves whole what the colour picture shows, in a vehicle and in a world. The
        /// alpha was of the bodies the physics holds the parts by: a vehicle lost its wheels.
        /// </summary>
        [Theory]
        [InlineData("obstacle-avoider", false)]
        [InlineData("car", true)]
        [InlineData("servo-arm", true)]
        public void AMaskIsOfWhatThePictureShows(string example, bool world)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':" + (world ? "true" : "false") + ",'firmware':false}");
            const int w = 200, h = 140;
            string view = (world ? "'view':'iso'" : "'object':'vehicle'") + $",'width':{w},'height':{h}";
            string hide = string.Join(",", Ok(s, "object.list").AsArray().Select(o => "'" + (string)o!["id"]! + "'"));
            byte[] Data(string more) => Convert.FromBase64String((string)Ok(s, "render.frame", "{" + view + more + "}")["data"]!);
            static int Colour(byte[] rgb, int i) => Math.Max(rgb[3 * i], Math.Max(rgb[3 * i + 1], rgb[3 * i + 2])) - Math.Min(rgb[3 * i], Math.Min(rgb[3 * i + 1], rgb[3 * i + 2]));
            byte[] with = Data(""), without = Data(",'hide':[" + hide + "]"), clear = Data(",'background':'transparent'"), mask = Data(",'output':'instance','style':'real'"), bodies = Data(",'output':'instance'");
            int shown = 0, cut = 0, held = 0;
            for (int i = 0; i < w * h; i++)
            {
                Assert.Equal(mask[2 * i] != 0 || mask[2 * i + 1] != 0, clear[4 * i + 3] != 0);
                if (Colour(with, i) < 70 || Colour(without, i) > 35) continue;   // the parts' own bright colours: a shadow on the pale floor has none
                shown++;
                if (clear[4 * i + 3] == 0) cut++;
                if (bodies[2 * i] == 0 && bodies[2 * i + 1] == 0) held++;
            }

            _out.WriteLine($"{example}: {shown} pixels, {cut} cut away; {held} by the bodies");
            Assert.True(shown > 100, "too little to judge by");
            Assert.True(cut < 0.02 * shown, $"{cut} of {shown} pixels cut away");
        }

        /// <summary>A pixel of a wheel is the vehicle's; a flat picture has the floor there.</summary>
        [Fact]
        public void APixelOfAWheelIsTheVehicles()
        {
            using var s = Loaded("obstacle-avoider");
            var at = Ok(s, "object.get_pose", "{'id':'vehicle'}")["position"]!.AsArray().Select(x => (double)x!).ToArray();
            var a = VehicleTemplates.ObstacleAvoider(PartLibrary.Default).Assembly!;
            // down on the tyre's rear edge, behind the axle
            double x = at[0] + a.AxleX - 0.8 * a.WheelRadius, y = at[1] + a.Width / 2 + a.WheelWidth / 2 + 0.003;
            string look = FormattableString.Invariant($"{{'eye':[{x}, {y}, 0.6],'target':[{x + 1e-4}, {y}, 0],'x':50,'y':50,'width':101,'height':101,'fov_deg':20");
            string real = (string)Ok(s, "render.pick", look + "}")["object"]!, flat = (string)Ok(s, "render.pick", look + ",'style':'flat'}")["object"]!, hidden = (string)Ok(s, "render.pick", look + ",'hide':['vehicle']}")["object"]!;
            _out.WriteLine(real + " | " + flat + " | " + hidden);
            Assert.Equal(("vehicle", "floor"), (real, hidden));
        }

        /// <summary>The whole vehicle is in a picture nobody gave a place, and hiding it leaves the floor.</summary>
        [Theory]
        [InlineData("obstacle-avoider")]
        [InlineData("line-follower")]
        [InlineData("quadcopter")]
        public void APictureWithoutAPlaceHoldsTheWholeVehicle(string example)
        {
            using var s = Loaded(example);
            const int w = 160, h = 120;
            foreach (string of in new[] { "", "'object':'vehicle'," })
            {
                byte[] Picture(string more) => Convert.FromBase64String((string)Ok(s, "render.frame", "{" + of + more + "'width':160,'height':120}")["data"]!);
                byte[] with = Picture(""), without = Picture("'hide':['vehicle'],");
                int left = w, right = -1, top = h, bottom = -1, n = 0;
                for (int i = 0; i < w * h; i++)
                {
                    // what the vehicle changes strongly: itself, and its shadow
                    if (Enumerable.Range(0, 3).Sum(c => Math.Abs(with[3 * i + c] - without[3 * i + c])) < 90) continue;
                    n++;
                    (left, right, top, bottom) = (Math.Min(left, i % w), Math.Max(right, i % w), Math.Min(top, i / w), Math.Max(bottom, i / w));
                }

                _out.WriteLine($"{example} {of}: {n} pixels, {left}…{right} × {top}…{bottom}");
                Assert.InRange(n, 0.03 * w * h, 0.6 * w * h);
                Assert.True(left > 0 && right < w - 1 && top > 0 && bottom < h - 1, $"cut off at {left}…{right} × {top}…{bottom}");
            }
        }

        /// <summary>Wheels, motors, boards and sensors stand where the run has them, the wheels on the floor.</summary>
        [Fact]
        public void ARoversPartsAreDrawnWhereTheyStand()
        {
            using var v = Running(l => VehicleTemplates.ObstacleAvoider(l));
            var m = v.Mechanics!;
            var a = m.Assembly;
            double axle = a.WheelRadius - a.RideHeight, half = a.Width / 2 + a.WheelWidth / 2 + 0.003;
            var up = m.Body.Orientation.Rotate(Vec3.UnitZ);
            foreach (int side in new[] { 1, -1 })
            {
                // from beside it, its tyre near the wheel's own edge, and its lowest place on the floor
                var tread = Seen(v, On(v, a.AxleX, side * 0.5, axle - 0.95 * a.WheelRadius), m.Body.Orientation.Rotate(new Vec3(0, -side, 0)));
                Assert.InRange(0.5 - tread!.Value.Distance, half - a.WheelWidth / 2 - 0.002, half + a.WheelWidth / 2 + 0.002);
                double floor = Enumerable.Range(-20, 41).Select(k => Seen(v, On(v, a.AxleX + k * 0.0005, side * half, -0.3), up)).Where(hit => hit != null).Min(hit => hit!.Value.Distance) - 0.3;
                _out.WriteLine($"side {side}: tyre at {0.5 - tread.Value.Distance:F4} of {half:F4}, lowest at {floor:F4} of {axle - a.WheelRadius:F4}");
                Assert.InRange(floor, axle - a.WheelRadius - 0.002, axle - a.WheelRadius + 0.002);
            }

            foreach (var module in a.Modules)
            {
                var over = Seen(v, On(v, module.X, module.Y, 0.3), -up);
                Assert.True(0.3 - over!.Value.Distance > a.DeckZ + 0.001, module.RefDes + " is not on the deck");
            }

            foreach (var sensor in a.Sensors.Where(x => x.Kind == SensorKind.Ultrasonic))
            {
                var front = Seen(v, On(v, 0.6, sensor.Y + 0.013, sensor.Z + a.DeckZ + 0.018), m.Body.Orientation.Rotate(new Vec3(-1, 0, 0)));
                _out.WriteLine($"{sensor.RefDes}: seen at {0.6 - front!.Value.Distance:F4} of {sensor.X:F4}");
                Assert.InRange(0.6 - front!.Value.Distance, sensor.X - 0.005, sensor.X + 0.025);
            }
        }

        /// <summary>A sensor tilted towards the floor is drawn tilted, its upper edge ahead of its lower one.</summary>
        [Fact]
        public void ATiltedSensorIsDrawnTilted()
        {
            double Lean(double pitch)
            {
                using var v = Running(l =>
                {
                    var d = VehicleTemplates.ObstacleAvoider(l);
                    d.Assembly!.Sensors.Single(x => x.Kind == SensorKind.Ultrasonic).Pitch = pitch;
                    return d;
                });
                var a = v.Mechanics!.Assembly;
                var s = a.Sensors.Single(x => x.Kind == SensorKind.Ultrasonic);
                double At(double z) => 0.6 - Seen(v, On(v, 0.6, s.Y, s.Z + a.DeckZ + z), v.Mechanics!.Body.Orientation.Rotate(new Vec3(-1, 0, 0)))!.Value.Distance;
                return Math.Atan2(At(0.022) - At(0.012), 0.010) * 180 / Math.PI;
            }

            double straight = Lean(0), down = Lean(20);
            _out.WriteLine($"{straight:F1}°, {down:F1}°");
            Assert.InRange(down - straight, 15, 25);
        }

        /// <summary>A wheel's model turns as far as the wheel does, a propeller's about its own axis.</summary>
        [Fact]
        public void WheelsAndPropellersTurnAsTheyRun()
        {
            using var v = Running(l => VehicleTemplates.ObstacleAvoider(l));
            v.WritePin(null, "D5", "pwm", 0.7);
            v.WritePin(null, "D6", "pwm", 0.7);
            foreach (string forwards in new[] { "D7", "D11" }) v.WritePin(null, forwards, "high", 1);
            for (int i = 0; i < 40; i++) v.Step(0.01);
            var wheel = v.Mechanics!.Wheels[0].Wheel;
            var turning = v.VisualSurfaces(true).Where(s => (s.Turned(Vec3.UnitX) - v.Mechanics.Body.Orientation.Rotate(Vec3.UnitX)).Length > 1e-6).ToList();
            _out.WriteLine($"{wheel.Angle:F3} rad, {turning.Count} turned");
            Assert.True(Math.Abs(wheel.Angle) > 0.5, "the wheel turned " + wheel.Angle);
            var expected = (v.Mechanics.Body.Orientation * Quat.FromAxisAngle(Vec3.UnitY, wheel.Angle)).Rotate(Vec3.UnitX);
            Assert.Contains(turning, s => (s.Turned(Vec3.UnitX) - expected).Length < 1e-9);

            using var q = Running(l => VehicleTemplates.MicroQuadcopter(l));
            double arm = q.Mechanics!.Assembly.ArmLength * Math.Sqrt(0.5);
            foreach (var (x, y) in new[] { (arm, arm), (arm, -arm), (-arm, -arm), (-arm, arm) })
            {
                var hub = Seen(q, On(q, x, y, 0.3), new Vec3(0, 0, -1));
                Assert.InRange(0.3 - hub!.Value.Distance, 0.012, 0.022);
            }
        }

        /// <summary>A battery thrown off lies in the picture where it fell, not on the deck; a wheel that is lost is gone.</summary>
        [Fact]
        public void WhatCameOffIsDrawnWhereItFell()
        {
            using var v = Running(l => VehicleTemplates.ObstacleAvoider(l));
            var m = v.Mechanics!;
            int whole = v.VisualSurfaces(true).Count;
            m.Body.Position += new Vec3(0, 0, 5);
            v.Step(1.3);
            int lost = m.Wheels.Count(w => w.Detached);
            _out.WriteLine($"{m.DetachedModules.Count} modules and {lost} wheels off");
            Assert.NotEmpty(m.DetachedModules);
            var drawn = v.VisualSurfaces(true);
            Assert.Equal(whole - lost, drawn.Count);
            foreach (var d in m.DetachedModules)
            {
                var at = drawn.Single(s => s.Key == v.LabelOf(d.Body).Id);
                double apart = ((at.Bounds.Min + at.Bounds.Max) * 0.5 - d.Body.Position).Length;
                _out.WriteLine($"{d.Mount.RefDes}: drawn {1000 * apart:F1} mm from its body");
                Assert.True(apart < 0.03, d.Mount.RefDes + " is drawn " + apart + " m away");
                Assert.NotEqual("vehicle", at.Key);
            }
        }
    }
}
