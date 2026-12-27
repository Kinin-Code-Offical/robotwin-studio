using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[tolerans-zinciri] The chain of dimensions between two faces of an assembly, found through its mates.</summary>
    public class ToleranceLoopTests
    {
        private static MateFeature Face(WorldObject o, double z, bool up = true) => MateFeature.In(o.Id, MateFeatureKind.Plane, new Vec3(0, 0, z), up ? Vec3.UnitZ : -Vec3.UnitZ);

        /// <summary>A plate 10 thick, a block of 30 on it, a lid of 5 two over the block; a post of 60 on the plate.</summary>
        private static (WorldDocument W, WorldObject Plate, WorldObject Block, WorldObject Lid, WorldObject Post) Stack()
        {
            var w = new WorldDocument { IsAssembly = true };
            var plate = w.AddBody("box", 0.2, 0.2, 0.01, new WorldPose());
            var block = w.AddBody("box", 0.04, 0.04, 0.03, new WorldPose { Z = 0.01 });
            var lid = w.AddBody("box", 0.04, 0.04, 0.005, new WorldPose { Z = 0.042 });
            var post = w.AddBody("box", 0.02, 0.02, 0.06, new WorldPose { X = 0.06, Z = 0.01 });
            plate.IsStatic = true;
            (plate.Name, block.Name, lid.Name, post.Name) = ("Plate", "Block", "Lid", "Post");
            w.Mates = new List<WorldMate>
            {
                new WorldMate { Id = "M1", Kind = MateKind.Mate, A = Face(plate, 0.01), B = Face(block, 0, false) },
                new WorldMate { Id = "M2", Kind = MateKind.Mate, A = Face(block, 0.03), B = Face(lid, 0, false), Value = 0.002 },
                new WorldMate { Id = "M3", Kind = MateKind.Mate, A = Face(plate, 0.01), B = Face(post, 0, false) }
            };
            return (w, plate, block, lid, post);
        }

        [Fact]
        public void TheChainIsThePartsAndGapsBetweenTheFacesWithTheirSigns()
        {
            var (w, plate, block, lid, post) = Stack();
            // from the lid's top up to the post's: the post less the block, the two over it and the lid
            var (loop, why) = ToleranceLoop.Between(w, Face(lid, 0.005), Face(post, 0.06));
            Assert.Null(why);
            Assert.Equal(new[] { lid.Id + "|from|M2:-5", "M2:-2", block.Id + "|M2|M1:-30", post.Id + "|M3|to:60" },
                loop!.Links.Select(l => l.Key + ":" + Math.Round(l.Direction * l.Length * 1000, 6).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Equal(0.023, loop.Gap, 12);
            Assert.True(Math.Abs((loop.Way - Vec3.UnitZ).Length) < 1e-12);

            // the same dimensions by hand
            var chain = new ToleranceChain { Own = { ["M2"] = "±0.05", [post.Id + "|M3|to"] = "h9" } };
            var stack = loop.Stack(w, chain);
            Assert.Equal(0.023, stack.Nominal, 12);
            var h9 = IsoFits.Deviations(0.06, "h9");
            double half = (0.0001 * 2 + 0.00005 * 2 + 0.0002 * 2 + (h9.Upper - h9.Lower)) / 2, mean = 0.023 + (h9.Upper + h9.Lower) / 2;   // m at 5 and at 30 mm: 0.1, 0.2
            Assert.Equal(mean - half, stack.WorstCase.Min, 12);
            Assert.Equal(mean + half, stack.WorstCase.Max, 12);
            Assert.Equal(Math.Sqrt(0.0002 * 0.0002 + 0.0001 * 0.0001 + 0.0004 * 0.0004 + Math.Pow(h9.Upper - h9.Lower, 2)) / 6, stack.Sigma, 12);

            // the other way round it is the same chain backwards
            var back = ToleranceLoop.Between(w, Face(post, 0.06), Face(lid, 0.005)).Loop!;
            Assert.Equal(0.023, back.Gap, 12);
            Assert.Equal(4, back.Links.Count);
            // one part's own two faces are one dimension
            Assert.Equal(block.Id + "|from|to", Assert.Single(ToleranceLoop.Between(w, Face(block, 0, false), Face(block, 0.03)).Loop!.Links).Key);
            Assert.Equal(new[] { "Plate", "Block" }, new[] { plate.Name, block.Name });
        }

        /// <summary>A copy of the parts, or what is cut and pasted, has its own chain with the tolerances written for its own parts and mates; a copy of one end alone has none.</summary>
        [Fact]
        public void ACopiedAssemblyHasItsOwnChain()
        {
            var (w, plate, block, lid, post) = Stack();
            var chain = new ToleranceChain { Id = "TZ1", Name = "Gap", From = Face(lid, 0.005), To = Face(post, 0.06), Own = { ["M2"] = "±0.05", [post.Id + "|M3|to"] = "h9" } };
            w.ToleranceChains = new List<ToleranceChain> { chain };
            (double, double) Worst(ToleranceChain c)
            {
                var (loop, why) = ToleranceLoop.Between(w, c.From, c.To);
                Assert.Null(why);
                Assert.All(c.Own.Keys, k => Assert.Contains(k, loop!.Links.Select(l => l.Key)));
                var stack = loop!.Stack(w, c).WorstCase;
                return (Math.Round(stack.Min, 9), Math.Round(stack.Max, 9));
            }

            var was = Worst(chain);
            Assert.Empty(WorldFragment.Take(w, new[] { block.Id, lid.Id }).ToleranceChains);
            var all = new[] { plate.Id, block.Id, lid.Id, post.Id };
            string copy = WorldFragment.Take(w, all).ToJson();
            WorldFragment.FromJson(copy)!.PasteInto(w, new Vec3(1, 0, 0));
            Assert.Equal(new[] { "TZ1", "TZ2" }, w.ToleranceChains.Select(c => c.Id));
            var its = w.ToleranceChains[1];
            Assert.DoesNotContain(its.From.Object, all);
            Assert.Empty(its.Own.Keys.Intersect(chain.Own.Keys));
            Assert.NotEqual("Gap", its.Name);
            Assert.Equal(was, Worst(its));
            Assert.Equal(was, Worst(chain));

            WorldFragment.RemoveFrom(w, all);
            Assert.Same(its, Assert.Single(w.ToleranceChains!));
            WorldFragment.FromJson(copy)!.PasteInto(w, Vec3.Zero);
            Assert.Equal(was, Worst(w.ToleranceChains![1]));
        }

        [Fact]
        public void WhatHasNoChainSaysWhy()
        {
            var (w, _, block, lid, post) = Stack();
            string Why(MateFeature a, MateFeature b)
            {
                var (loop, why) = ToleranceLoop.Between(w, a, b);
                Assert.Null(loop);
                return why!.Value.English;
            }

            Assert.Contains("not parallel", Why(Face(block, 0.03), MateFeature.In(post.Id, MateFeatureKind.Plane, new Vec3(0.01, 0, 0.03), Vec3.UnitX)));
            Assert.Contains("level", Why(Face(block, 0), Face(post, 0)));
            w.Mates!.RemoveAll(m => m.Id == "M3");
            Assert.Contains("no mates hold", Why(Face(lid, 0.005), Face(post, 0.06)));
        }

        /// <summary>A shaft in its hole leaves the gap as much as the hole is wider; a limit distance anywhere between its ends; a middle on a middle is one place.</summary>
        [Fact]
        public void PlayLimitsAndMiddlesAreInTheChain()
        {
            var w = new WorldDocument { IsAssembly = true };
            var plate = w.AddBody("box", 0.2, 0.2, 0.05, new WorldPose());
            var arm = w.AddBody("box", 0.05, 0.02, 0.02, new WorldPose { X = 0.1, Z = 0.02 });
            MateFeature Axis(WorldObject o, double z) => MateFeature.In(o.Id, MateFeatureKind.Axis, new Vec3(0, 0, z), Vec3.UnitY);
            w.Mates = new List<WorldMate> { new WorldMate { Id = "M1", Kind = MateKind.Concentric, A = Axis(plate, 0.03), B = Axis(arm, 0.01) } };
            var loop = ToleranceLoop.Between(w, Face(plate, 0.05), Face(arm, 0.02), f => f.Object == plate.Id ? 0.0041 : 0.004).Loop!;
            Assert.Equal(3, loop.Links.Count);
            Assert.True(loop.Links[1].Play);
            Assert.Equal(0, loop.Links[1].Length, 12);
            Assert.Equal(-0.0001, loop.Links[1].Fixed!.Value.Lower, 12);
            Assert.Equal(0.0001, loop.Links[1].Fixed!.Value.Upper, 12);
            Assert.Equal("uniform", loop.Stack(w, new ToleranceChain()).Dimensions[1].Distribution);

            // 3 … 8 mm over the plate, 5 mm now: the way down and the way up
            arm.Pose.Z = 0.055;
            w.Mates = new List<WorldMate> { new WorldMate { Id = "M1", Kind = MateKind.LimitDistance, A = Face(plate, 0.05), B = Face(arm, 0, false), Value = 0.003, Value2 = 0.008 } };
            foreach (bool turned in new[] { false, true })
            {
                var (a, b) = (Face(plate, 0, false), Face(arm, 0.02));
                loop = (turned ? ToleranceLoop.Between(w, b, a) : ToleranceLoop.Between(w, a, b)).Loop!;
                var stack = loop.Stack(w, new ToleranceChain { Grade = "±0" });
                Assert.Equal(0.075, loop.Gap, 12);
                Assert.Equal(0.073, stack.WorstCase.Min, 12);
                Assert.Equal(0.078, stack.WorstCase.Max, 12);
            }

            // a tab of 20 in the middle of a groove 24 … 36: its middle is the groove's, no dimension between them
            arm.Pose.Z = 0.02;
            w.Mates = new List<WorldMate>
            {
                new WorldMate { Id = "M1", Kind = MateKind.Width, A = Face(plate, 0.024), C = Face(plate, 0.036, false), B = Face(arm, 0, false), D = Face(arm, 0.02) }
            };
            loop = ToleranceLoop.Between(w, Face(plate, 0, false), Face(arm, 0.02)).Loop!;
            Assert.Equal(new[] { 30.0, 10.0 }, loop.Links.Select(l => Math.Round(l.Length * 1000, 6)));
        }

        /// <summary>
        /// Five hundred random stacks, more mates than they need, in any order, tipped any way: the chain adds up to the gap measured,
        /// no part is in it twice, and no other way has fewer dimensions (all of them walked).
        /// </summary>
        [Fact]
        public void RandomStacksAddUpAndNoOtherWayIsShorter()
        {
            var rng = new Random(12);
            int longest = 0;
            for (int run = 0; run < 500; run++)
            {
                var w = new WorldDocument { IsAssembly = true };
                var (roll, pitch, yaw) = (rng.NextDouble() * 360, rng.NextDouble() * 170 - 85, rng.NextDouble() * 360);
                var q = new WorldPose { Roll = roll, Pitch = pitch, Yaw = yaw }.Orientation;
                int parts = 3 + rng.Next(4);
                var made = new List<WorldObject>();
                for (int i = 0; i < parts; i++)
                {
                    var o = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose());
                    var at = q.Rotate(new Vec3(rng.NextDouble(), rng.NextDouble(), Math.Round(rng.NextDouble() * 0.2, 3)));
                    (o.Pose.X, o.Pose.Y, o.Pose.Z, o.Pose.Roll, o.Pose.Pitch, o.Pose.Yaw) = (at.X, at.Y, at.Z, roll, pitch, yaw);
                    made.Add(o);
                }

                double Height(WorldObject o) => q.InverseRotate(o.Pose.Position).Z;
                w.Mates = new List<WorldMate>();
                for (int m = 0; m < parts + 2; m++)
                {
                    var a = made[rng.Next(parts)];
                    var b = made[rng.Next(parts)];
                    if (a == b) continue;
                    double za = Math.Round(rng.NextDouble() * 0.05, 3), apart = rng.Next(3) == 0 ? Math.Round(rng.NextDouble() * 0.01, 3) : 0;
                    w.Mates.Add(new WorldMate { Id = "M" + m, Kind = MateKind.Distance, A = Face(a, za), B = Face(b, Height(a) + za + apart - Height(b), false), Value = apart });
                }

                var (from, to) = (Face(made[0], 0.05), Face(made[1], 0.0125));
                double gap = Math.Abs(Height(made[1]) + 0.0125 - Height(made[0]) - 0.05);
                int fewest = Fewest(w, from, to, Height);
                var (loop, why) = ToleranceLoop.Between(w, from, to);
                if (gap < 1e-7) continue;
                if (fewest == int.MaxValue)
                {
                    Assert.Contains("no mates hold", why!.Value.English);
                    continue;
                }

                Assert.True(loop != null, "run " + run + ": " + why?.English);
                Assert.Equal(gap, loop!.Gap, 9);
                Assert.True(Math.Abs(gap - loop.Links.Sum(l => l.Direction * l.Length)) < 1e-9, "run " + run);
                Assert.True(fewest == loop.Links.Count, "run " + run + ": " + loop.Links.Count + " dimensions, " + fewest + " would do");
                var own = loop.Links.Where(l => l.Part != null).Select(l => l.Part).ToList();
                Assert.Equal(own.Count, own.Distinct().Count());
                Assert.Equal(loop.Links.Count, loop.Links.Select(l => l.Key).Distinct().Count());
                longest = Math.Max(longest, loop.Links.Count);
            }

            Assert.True(longest >= 5, "the longest had " + longest);
        }

        /// <summary>Every way walked part by part: the fewest dimensions between two faces.</summary>
        private static int Fewest(WorldDocument w, MateFeature from, MateFeature to, Func<WorldObject, double> height)
        {
            double Z(MateFeature f) => height(w.Find(f.Object)!) + f.Z;
            int best = int.MaxValue;
            void Walk(string part, double z, int count, HashSet<string> been)
            {
                if (part == to.Object) best = Math.Min(best, count + (Math.Abs(Z(to) - z) < 1e-7 ? 0 : 1));
                foreach (var m in w.Mates!)
                    foreach (var (here, there) in new[] { (m.A, m.B), (m.B, m.A) })
                        if (here.Object == part && !been.Contains(there.Object))
                            Walk(there.Object, Z(there), count + (Math.Abs(Z(here) - z) < 1e-7 ? 0 : 1) + (m.Value > 0 ? 1 : 0), new HashSet<string>(been) { there.Object });
            }

            Walk(from.Object, Z(from), 0, new HashSet<string> { from.Object });
            return best;
        }

        [Theory]
        [InlineData("m", 25, -0.2, 0.2)]
        [InlineData("f", 3, -0.05, 0.05)]
        [InlineData("c", 1500, -3, 3)]
        [InlineData("v", 3.1, -0.5, 0.5)]
        [InlineData("H7", 25, 0, 0.021)]
        [InlineData("±0,1", 25, -0.1, 0.1)]
        [InlineData("0.03", 25, -0.03, 0.03)]
        [InlineData("+0.1/-0.05", 25, -0.05, 0.1)]
        [InlineData("−0,2 / 0", 25, -0.2, 0)]
        public void ATolerancesTextIsRead(string text, double mm, double lower, double upper)
        {
            var (l, u) = ToleranceText.Read(text, mm / 1000);
            Assert.Equal(lower / 1000, l, 9);
            Assert.Equal(upper / 1000, u, 9);
        }

        [Theory]
        [InlineData("v", 2)]
        [InlineData("m", 5000)]
        [InlineData("f", 3000)]
        [InlineData("-0.1", 25)]
        [InlineData("H77", 25)]
        [InlineData("", 25)]
        [InlineData("x", 25)]
        [InlineData("1/2/3", 25)]
        public void OneThatCannotBeReadIsRefused(string text, double mm) => Assert.ThrowsAny<ArgumentException>(() => ToleranceText.Read(text, mm / 1000));

        /// <summary>A chain is saved with its assembly, goes with its parts under new names, and is gone with a part it ends on.</summary>
        [Fact]
        public void AChainIsKeptWithTheAssembly()
        {
            var (w, _, block, lid, post) = Stack();
            w.ToleranceChains = new List<ToleranceChain>
            {
                new ToleranceChain { Id = "T1", Name = "Air", From = Face(lid, 0.005), To = Face(post, 0.06), Grade = "f", Least = 0.02, TemperatureC = 60, Own = { [block.Id + "|M2|M1"] = "h9", ["M2"] = "±0.05" } }
            };
            var back = w.Clone();
            var c = Assert.Single(back.ToleranceChains!);
            Assert.Equal(("T1", "Air", "f", 0.02, (double?)null, 60.0), (c.Id, c.Name, c.Grade, c.Least!.Value, c.Most, c.TemperatureC!.Value));
            Assert.Equal("h9", c.Own[block.Id + "|M2|M1"]);
            WorldBelongings.Renumber(back, new Dictionary<string, string> { [lid.Id] = "X1", [block.Id] = "X2" });
            Assert.Equal("X1", c.From.Object);
            Assert.Equal(new[] { "M2", "X2|M2|M1" }, c.Own.Keys.OrderBy(k => k, StringComparer.Ordinal));
            w.Remove(block);
            Assert.NotNull(w.ToleranceChains);
            w.Remove(post);
            Assert.Null(w.ToleranceChains);
        }

        /// <summary>The share outside two limits, and what each dimension brings: by hand, and by drawing.</summary>
        [Fact]
        public void TheShareOutsideIsWhatDrawingGives()
        {
            var stack = new ToleranceStack();
            stack.Dimensions.Add(new StackDimension { Nominal = 0.03, Lower = -0.0003, Upper = 0.0003 });
            stack.Dimensions.Add(new StackDimension { Nominal = 0.029, Lower = -0.0001, Upper = 0.0002, Direction = -1 });
            double sigma = Math.Sqrt(1e-8 + 0.25e-8), mean = 0.001 - 0.00005;
            Assert.Equal(1 / 1.25, stack.ShareOf(stack.Dimensions[0]), 9);
            Assert.Equal(1, stack.Dimensions.Sum(stack.ShareOf), 9);
            Assert.Equal(0.317310507863, stack.ShareOutside(mean - sigma, mean + sigma), 6);
            Assert.Equal(0.5, stack.ShareOutside(null, mean), 6);
            Assert.Equal(0, stack.ShareOutside(null, null));
            var drawn = stack.Sample(200000, 3);
            foreach (var (least, most) in new (double?, double?)[] { (0.0008, 0.0012), (null, 0.001), (0.0007, null) })
                Assert.Equal(drawn.Count(g => g < least || g > most) / 200000.0, stack.ShareOutside(least, most), 2);
        }

        /// <summary>A hole's wall and a shaft's are found about their axis, the one nearest the place where there are several.</summary>
        [Fact]
        public void TheRadiusAboutAnAxisIsTheWallsThere()
        {
            var plate = Csg.Difference(PrimitiveBuilder.Box(40, 40, 20), PrimitiveBuilder.Cylinder(4, 40, 48));
            var stepped = Csg.Union(PrimitiveBuilder.Cylinder(3, 40, 48), PrimitiveBuilder.Cylinder(6, 10, 48)).ToMeshModel();
            Assert.Equal(0.004, SurfaceMap.Of(plate.ToMeshModel()).RadiusAbout(Vec3.Zero, Vec3.UnitZ)!.Value, 5);
            Assert.Null(SurfaceMap.Of(plate.ToMeshModel()).RadiusAbout(new Vec3(0.01, 0, 0), Vec3.UnitZ));
            Assert.Null(SurfaceMap.Of(plate.ToMeshModel()).RadiusAbout(Vec3.Zero, Vec3.UnitX));
            Assert.Equal(0.006, SurfaceMap.Of(stepped).RadiusAbout(Vec3.Zero, Vec3.UnitZ)!.Value, 5);
            Assert.Equal(0.003, SurfaceMap.Of(stepped).RadiusAbout(new Vec3(0, 0, 0.0125), Vec3.UnitZ)!.Value, 5);
        }

        /// <summary>Through the API: two faces give the chain, its dimensions as given by hand reckon the same, and a kept one is changed, read and taken off.</summary>
        [Fact]
        public void TheApiFindsAndKeepsTheChain()
        {
            using var s = new ApiSession();
            JsonObject Said(string method, string p) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p.Replace('\'', '"') + "}")!)!.AsObject();
            JsonNode Ok(string method, string p)
            {
                var r = Said(method, p);
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            JsonNode Edit(string op) => Ok("world.edit", "{'ops':[" + op + "]}");
            Ok("world.load", "{'example':'empty','seed':1}");
            Edit("{'op':'add_body','shape':'box','name':'Base','size':[0.2,0.1,0.02],'fixed':true},{'op':'add_body','shape':'box','name':'Post','size':[0.04,0.04,0.06],'position':[0,0,0.02]}," +
                "{'op':'mate','a':{'object':'Base','face':'+z'},'b':{'object':'Post','face':'-z'},'value':0.0005}");
            const string Ends = "'from':{'object':'Base','face':'-z'},'to':{'object':'Post','face':'+z'}";
            var found = Ok("assembly.tolerance", "{" + Ends + ",'own':{'MT1':'±0.05'},'least_mm':80.4,'most_mm':80.9,'runs':2000}");
            Assert.Equal(80.5, (double)found["nominal_mm"]!, 9);
            Assert.Equal(new[] { "Base part m 20", "MT1 distance ±0.05 0.5", "Post part m 60" },
                ((JsonArray)found["dims"]!).Select(d => d!["name"] + " " + d["kind"] + " " + d["tolerance"] + " " + ((double)d["nominal_mm"]!).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)));
            var rows = string.Join(",", ((JsonArray)found["dims"]!).Select(d => "{'nominal_mm':" + d!["nominal_mm"]!.ToJsonString() + ",'lower_mm':" + d["lower_mm"]!.ToJsonString() + ",'upper_mm':" + d["upper_mm"]!.ToJsonString() + ",'direction':" + d["direction"] + "}"));
            var byHand = Ok("assembly.tolerance", "{'dims':[" + rows + "],'runs':2000}");
            foreach (string part in new[] { "worst", "rss", "monte_carlo", "mean_mm" }) Assert.Equal(byHand[part]!.ToJsonString(), found[part]!.ToJsonString());
            Assert.Equal(new[] { 80.5 - 0.55, 80.5 + 0.55 }, new[] { (double)found["worst"]!["min_mm"]!, (double)found["worst"]!["max_mm"]! }.Select(v => Math.Round(v, 9)));
            Assert.InRange((double)found["outside"]!, 0.1, 0.4);

            Assert.Equal("TZ1", (string)Edit("{'op':'tolerance','name':'Height'," + Ends + ",'grade':'f','own':{'MT1':'±0.05'},'least_mm':80}")["ids"]![0]!);
            Edit("{'op':'tolerance','chain':'Height','most_mm':81,'own':{'MT1':''}}");
            var kept = Assert.Single((JsonArray)Ok("world.describe", "{}")["tolerance_chains"]!)!;
            Assert.Equal(("TZ1", "Height", "f", 80.0, 81.0, true), ((string)kept["id"]!, (string)kept["name"]!, (string)kept["grade"]!, (double)kept["least_mm"]!, (double)kept["most_mm"]!, kept["own"] == null));
            Assert.Equal(0.3, (double)Ok("assembly.tolerance", "{'chain':'TZ1'}")["worst"]!["max_mm"]! - 80.5, 9);   // f: 0.1, 0.05, 0.15

            foreach (var (method, p, what) in new[]
            {
                ("assembly.tolerance", "{" + Ends + ",'own':{'MT7':'±0.05'}}", "MT7"),
                ("assembly.tolerance", "{" + Ends + ",'own':{'MT1':'loose'}}", "own.MT1"),
                ("assembly.tolerance", "{" + Ends + ",'grade':'z'}", "grade"),
                ("assembly.tolerance", "{" + Ends + ",'dims':[]}", "one or the other"),
                ("assembly.tolerance", "{'from':{'object':'Base','face':'-z'}}", "'to'"),
                ("assembly.tolerance", "{'from':{'object':'Base','face':'-z'},'to':{'object':'Post','face':'+x'}}", "not parallel"),
                ("assembly.tolerance", "{'dims':[{'nominal_mm':10,'lower_mm':0,'upper_mm':1}],'grade':'m'}", "a chain's"),
                ("assembly.tolerance", "{" + Ends + ",'least_mm':81,'most_mm':80}", "under the least"),
                ("assembly.tolerance", "{'chain':'TZ9'}", "TZ9"),
                ("world.edit", "{'ops':[{'op':'tolerance','remove':true}]}", "chain")
            })
                Assert.Contains(what, (string)Said(method, p)["error"]!["message"]!);
            Edit("{'op':'tolerance','chain':'TZ1','remove':true}");
            Assert.Null(Ok("world.describe", "{}")["tolerance_chains"]);
        }

        /// <summary>Warmer, each part grows by what it is made of: aluminium in steel closes the gap by their difference.</summary>
        [Fact]
        public void TheChainIsWrittenOutAsATableAndAPage()
        {
            var (w, _, _, lid, post) = Stack();
            lid.Name = "Lid, upper";
            var chain = new ToleranceChain { Name = "Gap", Least = 0.0225, Most = 0.0235, Own = { ["M2"] = "+0.1/-0.05" } };
            var loop = ToleranceLoop.Between(w, Face(lid, 0.005), Face(post, 0.06)).Loop!;
            var stack = loop.Stack(w, chain);
            string[] lines = ToleranceReport.Csv(w, chain, loop, stack, t => t).Replace("\r", string.Empty).Split('\n');
            Assert.Equal("Ölçü,Anma (mm),Tolerans,Sapma (mm),Pay (%)", lines[0]);
            Assert.Equal("\"Lid, upper\",−5,m,±0.1," + (stack.ShareOf(stack.Dimensions[0]) * 100).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), lines[1]);
            Assert.StartsWith("\"Bağ aralığı: Block ↔ Lid, upper\",−2,+0.1/-0.05,+0.1 / −0.05,", lines[2]);
            Assert.Contains("En kötü,22.3 … 23.65 mm", lines);
            Assert.Contains("Alt sınır,22.5 mm", lines);
            Assert.Contains(lines, l => l.StartsWith("Sınır dışı,", StringComparison.Ordinal));
            byte[] pdf = ToleranceReport.Pdf(w, chain, loop, stack, t => t, TextCulture.Turkish);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
            Assert.Equal("0 %", ToleranceReport.Percent(0, TextCulture.Turkish));
            Assert.Equal("< 0,001 %", ToleranceReport.Percent(2e-9, TextCulture.Turkish));
            Assert.Equal("0,011 %", ToleranceReport.Percent(1.08e-4, TextCulture.Turkish));
            if (Environment.GetEnvironmentVariable("ROBOTWIN_WRITE_PDF") is { Length: > 0 } at) System.IO.File.WriteAllBytes(at, pdf);
        }

        [Fact]
        public void PartsGrowByTheirMaterials()
        {
            var (w, _, block, _, post) = Stack();
            (block.Material, post.Material) = ("Alüminyum 6061", "Çelik");
            var loop = ToleranceLoop.Between(w, Face(block, 0.03), Face(post, 0.06)).Loop!;
            double cold = loop.Stack(w, new ToleranceChain()).Nominal, warm = loop.Stack(w, new ToleranceChain { TemperatureC = 120 }).Nominal;
            double ab = StructuralMaterial.For(block.Material).Alpha, ap = StructuralMaterial.For(post.Material).Alpha;
            Assert.True(ab > ap * 1.5);
            Assert.Equal(0.03, cold, 12);
            Assert.Equal((0.06 * ap - 0.03 * ab) * 100, warm - cold, 12);
        }
    }
}
