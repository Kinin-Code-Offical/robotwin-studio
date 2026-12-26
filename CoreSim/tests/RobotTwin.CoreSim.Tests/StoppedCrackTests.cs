using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yarim-catlak] Cracks that stop inside a part: Mechanics/EdgeCrack.cs, Sandbox/WorldPhysics.HalfCracks.cs.</summary>
    public class StoppedCrackTests
    {
        private readonly ITestOutputHelper _out;

        public StoppedCrackTests(ITestOutputHelper output) => _out = output;

        /// <summary>The shape factors against the polynomials the same handbook gives for shallower cracks (within 3 % of each other below 0.6).</summary>
        [Fact]
        public void TheShapeFactorsAreTheHandbooks()
        {
            for (double s = 0.05; s <= 0.6; s += 0.05)
            {
                double bent = 1.122 + s * (-1.40 + s * (7.33 + s * (-13.08 + s * 14.0))), pulled = 1.122 + s * (-0.231 + s * (10.55 + s * (-21.72 + s * 30.39)));
                _out.WriteLine($"{s:0.00}: bent {EdgeCrack.Bent(s):0.000} ({bent:0.000}), pulled {EdgeCrack.Pulled(s):0.000} ({pulled:0.000})");
                Assert.InRange(EdgeCrack.Bent(s) / bent, 0.97, 1.03);
                Assert.InRange(EdgeCrack.Pulled(s) / pulled, 0.97, 1.03);
            }
        }

        /// <summary>
        /// A blow's crack stops where the books say: never past what the blow brings, farther for one that brings more, and there the energy left loads the
        /// part, softer for the crack, just under what would drive it on. In a small section by the strength of what is left, in a large one by the energy set free.
        /// </summary>
        [Theory]
        [InlineData(0.01, 27.5e6)]
        [InlineData(0.2, 27.5e6)]
        [InlineData(1.0, 27.5e6)]
        public void ACrackStopsWhereTheEnergyLeftNoLongerDrivesIt(double h, double strength)
        {
            double area = 0.01 * h, stiffness = 3.5e9, parts = 1000, work = parts * area, last = 0;
            for (double share = 0.05; share < 1; share += 0.05)
            {
                double stress = strength * Math.Sqrt(share / 0.05) * 1.01, s = EdgeCrack.Stops(0, h, area, stress, 0, 0, stiffness, parts, strength, strength, share * work);
                double Drives(double at)
                {
                    double held = 0;
                    for (int i = 0; i < 20000; i++) held += area * at / 20000 * EdgeCrack.Release((i + 0.5) / 20000 * at, h, stress, 0, 0, stiffness);
                    return Math.Sqrt(Math.Max(0, share * work - work * at) / (share * work + held)) * EdgeCrack.Used(at, h, stress, 0, 0, stiffness, parts, strength, strength);
                }

                _out.WriteLine($"{h * 1000:0} mm, {share:0.00} of the energy, {stress / 1e6:0} MPa: {s:0.000} of the depth, there {(s < 1 ? Drives(s) : 0):0.00} of what drives it, a little on {(s < 1 ? Drives(s + 1.0 / 512) : 0):0.00}");
                Assert.InRange(s, last - 1e-9, share);
                if (s > 0) Assert.True(Drives(s) > 0.99);
                Assert.True(Drives(s + 1.0 / 512) < 1.01);
                last = s;
            }

            Assert.True(last > 0.5);
        }

        /// <summary>A section with a crack bears, bent open, what the fracture mechanics handbook says, or what is left of it does, whichever is less; bent shut, what a whole one does.</summary>
        [Theory]
        [InlineData(0.01, 0.3)]
        [InlineData(0.05, 0.3)]
        [InlineData(0.2, 0.5)]
        public void ACrackedSectionBearsWhatTheHandbookSays(double h, double share)
        {
            double b = 0.02, k = 1.0e6, e = 3.2e9, strength = 70e6;
            var at = SolidSections.At(MeshModel.CreateBox(new Vec3(10 * h, b, h)), Vec3.UnitX, 0, 1200)!;
            var m = new PartingStrength(strength, 0.02, e, k, null);
            var side = at.Opens(Vec3.Zero, new Vec3(0, 1, 0))!.Value;
            at.Cracks = new[] { new SectionCrack(side, at.DepthAlong(side), share, k * k / e, e, strength, strength, false) };
            double byCrack = k * b * h * h / (6 * EdgeCrack.Bent(share) * Math.Sqrt(Math.PI * share * h)), byRest = strength * b * h * h * (1 - share) * (1 - share) / 6, whole = strength * b * h * h / 6;
            double open = 1 / at.Of(Vec3.Zero, new Vec3(0, 1, 0), m).Used, shut = 1 / at.Of(Vec3.Zero, new Vec3(0, -1, 0), m).Used;
            _out.WriteLine($"{h * 1000:0} mm cracked {share:0.0} deep: opens at {open:0.000} N·m (by the crack {byCrack:0.000}, by what is left {byRest:0.000}), shut {shut:0.000} ({whole:0.000})");
            if (h == 0.05) ValidationRecord.Row("fracture.cracked-section", Math.Min(byCrack, byRest), open, "N·m", 2, 1);
            Assert.InRange(open / Math.Min(byCrack, byRest), 0.999, 1.001);
            Assert.InRange(shut / whole, 0.99, 1.01);
        }

        private static WorldDocument Space()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            return w;
        }

        private static WorldPhysics Build(WorldDocument w)
        {
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        /// <summary>A bar clamped at its left end, struck at its right one by a falling steel block again and again.</summary>
        private (WorldPhysics Run, int Blows, List<double> Shares) Struck(string material, string grain, Vec3 size, double speed, int most, double heavy = 0.2, int turnAt = int.MaxValue)
        {
            var w = Space();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 1 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", size.X, size.Y, size.Z, new WorldPose { X = size.X / 2, Z = 1 - size.Z / 2 }, material);   // (a box stands on its own origin)
            if (grain.Length > 0) bar.Parameters[WorldPhysics.GrainKey] = grain;
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            var hammer = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = size.X - 0.005, Z = 1 + size.Z / 2 + 0.001 }, "ÇELİK");
            hammer.MassKg = heavy;
            var p = Build(w);
            var falls = p.Scene.Bodies.Single(b => ReferenceEquals(b.Tag, hammer));
            var shares = new List<double>();
            int blows = 0;
            for (; blows < most && p.Breaks.Count + p.Bends.Count == 0; blows++)
            {
                double way = blows >= turnAt ? 1 : -1;
                (falls.Position, falls.Orientation, falls.Velocity, falls.AngularVelocity) = (new Vec3(size.X - 0.005, 0, 1 - way * (size.Z / 2 + 0.0055)), Quat.Identity, new Vec3(0, 0, way * speed), Vec3.Zero);
                double until = p.Scene.Time + 0.03;
                while (p.Scene.Time < until && p.Breaks.Count == 0) p.Advance(p.Step, null);
                shares.Add(p.StoppedCracks.Count == 0 ? 0 : p.StoppedCracks.Max(c => c.Share));
            }

            return (p, blows, shares);
        }

        /// <summary>
        /// A blow too weak to part the bar leaves a crack, the next goes on from there, and the one that parts it comes no sooner than all of them together
        /// have brought what parting takes.
        /// </summary>
        [Theory]
        [InlineData("BETON", "")]
        [InlineData("MDF", "x")]
        [InlineData("PLA", "x")]
        public void BlowsThatDoNotPartItAddUp(string material, string grain)
        {
            var size = new Vec3(0.05, 0.012, 0.01);
            double one = 0.05;
            while (Struck(material, grain, size, one, 1).Run.Breaks.Count == 0) one *= 1.03;
            double work = Struck(material, grain, size, one, 1).Run.Breaks[0].Energy;
            int most = 0;
            foreach (double part in new[] { 0.95, 0.85, 0.75, 0.65, 0.5 })
            {
                var (p, blows, shares) = Struck(material, grain, size, part * one, 12);
                double brought = 0.5 * 0.2 * part * part * one * one * blows;
                _out.WriteLine($"{material} parts at {one:0.00} m/s ({work * 1000:0.0} mJ); at {part:0.00} of it after {blows} blows, {brought * 1000:0.0} mJ in all ({p.Breaks.Count} breaks): {string.Join(" ", shares.Select(s => s.ToString("0.00")))}");
                if (shares[0] == 0) continue;   // too weak to open it at all
                for (int i = 1; i < shares.Count - 1; i++) Assert.True(shares[i] > shares[i - 1]);
                for (int i = 0; i < shares.Count - 1; i++) Assert.True(shares[i] * work <= brought / blows * (i + 1) * 1.001);
                Assert.Single(p.Breaks);
                Assert.True(brought > 0.97 * work, $"{brought} J parted it, {work} is what that takes");
                most = Math.Max(most, blows);
            }

            Assert.True(most >= (material == "PLA" ? 2 : 4));
        }

        /// <summary>Struck from below, a bar cracked from above is as whole as it was: it cracks from that side too, by as much, and a blow from above goes on where the first stopped.</summary>
        [Fact]
        public void ABlowTheOtherWayPressesTheCrackShut()
        {
            var size = new Vec3(0.05, 0.012, 0.01);
            var (above, _, first) = Struck("BETON", "", size, 0.2, 1);
            var (both, _, _) = Struck("BETON", "", size, 0.2, 2, turnAt: 1);
            foreach (var c in both.StoppedCracks) _out.WriteLine($"{c.Share:0.000} from ({c.Side.X:0.0}, {c.Side.Y:0.0}, {c.Side.Z:0.0}), holds {c.Holds:0.00}, {c.Lines.Count} lines");
            Assert.Empty(both.Breaks);
            Assert.Equal(2, both.StoppedCracks.Count);
            Assert.Equal(above.StoppedCracks[0].Share, both.StoppedCracks[0].Share);
            Assert.InRange(both.StoppedCracks[1].Share / first[0], 0.9, 1.1);
            Assert.True(both.StoppedCracks[0].Side.Z > 0.9 && both.StoppedCracks[1].Side.Z < -0.9);

            // each shows on its own face and on the two sides, as far as it has gone
            foreach (var c in both.StoppedCracks)
            {
                Assert.InRange(c.Lines.Sum(l => (l.To - l.From).Length), 0.012 + 2 * c.Share * 0.01 - 1e-6, 0.012 + 2 * c.Share * 0.01 + 1e-6);
                Assert.All(c.Lines, l => Assert.True(l.Out.Dot((l.From + l.To) / 2 - c.Mouth + c.Side * 0.005) > 0));
            }
        }

        /// <summary>A cracked bar that breaks elsewhere under a load that stays: the piece the crack is in keeps it, where it was, and the crack goes on parting that piece at less.</summary>
        [Fact]
        public void APieceKeepsTheCrackThatIsInIt()
        {
            var w = Space();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 1 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", 0.08, 0.012, 0.01, new WorldPose { X = 0.04, Z = 0.995 }, "BETON");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            var hammer = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = 0.075, Z = 1.006 }, "ÇELİK");
            hammer.MassKg = 0.2;

            // up at the middle and down at the end: at the clamp the crack is pressed shut, in the middle the top is pulled
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = 80, Start = 0.1, Duration = 2, Rise = 2, At = new[] { 0.0, 0, 0.005 } },
                new TimedLoad { Id = "L2", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -40, Start = 0.1, Duration = 2, Rise = 2, At = new[] { 0.035, 0, 0.005 } },
            };
            var p = Build(w);
            p.Scene.Bodies.Single(b => ReferenceEquals(b.Tag, hammer)).Velocity = new Vec3(0, 0, -0.27);
            while (p.Scene.Time < 0.09) p.Advance(p.Step, null);
            var crack = Assert.Single(p.StoppedCracks);
            var mouth = crack.In.Position + crack.In.Orientation.Rotate(crack.Mouth);
            double share = crack.Share, holds = crack.Holds;
            while (p.Breaks.Count == 0 && p.Scene.Time < 2) p.Advance(p.Step, null);
            var broke = Assert.Single(p.Breaks);
            var kept = Assert.Single(p.StoppedCracks);
            var now = kept.In.Position + kept.In.Orientation.Rotate(kept.Mouth);
            _out.WriteLine($"cracked {share:0.00} at x {mouth.X * 1000:0.0} mm, broke at {broke.Point.X * 1000:0.0} mm at {p.Scene.Time:0.00} s; now {kept.Share:0.00} at {now.X * 1000:0.0} mm in a piece of {kept.In.Mass * 1000:0.0} g");
            Assert.True(broke.Point.X > 0.03);
            Assert.True((now - mouth).Length < 5e-4);
            Assert.Equal(share, kept.Share, 9);
            Assert.Equal(holds, kept.Holds, 3);
            Assert.True(kept.In.Mass < 0.7 * 0.08 * 0.012 * 0.01 * 2400);
            Assert.Equal(1, p.CracksLocal(bar.Id)!.Count);
        }

        /// <summary>
        /// Short plywood, its layers along it, slides apart between them: a blow short of what that takes splits it part of the way from its end, the next
        /// goes on from there in the same plane, and it is through no sooner than all of them have brought what the plane takes.
        /// </summary>
        [Theory]
        [InlineData(0.6, 3)]
        [InlineData(0.75, 2)]
        public void ASplitAlongThePartGoesOnFromBlowToBlow(double part, int least)
        {
            var size = new Vec3(0.04, 0.014, 0.012);
            double one = 0.1;
            while (one < 20 && Struck("KONTRPLAK", "z", size, one, 1).Run is { Breaks: { Count: 0 }, Bends: { Count: 0 } }) one *= 1.04;
            var whole = Struck("KONTRPLAK", "z", size, one, 1).Run.Breaks[0];
            Assert.Equal(CoreSim.Analysis.Fem.MaterialGrain.Layers, whole.Along);
            var (p, blows, shares) = Struck("KONTRPLAK", "z", size, part * one, 12);
            double brought = 0.5 * 0.2 * part * part * one * one * blows;
            _out.WriteLine($"parts at {one:0.00} m/s ({whole.Energy * 1000:0} mJ); at {part:0.00} of it after {blows} blows, {brought * 1000:0} mJ in all: {string.Join(" ", shares.Select(s => s.ToString("0.00")))}");
            Assert.InRange(blows, least, 6);
            Assert.True(brought >= whole.Energy, $"{brought} J parted what takes {whole.Energy} J");
            for (int i = 1; i < shares.Count - 1; i++) Assert.True(shares[i] > shares[i - 1], "the split did not go on");
            Assert.NotEmpty(p.Breaks);
            Assert.Equal(CoreSim.Analysis.Fem.MaterialGrain.Layers, p.Breaks[0].Along);
            Assert.InRange(Math.Abs(p.Breaks[0].Normal.Z), 0.999, 1);
        }

        /// <summary>
        /// Between layers a load that presses beside their middle opens a split only as far as its own pressing lets it, however large it grows: nowhere past
        /// where it runs through the middle third of what is left (e − s·h/2 = (1 − s)·h/6). By the strength of what is left, q times what opens it takes it to
        /// q·(1.8 − 1.6·s) − 0.8·q = (1 − s)²; the part holds.
        /// </summary>
        [Fact]
        public void WhatPressesBesideASplitStopsIt()
        {
            var size = new Vec3(0.04, 0.006, 0.06);
            const double Arm = 0.015;
            var m = CoreSim.Analysis.Fem.StructuralMaterial.For("MDF");
            double Hand(double q) => q < 1 ? 0 : (2 - 1.6 * q + Math.Sqrt((2 - 1.6 * q) * (2 - 1.6 * q) - 4 * (1 - q))) / 2;
            double opens = m.Ultimate * m.OpensShare, area = size.X * size.Y, first = opens * area / (6 * Arm / size.X - 1), third = (Arm - size.X / 6) / (size.X / 2 - size.X / 6);
            var w = Space();
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = size.X / 2, Z = 0.95 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", size.X, size.Y, size.Z, new WorldPose { X = size.X / 2, Z = 1 }, "MDF");
            bar.Parameters[WorldPhysics.GrainKey] = "z";
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = size.X / 2, AnchorZ = 1 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -3 * first, Start = 0, Duration = 4, Rise = 4, At = new[] { Arm, 0, size.Z } } };
            var p = Build(w);
            double began = 0, share = 0, last = 0;
            while (p.Scene.Time < 3.9 && p.Breaks.Count == 0)
            {
                double force = p.TimedLoadNow("L1") is { } now ? now.Force.Length : 0;
                p.Advance(p.Step, null);
                double s = p.StoppedCracks.Count == 0 ? 0 : p.StoppedCracks.Max(c => c.Share);
                if (s > 0 && began == 0) began = force;
                if (s > share + 0.02) _out.WriteLine($"{force:0.0} N ({force / first:0.00} of what opens it): {s:0.000} of the depth, by hand {Hand(force / first):0.000}");
                if (force > 1.05 * first) Assert.InRange(s, Hand(force / first) - 0.02, Hand(force / first) + 0.01);
                (share, last) = (Math.Max(share, s), force / first);
            }

            _out.WriteLine($"opens at {began:0.0} N (by hand {first:0.0}), ends at {share:0.000} (by hand {Hand(last):0.000}, {third:0.000} however hard it is pressed), {p.StoppedCracks.Count} cracks, {p.Breaks.Count} breaks, {p.Bends.Count} bends");
            Assert.Empty(p.Breaks);
            Assert.InRange(began, 0.99 * first, 1.02 * first);
            Assert.True(share < third);
            // (alike all the way up, it opens in several planes, none nearer to the next than the first was deep)
            var planes = p.StoppedCracks.Select(c => c.At.Centre.Z).OrderBy(z => z).ToList();
            for (int i = 1; i < planes.Count; i++) Assert.True(planes[i] - planes[i - 1] > 0.39 * size.X);
            ValidationRecord.Row("fracture.split-stops", Hand(last) * size.X * 1000, share * size.X * 1000, "mm", 1, 1);
        }

        /// <summary>
        /// A blow there opens it no further than so either, but the loose half swings back: blow after blow what is left between them grows less, until the
        /// swing tears it off.
        /// </summary>
        [Theory]
        [InlineData(0.32)]
        [InlineData(0.36)]
        [InlineData(0.42)]
        public void TheLooseHalfOfASplitTearsOffByItsOwnSwing(double speed)
        {
            var (p, blows, shares) = Struck("MDF", "z", new Vec3(0.04, 0.006, 0.016), speed, 12);
            _out.WriteLine($"{speed:0.00} m/s, after {blows} blows: {string.Join(" ", shares.Select(s => s.ToString("0.000")))}");
            Assert.True(blows > 2);
            Assert.True(shares[0] < 0.64);
            for (int i = 1; i < blows - 1; i++) Assert.True(shares[i] > shares[i - 1]);
            Assert.NotEmpty(p.Breaks);
        }

        /// <summary>A checkpoint keeps the cracks, and the run goes on from it as it went; breaks.list tells them.</summary>
        [Fact]
        public void ACheckpointKeepsTheCracks()
        {
            using var s = new ApiSession();
            JsonNode Ok(string method, JsonObject? p = null) => s.Call(method, p ?? new JsonObject())!;
            Ok("world.load", JsonNode.Parse("{\"example\":\"empty\",\"world\":true,\"environment\":{\"fracture\":true,\"gravity\":0}}")!.AsObject());
            var made = Ok("world.edit", JsonNode.Parse("""
                {"ops":[
                  {"op":"add_body","shape":"box","name":"block","size":[0.05,0.05,0.05],"position":[-0.025,0,1],"material":"ÇELİK","fixed":true},
                  {"op":"add_body","shape":"box","name":"bar","size":[0.05,0.012,0.01],"position":[0.025,0,1.02],"material":"BETON"},
                  {"op":"add_body","shape":"box","name":"hammer","size":[0.01,0.01,0.01],"position":[0.045,0,1.031],"mass_g":200,"material":"ÇELİK"},
                  {"op":"join","a":"bar","b":"block","kind":"fixed"}]}
                """)!.AsObject());
            var world = ((WorldRunner)s.Runner!).Physics!;
            _out.WriteLine(made.ToJsonString());
            void Throw() => world.Scene.Bodies.Single(b => b.Tag is WorldObject { Name: "hammer" }).Velocity = new Vec3(0, 0, -0.2);
            Throw();
            Ok("sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 3 });
            var told = (JsonArray)Ok("breaks.list")["cracks"]!;
            _out.WriteLine(told.ToJsonString());
            Assert.Single(told);
            Ok("sim.checkpoint", new JsonObject { ["name"] = "a" });
            string before = told.ToJsonString();
            Ok("world.reset");
            Assert.Empty((JsonArray)Ok("breaks.list")["cracks"]!);
            Ok("sim.checkpoint_restore", new JsonObject { ["id"] = "a" });
            Assert.Equal(before, Ok("breaks.list")["cracks"]!.ToJsonString());
        }
    }
}
