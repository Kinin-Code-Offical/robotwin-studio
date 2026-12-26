using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [arac-temas] What a vehicle touches: its wheels, its caster, a bumper on it. A contact sensor on a vehicle's bar said
    /// <c>valid: false</c> whatever pressed on it, and contacts.list refused a vehicle.
    /// </summary>
    public class VehicleContactsTests
    {
        private readonly ITestOutputHelper _out;

        public VehicleContactsTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args.Replace('\'', '"') + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static Vec3 V(JsonNode? n) => new Vec3((double)n![0]!, (double)n[1]!, (double)n[2]!);

        /// <summary>A ready vehicle with a bar held fast across its front.</summary>
        private static ApiSession Bumpered(string example)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':false,'firmware':false}");
            Ok(s, "circuit.open");
            Ok(s, "circuit.edit", "{'ops':[{'op':'link','name':'bumper','joint':'fixed','x':0.1,'z':0.0,'axis':[1,0,0],'length':0.03,'width':0.12,'thickness':0.02,'mass_g':10}]}");
            Ok(s, "circuit.run", "{'firmware':false}");
            return s;
        }

        /// <summary>The forces on the vehicle and its bars added up (N), from each row's force on its first body.</summary>
        private static Vec3 Total(IEnumerable<JsonNode?> rows)
        {
            var sum = Vec3.Zero;
            foreach (var r in rows)
            {
                static bool Own(JsonNode? id) => (string?)id is { } x && (x == "vehicle" || x.StartsWith("link:", StringComparison.Ordinal));
                bool a = Own(r!["a"]), b = Own(r["b"]);
                if (a == b) continue;
                var f = V(r["normal"]) * (double)r["normal_force_n"]! + V(r["friction"]);
                sum += a ? f : -f;
            }

            return sum;
        }

        /// <summary>Standing still, the wheels and the caster carry the vehicle's weight, and each wheel is told by its place.</summary>
        [Fact]
        public void AtRestTheContactsCarryTheWeight()
        {
            using var s = Bumpered("obstacle-avoider");
            Ok(s, "sim.step", "{'dt':0.01,'steps':150}");
            var rows = Ok(s, "contacts.list").AsArray();
            var runner = (VehicleRunner)s.Runner!;
            double weight = 9.81 * (runner.Mechanics!.Body.Mass + runner.Mechanics.Links.Sum(l => l.Body.Mass)), held = Total(rows).Z;
            foreach (var r in rows) _out.WriteLine(r!.ToJsonString());
            _out.WriteLine($"{held:F3} N of {weight:F3} N");
            Assert.InRange(held, 0.99 * weight, 1.01 * weight);
            Assert.Equal(new[] { "L", "R" }, rows.Where(r => r!["wheel"] != null).Select(r => (string)r!["wheel"]!).OrderBy(x => x));
            Assert.All(rows.Where(r => r!["wheel"] != null), r => Assert.Equal(("vehicle", null), ((string)r!["a"]!, (string?)r["b"])));
            Assert.Equal(rows.Count(r => r!["wheel"] == null), rows.Count - 2);
        }

        /// <summary>
        /// A bumper feels nothing on the way; against the wall it feels what the wheels push with, and the wall is named. The
        /// contacts of the whole vehicle add up to nothing along the floor once it stands.
        /// </summary>
        [Fact]
        public void ABumperFeelsWhatTheWheelsPushWith()
        {
            using var s = Bumpered("obstacle-avoider");
            Ok(s, "sensor.add", "{'name':'bump','type':'contact','object':'link:bumper'}");
            Ok(s, "sim.step", "{'dt':0.01,'steps':50}");
            var free = Ok(s, "sensor.read", "{'name':'bump'}");
            Assert.Equal((true, false), ((bool)free["valid"]!, (bool)free["touching"]!));
            Ok(s, "drive.differential", "{'v':0.25,'w':0}");
            JsonNode read = free;
            double at = 0;
            for (int i = 0; i < 1200 && !(bool)read["touching"]!; i++)
            {
                Ok(s, "sim.step", "{'dt':0.01,'steps':1}");
                read = Ok(s, "sensor.read", "{'name':'bump'}");
                at += 0.01;
            }

            Assert.True((bool)read["touching"]!, "it met nothing");
            Ok(s, "sim.step", "{'dt':0.01,'steps':150}");
            var pressed = Vec3.Zero;
            var push = Vec3.Zero;
            var all = Vec3.Zero;
            const int n = 40;
            string met = string.Empty;
            for (int i = 0; i < n; i++)
            {
                Ok(s, "sim.step", "{'dt':0.01,'steps':1}");
                read = Ok(s, "sensor.read", "{'name':'bump'}");
                pressed += V(read["force"]) / n;
                if (read["contacts"]!.AsArray().FirstOrDefault() is { } c) met = (string)c["object"]!;
                var rows = Ok(s, "contacts.list").AsArray();
                push += Total(rows.Where(r => r!["wheel"] != null)) / n;
                all += Total(rows) / n;
            }

            _out.WriteLine($"met {met} after {at:F2} s; bumper {pressed}, wheels {push}, all {all}");
            Assert.Matches("^(wall|obstacle)", met);
            double back = Math.Sqrt(pressed.X * pressed.X + pressed.Y * pressed.Y), forth = Math.Sqrt(push.X * push.X + push.Y * push.Y);
            Assert.True(back > 0.3, "hardly pressed: " + back);
            Assert.InRange(back, 0.85 * forth, 1.15 * forth);   // (the caster rubs a little)
            Assert.True(Math.Sqrt(all.X * all.X + all.Y * all.Y) < 0.05 * forth, "the contacts do not add up: " + all);
        }

        /// <summary>An object's contacts alone: what the bumper touches, not the wheels.</summary>
        [Fact]
        public void OneObjectsContactsAreItsOwn()
        {
            using var s = Bumpered("obstacle-avoider");
            Ok(s, "sim.step", "{'dt':0.01,'steps':60}");
            Assert.Empty(Ok(s, "contacts.list", "{'object':'link:bumper'}").AsArray());
            Assert.Equal(2, Ok(s, "contacts.list", "{'object':'vehicle'}").AsArray().Count(r => r!["wheel"] != null));
        }
    }
}
