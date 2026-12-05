using System;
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
    /// [h-temas-kuvvet] An outside tester's 0.12 report: each contact's normal and friction force, its point and an impact's
    /// duration were not reported. contacts.list gives them; an impact event carries its peak force, contact time and impulse.
    /// </summary>
    public class ApiContactForceTests
    {
        private readonly ITestOutputHelper _out;

        public ApiContactForceTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ABoxOnASlopeIsHeldByItsNormalForceAndFriction()
        {
            const double deg = 20, mass = 1.0;
            var w = new WorldDocument { Title = "Eğim" };
            var slope = w.AddBody("box", 1.0, 0.5, 0.05, new WorldPose { Z = 0.3, Pitch = deg }, "KAUÇUK");
            slope.Name = "Eğim";
            slope.IsStatic = true;
            var up = slope.Pose.Orientation.Rotate(Vec3.UnitZ);
            var at = new Vec3(0, 0, 0.3) + up * (0.025 + 0.05 + 0.001);
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = at.X, Y = at.Y, Z = at.Z, Pitch = deg }, "KAUÇUK");
            box.Name = "Kutu";
            box.MassKg = mass;

            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() });
            Ok(s, "sim.step", new JsonObject { ["duration"] = 1.0 });
            var contacts = ((JsonArray)Ok(s, "contacts.list", new JsonObject { ["object"] = "Kutu" })).Select(x => x!.AsObject()).ToList();
            double normal = contacts.Sum(c => (double)c["normal_force_n"]!);
            // a body's contacts' frictions add up as vectors (the corners' pull partly against each other)
            double friction = Math.Sqrt(new[] { 0, 1, 2 }.Sum(k => Math.Pow(contacts.Sum(c => (double)c["friction"]![k]!), 2)));
            _out.WriteLine($"{contacts.Count} contacts: normal {normal:F3} N, friction {friction:F3} N (m g cos {deg} = {mass * 9.81 * Math.Cos(deg * Math.PI / 180):F3}, sin = {mass * 9.81 * Math.Sin(deg * Math.PI / 180):F3})");
            Assert.NotEmpty(contacts);
            Assert.InRange(normal, 0.97 * mass * 9.81 * Math.Cos(deg * Math.PI / 180), 1.03 * mass * 9.81 * Math.Cos(deg * Math.PI / 180));
            // the friction holds it on the slope: m g sin θ up the slope
            Assert.InRange(friction, 0.97 * mass * 9.81 * Math.Sin(deg * Math.PI / 180), 1.03 * mass * 9.81 * Math.Sin(deg * Math.PI / 180));
            Assert.All(contacts, c => Assert.True((double)c["slip_speed_m_s"]! < 0.01));
        }

        [Fact]
        public void AnImpactSaysHowLongItLastedAndItsImpulse()
        {
            var w = new WorldDocument { Title = "Bilye" };
            var plate = w.AddBody("box", 0.3, 0.3, 0.02, new WorldPose { Z = 0.01 }, "ÇELİK");
            plate.IsStatic = true;
            var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { Z = 0.3 }, "ÇELİK");
            ball.Name = "Bilye";
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() });
            Ok(s, "sim.step", new JsonObject { ["duration"] = 0.35 });
            var impact = ((JsonArray)Ok(s, "events.poll")).Select(x => x!.AsObject()).First(e => (string)e["code"]! == "impact");
            _out.WriteLine(impact.ToJsonString());
            double v = (double)impact["relative_speed_m_s"]!, duration = (double)impact["duration_s"]!, impulse = (double)impact["impulse_ns"]!;
            Assert.InRange(v, 0.9 * Math.Sqrt(2 * 9.81 * 0.28), 1.1 * Math.Sqrt(2 * 9.81 * 0.28));   // fallen 0.28 m
            Assert.InRange(duration, 5e-6, 2e-3);   // steel on steel: tens of microseconds (Hertz)
            double m = 7850 * 4.0 / 3 * Math.PI * Math.Pow(0.01, 3);
            Assert.InRange(impulse, 0.9 * m * v, 2.05 * m * v);   // m v (1 + e): stopped and bounced back
            Assert.True((double)impact["peak_force_n"]! > 50);
        }
    }
}
