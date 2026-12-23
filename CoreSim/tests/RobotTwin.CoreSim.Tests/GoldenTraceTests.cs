using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [H14] The same world gives the same result on every platform: a few templates run headless and their traces (what
    /// they do over time, sampled) are compared with the traces recorded on Windows (Fixtures/golden-traces.json), each
    /// quantity within its own tolerance: a rigid pendulum to a millionth (only the math library's last bits may differ), a
    /// flexible body to a few ten-thousandths (weights bounce on two of them, and one swings by micrometres until it
    /// sleeps: weights a picometre off moved the plate's tip by 1.1·10⁻⁴ of its height), a boiling, steaming liquid within a tenth (its particles are chaotic, its
    /// totals are not). A failure names the first quantity and time that left the trace, which is where a platform's
    /// difference starts. Recorded again with ROBOTWIN_GOLDEN=record (on Windows, after a change that moves a trace).
    /// The tolerances are checked on Windows too: nudged by a billionth of a kelvin (a picometre for what is solid), the
    /// worlds stay on their traces, as another platform's last bits must.
    /// </summary>
    public class GoldenTraceTests
    {
        private readonly ITestOutputHelper _out;

        public GoldenTraceTests(ITestOutputHelper output) => _out = output;

        /// <summary>A scene's trace: its quantities' names and tolerances (relative, absolute), and their values at each sample.</summary>
        private sealed class Trace
        {
            public string[] Names { get; set; } = Array.Empty<string>();
            public double[] Relative { get; set; } = Array.Empty<double>();
            public double[] Absolute { get; set; } = Array.Empty<double>();
            public double[] Times { get; set; } = Array.Empty<double>();
            public double[][] Values { get; set; } = Array.Empty<double[]>();
        }

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        /// <summary>Runs a world for a time, sampling the quantities every interval.</summary>
        private static Trace Run(WorldPhysics p, double seconds, double every, (string Name, double Rel, double Abs, Func<double> Read)[] quantities)
        {
            var times = new List<double>();
            var values = new List<double[]>();
            int steps = (int)Math.Round(seconds / 1e-3), stride = (int)Math.Round(every / 1e-3);
            for (int i = 1; i <= steps; i++)
            {
                p.Advance(1e-3, null);
                if (i % stride != 0) continue;
                times.Add(i * 1e-3);
                values.Add(quantities.Select(q => q.Read()).ToArray());
            }

            return new Trace
            {
                Names = quantities.Select(q => q.Name).ToArray(),
                Relative = quantities.Select(q => q.Rel).ToArray(),
                Absolute = quantities.Select(q => q.Abs).ToArray(),
                Times = times.ToArray(),
                Values = values.ToArray(),
            };
        }

        /// <summary>The dynamic bodies' positions summed and their kinetic energy: a whole rigid scene in four numbers.</summary>
        private static (string, double, double, Func<double>)[] Rigid(WorldPhysics p, double rel, double abs)
        {
            IEnumerable<SceneBody> Moving() => p.Scene.Bodies.Where(b => !b.IsStatic);
            return new (string, double, double, Func<double>)[]
            {
                ("Σx (m)", rel, abs, () => Moving().Sum(b => b.Position.X)),
                ("Σy (m)", rel, abs, () => Moving().Sum(b => b.Position.Y)),
                ("Σz (m)", rel, abs, () => Moving().Sum(b => b.Position.Z)),
                ("kinetic energy (J)", rel, abs * 10, () => Moving().Sum(b => 0.5 * b.Mass * b.Velocity.LengthSquared)),
            };
        }

        /// <summary>The scenes' traces, nudged by <paramref name="nudge"/> K (a thousandth of it in metres for the pendulum).</summary>
        private static Dictionary<string, Trace> Scenes(double nudge)
        {
            var scenes = new Dictionary<string, Trace>();

            // a rigid pendulum: only the math library's last bits may differ
            {
                var w = WorldExamples.Pendulum(PartLibrary.Default);
                foreach (var o in w.Objects.Where(o => !o.IsStatic)) o.Pose.X += 1e-3 * nudge;
                var p = Build(w);
                scenes["pendulum"] = Run(p, 2.0, 0.1, Rigid(p, 1e-6, 1e-9));
            }

            // flexible bodies: a ruler, a plate, an arch and a hot bimetal strip
            {
                var w = WorldExamples.FlexShowcase(PartLibrary.Default);
                foreach (var o in w.Objects.Where(o => !o.IsStatic)) o.Pose.X += 1e-3 * nudge;
                var p = Build(w);
                WorldObject Named(string start) => w.Objects.First(o => o.Name.StartsWith(start, StringComparison.Ordinal));
                var ruler = Named("Çelik cetvel");
                var plate = Named("Alüminyum plaka");
                var arch = Named("Çelik kemer");
                var bimetal = Named("Bimetal şerit");
                if (nudge != 0) p.SetTemperature(bimetal.Id, p.TemperatureOf(bimetal.Id) + nudge);
                double Z(WorldObject o) => p.FlexTip(o.Id)?.Z ?? double.NaN;
                scenes["flexible bodies"] = Run(p, 1.0, 0.1, new (string, double, double, Func<double>)[]
                {
                    ("ruler tip z (m)", 1e-4, 1e-7, () => Z(ruler)),
                    ("plate tip z (m)", 4e-4, 1e-7, () => Z(plate)),
                    ("arch tip z (m)", 4e-4, 1e-7, () => Z(arch)),
                    ("bimetal tip z (m)", 1e-4, 1e-7, () => Z(bimetal)),
                    ("bimetal T (°C)", 1e-6, 1e-6, () => p.TemperatureOf(bimetal.Id)),
                });
            }

            // boiling water under a cold lid: its particles are chaotic, its totals are not
            {
                var w = WorldExamples.SteamLid(PartLibrary.Default);
                var p = Build(w);
                var l = p.Liquids.Single();
                var lid = w.Objects.First(o => o.Name.StartsWith("Kapak (", StringComparison.Ordinal));
                var stone = w.Objects.First(o => o.Name.StartsWith("Kızgın", StringComparison.Ordinal));
                if (nudge != 0) p.SetTemperature(stone.Id, p.TemperatureOf(stone.Id) + nudge);
                scenes["steam"] = Run(p, 6.0, 0.5, new (string, double, double, Func<double>)[]
                {
                    ("stone T (°C)", 0.1, 2, () => Heat(p, stone.Id)),
                    ("water T (°C)", 0.01, 0.2, () => l.Temperature),
                    ("boiled (g)", 0.1, 0.02, () => l.Boiled * 1000),
                    ("evaporated (g)", 0.1, 0.02, () => l.Evaporated * 1000),
                    ("puffs", 0.1, 3, () => p.Vapour.Count),
                    ("condensed (g)", 0.15, 0.02, () => p.VapourFrom(l).Condensed * 1000),
                    ("dripped back (g)", 0.5, 0.16, () => l.Condensed * 1000),   // two of Tate's 75 mg drops
                    ("lid T (°C)", 0.05, 0.5, () => Heat(p, lid.Id)),
                    ("particles", 0.02, 30, () => l.Body.Count),
                });
            }

            return scenes;
        }

        /// <summary>The fixture in the source tree (for recording), found from the test's output folder up.</summary>
        private static string SourceFixture()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RobotTwin.CoreSim.Tests.csproj")))
            {
                var probe = Path.Combine(dir.FullName, "CoreSim", "tests", "RobotTwin.CoreSim.Tests");
                if (File.Exists(Path.Combine(probe, "RobotTwin.CoreSim.Tests.csproj")))
                {
                    dir = new DirectoryInfo(probe);
                    break;
                }

                dir = dir.Parent;
            }

            return Path.Combine(dir?.FullName ?? AppContext.BaseDirectory, "Fixtures", "golden-traces.json");
        }

        /// <summary>
        /// [e-render-fizik] A part's temperature as its heat gives it (its field's mean): a field's hottest cell is where the
        /// puffs of steam happened to meet the lid, which a billionth of a kelvin moves; their heat in all it does not.
        /// </summary>
        private static double Heat(WorldPhysics p, string id) => p.HeatFieldOf(id)?.Mean() ?? p.TemperatureOf(id);

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void EveryPlatformTracesTheTemplatesAsWindowsDid()
        {
            var scenes = Scenes(0);
            if (string.Equals(Environment.GetEnvironmentVariable("ROBOTWIN_GOLDEN"), "record", StringComparison.OrdinalIgnoreCase))
            {
                string path = SourceFixture();
                File.WriteAllText(path, JsonSerializer.Serialize(scenes, new JsonSerializerOptions { WriteIndented = true }));
                _out.WriteLine("recorded " + path);
                return;
            }

            Compare(scenes, "this platform left the Windows traces");
        }

        /// <summary>
        /// [H14] A billionth of a kelvin does not move a world off its trace: its particles take another path, its totals stay.
        /// Before H14's fix a nudge like it decided whether the steam's lid dripped (a splash under the lid's rim taken for the
        /// water's surface sent every puff over the lid): 0.04 or 0.18 g condensed in 3 s, as Linux's last bits did.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ABillionthOfAKelvinKeepsTheWorldsOnTheirTraces() => Compare(Scenes(1e-9), "a billionth of a kelvin moved a world off its trace");

        /// <summary>[cekirdek-sayisi] One core or several to share the work: the same worlds, to the last bit, and on their traces.</summary>
        [Trait("Speed", "Slow")]
        [Fact]
        public void OneCoreTracesTheWorldsAsSeveralDo()
        {
            Dictionary<string, Trace> one = CoreCountTests.WithCores(1, () => Scenes(0)), four = CoreCountTests.WithCores(4, () => Scenes(0));
            Compare(one, "with one core a world left its trace");
            var apart = new List<string>();
            foreach (var (name, trace) in one)
                for (int s = 0; s < trace.Times.Length; s++)
                {
                    int q = Enumerable.Range(0, trace.Names.Length).FirstOrDefault(k => !trace.Values[s][k].Equals(four[name].Values[s][k]), -1);
                    if (q < 0) continue;
                    apart.Add(string.Format(CultureInfo.InvariantCulture, "{0} · {1} at {2:0.0} s: {3:R} with one core, {4:R} with four", name, trace.Names[q], trace.Times[s], trace.Values[s][q], four[name].Values[s][q]));
                    break;
                }

            Assert.True(apart.Count == 0, "the number of cores decided what happened:\n" + string.Join("\n", apart));
        }

        private void Compare(Dictionary<string, Trace> scenes, string what)
        {
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "golden-traces.json");
            Assert.True(File.Exists(fixture), "no golden traces: record them on Windows with ROBOTWIN_GOLDEN=record");
            var golden = JsonSerializer.Deserialize<Dictionary<string, Trace>>(File.ReadAllText(fixture))!;
            var failures = new List<string>();
            foreach (var (name, trace) in scenes)
            {
                Assert.True(golden.TryGetValue(name, out var gold), $"no golden trace for '{name}': record again");
                for (int q = 0; q < trace.Names.Length; q++)
                {
                    int k = Array.IndexOf(gold!.Names, trace.Names[q]);
                    Assert.True(k >= 0, $"'{name}' has no golden '{trace.Names[q]}': record again");
                    double worst = 0;
                    string? first = null;
                    for (int s = 0; s < Math.Min(trace.Times.Length, gold.Times.Length); s++)
                    {
                        double got = trace.Values[s][q], want = gold.Values[s][k];
                        double allowed = Math.Max(gold.Absolute[k], gold.Relative[k] * Math.Abs(want));
                        double off = Math.Abs(got - want);
                        worst = Math.Max(worst, allowed > 0 ? off / allowed : 0);
                        if (first == null && !(off <= allowed))
                            first = string.Format(CultureInfo.InvariantCulture, "{0} · {1} left its trace at {2:0.0} s: {3:G6} for {4:G6} (allowed ±{5:G3})", name, trace.Names[q], trace.Times[s], got, want, allowed);
                    }

                    _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} · {1}: within {2:P0} of its tolerance at worst{3}", name, trace.Names[q], worst, first != null ? " — " + first : string.Empty));
                    if (first != null) failures.Add(first);
                }
            }

            Assert.True(failures.Count == 0, what + ":\n" + string.Join("\n", failures));
        }
    }
}
