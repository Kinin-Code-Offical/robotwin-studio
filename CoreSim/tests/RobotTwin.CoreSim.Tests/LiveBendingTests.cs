using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [canli-hasar] A ductile part bends and stays bent: as far as the layers of its material flow under the load (added up here one by
    /// one), as far as a blow's energy goes, and until it parts where the material stretches no further.
    /// </summary>
    public class LiveBendingTests
    {
        private readonly ITestOutputHelper _out;

        public LiveBendingTests(ITestOutputHelper output) => _out = output;

        private static (WorldDocument World, WorldObject Bar) Clamped(string material, double l, double b, double h)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", l, b, h, new WorldPose { X = l / 2, Z = 1 - h / 2 }, material);
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            return (w, bar);
        }

        private static WorldPhysics Build(WorldDocument w)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        /// <summary>
        /// [bukum-patlama] A steel ball strikes a plastic strip at 25 m/s: it bends, cracks and flies on in pieces, and no step of it makes energy. A bend
        /// that yielded gave the light piece beside it more than the bend could hold: 80 J became 669 in one substep, and two later nothing was a number.
        /// </summary>
        [Fact]
        public void ABlowOnAPlasticStripMakesNoEnergyAsItBendsAndCracks()
        {
            for (int start = 0; start < 4; start++)
            {
                var w = new WorldDocument();
                (w.Environment.Gravity, w.Environment.AmbientC, w.Environment.Fracture, w.Sdk.Aero.Drag) = (0, 20, true, false);
                var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = -0.05, Y = 0.02 + start * 1e-7, Z = 10.004 }, "ÇELİK");
                w.AddBody("box", 0.004, 0.3, 0.03, new WorldPose { Z = 10 }, "PLA");
                w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = ball.Id, Kind = TimedLoadKind.Velocity, X = 25, Start = 0 } };
                var p = WorldPhysics.Build(w, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                p.Scene.AirDensity = 0;
                foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
                p.Advance(2e-3, null);
                double began = p.Scene.KineticEnergy(), was = began, most = 0;
                while (p.Scene.Time < 0.03)
                {
                    p.Advance(p.Step, null);
                    double now = p.Scene.KineticEnergy();
                    Assert.True(double.IsFinite(now), $"start {start}: no number at {p.Scene.Time * 1000:F2} ms");
                    (most, was) = (Math.Max(most, now - was), now);
                }

                _out.WriteLine($"start {start}: {began:F2} J to {was:F2}, {p.Breaks.Count} breaks, the most a step gained {most * 1000:G3} mJ");
                Assert.True(p.Breaks.Count > 2, "it cracks");
                Assert.True(most < 1e-5 * began, $"start {start}: a step made {most:G3} J");
            }
        }

        /// <summary>What stays of a clamped bar's bend under a tip load once it is gone, by its layers: ∫κ_p dx along it.</summary>
        private static double SetOf(StructuralMaterial m, double force, double l, double b, double h)
        {
            double hard = m.Hardening;
            double Moment(double kappa)
            {
                double sum = 0;
                const int n = 400;
                for (int i = 0; i < n; i++)
                {
                    double y = (i + 0.5) / n * h / 2, strain = kappa * y, s = Math.Min(m.E * strain, m.Yield + hard * (strain - m.Yield / m.E));
                    sum += 2 * s * y * b * (h / 2 / n);
                }

                return sum;
            }

            double angle = 0;
            const int steps = 200;
            for (int i = 0; i < steps; i++)
            {
                double moment = force * l * (1 - (i + 0.5) / steps), lo = 0, hi = 50;
                for (int k = 0; k < 50; k++)
                    if (Moment((lo + hi) / 2) < moment) lo = (lo + hi) / 2;
                    else hi = (lo + hi) / 2;
                angle += (lo - moment / (m.E * b * h * h * h / 12)) * l / steps;
            }

            return angle;
        }

        [Theory]
        [InlineData("ALÜMİNYUM", 1.45)]
        [InlineData("ALÜMİNYUM", 1.6)]
        [InlineData("ÇELİK", 1.5)]
        [InlineData("ÇELİK", 1.65)]
        public void ABarKeepsTheBendItsLayersTook(string material, double times)
        {
            const double l = 0.2, b = 0.01, h = 0.012;
            var m = StructuralMaterial.For(material);
            double force = times * m.Yield * b * h * h / 6 / l, expected = SetOf(m, force, l, b, h);
            var (w, bar) = Clamped(material, l, b, h);
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -force, Start = 0, Duration = 3, Rise = 2, Fall = 0.5, At = new[] { l / 2, 0, h } } };
            var p = Build(w);
            double held = 0;
            for (int i = 0; i < 5000; i++)
            {
                p.Advance(p.Step, null);
                if (p.Scene.Time < 2.45) held = p.Bends.Count > 0 ? p.Bends[0].Angle : 0;
            }

            _out.WriteLine($"{material} ×{times}: {p.Bends.Count} bend(s): " + string.Join("; ", p.Bends.Select(x => $"{x.Angle * 180 / Math.PI:F2}° at {x.Point.X * 1000:F1} mm, holds {x.Holds:F2} N·m, strain {x.Strain:P2}")) + $"; under the load {held * 180 / Math.PI:F2}°, by its layers {expected * 180 / Math.PI:F2}°; {p.Breaks.Count} break(s)");
            var bend = Assert.Single(p.Bends);
            if (times > 1.55) ValidationRecord.Row(material == "ÇELİK" ? "fracture.bend-steel" : "fracture.bend-aluminium", expected * 180 / Math.PI, Math.Abs(bend.Angle) * 180 / Math.PI, "°", 2, 1);
            Assert.InRange(Math.Abs(bend.Angle) / expected, 0.85, 1.15);
            Assert.InRange(bend.Angle - held, -2e-4, 2e-4);   // it keeps it once the load has gone
            Assert.Empty(p.Breaks);
        }

        [Fact]
        public void AThickSteelBarHangsDownAndHolds()
        {
            // S235 stretches 26 %: a 12 mm bar pushed at half as much again as its whole section bears hangs from its clamp, and does not part
            const double l = 0.2, b = 0.01, h = 0.012;
            var m = StructuralMaterial.For("ÇELİK");
            var (w, bar) = Clamped("ÇELİK", l, b, h);
            double force = 1.5 * b * h * h * m.Ultimate / 4 / l;
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -force, Start = 0, Duration = 4, Rise = 2, Fall = 0.5, At = new[] { l / 2, 0, h } } };
            var p = Build(w);
            for (int i = 0; i < 5000; i++) p.Advance(p.Step, null);
            double hangs = p.Bends.Sum(x => x.Angle) * 180 / Math.PI;
            _out.WriteLine($"{p.Bends.Count} bend(s), hangs {hangs:F0}° down, {p.Breaks.Count} break(s), strain {p.Bends.Max(x => x.Strain):P0}");
            Assert.Empty(p.Breaks);
            Assert.InRange(hangs, 40, 90);
        }

        [Fact]
        public void ABlowBendsABarAsFarAsItsEnergyGoes()
        {
            // a heavy block onto the tip of a light aluminium strip: what it brought goes into the bend (Parkes)
            const double l = 0.15, b = 0.02, h = 0.003;
            var (w, bar) = Clamped("ALÜMİNYUM", l, b, h);
            var block = w.AddBody("box", 0.06, 0.06, 0.06, new WorldPose { X = l - 0.01, Z = 1 + 0.0305 }, "ÇELİK");
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = block.Id, Kind = TimedLoadKind.Velocity, Z = -2, Start = 0 } };
            var p = Build(w);
            var hit = p.Scene.Bodies.Single(x => x.Tag == block);
            double brought = 0.5 * hit.Mass * 4;
            for (int i = 0; i < 1500; i++) p.Advance(p.Step, null);
            double left = p.Scene.Bodies.Where(x => !x.IsStatic).Sum(x => x.KineticEnergy), took = p.Bends.Sum(x => x.Energy);
            _out.WriteLine($"{hit.Mass:F2} kg at 2 m/s, {brought:F2} J: {p.Bends.Count} bend(s) " + string.Join("; ", p.Bends.Select(x => $"{x.Angle * 180 / Math.PI:F1}° at {x.Point.X * 1000:F0} mm, {x.Energy:F2} J")) + $", {left:F2} J still moving, {p.Breaks.Count} break(s)");
            Assert.NotEmpty(p.Bends);
            Assert.InRange((took + left) / brought, 0.75, 1.02);
            Assert.InRange(took / brought, 0.4, 1);
        }

        [Fact]
        public void AStripOverTwoStandsKeepsItsSagAndTheClampReadsTheLoad()
        {
            // pushed at its middle, nothing fixing it: the moment falls away on both sides
            const double span = 0.3, b = 0.04, h = 0.003;
            var m = StructuralMaterial.For("ALÜMİNYUM");
            double force = 0.99 * m.Yield * b * h * h / 4 * 4 / span, expected = 0;
            for (int i = 0; i < 40; i++) expected = 2 * SetOf(m, force / 2 / Math.Pow(Math.Cos(expected / 2), 2), span / 2, b, h);   // (its ends push back along their own slope, on a longer arm)
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            foreach (double x in new[] { -1, 1 }) w.AddBody("box", 0.01, 0.08, 0.1, new WorldPose { X = x * (span / 2 + 0.005), Z = 0.05 }, "ÇELİK").IsStatic = true;
            var strip = w.AddBody("box", 0.4, b, h, new WorldPose { Z = 0.1 + h / 2 }, "ALÜMİNYUM");
            w.FrictionPairs = new List<FrictionPair> { new FrictionPair { A = "ÇELİK", B = "ALÜMİNYUM", StaticFriction = 0.01, KineticFriction = 0.01 } };   // (rollers: dry stands hold its ends in, and 3 % of the moment)
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = strip.Id, Kind = TimedLoadKind.Force, Z = -force, Start = 0.2, Duration = 3, Rise = 2, Fall = 0.5, At = new[] { 0, 0, h } } };
            var p = Build(w);
            for (int i = 0; i < 4000; i++) p.Advance(p.Step, null);
            double kept = p.Bends.Sum(x => Math.Abs(x.Angle));
            _out.WriteLine($"{force:F0} N at the middle: {p.Bends.Count} bend(s), {kept * 180 / Math.PI:F2}° of {expected * 180 / Math.PI:F2}° by its layers, at {string.Join(", ", p.Bends.Select(x => $"{x.Point.X * 1000:F0} mm"))}; {p.Breaks.Count} break(s)");
            Assert.Empty(p.Breaks);
            Assert.InRange(kept / expected, 0.8, 1.25);

            // a clamped one: what the bend passes goes through the clamp, and is read there
            var (c, bar) = Clamped("ALÜMİNYUM", 0.2, 0.01, 0.012);
            double push = 1.6 * m.Yield * 0.01 * 0.012 * 0.012 / 6 / 0.2;
            c.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -push, Start = 0, Duration = 10, Rise = 1, At = new[] { 0.1, 0, 0.012 } } };
            p = Build(c);
            for (int i = 0; i < 2500; i++) p.Advance(p.Step, null);
            var clamp = p.Scene.Joints.Single(j => j.Id == "J1");
            _out.WriteLine($"the clamp carries {clamp.ReactionForce.Length:F1} N of {push:F1} and {clamp.ReactionTorque.Length:F1} N·m, bent {p.Bends.Single().Angle * 180 / Math.PI:F1}°");
            Assert.InRange(clamp.ReactionForce.Length / push, 0.99, 1.01);
            Assert.InRange(clamp.ReactionTorque.Length / (push * 0.2), 0.95, 1.02);
        }

        [Fact]
        public void ABendIsToldRecordedAndDrawn()
        {
            using var s = new Automation.ApiSession();
            System.Text.Json.Nodes.JsonObject Ok(string method, string p)
            {
                var reply = System.Text.Json.Nodes.JsonNode.Parse(s.Handle($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\",\"params\":{p}}}")!)!;
                Assert.True(reply["error"] == null, $"{method}: {reply["error"]}");
                return (System.Text.Json.Nodes.JsonObject)reply["result"]!;
            }

            Ok("world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"fracture\":true}}");
            Ok("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.01,0.08,0.1],\"fixed\":true,\"name\":\"S1\",\"position\":[-0.155,0,0.05]},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.01,0.08,0.1],\"fixed\":true,\"name\":\"S2\",\"position\":[0.155,0,0.05]},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.4,0.04,0.003],\"name\":\"strip\",\"material\":\"ALÜMİNYUM\",\"position\":[0,0,0.1015]},"
                + "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"size\":[0.08,0.08,0.1],\"rpy_deg\":[90,0,0],\"name\":\"roll\",\"material\":\"ÇELİK\",\"position\":[0.004,0,0.7]}]}");
            Ok("sim.step", "{\"duration\":0.8}");
            var told = Ok("breaks.list", "{}");
            _out.WriteLine(told.ToJsonString());
            var bend = told["bends"]![0]!;
            Assert.Equal("strip", (string)bend["name"]!);
            Assert.Equal("bend", (string)bend["kind"]!);
            Assert.True(told["bends"]!.AsArray().Max(x => Math.Abs((double)x!["angle_deg"]!)) > 3);
            Assert.Equal(0.4 * 0.04 * 0.003 * StructuralMaterial.For("ALÜMİNYUM").Density, told["pieces"]!.AsArray().Sum(x => (double)x!["mass_kg"]!), 6);

            // the same world recorded, saved and read again
            var w = new WorldDocument();
            w.Environment.Fracture = true;
            foreach (double x in new[] { -0.155, 0.155 }) w.AddBody("box", 0.01, 0.08, 0.1, new WorldPose { X = x, Z = 0.05 }, "ÇELİK").IsStatic = true;
            w.AddBody("box", 0.4, 0.04, 0.003, new WorldPose { Z = 0.1015 }, "ALÜMİNYUM");
            var roll = w.AddBody("cylinder", 0.08, 0.08, 0.1, new WorldPose { X = 0.004, Z = 0.7 }, "ÇELİK");
            roll.Pose.Roll = 90;
            var r = CoreSim.Analysis.AnalysisRun.Run(w, new CoreSim.Analysis.AnalysisSettings { Preset = CoreSim.Analysis.AnalysisPreset.Custom, Duration = 0.8, OutputRate = 200, Accuracy = CoreSim.Analysis.AccuracyPreset.Standard, Firmware = false });
            string id = r.Breaks!.Stages[0].ObjectId;
            Assert.Null(r.Breaks.BrokeAt(id));
            Assert.InRange(r.Breaks.ChangedAt(id)!.Value, 0.25, 0.45);
            var last = r.Breaks.At(id, 0.8)!;
            Assert.Equal(r.Breaks.Stages[^1].Meshes.Count + r.Breaks.Stages[^1].Bends.Count, last.Count);
            using var kept = new System.IO.MemoryStream();
            using var bends = new System.IO.MemoryStream();
            r.Breaks.Write(kept);
            r.Breaks.WriteBends(bends);
            kept.Position = bends.Position = 0;
            var back = CoreSim.Analysis.BreakTrack.Read(new System.IO.BinaryReader(kept));
            back.ReadBends(new System.IO.BinaryReader(bends));
            Assert.Equal(last.Count, back.At(id, 0.8)!.Count);
            Assert.Equal(last[^1].Mesh.Vertices.Count, back.At(id, 0.8)![^1].Mesh.Vertices.Count);
        }

        [Fact]
        public void ABlowBendsAStripAlikeAtEveryStepAndMakesNoEnergy()
        {
            // a 3.9 kg roll falls half a metre onto a strip over two stands: one bend, as far whatever the step, of no more than the roll brought
            var angles = new List<double>();
            foreach (double step in new[] { 1e-3, 5e-4, 2.5e-4, 1e-4 })
            {
                var w = new WorldDocument();
                w.Environment.Fracture = true;
                foreach (double x in new[] { -0.155, 0.155 }) w.AddBody("box", 0.01, 0.08, 0.1, new WorldPose { X = x }, "ÇELİK").IsStatic = true;
                w.AddBody("box", 0.4, 0.04, 0.003, new WorldPose { Z = 0.1 }, "ALÜMİNYUM");
                w.AddBody("cylinder", 0.08, 0.08, 0.1, new WorldPose { X = 0.004, Y = 0.05, Z = 0.6, Roll = 90 }, "ÇELİK");
                var p = Build(w);
                p.Step = step;
                double All() => p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.KineticEnergy + b.Mass * 9.81 * b.Position.Z) + p.Bends.Sum(b => b.Energy);
                p.Advance(step, null);
                double first = All(), most = first;
                while (p.Scene.Time < 0.8)
                {
                    p.Advance(step, null);
                    most = Math.Max(most, All());
                }

                angles.Add(p.Bends.Sum(b => Math.Abs(b.Angle)) * 180 / Math.PI);
                _out.WriteLine($"{step * 1e6:F0} µs: {p.Bends.Count} bend(s), {angles[^1]:F1}°, {p.Bends.Sum(b => b.Energy):F1} J of {first:F1}; {(most - first) * 1000:F0} mJ more than there was at most, {p.Breaks.Count} break(s)");
                Assert.Single(p.Bends);
                Assert.Empty(p.Breaks);
                Assert.InRange(most / first, 0.99, 1.01);
            }

            // (it slides over its stands or holds on to them as it folds, and that alone is 39.5° or 42°: dropped from a fifth of a millimetre higher it may do the other, at any step)
            Assert.InRange(angles.Max() / angles.Min(), 1, 1.13);
        }

        [Fact]
        public void AWirePulledToAndFroCracksAfterItsStrainLife()
        {
            const double l = 0.1, b = 0.004, h = 0.004;
            var m = StructuralMaterial.For("ÇELİK");
            double force = 1.05 * m.Yield * b * h * h / 4 / l;
            var (w, bar) = Clamped("ÇELİK", l, b, h);
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -force, Start = 0, Duration = 200, Shape = TimedLoadShape.Sine, Frequency = 2, At = new[] { l / 2, 0, h } } };
            var p = Build(w);
            var bent = new List<double> { 0 };
            while (p.Breaks.Count == 0 && p.Scene.Time < 120)
            {
                p.Advance(p.Step, null);
                if (p.Bends.Count > 0) bent.Add(p.Bends[0].Strain * Math.Sign(p.Bends[0].Angle));
            }

            // the cycles it went through, each off the strain-life line (Coffin, Manson and Basquin), added up as Miner does
            double sum = Fatigue.Rainflow(bent).Where(c => c.Range > 1e-4).Sum(c => c.Count / Fatigue.StrainLife(m, c.Range / 2));
            double most = bent.Max(Math.Abs);
            _out.WriteLine($"bent to and fro to {most:P2}: " + (p.Breaks.Count > 0 ? $"cracked after {p.Breaks[0].Cycles:F0} cycles, when they add up to {sum:F2}" : "held") + $"; its life at the widest {Fatigue.StrainLife(m, most):F0}; {p.Bends.Count} bend(s), {string.Join("; ", p.Bends.Select(x => $"{x.Most * 180 / Math.PI:F1}°"))}");
            Assert.Single(p.Breaks);
            ValidationRecord.Row("fracture.bend-cracked", 1, sum, "", 2, 1);
            Assert.InRange(sum, 0.9, 1.1);
            Assert.InRange(p.Breaks[0].Cycles, 20, 200);
        }

        [Fact]
        public void ABendWithinABendIsNoStrongerThanTheMetal()
        {
            // bent to and fro by chance: never past what the section parts at, the same moment wherever it is back where it was
            var m = StructuralMaterial.For("ALÜMİNYUM");
            var s = SolidSections.At(WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(0.2, 0.04, 0.003)))!, Vec3.UnitX, 0, 2700)!;
            var yield = s.YieldAbout(s.U.Dot(Vec3.UnitY) is var u && Math.Abs(u) > 0.5 ? s.U : s.V, false, m).Yield;
            var law = new BendLaw(new[] { (-0.1, 0.0, yield), (0.0, 1.0, yield), (0.1, 0.0, yield) }, 1, m);
            var state = new BendState(law);
            var random = new Random(5);
            double at = 0, most = 0;
            for (int i = 0; i < 4000; i++)
            {
                state.Go(at = Math.Max(-law.LastTurn, Math.Min(law.LastTurn, at + (random.NextDouble() - 0.5) * 0.1)));
                var (forth, back) = state.Stands;
                most = Math.Max(most, Math.Max(forth, -back));
                Assert.True(back < 0 && forth > 0);
            }

            state.Go(law.LastTurn);
            Assert.Equal(law.LastMoment, state.Stands.Forth, 9);
            state.Go(0.48 * law.LastTurn);
            double half = state.Stands.Back;
            state.Go(law.LastTurn);
            foreach (double small in new[] { 0.5, 0.52, 0.49, 0.51, 0.48 }) state.Go(small * law.LastTurn);
            _out.WriteLine($"at most {most:F2} N·m of {law.LastMoment:F2}; half way back it flows at {half:F2}, after a smaller bend to and fro at {state.Stands.Back:F2}");
            Assert.InRange(most / law.LastMoment, 0.9, 1.0001);
            Assert.InRange(state.Stands.Back / half, 0.99, 1.01);
        }

        [Fact]
        public void ASectionsPlasticModulusIsItsOwnWhicheverWayItIsTurned()
        {
            const double b = 0.01, h = 0.02;
            foreach (double turn in new[] { 0, 0.3, 0.7 })
            {
                var q = Quat.FromAxisAngle(Vec3.UnitX, turn);
                var mesh = WorldPhysics.MeshOf(CollisionShape.Box(new Vec3(0.1, b, h)))!;
                for (int i = 0; i < mesh.Vertices.Count; i++) mesh.Vertices[i] = q.Rotate(mesh.Vertices[i]);
                var s = SolidSections.At(mesh, Vec3.UnitX, 0.01, 7850)!;
                Vec3 flat = q.Rotate(Vec3.UnitY), edge = q.Rotate(Vec3.UnitZ);
                double tall = s.PlasticAbout(flat.Dot(s.U), flat.Dot(s.V)), wide = s.PlasticAbout(edge.Dot(s.U), edge.Dot(s.V));
                _out.WriteLine($"turned {turn}: {tall * 1e9:F1} and {wide * 1e9:F1} mm³ of {b * h * h / 4 * 1e9:F1} and {h * b * b / 4 * 1e9:F1}");
                Assert.InRange(tall / (b * h * h / 4), 0.995, 1.005);
                Assert.InRange(wide / (h * b * b / 4), 0.99, 1.02);

                // a moment between the two: the line it bends about leans to the weak way, M₁/M₁₀ + ¾·(M₂/M₂₀)² = 1 while that line leaves through the short sides
                var between = (flat * Math.Cos(1.25) + edge * Math.Sin(1.25)).Normalized();
                double m0 = s.PlasticAbout(between.Dot(s.U), between.Dot(s.V)), m1 = m0 * Math.Sin(1.25) / (h * b * b / 4), m2 = m0 * Math.Cos(1.25) / (b * h * h / 4);
                _out.WriteLine($"  askew {m0 * 1e9:F1} mm³: {m1 + 0.75 * m2 * m2:F4}");
                if (turn == 0.3) ValidationRecord.Row("fracture.section-askew", 1, m1 + 0.75 * m2 * m2, "", 3, 1);
                Assert.InRange(m1 + 0.75 * m2 * m2, 0.985, 1.005);
            }
        }
    }
}
