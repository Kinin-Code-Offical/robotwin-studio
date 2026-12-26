using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yorulma-omur] A flexible body's fatigue as it moves: the rainflow count as the values come gives the whole series'
    /// cycles; a clamped aluminium ruler let go to swing has, at its clamp's fibre, the damage an offline rainflow of that
    /// fibre's recorded stress gives, its stress at rest being M/W of its weight's moment.
    /// </summary>
    public sealed class FlexFatigueTests
    {
        private readonly ITestOutputHelper _out;

        public FlexFatigueTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void CountingAsTheValuesComeIsTheWholeSeriesCount()
        {
            var random = new Random(11);
            var series = new List<double>();
            double x = 0;
            for (int i = 0; i < 5000; i++)
            {
                x += random.NextDouble() - 0.5 + (i % 50 == 0 ? 3 * (random.NextDouble() - 0.5) : 0);
                series.Add(i % 7 == 0 && i > 0 ? series[i - 1] : x);   // with repeats
            }

            var whole = Fatigue.Rainflow(series).Select(c => (Math.Round(c.Range, 12), Math.Round(c.Mean, 12), c.Count)).OrderBy(c => c).ToList();
            var flow = new StreamingRainflow();
            var counted = new List<(double, double, double)>();
            foreach (double v in series) flow.Add(v, (r, m, c) => counted.Add((Math.Round(r, 12), Math.Round(m, 12), c)));
            int closed = counted.Count;
            flow.Residue((r, m, c) => counted.Add((Math.Round(r, 12), Math.Round(m, 12), c)));
            _out.WriteLine($"{whole.Count} cycles in the whole series; {closed} closed as they came, {counted.Count - closed} open");
            Assert.Equal(whole, counted.OrderBy(c => c).ToList());

            var again = new List<(double, double, double)>();
            flow.Residue((r, m, c) => again.Add((r, m, c)));
            Assert.Equal(counted.Count - closed, again.Count);   // asking does not change the count
        }

        /// <summary>
        /// [omur-hizi] What a step asks before it counts the open cycles out never says no when the damage has come that far, whatever its
        /// fibres went through; and it asks for the count seldom.
        /// </summary>
        [Theory]
        [InlineData("aluminium", null)]
        [InlineData("ÇELİK", null)]
        [InlineData("PLA", "x")]    // wears between its layers too
        [InlineData("PLA", null)]
        [InlineData("CAM", null)]   // breaks without flowing: pressed it bears more
        public void TheQuickAskNeverMissesAWornFibre(string material, string? grain)
        {
            var m = StructuralMaterial.For(material);
            var random = new Random(5);
            int asked = 0, steps = 0, missed = 0;
            for (int run = 0; run < 60; run++)
            {
                var life = new FlexFatigueLife("P", "strip", m, 1, grain != null ? WeakPlanes.Of(m, WorldPhysics.GrainNamed(grain) ?? Vec3.UnitZ) : null);
                double size = m.Ultimate * (0.05 + 0.6 * random.NextDouble()), thermal = m.Ultimate * 0.2 * (random.NextDouble() - 0.5), y = 0, z = 0;
                for (int i = 0; i < 400; i++, steps++)
                {
                    y = 0.7 * y + size * (random.NextDouble() - 0.5);
                    z = 0.7 * z + size * (random.NextDouble() - 0.5);
                    life.Add(new FlexReading(0, 0, 0, 0, 0, m.Yield, 0, false, 0, thermalStress: thermal, sectionMoments: new[] { new Vec3(0, y, z) }, rootMoments: new Vec3(0, z, y), modulusA: 1, modulusB: 1), 1e-3);
                    double worn = life.Damage;
                    if (worn > 0 && !life.MayReach(worn)) missed++;
                    if (life.MayReach(1)) asked++;
                    Assert.False(worn >= 1 && !life.MayReach(1), $"{material} run {run} step {i}: worn {worn:E3}");
                }
            }

            _out.WriteLine($"{material} {grain}: the count asked for in {asked} of {steps} steps");
            Assert.Equal(0, missed);
        }

        [Fact]
        public void ASwingingRulersClampFibreWearsAsItsRecordedStressSays()
        {
            const double l = 0.30, b = 0.025, h = 0.001;
            var w = new WorldDocument();
            var al = StructuralMaterial.For("aluminium");
            var ruler = w.AddBody("box", l, b, h, new WorldPose { Z = 0.5 }, "aluminium");
            double mass = al.Density * l * b * h;
            ruler.MassKg = mass;
            ruler.IsStatic = true;   // clamped at its −x end
            ruler.Parameters[WorldPhysics.FlexKey] = "true";
            ruler.Parameters[WorldPhysics.FlexDampingKey] = "0.02";
            var physics = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" }, null);
            var recorded = new List<double>();
            FlexFatigueLife? life = null;
            for (int i = 0; i < 3000; i++)
            {
                physics.Advance(1e-3, null);
                life ??= physics.FlexLives.SingleOrDefault();
                if (life != null && life.Stress.Length > 0) recorded.Add(life.Stress[0]);
            }

            Assert.NotNull(life);
            double offline = Fatigue.Rainflow(recorded).Sum(c => life!.CycleDamage(c.Range, c.Mean, c.Count));
            double live = life!.FibreDamage()[0];
            var s = physics.FlexStateOf(ruler.Id)!.Value;
            double q = mass / l * 9.81, rest = q * l * l / 2 / (b * h * h / 6);
            _out.WriteLine($"clamp fibre now {recorded[^1] / 1e6:F3} MPa (weight's M/W {rest / 1e6:F3}), between {recorded.Min() / 1e6:F3} and {recorded.Max() / 1e6:F3}; damage live {live:E6}, offline {offline:E6}; worst {life.Worst}");
            Assert.True(live > 0, "the swing wears an aluminium ruler, however little");
            Assert.InRange(live / offline, 1 - 1e-9, 1 + 1e-9);
            Assert.InRange(Math.Abs(recorded[^1]) / rest, 0.95, 1.05);   // settled: its weight's bending at the clamp
            Assert.Equal(0, life.Worst.Section);   // the clamp's section wears first
        }
    }
}
