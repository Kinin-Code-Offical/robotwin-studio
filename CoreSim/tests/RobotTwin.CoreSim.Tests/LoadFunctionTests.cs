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
    /// <summary>[yuk-formul] Loads that follow functions of the time: the part goes where the integral of the function takes it.</summary>
    public class LoadFunctionTests
    {
        private readonly ITestOutputHelper _out;

        public LoadFunctionTests(ITestOutputHelper output) => _out = output;

        private static (WorldPhysics P, SceneBody Body) Space(TimedLoad load, double gravity = 0, double kg = 2)
        {
            var w = new WorldDocument { Loads = new List<TimedLoad>() };
            w.Environment.Gravity = gravity;
            w.Environment.AmbientC = 20;
            w.Sdk.Aero.Drag = false;
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 50 }, "ÇELİK");
            box.MassKg = kg;
            load.Id = "L1";
            load.Target = box.Id;
            w.Loads.Add(load);
            Assert.Null(load.Problem());
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            var body = p.Scene.Bodies.First(b => b.Tag == box);
            body.LinearDrag = body.AngularDrag = 0;
            return (p, body);
        }

        private static void Run(WorldPhysics p, double until)
        {
            while (p.Scene.Time < until - 1e-9) p.Advance(p.Step, null);
        }

        [Fact]
        public void ASizeAndADirectionFollowTheirFunctions()
        {
            // the size alone, along a slanted vector: ∫ 5·sin(2πt) over half a turn is 5/π
            var (p, body) = Space(new TimedLoad { Kind = TimedLoadKind.Force, X = 3, Y = 4, Size = "5*sin(2*pi*t)", Duration = 1 });
            Run(p, 0.5);
            _out.WriteLine($"half a wave: {body.Velocity.X:F6}, {body.Velocity.Y:F6} of {5 / Math.PI / 2 * 0.6:F6}, {5 / Math.PI / 2 * 0.8:F6}");
            Assert.InRange(body.Velocity.X, 5 / Math.PI / 2 * 0.6 - 1e-6, 5 / Math.PI / 2 * 0.6 + 1e-6);
            Assert.InRange(body.Velocity.Y, 5 / Math.PI / 2 * 0.8 - 1e-6, 5 / Math.PI / 2 * 0.8 + 1e-6);
            Run(p, 1);
            Assert.InRange(body.Velocity.Length, 0, 1e-6);   // and the other half takes it back

            // each part its own: the direction turns round, the size grows as t
            (p, body) = Space(new TimedLoad { Kind = TimedLoadKind.Force, XOf = "cos(2*pi*t)", YOf = "sin(2*pi*t)", Z = 1, Size = "6*t", Duration = 2 });
            double vx = 0, vy = 0, vz = 0;
            const int n = 200_000;
            for (int i = 0; i < n; i++)
            {
                double t = (i + 0.5) * 1.5 / n, s = 6 * t / Math.Sqrt(2) / 2 * 1.5 / n;
                vx += s * Math.Cos(2 * Math.PI * t);
                vy += s * Math.Sin(2 * Math.PI * t);
                vz += s;
            }

            Run(p, 1.5);
            Assert.InRange((body.Velocity - new Vec3(vx, vy, vz)).Length, 0, 1e-5);
            Assert.InRange((p.TimedLoadValue("L1")!.Value).Length, 6 * 1.499, 6 * 1.5);
        }

        [Fact]
        public void ASpeedGoesRoundAsItsPartsSayAndFallsWhereNoneHoldsIt()
        {
            const double r = 0.3, w = 4;
            var (p, body) = Space(new TimedLoad { Kind = TimedLoadKind.Velocity, XOf = $"-{w}*{r}*sin({w}*t)".Replace(',', '.'), YOf = $"{w}*{r}*cos({w}*t)".Replace(',', '.'), Duration = 3 }, 9.81);
            var start = body.Position;
            double worst = 0;
            while (p.Scene.Time < 2)
            {
                p.Advance(p.Step, null);
                double t = p.Scene.Time;
                var off = body.Position - start - new Vec3(r * Math.Cos(w * t) - r, r * Math.Sin(w * t), -9.81 * t * t / 2);
                if (t > 0.05) worst = Math.Max(worst, Math.Sqrt(off.X * off.X + off.Y * off.Y));
            }

            _out.WriteLine($"round a circle of 300 mm, at most {worst * 1000:F3} mm off; fallen {start.Z - body.Position.Z:F3} m of {9.81 * 2:F3}");
            Assert.InRange(worst, 0, 2e-4);
            Assert.InRange(start.Z - body.Position.Z, 9.81 * 2 * 0.995, 9.81 * 2 * 1.005);
        }

        [Fact]
        public void AForceThatReadsThePartsPlaceIsItsSpring()
        {
            // −k·x: 2 kg on 80 N/m swings with 2π·√(m/k), let go 0.1 m off
            var (p, body) = Space(new TimedLoad { Kind = TimedLoadKind.Force, XOf = "-80*(x - 0.1)", Duration = 100 });
            var crossings = new List<double>();
            double last = body.Position.X - 0.1;
            while (p.Scene.Time < 8)
            {
                p.Advance(p.Step, null);
                double x = body.Position.X - 0.1;
                if (last < 0 && x >= 0) crossings.Add(p.Scene.Time);
                last = x;
            }

            double period = (crossings[crossings.Count - 1] - crossings[0]) / (crossings.Count - 1), law = 2 * Math.PI * Math.Sqrt(2 / 80.0);
            _out.WriteLine($"period {period:F5} s of {law:F5}");
            Assert.InRange(period, law * 0.998, law * 1.002);
            Assert.True(new TimedLoad { Kind = TimedLoadKind.Force, XOf = "-80*x", Duration = 1 }.FollowsThePart);
            Assert.False(new TimedLoad { Kind = TimedLoadKind.Force, XOf = "80*t/T", Duration = 1 }.FollowsThePart);
        }

        [Fact]
        public void WhatCannotBeReadIsToldAndWhatHasNoValueGivesNothing()
        {
            var load = new TimedLoad { Kind = TimedLoadKind.Force, X = 1, Size = "5*sin(2*pi*t", Duration = 1 };
            Assert.NotNull(load.Problem());
            load.Size = "5*u";
            Assert.Contains("variables", load.Problem()!.Value.English);
            load.Size = "5";
            load.Kind = TimedLoadKind.Impulse;
            Assert.NotNull(load.Problem());
            var (p, body) = Space(new TimedLoad { Kind = TimedLoadKind.Force, X = 1, Size = "if(t < 0.5, sqrt(-1), 4)", Duration = 1 });
            Run(p, 0.5);
            Assert.Equal(0, body.Velocity.Length);
            Run(p, 1);
            Assert.InRange(body.Velocity.X, 0.999, 1.001);
        }

        [Fact]
        public void ThroughTheApiAFunctionIsGivenAndReadBack()
        {
            using var s = new ApiSession();
            JsonNode Call(string method, string json)
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!;
                return r["error"] ?? r["result"]!;
            }

            Call("world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Call("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[100,100,100],\"position\":[0,0,0],\"name\":\"Kutu\",\"mass_g\":1000}]}");
            var load = Call("load.add", "{\"target\":\"Kutu\",\"kind\":\"force\",\"vector\":[\"cos(t)\",0,\"2\"],\"size\":\"20*t\",\"duration\":2}");
            _out.WriteLine(load.ToJsonString());
            Assert.Equal("cos(t)", (string)load["vector"]![0]!);
            Assert.Equal(2, (double)load["vector"]![2]!);
            Assert.Equal("20*t", (string)load["size"]!);
            Assert.Contains("cannot be read", Call("load.set", "{\"id\":\"" + (string)load["id"]! + "\",\"size\":\"20*\"}").ToJsonString());
            var plain = Call("load.set", "{\"id\":\"" + (string)load["id"]! + "\",\"size\":null,\"vector\":[0,0,15]}");
            Assert.Null(plain["size"]);
            Assert.Equal(0, (double)plain["vector"]![0]!);
            Call("sim.step", "{\"dt\":0.001,\"steps\":100}");
            Assert.Equal(15, (double)Call("load.list", "{}")[0]!["now"]!["value"]![2]!, 6);
        }
    }
}
