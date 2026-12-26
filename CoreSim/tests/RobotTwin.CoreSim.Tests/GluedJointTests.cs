using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yapisma] Parts glued in a world: what holds them is the face they share, and which way they are pulled.</summary>
    public class GluedJointTests
    {
        private readonly ITestOutputHelper _out;

        public GluedJointTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        private static WorldObject Held(WorldDocument w, WorldObject part, WorldObject holder, string glue)
        {
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = part.Id, ObjectB = holder.Id, Fastening = glue });
            return part;
        }

        /// <summary>A steel block of so many kilograms, its glued side <paramref name="wide"/> × <paramref name="tall"/>, on the end of an arm so long from a steel wall (0: hung under a beam).</summary>
        private static WorldPhysics Bracket(string glue, double kg, double arm, double wide = 0.02, double tall = 0.03, string material = "ÇELİK", string wallOf = "ÇELİK")
        {
            var w = new WorldDocument();
            var wall = w.AddBody("box", 0.05, 0.2, 0.2, new WorldPose { X = -0.025, Z = 0.5 }, wallOf);
            wall.IsStatic = true;
            var held = w.AddBody("box", 2 * arm, wide, tall, new WorldPose { X = arm, Z = 0.6 - tall / 2 }, material);   // its middle, so its weight, an arm away
            held.MassKg = kg;
            Held(w, held, wall, glue);
            return Build(w);
        }

        private static WorldPhysics Hung(string glue, double kg, double side = 0.01, string material = "ÇELİK", string beamOf = "ÇELİK", double turned = 0)
        {
            var w = new WorldDocument();
            var beam = w.AddBody("box", 0.2, 0.2, 0.05, new WorldPose { Z = 0.5, Yaw = turned }, beamOf);
            beam.IsStatic = true;
            var held = w.AddBody("box", side, side, 0.05, new WorldPose { Z = 0.45, Yaw = turned / 2 }, material);
            held.MassKg = kg;
            Held(w, held, beam, glue);
            return Build(w);
        }

        private static bool Holds(WorldPhysics p, double seconds = 2)
        {
            for (int i = 0; i < seconds * 1000; i++) p.Advance(1e-3, (AnalogSimulator?)null);
            return !p.Scene.Joints.First(j => j.Id == "J1").Broken;
        }

        /// <summary>The weight (N) it lets go of, to one part in 128 of the span.</summary>
        private static double Limit(Func<double, WorldPhysics> of, double low, double high)
        {
            Assert.True(Holds(of(low / 9.80665)));
            Assert.False(Holds(of(high / 9.80665)));
            for (int i = 0; i < 7; i++)
            {
                double at = (low + high) / 2;
                if (Holds(of(at / 9.80665))) low = at;
                else high = at;
            }

            return (low + high) / 2;
        }

        [Theory]
        [InlineData("siyanoakrilat", 6e6, 0)]
        [InlineData("epoksi", 15e6, 0)]
        [InlineData("bant", 0.48e6, 0)]
        [InlineData("epoksi", 15e6, 30)]
        public void HungFromItsGlueAWeightIsHeldByTheAreaThatMeets(string glue, double strength, double turned)
        {
            double hand = strength * 0.5 * 1e-4, found = Limit(kg => Hung(glue, kg, turned: turned), 0.6 * hand, 1.4 * hand);
            _out.WriteLine($"{glue}, turned {turned}°: {found:F1} N, strength × half of 1 cm² {hand:F1} N");
            Assert.InRange(found / hand, 0.97, 1.03);
            if (glue == "epoksi" && turned == 0) ValidationRecord.Row("fracture.glue-hung", hand, found, "N", 0, 1);
        }

        [Fact]
        public void OnTheEndOfAnArmItLetsGoOfFarLess()
        {
            const double wide = 0.02, tall = 0.03, arm = 0.1;
            double straight = 15e6 * 0.5 * wide * tall, edge = 15e6 * 0.5 * wide * tall * tall / 6 / arm;
            double found = Limit(kg => Bracket("epoksi", kg, arm), 0.8 * edge, 3.2 * edge);
            var p = Bracket("epoksi", 0.9 * edge / 9.80665, arm);
            Assert.True(Holds(p));
            var (area, _, used, open) = p.GlueState("J1")!.Value;
            _out.WriteLine($"100 mm out: {found:F0} N; its edge at its strength {edge:F0} N, all of it pulling {3 * edge:F0}, slid straight {straight:F0}; at 0.9 of the first: {area * 1e4:F3} cm², used {used:F3}, open {open:P0}");
            Assert.InRange(found, edge, 3 * edge);
            Assert.InRange(area / (wide * tall), 0.999, 1.001);
            Assert.InRange(used, 0.87, 0.92);   // (the outermost point of the grid is at 0.98 of the half height, and it slides a little too)
            Assert.Equal(0, open);
        }

        [Fact]
        public void StandingOnItsEdgeTheSameFaceHoldsMoreThanLyingFlat()
        {
            double upright = Limit(kg => Bracket("siyanoakrilat", kg, 0.1, 0.01, 0.04), 20, 800), flat = Limit(kg => Bracket("siyanoakrilat", kg, 0.1, 0.04, 0.01), 5, 200);
            _out.WriteLine($"10 × 40 mm of glue 100 mm from the weight: {upright:F0} N upright, {flat:F0} N flat");
            Assert.InRange(upright / flat, 2.5, 5);   // 4 by the section alone
        }

        [Theory]
        [InlineData("KÖPÜK", "KÖPÜK", 0.0)]
        [InlineData("AHŞAP", "ÇELİK", 2.9e6)]   // hung across the grain of the beam
        [InlineData("PLA", "PLA", 0.0)]
        public void WhereThePartIsWeakerThanTheGlueThePartLetsGo(string beam, string held, double known)
        {
            var solid = CoreSim.Analysis.Fem.StructuralMaterial.For(beam);
            double weak = known > 0 ? known : Math.Min(15e6, solid.Ultimate * (solid.Grain == CoreSim.Analysis.Fem.MaterialGrain.None ? 1 : solid.OpensShare)), hand = weak * 0.5 * 1e-4;
            double found = Limit(kg => Hung("epoksi", kg, material: held, beamOf: beam), 0.6 * hand, 1.4 * hand);
            _out.WriteLine($"epoxy on {beam}: {found:F1} N, {weak / 1e6:F2} MPa × half of 1 cm² {hand:F1} N");
            Assert.InRange(found / hand, 0.95, 1.05);
            if (beam == "AHŞAP") ValidationRecord.Row("fracture.glue-on-wood", hand, found, "N", 0, 1);
        }

        [Fact]
        public void TheFaceIsWhatTheTwoShare()
        {
            double Area(string shape, double x, double sizeX, double sizeY, double z = 0.02, double pitch = 0)
            {
                var w = new WorldDocument();
                var plate = w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose(), "ALÜMİNYUM");
                plate.IsStatic = true;
                var part = w.AddBody(shape, sizeX, sizeY, 0.02, new WorldPose { X = x, Z = z, Pitch = pitch }, "ALÜMİNYUM");
                Held(w, part, plate, "epoksi");
                return (Build(w).GlueState("J1")?.Area ?? 0) * 1e4;
            }

            double whole = Area("box", 0, 0.03, 0.04), over = Area("box", 0.05, 0.03, 0.04), round = Area("cylinder", 0, 0.03, 0.03), gap = Area("box", 0, 0.03, 0.04, 0.0205), sunk = Area("box", 0, 0.03, 0.04, 0.0195),
                away = Area("box", 0, 0.03, 0.04, 0.03), beside = Area("box", 0.065, 0.03, 0.04, 0);
            _out.WriteLine($"30 × 40 mm: {whole:F3} cm², half over the edge {over:F3}, ⌀30 mm {round:F3} (hand {Math.PI * 2.25:F3}), drawn 0.5 mm away {gap:F3}, 0.5 mm in {sunk:F3}, 10 mm away {away:F3}, beside it {beside:F3}");
            Assert.Equal(12, whole, 3);
            Assert.Equal(6, over, 3);
            Assert.InRange(round, 0.94 * Math.PI * 2.25, 1.06 * Math.PI * 2.25);
            Assert.Equal(12, gap, 3);
            Assert.InRange(sunk, 11.99, 12.7);   // and the half millimetre round it
            Assert.Equal(0, away);
            Assert.Equal(8, beside, 3);
        }

        /// <summary>Random pairs, glued any way round and dropped: parting may not take more than the fall brought.</summary>
        [Fact]
        public void PartingTakesNoMoreThanTheFallBrings()
        {
            string[] glues = { "bant", "sicak-tutkal", "siyanoakrilat", "epoksi" };
            var told = new System.Collections.Concurrent.ConcurrentBag<(int Seed, string Glue, double Height, double Brings, double Spent, double Took, bool Parted)>();
            System.Threading.Tasks.Parallel.For(0, 160, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
            {
                var r = new Random(seed);
                double Side() => 0.02 + 0.06 * r.NextDouble();
                double ax = Side(), ay = Side(), az = Side(), bx = 0.05 + 0.2 * r.NextDouble(), by = Side(), bz = Side(), h = 0.05 + 1.5 * r.NextDouble() * r.NextDouble();
                double turn = r.Next(3) * 15, up = h + 0.15;
                var w = new WorldDocument();
                var a = w.AddBody("box", ax, ay, az, new WorldPose { Z = up }, "PLA");
                var b = w.AddBody("box", bx, by, bz, new WorldPose { X = (ax + bx) / 2, Z = up + (az - bz) / 2 }, "PLA");
                (a.MassKg, b.MassKg) = (ax * ay * az * 1240, bx * by * bz * 1240 * (1 + 4 * r.NextDouble()));
                string glue = glues[seed % 4];
                Held(w, b, a, glue);
                if (turn > 0)
                {
                    var q = new WorldPose { Pitch = turn }.Orientation;
                    foreach (var o in new[] { a, b })
                    {
                        var at = q.Rotate(new Vec3(o.Pose.X, o.Pose.Y, o.Pose.Z - up));
                        o.Pose = new WorldPose { X = at.X, Y = at.Y, Z = up + at.Z, Pitch = turn };
                    }
                }

                var p = Build(w);
                double brings = 0, spent = 0, took = 0;
                double Fall() => p.Scene.Bodies.Where(x => !x.IsStatic).Sum(x => x.Mass * 9.80665 * x.Position.Z);
                double start = Fall();
                for (int i = 0; i < 1500; i++)
                {
                    p.Advance(1e-3, (AnalogSimulator?)null);
                    spent = p.GlueSpent("J1");
                    brings = Math.Max(brings, start - Fall());
                    took = Math.Max(took, spent);
                }

                told.Add((seed, glue, h, brings, spent, p.GlueState("J1")?.Open ?? 1, p.Scene.Joints.First(j => j.Id == "J1").Broken));
            });
            foreach (var g in glues)
            {
                var of = told.Where(t => t.Glue == g).ToList();
                _out.WriteLine($"{g}: {of.Count(t => t.Parted)} of {of.Count} parted, {of.Count(t => !t.Parted && t.Spent > 0)} opened a little; the most taken {of.Max(t => t.Spent / t.Brings):P0} of the fall");
            }

            foreach (var t in told.OrderByDescending(t => t.Spent / t.Brings).Take(12))
                _out.WriteLine($"  seed {t.Seed} {t.Glue} from {t.Height * 100:F0} cm: the fall {t.Brings:F3} J, parting {t.Spent:F3} J{(t.Parted ? ", parted" : "")}");
            Assert.All(told, t => Assert.True(t.Spent <= t.Brings, $"seed {t.Seed}: {t.Spent} J of {t.Brings}"));
        }

        [Fact]
        public void AProgramReadsTheFaceAndWhatItBears()
        {
            var s = new ApiSession();
            System.Text.Json.Nodes.JsonNode? Call(string method, string p) => s.Call(method, System.Text.Json.Nodes.JsonNode.Parse(p)!.AsObject());
            Call("world.load", "{\"example\":\"empty\",\"world\":true}");
            Call("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"name\":\"Beam\",\"size\":[0.2,0.2,0.05],\"position\":[0,0,0.5],\"fixed\":true,\"material\":\"steel\"},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"name\":\"Load\",\"size\":[0.02,0.01,0.05],\"position\":[0,0,0.45],\"mass_g\":5000,\"material\":\"steel\"},"
                + "{\"op\":\"join\",\"a\":\"Load\",\"b\":\"Beam\",\"fastening\":\"epoksi\"}]}");
            Call("sim.step", "{\"dt\":0.2}");
            var glue = Call("world.joints", "{}")!.AsArray()[0]!["glue"]!;
            _out.WriteLine(glue.ToJsonString());
            Assert.Equal(2e-4, glue["area_m2"]!.GetValue<double>(), 6);
            Assert.Equal(15e6 * 0.5 * 2e-4, glue["straight_n"]!.GetValue<double>(), 1);
            Assert.InRange(glue["used"]!.GetValue<double>(), 0.032, 0.034);   // 49 N of 1500
            Assert.Equal(0, glue["open"]!.GetValue<double>());
        }

        [Fact]
        public void TapeOpensFromItsEdgeAndSaysSo()
        {
            const double wide = 0.02, tall = 0.03, arm = 0.1;
            double edge = 0.48e6 * 0.5 * wide * tall * tall / 6 / arm;
            double found = Limit(kg => Bracket("bant", kg, arm), 0.8 * edge, 3.2 * edge);
            var p = Bracket("bant", 1.05 * found / 9.80665, arm);
            Assert.False(Holds(p));
            var told = p.DrainEvents();
            foreach (var e in told) _out.WriteLine($"{e.Time:F3} s {e.Code}: {e.Message} / {e.English}");
            _out.WriteLine($"tape 100 mm from the weight: {found:F2} N; its edge at its strength {edge:F2} N");
            Assert.Contains(told, e => e.Code == EventCodes.BondParted && e.Message.Contains("soyuldu"));
            Assert.InRange(found / edge, 1.2, 3);
        }
    }
}
