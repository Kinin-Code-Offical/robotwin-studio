using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[bag-isisi] The heat a joint carries: through the faces that meet, as large as they are and where they are, until it lets go.</summary>
    public class JointHeatTests
    {
        private readonly ITestOutputHelper _out;

        public JointHeatTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        private static void Advance(WorldPhysics p, double seconds)
        {
            for (int i = 0; i < seconds * 1000; i++) p.Advance(1e-3, null);
        }

        private static WorldObject Held(WorldDocument w, double x, double c)
        {
            var o = w.AddBody("box", 0.02, 0.04, 0.04, new WorldPose { X = x, Z = 0.485 }, "copper");
            o.IsStatic = true;
            o.Parameters["temperature"] = o.Parameters["heat.hold"] = FormattableString.Invariant($"{c}");
            return o;
        }

        /// <summary>
        /// A 100 × 10 × 10 mm bar soldered by its ends between blocks held at 45 and 5 °C in a room at 25: Fourier's k·A·ΔT/L, and what its surface trades
        /// with the air on the way, half of it from each end's side. Both ends' heat went into its middle, which stood at 25 °C with no heat along the bar.
        /// </summary>
        [Theory]
        [InlineData("aluminium")]
        [InlineData("copper")]
        [InlineData("steel")]
        public void ABarBetweenAWarmAndAColdEndCarriesFouriersHeat(string material)
        {
            var w = new WorldDocument { Title = "bar" };
            var bar = w.AddBody("box", 0.1, 0.01, 0.01, new WorldPose { Z = 0.5 }, material);
            bar.IsStatic = true;
            var hot = Held(w, 0.06, 45);
            var cold = Held(w, -0.06, 5);
            foreach (var (id, end) in new[] { ("J1", hot), ("J2", cold) })
                w.Joints.Add(new WorldJoint { Id = id, Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = end.Id, Fastening = "lehim" });
            var p = Build(w);
            var solid = CoreSim.Analysis.Fem.StructuralMaterial.For(material);
            double k = solid.Conductivity, settle = 0.1 * 0.1 / (Math.PI * Math.PI * k / (solid.Density * solid.SpecificHeat));
            Advance(p, 6 * settle);
            double into = -p.HeatLinksOf(bar.Id).Single(l => l.OtherId == hot.Id).FlowW, outOf = p.HeatLinksOf(bar.Id).Single(l => l.OtherId == cold.Id).FlowW;
            // in series with the bar at each end: solder's 60 000 W/m²K, and the way from a 10 mm face into a 40 mm block of copper 20 mm deep
            // (what the bar's warm half gives the air is made up at its warm end, what the cold half takes from it leaves at the cold one: a fin's m·L/tanh)
            const double face = 1e-4;
            double h = p.Graph().Edges.Single(e => e.Kind == InteractionKind.Heat && e.A == bar.Id && e.B == InteractionGraph.World).Measure / (0.04 * 0.1);   // (the film as the run has it)
            double b = Math.Sqrt(face / Math.PI), ring = Math.Sqrt(1.6e-3 / Math.PI), kc = CoreSim.Analysis.Fem.StructuralMaterial.For("copper").Conductivity;
            double seam = 1 / (60000 * face) + Math.Pow(1 - b / ring, 1.5) / (4 * kc * b) + 0.02 / 3 / (kc * 1.6e-3);
            double m = Math.Sqrt(h * 0.04 / (k * face)) * 0.05, along = 0.1 / (k * face), expected = 40 / (along * Math.Tanh(m) / m + 2 * seam);
            _out.WriteLine($"{material}: {into:F4} W in at the warm end, {outOf:F4} W out at the cold one after {6 * settle:F0} s; expected {expected:F4} W, the bar alone {40 / along:F4}; its film {h:F2} W/m²K");
            Assert.InRange(into / outOf, 0.995, 1.005);
            Assert.InRange((into + outOf) / 2 / expected, 0.993, 1.007);
        }

        /// <summary>A block glued on by a corner of its face: the path is as large as the corner.</summary>
        [Fact]
        public void ThePathIsAsLargeAsTheFacesMeet()
        {
            double Path(double shift)
            {
                var w = new WorldDocument { Title = "lap" };
                var low = w.AddBody("box", 0.04, 0.04, 0.01, new WorldPose { Z = 0.2 }, "aluminium");
                low.IsStatic = true;
                var top = w.AddBody("box", 0.04, 0.04, 0.01, new WorldPose { X = shift, Y = shift, Z = 0.21 }, "aluminium");
                w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = top.Id, ObjectB = low.Id, Fastening = "bant" });
                var p = Build(w);
                Advance(p, 0.1);
                return p.HeatLinksOf(low.Id).Single().ConductanceWK;
            }

            double whole = Path(0), quarter = Path(0.02), corner = Path(0.03);
            _out.WriteLine($"taped over the whole face {whole:F4} W/K, a quarter of it {quarter:F4}, a sixteenth {corner:F4}");
            Assert.InRange(whole, 0.97 * 80 * 1.6e-3, 1.0 * 80 * 1.6e-3);   // tape: 100 W/m²K over eight tenths of it
            Assert.InRange(quarter / whole, 0.24, 0.2505);
            Assert.InRange(corner / whole, 0.058, 0.0626);
        }

        /// <summary>
        /// A 40 × 40 × 40 mm block of PLA soldered on a face held at 80 °C, in a room at 25: what a deep body takes, 2·k·ΔT·√(t/πα), from the first second to
        /// ten minutes. Its cells are ten millimetres deep, and each took the heat straight to its middle, or as if it had already come there.
        /// </summary>
        [Fact]
        public void AFaceTakesHeatAsDeepAsItHasCome()
        {
            var w = new WorldDocument { Title = "deep" };
            var hot = w.AddBody("box", 0.04, 0.04, 0.02, new WorldPose { Z = 0.48 }, "copper");
            hot.IsStatic = true;
            hot.Parameters["temperature"] = hot.Parameters["heat.hold"] = "80";
            var block = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.5 }, "PLA");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = block.Id, ObjectB = hot.Id, Fastening = "lehim" });
            var p = Build(w);
            var pla = CoreSim.Analysis.Fem.StructuralMaterial.For("PLA");
            double alpha = pla.Conductivity / (pla.Density * pla.SpecificHeat), taken = 0, now = 0;
            foreach (double until in new[] { 1.0, 5, 20, 60, 200, 600 })
            {
                for (; now < until - 1e-9; now += 0.05)
                {
                    p.Advance(0.05, null);
                    taken -= p.HeatLinksOf(block.Id).Single().FlowW * 0.05;
                }

                double deep = 2 * pla.Conductivity * 55 * Math.Sqrt(until / (Math.PI * alpha)) * 1.6e-3;
                _out.WriteLine($"after {until:F0} s {taken:F1} J, a deep body takes {deep:F1} J: {taken / deep:F3}");
                Assert.InRange(taken / deep, until < 2 ? 0.75 : 0.88, 1.08);
            }
        }

        /// <summary>
        /// Three 20 mm cubes soldered in a row, copper kept at 45 °C, steel, copper at the room's 25: heat goes in at one side of the steel and out at the other,
        /// through all its 20 mm. Beside a one-dimensional solution of its own (300 finite volumes, the same films and solder): the last cube stood at 35.88 °C
        /// after 30 s and at 41.33 after a minute, for 33.30 and 38.90, while each side met the third of its depth that heats a block from one side only.
        /// </summary>
        [Fact]
        public void HeatGoingOnThroughAShortBlockMeetsItsWholeLength()
        {
            var w = new WorldDocument { Title = "stack" };
            WorldObject Cube(double x, string material)
            {
                var o = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = x, Z = 0.5 }, material);
                o.IsStatic = true;
                return o;
            }

            var (hot, steel, sink) = (Cube(-0.02, "copper"), Cube(0, "steel"), Cube(0.02, "copper"));
            hot.Parameters["temperature"] = hot.Parameters["heat.hold"] = "45";
            foreach (var (a, b) in new[] { (steel, hot), (sink, steel) })
                w.Joints.Add(new WorldJoint { Id = "J" + w.Joints.Count, Kind = WorldJointKind.Fixed, ObjectA = a.Id, ObjectB = b.Id, Fastening = "lehim" });
            var p = Build(w);
            double now = 0;
            foreach (var (until, middle, last, within) in new[] { (10.0, 34.621, 26.914, 0.75), (20, 36.961, 30.395, 0.45), (30, 38.575, 33.297, 0.25), (60, 41.647, 38.899, 0.05) })
            {
                for (; now < until - 1e-9; now += 0.05) p.Advance(0.05, null);
                double m = p.TemperatureOf(steel.Id), l = p.TemperatureOf(sink.Id);
                _out.WriteLine($"{until:F0} s: steel {m:F3} °C ({middle:F3}), the last cube {l:F3} °C ({last:F3})");
                Assert.InRange(m, middle - 0.1, middle + 0.1);
                Assert.InRange(l, last - within, last + within);
            }
        }

        /// <summary>A joint that has let go carries nothing: its part fell away and went on being warmed through the air between them.</summary>
        [Fact]
        public void AJointThatHasLetGoCarriesNoHeat()
        {
            var w = new WorldDocument { Title = "let go" };
            var hot = Held(w, 0, 90);
            var hung = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.465 }, "aluminium");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = hung.Id, ObjectB = hot.Id, Fastening = "lehim" });
            var p = Build(w);
            Advance(p, 1);
            Assert.NotEmpty(p.HeatLinksOf(hung.Id));
            double held = p.TemperatureOf(hung.Id);
            p.Scene.Joints.Single(j => j.Id == "J1").Broken = true;
            foreach (var b in p.Scene.Bodies) p.Scene.Wake(b);
            Advance(p, 1);
            double let = p.TemperatureOf(hung.Id);
            _out.WriteLine($"held a second {held:F2} °C, let go for one {let:F2} °C, {p.PoseOf(hung.Id)!.Value.Position.Z * 1000:F0} mm up");
            Assert.True(p.PoseOf(hung.Id)!.Value.Position.Z < 0.05, "it fell");
            Assert.DoesNotContain(p.HeatLinksOf(hung.Id), l => l.OtherId == hot.Id);
            Assert.True(held > 35 && let < held, "and only cools");
        }
    }
}
