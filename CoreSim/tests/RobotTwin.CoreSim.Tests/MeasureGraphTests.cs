using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [olcum-grafigi] The measurement graph: each node against what it should give on a known signal, typed links that
    /// refuse a wrong one, and an experiment whose metrics are graphs (a falling ball's time through half its height and
    /// its top speed from the derivative of its height), saved and read back as one file.
    /// </summary>
    public class MeasureGraphTests
    {
        private readonly ITestOutputHelper _out;

        public MeasureGraphTests(ITestOutputHelper output) => _out = output;

        /// <summary>0.5 + sin(2π·50·t) sampled at 2 kHz for one second.</summary>
        private static MeasureSeries Sine()
        {
            var t = Enumerable.Range(0, 2001).Select(i => i / 2000.0).ToArray();
            return new MeasureSeries(t, t.Select(x => 0.5 + Math.Sin(2 * Math.PI * 50 * x)).ToArray());
        }

        private static double One(MeasureGraph g, string node, MeasureSeries input) => g.Evaluate(_ => input).ValueOf(node);

        [Fact]
        public void EachNodeGivesWhatItShouldOnAKnownSignal()
        {
            var g = new MeasureGraph();
            var ch = g.Add("channel", settings: new System.Collections.Generic.Dictionary<string, string> { ["source"] = "node:OUT" });
            var rms = g.Add("reduce");
            var mean = g.Add("reduce", settings: new System.Collections.Generic.Dictionary<string, string> { ["how"] = "mean" });
            var fft = g.Add("fft", settings: new System.Collections.Generic.Dictionary<string, string> { ["min_hz"] = "1" });
            var lp = g.Add("lowpass", settings: new System.Collections.Generic.Dictionary<string, string> { ["fc"] = "0.5" });
            var lpFinal = g.Add("reduce", settings: new System.Collections.Generic.Dictionary<string, string> { ["how"] = "final" });
            var hp = g.Add("highpass", settings: new System.Collections.Generic.Dictionary<string, string> { ["fc"] = "1" });
            var hpRms = g.Add("reduce");
            var th = g.Add("threshold", settings: new System.Collections.Generic.Dictionary<string, string> { ["level"] = "0.5", ["hysteresis"] = "0.1" });
            var duty = g.Add("edge", settings: new System.Collections.Generic.Dictionary<string, string> { ["what"] = "duty" });
            var rises = g.Add("edge", settings: new System.Collections.Generic.Dictionary<string, string> { ["what"] = "rises" });
            foreach (var n in new[] { rms, mean, fft, lp, hp, th }) g.Connect(ch.Id, n.Id);
            g.Connect(lp.Id, lpFinal.Id);
            g.Connect(hp.Id, hpRms.Id);
            g.Connect(th.Id, duty.Id);
            g.Connect(th.Id, rises.Id);
            var r = g.Evaluate(src => src == "node:OUT" ? Sine() : null);
            Assert.Equal(Math.Sqrt(0.25 + 0.5), r.ValueOf(rms.Id), 3);        // √(DC² + A²/2)
            Assert.Equal(0.5, r.ValueOf(mean.Id), 3);
            Assert.Equal(50, r.ValueOf(fft.Id), 0);
            Assert.InRange(r.ValueOf(lpFinal.Id), 0.45, 0.55);               // 0.5 Hz lets the DC through, 50 Hz 1 % of it
            Assert.Equal(Math.Sqrt(0.5), r.ValueOf(hpRms.Id), 1);              // 1 Hz takes the DC away, the sine stays
            Assert.Equal(0.5, r.ValueOf(duty.Id), 2);                          // above its middle half the time
            Assert.Equal(50, r.ValueOf(rises.Id));                             // once a period

            // a ramp's derivative is its slope, a constant's integral grows by it
            var ramp = new MeasureSeries(new[] { 0.0, 0.1, 0.25, 0.5, 1.0 }, new[] { 0.0, 0.3, 0.75, 1.5, 3.0 });
            var d = new MeasureGraph();
            var c = d.Add("channel", settings: new System.Collections.Generic.Dictionary<string, string> { ["source"] = "x" });
            var der = d.Add("derivative");
            var dmax = d.Add("reduce", settings: new System.Collections.Generic.Dictionary<string, string> { ["how"] = "max" });
            var integ = d.Add("integral");
            var ifinal = d.Add("reduce", settings: new System.Collections.Generic.Dictionary<string, string> { ["how"] = "final" });
            d.Connect(c.Id, der.Id);
            d.Connect(der.Id, dmax.Id);
            d.Connect(c.Id, integ.Id);
            d.Connect(integ.Id, ifinal.Id);
            Assert.Equal(3, One(d, dmax.Id, ramp), 9);
            Assert.Equal(1.5, One(d, ifinal.Id, ramp), 9);   // ∫ 3t dt over 0 … 1
        }

        [Fact]
        public void LinksAreTypedAndAGraphWithAGapIsRefusedWhole()
        {
            var g = new MeasureGraph();
            var ch = g.Add("channel", settings: new System.Collections.Generic.Dictionary<string, string> { ["source"] = "Top.z" });
            var rms = g.Add("reduce");
            var lp = g.Add("lowpass");
            var end = g.Add("criterion");
            var math = g.Add("math");
            g.Connect(ch.Id, rms.Id);
            Assert.Contains("bağlanmaz", Assert.Throws<ToldException>(() => g.Connect(rms.Id, lp.Id)).Message);   // a number is not a signal
            Assert.Contains("bir çıkış", Assert.Throws<ToldException>(() => g.Connect(end.Id, lp.Id)).Message);
            g.Connect(ch.Id, lp.Id);
            Assert.Contains("döngü", Assert.Throws<ToldException>(() => g.Connect(lp.Id, lp.Id)).Message);
            var th = g.Add("threshold");
            g.Connect(lp.Id, th.Id);
            g.Connect(th.Id, math.Id, "a");   // a 0/1 signal goes where a signal does
            var problems = g.Problems();
            _out.WriteLine(string.Join("\n", problems));
            Assert.Contains(problems, p => p.Turkish.Contains(end.Id) && p.Turkish.Contains("bağlı değil"));
            Assert.Contains(problems, p => p.Turkish.Contains(math.Id) && p.Turkish.Contains("'b'"));
            Assert.Throws<ToldException>(() => g.Evaluate(_ => null));
        }

        [Fact]
        public void AnExperimentMeasuresAFallThroughItsGraphs()
        {
            // a 40 mm ball let go 1 m above the floor: through half its height (0.5 m) at √(2·0.5/g) = 0.319 s, its speed
            // from the derivative of its height at most √(2·g·0.98) = 4.38 m/s before it lands
            static MeasureGraph Crossing()
            {
                var g = new MeasureGraph();
                var z = g.Add("channel", 0, 0, new System.Collections.Generic.Dictionary<string, string> { ["source"] = "Top.z" });
                var th = g.Add("threshold", 200, 0, new System.Collections.Generic.Dictionary<string, string> { ["level"] = "0.5" });
                var edge = g.Add("edge", 400, 0, new System.Collections.Generic.Dictionary<string, string> { ["what"] = "first_fall" });
                var end = g.Add("criterion", 600, 0, new System.Collections.Generic.Dictionary<string, string> { ["name"] = "Yarı yol", ["accept"] = "0.3 … 0.34" });
                g.Connect(z.Id, th.Id);
                g.Connect(th.Id, edge.Id);
                g.Connect(edge.Id, end.Id);
                g.Connect(z.Id, g.Add("trace", 200, 200, new System.Collections.Generic.Dictionary<string, string> { ["name"] = "Yükseklik" }).Id);
                return g;
            }

            static MeasureGraph TopSpeed()
            {
                var g = new MeasureGraph();
                var z = g.Add("channel", settings: new System.Collections.Generic.Dictionary<string, string> { ["source"] = "Top.z" });
                var d = g.Add("derivative");
                var a = g.Add("abs");
                var max = g.Add("reduce", settings: new System.Collections.Generic.Dictionary<string, string> { ["how"] = "max" });
                var end = g.Add("criterion");
                g.Connect(z.Id, d.Id);
                g.Connect(d.Id, a.Id);
                g.Connect(a.Id, max.Id);
                g.Connect(max.Id, end.Id);
                return g;
            }

            var spec = new ExperimentSpec
            {
                Duration = 0.5, SampleInterval = 0.002, Repeats = 1, Firmware = false,
                Metrics =
                {
                    new ExperimentMetric { Name = "Yarı yol", Graph = Crossing() },
                    new ExperimentMetric { Name = "Hız (grafik)", Graph = TopSpeed() },
                    new ExperimentMetric { Name = "Hız", Source = "Top.speed", Reduce = "max" }
                }
            };

            // one file: the spec with its graphs read back as it was written
            var again = ExperimentSpec.FromJson(spec.ToJson());
            Assert.Equal(5, again.Metrics[0].Graph!.Nodes.Count);
            Assert.Equal("first_fall", again.Metrics[0].Graph!.Nodes.First(n => n.Kind == "edge").Param("what"));
            Assert.DoesNotContain("graphCriterion", spec.ToJson());

            var w = new WorldDocument { Title = "Düşen top" };
            w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { Z = 1.0 }, "ÇELİK").Name = "Top";
            var result = ExperimentRunner.Run(again, w);
            var run = result.Runs.Single();
            _out.WriteLine($"half way {run.Values[0]:0.0000} s, speed {run.Values[1]:0.000} m/s (graph), {run.Values[2]:0.000} m/s (Top.speed); {run.Error}");
            Assert.Equal(Math.Sqrt(2 * 0.5 / 9.81), run.Values[0], 2);
            Assert.True(run.Accepted, run.Missed);   // the criterion node's acceptance judged it
            Assert.Equal(run.Values[2], run.Values[1], 1);
            Assert.InRange(run.Values[1], 4.2, 4.45);

            // the trace node's height, every sample of the run, in traces.csv beside the other results
            Assert.Equal("Yükseklik", run.Traces.Single().Name);
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-mgraph-" + Guid.NewGuid().ToString("N"));
            try
            {
                result.Save(folder, w.Title);
                var rows = System.IO.File.ReadAllLines(System.IO.Path.Combine(folder, "traces.csv"));
                Assert.Equal("combination,seed,trace,t,value", rows[0]);
                Assert.Equal(run.Traces[0].Series.Count + 1, rows.Length);
                Assert.StartsWith("1,1,\"Yükseklik\",0,", rows[1]);
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }

            // a graph without its criterion is refused before any run
            var bad = new ExperimentSpec { Duration = 0.1, Repeats = 1, Firmware = false, Metrics = { new ExperimentMetric { Name = "Eksik", Graph = new MeasureGraph() } } };
            bad.Metrics[0].Graph!.Add("channel", settings: new System.Collections.Generic.Dictionary<string, string> { ["source"] = "Yok.z" });
            var ex = Assert.Throws<ExperimentSpecException>(() => ExperimentRunner.Run(bad, w));
            Assert.Contains(ex.Problems, p => p.Turkish.Contains("tek bir Ölçüt"));

            // a whole graph on a source the world does not have is refused too
            var unknown = new ExperimentSpec { Duration = 0.1, Repeats = 1, Firmware = false, Metrics = { new ExperimentMetric { Name = "Yok", Graph = TopSpeed() } } };
            unknown.Metrics[0].Graph!.Nodes.First(n => n.Kind == "channel").Params["source"] = "Yok.z";
            Assert.Contains(Assert.Throws<ExperimentSpecException>(() => ExperimentRunner.Run(unknown, w)).Problems, p => p.Turkish.Contains("Yok"));
        }
    }
}
