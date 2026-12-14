using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yuk-ortam] Timed winds and gravities over the whole world: added to its own, for their time.</summary>
    public class LoadAroundTests
    {
        private readonly ITestOutputHelper _out;

        public LoadAroundTests(ITestOutputHelper output) => _out = output;

        private static (WorldPhysics P, SceneBody Body) Space(double z, Action<WorldDocument> also, params TimedLoad[] loads)
        {
            var w = new WorldDocument { Loads = new List<TimedLoad>() };
            w.Environment.AmbientC = 20;
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = z }, "PLA");
            box.MassKg = 0.5;
            also(w);
            foreach (var l in loads)
            {
                l.Id = "L" + (w.Loads.Count + 1);
                l.Target = TimedLoad.World;
                Assert.Null(l.Problem());
                w.Loads.Add(l);
            }

            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            return (p, p.Scene.Bodies.First(b => b.Tag == box));
        }

        private static void Run(WorldPhysics p, double until, Action? each = null)
        {
            while (p.Scene.Time < until - 1e-9)
            {
                p.Advance(p.Step, null);
                each?.Invoke();
            }
        }

        [Fact]
        public void AGravityUpLeavesTheWorldWeightlessForItsTime()
        {
            var (p, body) = Space(500, w => w.Sdk.Aero.Drag = false, new TimedLoad { Kind = TimedLoadKind.Gravity, Z = 9.81, Start = 0.5, Duration = 1 });
            p.Scene.AirDensity = 0;
            body.LinearDrag = body.AngularDrag = body.LinearDamping = body.AngularDamping = 0;
            p.EnergyBalance();   // the books open
            Run(p, 0.5);
            Assert.Equal(-9.81 * 0.5, body.Velocity.Z, 9);
            Run(p, 1.5);
            Assert.Equal(-9.81 * 0.5, body.Velocity.Z, 9);
            Assert.InRange(p.Scene.Gravity.Length, 0, 1e-10);
            Run(p, 2);
            Assert.Equal(-9.81, body.Velocity.Z, 9);
            Assert.Equal(-9.81, p.Scene.Gravity.Z);
            double off = p.EnergyBalance().First(a => a.Account == EnergyAccount.Mechanical).Unaccounted;

            // as far as the books of a fall of the same second are off by themselves
            var (plain, other) = Space(500, w => w.Sdk.Aero.Drag = false);
            plain.Scene.AirDensity = 0;
            other.LinearDrag = other.AngularDrag = other.LinearDamping = other.AngularDamping = 0;
            plain.EnergyBalance();
            Run(plain, 1);
            double own = plain.EnergyBalance().First(a => a.Account == EnergyAccount.Mechanical).Unaccounted;
            _out.WriteLine($"v {body.Velocity.Z:F6} m/s, the books are off by {off:E3} J, a plain fall's by {own:E3} J");
            Assert.InRange(Math.Abs(off - own), 0, 1e-6);
        }

        /// <summary>A floor shaken sideways is a gravity that swings: a box that the friction holds stays, one it cannot hold slides.</summary>
        [Fact]
        public void ASidewaysGravityThatSwingsWakesAndSlidesABox()
        {
            double Slid(double g)
            {
                var (p, body) = Space(0, _ => { }, new TimedLoad { Kind = TimedLoadKind.Gravity, XOf = $"{g.ToString(System.Globalization.CultureInfo.InvariantCulture)}*sin(2*pi*2*t)", Start = 2, Duration = 1 });
                Run(p, 2);
                double x = body.Position.X, most = 0;
                Run(p, 3.5, () => most = Math.Max(most, Math.Abs(body.Position.X - x)));
                return most;
            }

            double weak = Slid(0.5), strong = Slid(12);
            _out.WriteLine($"0.5 m/s²: {weak * 1000:F3} mm, 12 m/s²: {strong * 1000:F1} mm");
            Assert.InRange(weak, 0, 5e-4);
            Assert.InRange(strong, 0.01, 1);
        }

        [Fact]
        public void AWindForATimeCarriesAsTheWorldsOwnWindDoes()
        {
            double Carried(bool clip)
            {
                var (p, body) = clip
                    ? Space(300, _ => { }, new TimedLoad { Kind = TimedLoadKind.Wind, X = 6, Y = -2, Duration = 10 }, new TimedLoad { Kind = TimedLoadKind.Wind, X = 3, Duration = 10 })
                    : Space(300, w => (w.Environment.WindX, w.Environment.WindY) = (9, -2));
                Run(p, 1.5);
                return body.Velocity.X;
            }

            double own = Carried(false), timed = Carried(true);
            _out.WriteLine($"{own:F6} m/s with the world's own wind, {timed:F6} with two clips");
            Assert.True(own > 0.2);
            Assert.InRange(timed, own * 0.999, own * 1.001);
        }

        [Fact]
        public void TheApiPutsThemOnTheWorldAndNotOnAPart()
        {
            using var s = new ApiSession();
            JsonNode Call(string method, string json) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!;
            Call("world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Call("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[100,100,100],\"position\":[0,0,0],\"name\":\"Kutu\",\"mass_g\":1000}]}");
            var wind = Call("load.add", "{\"kind\":\"wind\",\"vector\":[4,0,0],\"duration\":2}")["result"]!;
            Assert.Equal("world", (string?)wind["target"]);
            Assert.Equal("m/s", (string?)wind["unit"]);
            Assert.Contains("whole world", Call("load.add", "{\"target\":\"Kutu\",\"kind\":\"gravity\",\"vector\":[0,0,9.81],\"duration\":2}").ToJsonString());
            Assert.Contains("acts on a part", Call("load.add", "{\"target\":\"world\",\"kind\":\"force\",\"vector\":[0,0,9.81],\"duration\":2}").ToJsonString());
            Call("sim.step", "{\"dt\":0.001,\"steps\":100}");
            Assert.Equal(4, (double)Call("load.list", "{}")["result"]![0]!["now"]!["value"]![0]!, 6);
        }
    }
}
