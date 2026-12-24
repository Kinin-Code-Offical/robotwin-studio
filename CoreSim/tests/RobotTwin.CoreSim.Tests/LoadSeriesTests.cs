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

        /// <summary>[yuk-dizi-okuma] The units and the numbers as laboratories, spreadsheets and scripts write them: each table holds 0 and 2 ms, 1500 and -2500 N.</summary>
        [Theory]
        [InlineData("t (ms) F (kN)\n0 1.5\n2 -2.5\n", "F")]                       // spaces between the columns and within the headings
        [InlineData("t [ms]   F [kN]\n0,0   1,5\n2,0   -2,5\n", "F")]            // ... and a decimal comma
        [InlineData("# t(ms) F(kN)\n0 1.5\n2 -2.5\n", "F")]                      // the heading as a comment, as numpy writes it
        [InlineData("%t,F\n% ms,kN\n0,1.5\n2,-2.5\n", "F")]
        [InlineData("t/ms;F/kN\n0;1,5\n2;-2,5\n", "F")]                          // a quantity divided by its unit
        [InlineData("\"t, ms\",\"F, kN\"\n\"0,0\",\"1,5\"\n\"2,0\",\"-2,5\"\n", "F")]   // the separator inside quotes
        [InlineData("t in ms\tF in kN\n0\t1.5\n2\t-2.5\n", "F")]
        [InlineData("t_ms,F_kN\n0,1.5\n2,-2.5\n", "F_kN")]
        [InlineData("ms;kN\n0;1,5\n2;-2,5\n", "f1")]                             // units alone
        [InlineData("t (ms)\tF (N)\n0.0\t1,500\n2.0\t-2,500\n", "F")]           // thousands, beside a decimal point
        [InlineData("t (ms);F (N)\n0,0;1.500\n2,0;-2.500\n", "F")]              // ... and beside a decimal comma
        [InlineData("t (ms);F (N)\n0;1.500,0\n2;-2.500,0\n", "F")]
        [InlineData("t (ms);F (N)\n0;1\u00A0500,0\n2;-2\u00A0500,0\n", "F")]
        [InlineData("sep=;\nt (ms);F (kN)\n0;1,5\n2;-2,5\n", "F")]
        [InlineData("timeMs;kN\n0;1,5\n2;-2,5\n", "kN")]                      // [tablo-oku] a unit in the name, and one in its place
        [InlineData("ms since the trigger;F kN (left)\n0;1,5\n2;-2,5\n", "F")]
        public void ATableIsReadAsItWasMeant(string text, string name)
        {
            var s = Assert.Single(LoadSeries.Read(text));
            Assert.Equal(name, s.Name);
            Assert.Equal(new[] { 0, 0.002 }, s.Times.Select(x => Math.Round(x, 12)));
            Assert.Equal(new[] { 1500.0, -2500 }, s.Values.Select(x => Math.Round(x, 9)));
        }

        /// <summary>A record's first rows are never taken for its headings and lost: what cannot be read is named with its line.</summary>
        [Theory]
        [InlineData("t;F\n0;NaN\n1;5\n2;6\n", "'NaN' on line 2")]
        [InlineData("t;F\n0;\n1;5\n2;6\n", "line 2")]
        [InlineData("t,F,G\n0,1,\n1,5,6\n2,6,7\n", "line 2")]
        [InlineData("t (ms);F (kN)\n0;1,2,3\n1;5\n2;6\n", "'1,2,3' on line 2")]
        public void ARowThatCannotBeReadIsNamedAndNotDropped(string text, string says) =>
            Assert.Contains(says, Assert.Throws<LoadSeriesException>(() => LoadSeries.Read(text)).Message);

        /// <summary>Two thousand tables written in every mixture of separator, decimal mark, thousands, headings, quotes and comments, and read back.</summary>
        [Fact]
        public void TablesWrittenInAnyStyleReadBack()
        {
            var rng = new Random(20261224);
            T Any<T>(params T[] of) => of[rng.Next(of.Length)];
            for (int trial = 0; trial < 2000; trial++)
            {
                string sep = Any("\t", ";", ",", " ", "   ");
                bool spaced = sep[0] == ' ', comma = rng.Next(2) == 0;
                bool quotes = !spaced && rng.Next(3) == 0 || comma && sep == ",";
                string group = rng.Next(3) == 0 ? comma ? "." : "," : string.Empty;
                if (group == "," && sep == "," && !quotes) group = string.Empty;
                int columns = 1 + rng.Next(3), rows = 3 + rng.Next(5);
                var units = new (string Text, double Scale)[columns + 1];
                units[0] = Any(("s", 1.0), ("ms", 1e-3), ("us", 1e-6), ("min", 60.0));
                for (int c = 1; c <= columns; c++) units[c] = Any(("N", 1.0), ("kN", 1e3), ("Nmm", 1e-3), ("lbf", 4.4482216152605), ("rpm", Math.PI / 30), ("m/s", 1.0), ("km/h", 1 / 3.6));

                var values = new decimal[rows, columns + 1];
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c <= columns; c++)
                        values[r, c] = c == 0 ? (r == 0 ? 0 : values[r - 1, 0]) + Math.Round((decimal)(0.1 + 900 * rng.NextDouble()), 2) + 0.01m : Math.Round((decimal)((rng.NextDouble() - 0.5) * Any(3, 300, 30000, 3e6)), 2);
                string Cell(decimal v)
                {
                    string s = Math.Abs(v).ToString(group.Length > 0 ? "#,##0.00" : "0.00", System.Globalization.CultureInfo.InvariantCulture);
                    s = s.Replace(',', '_').Replace('.', comma ? ',' : '.').Replace("_", group);
                    return (v < 0 ? "-" : string.Empty) + s;
                }

                string Quote(string s) => quotes || s.Contains(sep) && !spaced ? "\"" + s + "\"" : s;
                string[] names = { "t", "Fx", "Fy", "Mz" };
                int style = rng.Next(5);
                string Head(int c) => style switch
                {
                    0 => $"{names[c]} ({units[c].Text})", 1 => $"{names[c]}[{units[c].Text}]", 2 => $"{names[c]}/{(units[c].Text.Contains('/') ? "(" + units[c].Text + ")" : units[c].Text)}",
                    3 => names[c], _ => spaced ? $"{names[c]}({units[c].Text})" : $"{names[c]}, {units[c].Text}"
                };
                string mark = rng.Next(4) == 0 ? Any("# ", "#", "% ", "// ") : string.Empty;
                var lines = new List<string>();
                if (rng.Next(3) == 0) lines.Add(Any("# rig 7, second shift, 21 degrees, all well", "", "Instrument: XY-3000 of the lower hall by the door"));
                lines.Add(mark + string.Join(sep, Enumerable.Range(0, columns + 1).Select(c => Quote(Head(c)))));
                if (style == 3) lines.Add(mark + string.Join(sep, Enumerable.Range(0, columns + 1).Select(c => Quote(units[c].Text))));
                for (int r = 0; r < rows; r++) lines.Add(string.Join(sep, Enumerable.Range(0, columns + 1).Select(c => Quote(Cell(values[r, c])))));
                string text = string.Join(Any("\n", "\r\n"), lines) + "\n";

                List<LoadSeries> read;
                try
                {
                    read = LoadSeries.Read(text);
                }
                catch (LoadSeriesException e)
                {
                    throw new Xunit.Sdk.XunitException($"table {trial}: {e.Message}\n{text}");
                }

                Assert.True(read.Select(s => s.Name).SequenceEqual(names.Skip(1).Take(columns)), $"table {trial}: {string.Join(" ", read.Select(s => s.Name))}\n{text}");
                for (int r = 0; r < rows; r++)
                {
                    double t = (double)(values[r, 0] - values[0, 0]) * units[0].Scale;
                    Assert.True(Math.Abs(read[0].Times[r] - t) <= 1e-9 * Math.Max(units[0].Scale, Math.Abs(t)), $"table {trial}, row {r}: t {read[0].Times[r]}, not {t}\n{text}");
                    for (int c = 1; c <= columns; c++)
                    {
                        double v = (double)values[r, c] * units[c].Scale;
                        Assert.True(Math.Abs(read[c - 1].Values[r] - v) <= 1e-9 * Math.Max(units[c].Scale, Math.Abs(v)), $"table {trial}, row {r}: {names[c]} {read[c - 1].Values[r]}, not {v}\n{text}");
                    }
                }
            }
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
