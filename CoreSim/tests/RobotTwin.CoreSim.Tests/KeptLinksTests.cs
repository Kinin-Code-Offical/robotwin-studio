using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[b51-kopan-baglar] What is kept by a part's name or number stays with that part when it is renamed, copied or deleted.</summary>
    public class KeptLinksTests
    {
        private static Schematic Resistors(params string[] names)
        {
            var s = new Schematic();
            for (int i = 0; i < names.Length; i++) s.Parts.Add(new SchematicPart { RefDes = names[i], PartId = "resistor", Position = new GridPoint(10 + 20 * i, 10) });
            return s;
        }

        private static ErcResult Run(Schematic s) => ErcPolicy.Apply(s, ElectricalRulesChecker.Check(s, PartLibrary.Default));

        [Theory]
        [InlineData("R7")]
        [InlineData("RPULL3")]
        [InlineData("DIRENC_1")]
        public void AnAcceptedWarningGoesWithARenamedPart(string now)
        {
            var s = Resistors("R1", "R2");
            foreach (var v in ElectricalRulesChecker.Check(s, PartLibrary.Default).Where(v => v.RefDes == "R1").ToList()) ErcPolicy.Exclude(s, v, "bilerek");
            var before = Run(s);
            Assert.NotEmpty(before.Excluded);
            int shown = before.Shown.Count;

            s = Schematic.FromJson(s.ToJson());
            s.Parts[0].RefDes = now;
            var r = Run(s);
            Assert.Equal(before.Excluded.Count, r.Excluded.Count);
            Assert.All(r.Excluded, x => Assert.Equal(now, x.Violation.RefDes));
            Assert.Equal(shown, r.Shown.Count);
            Assert.DoesNotContain(s.ErcExclusions, e => NamesR1(e.Message) || e.RefDes == "R1");

            static bool NamesR1(string text) => text.Split(' ', '.', ':', ',').Contains("R1");
        }

        [Fact]
        public void TwoPartsThatSwapNamesKeepTheirOwnAcceptedWarnings()
        {
            var s = Resistors("R1", "R2");
            foreach (var v in ElectricalRulesChecker.Check(s, PartLibrary.Default).Where(v => v.RefDes == "R1").ToList()) ErcPolicy.Exclude(s, v);
            (s.Parts[0].RefDes, s.Parts[1].RefDes) = ("R2", "R1");
            var r = Run(s);
            Assert.NotEmpty(r.Excluded);
            Assert.All(r.Excluded, x => Assert.Equal("R2", x.Violation.RefDes));
            Assert.Contains(r.Shown, v => v.RefDes == "R1");
        }

        [Fact]
        public void ANewPartDoesNotTakeOverADeletedOnesAcceptedWarnings()
        {
            var s = Resistors("R1");
            foreach (var v in ElectricalRulesChecker.Check(s, PartLibrary.Default).ToList()) ErcPolicy.Exclude(s, v);
            Assert.Empty(Run(s).Shown);
            var gone = s.Parts[0];
            s.Parts.Clear();
            s.Parts.Add(new SchematicPart { RefDes = "R1", PartId = "resistor", Position = new GridPoint(10, 10) });
            Assert.NotEmpty(Run(s).Shown);
            s.Parts[0] = gone;   // the deletion undone
            Assert.Empty(Run(s).Shown);
        }

        /// <summary>A file saved before parts were named by identity: its accepted warnings hold, and follow from then on.</summary>
        [Fact]
        public void AnAcceptedWarningFromAnOlderFileFollowsToo()
        {
            var s = Resistors("R1");
            foreach (var v in ElectricalRulesChecker.Check(s, PartLibrary.Default).ToList()) ErcPolicy.Exclude(s, v);
            foreach (var e in s.ErcExclusions) e.Parts = null;
            Assert.Empty(Run(s).Shown);
            s.Parts[0].RefDes = "R12";
            Assert.Empty(Run(s).Shown);
        }

        [Fact]
        public void ARenamedParameterIsRenamedInEveryFormula()
        {
            var doc = new ModelDocument
            {
                Parameters = new List<ModelParameter>
                {
                    new ModelParameter { Name = "en", Expression = "40" }, new ModelParameter { Name = "en2", Expression = "en*2" },
                    new ModelParameter { Name = "boy", Expression = "max(en, en2) + 1e1 - en/en" }
                }
            };
            var box = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            string size = box.Primitive!.Values.Keys.First();
            box.Primitive.Expressions = new Dictionary<string, string> { [size] = "en + en2" };
            Assert.Empty(ModelParameters.Apply(doc));
            double was = box.Primitive.Get(size), length = doc.Parameters[2].Value;

            Assert.NotNull(ModelParameters.Rename(doc, doc.Parameters[0], "en2"));   // taken
            Assert.NotNull(ModelParameters.Rename(doc, doc.Parameters[0], "2en"));   // not a name
            Assert.Null(ModelParameters.Rename(doc, doc.Parameters[0], "genişlik"));
            Assert.Empty(ModelParameters.Apply(doc));
            Assert.Equal("genişlik*2", doc.Parameters[1].Expression);
            Assert.Equal("max(genişlik, en2) + 1e1 - genişlik/genişlik", doc.Parameters[2].Expression);
            Assert.Equal("genişlik + en2", box.Primitive.Expressions[size]);
            Assert.Equal(length, doc.Parameters[2].Value);
            Assert.Equal(was, box.Primitive.Get(size));
            doc.Parameters[0].Expression = "50";
            Assert.Empty(ModelParameters.Apply(doc));
            Assert.Equal(150, box.Primitive.Get(size), 9);
        }

        [Fact]
        public void TheApiRenamesAParameterWithItsFormulas()
        {
            using var s = new ApiSession();
            s.Call("model.new", null);
            s.Call("model.constrain", JsonNode.Parse(@"{""parameters"":{""en"":40,""boy"":""en*2""}}")!.AsObject());
            var r = s.Call("model.constrain", JsonNode.Parse(@"{""rename"":{""en"":""genislik""}}")!.AsObject())!;
            Assert.Equal("genislik*2", (string)r["parameters"]!.AsArray().First(p => (string)p!["name"]! == "boy")!["expression"]!);
            Assert.ThrowsAny<Exception>(() => s.Call("model.constrain", JsonNode.Parse(@"{""rename"":{""en"":""x""}}")!.AsObject()));
            Assert.ThrowsAny<Exception>(() => s.Call("model.constrain", JsonNode.Parse(@"{""rename"":{""boy"":""genislik""}}")!.AsObject()));
        }

        [Fact]
        public void ADeletedPartsStudyAndNumberGoWithIt()
        {
            var doc = new ModelDocument();
            var kept = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            var gone = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
            doc.Studies = new List<PartStudy> { new PartStudy { ObjectId = kept.Id }, new PartStudy { ObjectId = gone.Id } };
            doc.Remove(gone);
            Assert.Equal(kept.Id, Assert.Single(doc.Studies!).ObjectId);

            doc = ModelDocument.FromJson(doc.ToJson());
            var next = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            Assert.NotEqual(gone.Id, next.Id);
            Assert.NotEqual(ModelLinks.KeyOf(doc, gone), ModelLinks.KeyOf(doc, next));   // a world's link to the deleted part does not take the new one
        }

        /// <summary>A study a file of before still has for a part that is gone.</summary>
        [Fact]
        public void ANewPartDoesNotTakeAnOlderFilesLeftOverStudy()
        {
            var doc = new ModelDocument();
            ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            doc.Studies = new List<PartStudy> { new PartStudy { ObjectId = "M2" } };
            Assert.Equal("M3", ModelOps.AddPrimitive(doc, PrimitiveKind.Box).Id);
        }

        /// <summary>A turned, scaled plate with a turned wedge on it and a ball on the wedge, and a box of nobody's.</summary>
        private static (ModelDocument Doc, ModelObject Root) Group()
        {
            var doc = new ModelDocument();
            var plate = ModelOps.AddPrimitive(doc, PrimitiveKind.Box, 30, 10);
            plate.Transform.Rotation = new Vec3(0, 0, 25);
            var wedge = ModelOps.AddPrimitive(doc, PrimitiveKind.Wedge);
            wedge.ParentId = plate.Id;
            wedge.Transform.Position = new Vec3(25, 5, 20);
            wedge.Transform.Rotation = new Vec3(10, 0, 40);
            var ball = ModelOps.AddPrimitive(doc, PrimitiveKind.Sphere);
            ball.ParentId = wedge.Id;
            ball.Transform.Position = new Vec3(0, 15, 12);
            ModelOps.AddPrimitive(doc, PrimitiveKind.Box, -80, 0);
            return (doc, plate);
        }

        private static List<Vec3> Corners(ModelDocument doc, ModelObject root)
        {
            var b = ModelOps.WorldBounds(doc, doc.WithDescendants(new[] { root }));
            var parts = doc.WithDescendants(new[] { root }).Select(o => ModelOps.WorldBounds(doc, new[] { o })).SelectMany(x => new[] { x.Min, x.Max });
            return new[] { b.Min, b.Max }.Concat(parts).ToList();
        }

        private static void Same(IReadOnlyList<Vec3> a, IReadOnlyList<Vec3> b)
        {
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++) Assert.True((a[i] - b[i]).Length < 1e-6, $"{i}: {a[i]} / {b[i]}");
        }

        [Fact]
        public void ACopysChildrenGoWithTheCopy()
        {
            var (doc, root) = Group();
            var was = Corners(doc, root);
            var copies = ModelOps.Duplicate(doc, new[] { root });
            Assert.Equal(3, copies.Count);
            Assert.Same(copies[0], Assert.Single(ModelOps.TopOf(copies)));
            Assert.Empty(copies.Select(c => c.Id).Intersect(doc.WithDescendants(new[] { root }).Select(o => o.Id)));
            Same(was, Corners(doc, copies[0]));

            copies[0].Transform.Position += new Vec3(100, 0, 0);
            Same(was, Corners(doc, root));
            Same(was.Select(p => p + new Vec3(100, 0, 0)).ToList(), Corners(doc, copies[0]));

            // picked with its child: still one copy of each, the child's on its parent's
            Assert.Equal(3, ModelOps.Duplicate(doc, new[] { doc.Children(root.Id).First(), root }).Count);
        }

        [Fact]
        public void APatternTakesTheChildren()
        {
            var (doc, root) = Group();
            var was = Corners(doc, root);
            var row = ModelOps.ArrayLinear(doc, new[] { root }, 4, new Vec3(0, 60, 5));
            Assert.Equal(9, row.Count);
            var top = ModelOps.TopOf(row);
            Assert.Equal(3, top.Count);
            for (int i = 0; i < 3; i++) Same(was.Select(p => p + new Vec3(0, 60, 5) * (i + 1)).ToList(), Corners(doc, top[i]));

            var half = ModelOps.ArrayCircular(doc, new[] { root }, 2, 360, Axis.Z, new Vec3(5, -7, 0));
            var turned = Corners(doc, Assert.Single(ModelOps.TopOf(half)));
            for (int i = 0; i < was.Count; i += 2)   // half a turn: the box's corners change places in the plane
            {
                Assert.True((turned[i] - new Vec3(10 - was[i + 1].X, -14 - was[i + 1].Y, was[i].Z)).Length < 1e-6);
                Assert.True((turned[i + 1] - new Vec3(10 - was[i].X, -14 - was[i].Y, was[i + 1].Z)).Length < 1e-6);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMirroredGroupIsMirroredPartByPart(bool inPlace)
        {
            var (doc, root) = Group();
            var was = Corners(doc, root);
            var volumes = doc.WithDescendants(new[] { root }).Select(o => doc.WorldMesh(o).Volume()).ToList();
            var center = new Vec3(12, 0, 0);
            if (inPlace) ModelOps.MirrorInPlace(doc, new[] { root }, Axis.X, center);
            else root = ModelOps.MirrorCopy(doc, new[] { root }, Axis.X, center)[0];
            var now = Corners(doc, root);
            for (int i = 0; i < was.Count; i += 2)
            {
                Assert.True((now[i] - new Vec3(24 - was[i + 1].X, was[i].Y, was[i].Z)).Length < 1e-6, $"{i}: {was[i]} → {now[i]}");
                Assert.True((now[i + 1] - new Vec3(24 - was[i].X, was[i + 1].Y, was[i + 1].Z)).Length < 1e-6, $"{i}: {was[i + 1]} → {now[i + 1]}");
            }

            var mirrored = doc.WithDescendants(new[] { root }).Select(o => doc.WorldMesh(o).Volume()).ToList();
            for (int i = 0; i < volumes.Count; i++) Assert.Equal(volumes[i], mirrored[i], 3);
        }
    }
}
