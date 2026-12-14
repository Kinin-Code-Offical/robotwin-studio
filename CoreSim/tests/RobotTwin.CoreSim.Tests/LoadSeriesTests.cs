using System;
using System.Collections.Generic;
using System.IO;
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
    /// <summary>[yuk-dizi] Measured curves a load's functions call by name, read from a table or given as numbers.</summary>
    public class LoadSeriesTests
    {
        private readonly ITestOutputHelper _out;

        public LoadSeriesTests(ITestOutputHelper output) => _out = output;

        private static (WorldPhysics P, SceneBody Body) Space(TimedLoad load)
        {
            var w = new WorldDocument { Loads = new List<TimedLoad>() };
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            w.Sdk.Aero.Drag = false;
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 50 }, "ÇELİK");
            box.MassKg = 2;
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

        [Fact]
        public void ATableIsReadWithItsDecimalsItsUnitsAndItsHeadings()
        {
            // a decimal comma, milliseconds that begin at a logger's own clock, kilonewtons, a heading the language uses and one with letters it has not
            var list = LoadSeries.Read("\uFEFF# çekme cihazı\nZaman (ms);Kuvvet sağ (kN);x [N];T\r\n1000,0;0,5;1;7\r\n1000,5;1,25;-2;8\r\n1002;0;3;9;\r\n", "deney.csv");
            Assert.Equal(new[] { "Kuvvet_sag", "x1", "T1" }, list.Select(s => s.Name));
            Assert.All(list, s => Assert.Equal("deney.csv", s.File));
            Assert.Equal(new[] { 0, 0.0005, 0.002 }, list[0].Times.Select(t => Math.Round(t, 12)));
            Assert.Equal(new[] { 500.0, 1250, 0 }, list[0].Values);
            Assert.Equal(new[] { 1.0, -2, 3 }, list[1].Values);

            // units in a line of their own, under the headings
            var lab = LoadSeries.Read("Run 7\nTime\tFx\tMz\ns\tN\tN·mm\n0\t1\t1000\n0.1\t2\t2000\n");
            Assert.Equal(new[] { "Fx", "Mz" }, lab.Select(s => s.Name));
            Assert.Equal(new[] { 1.0, 2 }, lab[1].Values.Select(v => Math.Round(v, 12)));

            // numbers alone, and names taken already
            var bare = LoadSeries.Read("0 1\n1 2\n", null, new[] { "f1" });
            Assert.Equal("f2", Assert.Single(bare).Name);
            Assert.Equal(1.5, bare[0].At(0.5), 12);
            Assert.Equal(0, bare[0].At(1.0001));
            Assert.Equal(0, bare[0].At(-1e-9));

            Assert.Contains("line 3", Assert.Throws<LoadSeriesException>(() => LoadSeries.Read("t,F\n0,1\n0.1,yok\n")).Message);
            Assert.Contains("goes back on line 4", Assert.Throws<LoadSeriesException>(() => LoadSeries.Read("t,F\n0,1\n0.2,1\n0.1,1\n")).Message);
            Assert.Contains("'furlong'", Assert.Throws<LoadSeriesException>(() => LoadSeries.Read("t,F (furlong)\n0,1\n1,1\n")).Message);
            Assert.Contains("two columns", Assert.Throws<LoadSeriesException>(() => LoadSeries.Read("3\n4\n")).Message);
        }

        /// <summary>A hammer blow sampled at 51.2 kHz, two jumps in it, far finer than the step: the part gets the record's own N·s.</summary>
        [Fact]
        public void APartGetsExactlyWhatTheRecordHolds()
        {
            var t = new List<double>();
            var v = new List<double>();
            for (int i = 0; i <= 4000; i++)
            {
                double at = i / 51200.0;
                t.Add(at);
                v.Add(at < 0.02 ? 0 : 900 * Math.Exp(-(at - 0.02) * 400) * Math.Abs(Math.Sin(9000 * at)) + 3 * Math.Sin(77 * at));
                if (i != 1500) continue;
                t.Add(at);   // a jump: two samples at one time
                v.Add(120);
            }

            double given = 0;
            for (int i = 1; i < t.Count; i++) given += (v[i] + v[i - 1]) / 2 * (t[i] - t[i - 1]);
            var load = new TimedLoad { Kind = TimedLoadKind.Force, X = 1, Size = "F(t)", Duration = 0.2, Start = 0.0103, Series = new List<LoadSeries> { new LoadSeries("F", null, t.ToArray(), v.ToArray()) } };
            var (p, body) = Space(load);
            while (p.Scene.Time < 0.25) p.Advance(p.Step, null);
            _out.WriteLine($"the record holds {given:F9} N·s, the part got {2 * body.Velocity.X:F9}; peak {load.Peak().Most:F3} of {v.Max():F3} N");
            Assert.InRange(2 * body.Velocity.X, given - 1e-9, given + 1e-9);
            Assert.Equal(v.Max(), load.Peak().Most, 9);   // its highest sample, not the nearest of a thousand looks

            // twice as strong and turned: what is written round a series acts on it
            load = load.Clone();
            load.Size = null;
            (load.X, load.XOf, load.YOf) = (0, "2*F(t)", "-F(t)");
            (p, body) = Space(load);
            while (p.Scene.Time < 0.25) p.Advance(p.Step, null);
            Assert.InRange((body.Velocity * 2 - new Vec3(2 * given, -given, 0)).Length, 0, 1e-9);
        }

        [Fact]
        public void TheWorldsFileKeepsTheSeriesAndACutClipGoesOnInIt()
        {
            var s = new LoadSeries("F", "a.csv", new[] { 0, 0.1, 0.30000000000000004, 1 }, new[] { 1, 1.0 / 3, -2e-17, 5 });
            var w = new WorldDocument { Loads = new List<TimedLoad>() };
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), "ÇELİK");
            w.Loads.Add(new TimedLoad { Id = "L1", Target = box.Id, Kind = TimedLoadKind.Force, X = 1, Size = "F(t)", Duration = 1, Series = new List<LoadSeries> { s } });
            string json = w.ToJson();
            Assert.Contains("\"0 0.1 0.30000000000000004 1\"", json);
            var back = WorldDocument.FromJson(json).Loads![0];
            Assert.True(back.Same(w.Loads[0]));
            Assert.Equal("a.csv", back.Series![0].File);

            var rest = back.Clone();
            rest.GoOnFrom(0.4, 1);
            Assert.Equal(back.VectorAt(0.9).X, rest.VectorAt(0.5).X, 12);
            Assert.False(new TimedLoad { Kind = TimedLoadKind.Force, Size = "F(t)", Duration = 1 }.Problem() == null);   // no such series
        }

        [Fact]
        public void TheApiTakesNumbersAndFiles()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-series-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "itme.csv"), "t (ms),Fx (N),Fy (N)\n0,0,1\n250,10,1\n500,0,1\n");
                using var api = new ApiSession(new ApiHostOptions { Workspace = dir });
                JsonNode Call(string method, string json) => JsonNode.Parse(api.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!;

                Call("world.load", "{\"example\":\"empty\",\"firmware\":false}");
                Call("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[100,100,100],\"position\":[0,0,0],\"name\":\"Kutu\",\"mass_g\":1000}]}");
                var load = Call("load.add", "{\"target\":\"Kutu\",\"kind\":\"force\",\"vector\":[\"Fx(t)\",\"2*Fy(t)\",0],\"series\":[{\"file\":\"itme.csv\"}],\"start\":0}")["result"]!;
                Assert.Equal(0.5, (double)load["duration"]!, 9);
                Assert.Equal("itme.csv", (string?)load["series"]![0]!["file"]);
                Assert.Equal(10, (double)load["series"]![0]!["max"]!);
                string id = (string)load["id"]!;
                Assert.Contains("not a number", Call("load.set", "{\"id\":\"" + id + "\",\"series\":[{\"name\":\"a\",\"t\":[0,1],\"v\":[0,\"x\"]}]}").ToJsonString());
                Assert.Contains("cannot be read", Call("load.set", "{\"id\":\"" + id + "\",\"series\":null}").ToJsonString());   // its vector still calls them
                var plain = Call("load.set", "{\"id\":\"" + id + "\",\"series\":[{\"name\":\"a\",\"t\":[0,0.5],\"v\":[0,4]}],\"vector\":[\"a(t)\",0,0]}")["result"]!;
                Assert.Single(plain["series"]!.AsArray());
                Assert.Equal("a(t)", (string?)plain["vector"]![0]);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
