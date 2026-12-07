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
    /// [flex] A flexible body in the world against beam theory: a steel ruler clamped at one end sags under its own weight as
    /// q·L⁴/(8·E·I) says and swings at its first bending frequency (1.875²/2π)·√(E·I/(μ·L⁴)).
    /// </summary>
    public class FlexBodyTests
    {
        private readonly ITestOutputHelper _out;

        public FlexBodyTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.30, B = 0.025, H = 0.001;   // a 300 mm × 25 mm × 1 mm steel ruler

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private static (WorldDocument World, WorldObject Ruler, double Mass) Ruler(double damping)
        {
            var w = new WorldDocument();
            var steel = StructuralMaterial.For("steel");
            var ruler = w.AddBody("box", L, B, H, new WorldPose { Z = 0.5 }, "steel");
            double mass = steel.Density * L * B * H;
            ruler.MassKg = mass;
            ruler.IsStatic = true;   // clamped at its -x end
            ruler.Parameters[WorldPhysics.FlexKey] = "true";
            ruler.Parameters[WorldPhysics.FlexDampingKey] = damping.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (w, ruler, mass);
        }

        [Fact]
        public void AClampedRulerSagsAndSwingsAsBeamTheorySays()
        {
            var (w, ruler, mass) = Ruler(0.005);
            var steel = StructuralMaterial.For("steel");
            double ei = steel.E * B * H * H * H / 12, mu = mass / L;
            double sag = mu * 9.81 * Math.Pow(L, 4) / (8 * ei);
            double f1 = 1.875 * 1.875 / (2 * Math.PI) * Math.Sqrt(ei / (mu * Math.Pow(L, 4)));

            var p = WorldPhysics.Build(w, Geometry, null);
            Assert.NotNull(p.FlexPieces(ruler.Id));
            double z0 = p.FlexTip(ruler.Id)!.Value.Z;
            var tip = new List<(double T, double Z)>();
            for (int i = 1; i <= 3000; i++)
            {
                p.Advance(1e-3, null);
                tip.Add((i * 1e-3, p.FlexTip(ruler.Id)!.Value.Z - z0));
            }

            // the swing: released straight, it oscillates about its sag
            var late = tip.Where(s => s.T > 1.0).ToList();
            double mean = late.Average(s => s.Z);
            var ups = new List<double>();
            for (int i = 1; i < late.Count; i++)
                if (late[i - 1].Z < mean && late[i].Z >= mean) ups.Add(late[i].T);
            double f = (ups.Count - 1) / (ups[^1] - ups[0]);
            _out.WriteLine($"sag {-mean * 1000:F3} mm (theory {sag * 1000:F3}), f1 {f:F2} Hz (theory {f1:F2})");
            ValidationRecord.Row("flex.ruler-sag", sag * 1000, -mean * 1000, "mm", 3, 1);   // [d21-1b]
            ValidationRecord.Row("flex.ruler-f1", f1, f, "Hz", 2, 1);
            Assert.InRange(-mean, sag * 0.97, sag * 1.03);
            Assert.InRange(f, f1 * 0.97, f1 * 1.03);
        }

        /// <summary>
        /// [flex] What a strain gauge at the clamp would read: the ruler's own weight bends its root with q·L²/2, a stress of
        /// 6·M/(b·h²); the dial gauge at the tip reads the sag; nothing yields.
        /// </summary>
        [Fact]
        public void TheClampSectionCarriesTheMomentAndStressBeamTheoryGives()
        {
            var (w, ruler, mass) = Ruler(0.3);
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            var s = p.FlexStateOf(ruler.Id)!.Value;
            var steel = StructuralMaterial.For("steel");
            double q = mass / L * 9.81, moment = q * L * L / 2, stress = 6 * moment / (B * H * H);
            double sag = q * Math.Pow(L, 4) / (8 * steel.E * B * H * H * H / 12);
            _out.WriteLine($"root M {s.Moment:F4} N·m (theory {moment:F4}), σ {s.BendingStress / 1e6:F2} MPa (theory {stress / 1e6:F2}), tip {s.TipDeflection * 1000:F3} mm (theory {sag * 1000:F3}), SF {s.SafetyFactor:F1} at {s.Where * 1000:F0} mm");
            Assert.InRange(s.Moment, moment * 0.97, moment * 1.03);
            ValidationRecord.Row("flex.ruler-stress", stress / 1e6, s.BendingStress / 1e6, "MPa", 2, 1);   // [d21-1b]
            Assert.InRange(s.BendingStress, stress * 0.97, stress * 1.03);
            Assert.InRange(s.TipDeflection, sag * 0.97, sag * 1.03);
            Assert.Equal(0, s.Where, 6);   // at the clamp
            Assert.False(s.Plastic);
            Assert.DoesNotContain(p.DrainEvents(), e => e.Kind == RobotTwin.CoreSim.Mechanics.PhysicsEventKind.Yielded);

            // [yorulma-omur] the same with its sign: the clamp's bending about one side carries it all, M/W its stress, and every
            // section the ruler sags under bends the same way, less towards the tip (q·(L − x)²/2)
            var m0 = s.RootMoments;
            double along = Math.Abs(m0.Y) > Math.Abs(m0.Z) ? m0.Y : m0.Z, across = Math.Abs(m0.Y) > Math.Abs(m0.Z) ? m0.Z : m0.Y;
            double w0 = Math.Abs(m0.Y) > Math.Abs(m0.Z) ? s.ModulusA : s.ModulusB;
            _out.WriteLine($"signed: clamp ({m0.X:F4}, {m0.Y:F4}, {m0.Z:F4}) N·m, M/W {along / w0 / 1e6:F2} MPa; sections {string.Join(" ", s.SectionMoments.Take(5).Select(v => (Math.Abs(m0.Y) > Math.Abs(m0.Z) ? v.Y : v.Z).ToString("F4")))} …");
            Assert.InRange(Math.Abs(along) / w0, s.BendingStress * 0.999, s.BendingStress * 1.001);
            Assert.True(Math.Abs(across) < 1e-3 * Math.Abs(along) + 1e-9);
            int n = s.SectionMoments.Length;
            for (int i = 0; i < n; i++)
            {
                double mi = Math.Abs(m0.Y) > Math.Abs(m0.Z) ? s.SectionMoments[i].Y : s.SectionMoments[i].Z, x = s.SectionAt[i];
                Assert.True(Math.Sign(mi) == Math.Sign(along) || Math.Abs(mi) < 1e-3 * Math.Abs(along), $"section {i} bends the other way");
                Assert.InRange(Math.Abs(mi), 0.9 * q * Math.Pow(L - x, 2) / 2 - 0.02 * moment, 1.1 * q * Math.Pow(L - x, 2) / 2 + 0.02 * moment);
            }
        }

        /// <summary>
        /// [flex] Loaded past its plastic moment (σy·b·h²/4) at the clamp, the ruler yields: the event says so, the section
        /// hinges at the plastic moment and the ruler keeps a set, as a real one bent too far does.
        /// </summary>
        [Fact]
        public void APlasticHingeFormsWhenTheClampSectionYields()
        {
            var (w, ruler, _) = Ruler(0.3);
            var steel = StructuralMaterial.For("steel");
            double plastic = steel.Yield * B * H * H / 4, arm = L - 0.005;
            var weight = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = L / 2 - 0.005, Z = 0.5 - 0.0105 }, "steel");
            weight.MassKg = 1.3 * plastic / arm / 9.81;
            w.Joints.Add(new WorldJoint { Id = "j1", Kind = WorldJointKind.Fixed, ObjectA = weight.Id, ObjectB = ruler.Id, AnchorX = L / 2 - 0.005, AnchorZ = 0.5 });
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            var s = p.FlexStateOf(ruler.Id)!.Value;
            var events = p.DrainEvents().Where(e => e.Kind == RobotTwin.CoreSim.Mechanics.PhysicsEventKind.Yielded).ToList();
            _out.WriteLine($"{weight.MassKg * 1000:F0} g: M {s.Moment:F3} N·m (plastic {plastic:F3}), σeq {s.EquivalentStress / 1e6:F0} MPa, tip {s.TipDeflection * 1000:F1} mm, set {s.ResidualTip * 1000:F1} mm");
            foreach (var e in events) _out.WriteLine(e.Message);
            Assert.Single(events);
            Assert.True(s.Plastic);
            Assert.True(s.ResidualTip > 0.005, "the ruler keeps a set");
            // [kalici-sekil-olcum] its hinge's work: about its plastic moment times the turn that left the set (its tip's set over its length)
            var pl = p.FlexPlasticity(ruler.Id)!.Value;
            double hinge = plastic * pl.PermanentTip / L;
            _out.WriteLine($"plastic work {pl.PlasticWork * 1000:F2} mJ (Mp·set/L {hinge * 1000:F2} mJ)");
            Assert.InRange(pl.PlasticWork, 0.7 * hinge, 1.5 * hinge);
        }

        /// <summary>[flex] A recording keeps the readings and the bent pieces: the replay draws the body as it was.</summary>
        [Fact]
        public void ARecordingKeepsTheBentPiecesAndTheReadings()
        {
            var (w, ruler, _) = Ruler(0.3);
            var p = WorldPhysics.Build(w, Geometry, null);
            var store = new RobotTwin.CoreSim.Analysis.Recording.ChannelStore();
            var poses = RobotTwin.CoreSim.Analysis.AnalysisRun.PoseRecorder(w, store);
            for (int i = 0; i < 1500; i++)
            {
                p.Advance(1e-3, null);
                if (i % 100 != 99) continue;
                store.BeginSample(p.Scene.Time);
                RobotTwin.CoreSim.Analysis.AnalysisRun.RecordPoses(p, store, poses, w);
            }

            int last = store.Count - 1;
            var recorded = RobotTwin.CoreSim.Analysis.AnalysisRun.RecordedFlexPieces(store, ruler.Id, last)!;
            var live = p.FlexPiecesLocal(ruler.Id)!;
            Assert.Equal(live.Count, recorded.Count);
            for (int i = 0; i < live.Count; i++) Assert.True((live[i].Position - recorded[i].Position).Length < 1e-12);
            var s = p.FlexStateOf(ruler.Id)!.Value;
            Assert.Equal(s.TipDeflection * 1000, store.Find("flex/" + ruler.Id + "/tip")![last], 9);
            Assert.Equal(s.EquivalentStress / 1e6, store.Find("flex/" + ruler.Id + "/stress")![last], 9);
            Assert.True(store.Find("flex/" + ruler.Id + "/safety")![last] > 5);
        }

        /// <summary>
        /// [render] The ruler's stress piece by piece, what colours it in a replay: highest at the clamp (the body's own reading),
        /// falling towards the free tip as its moment q·(L − x)²/2 does, and recorded as the render's channels.
        /// </summary>
        [Fact]
        public void EachPieceOfTheRulerCarriesItsSectionsStress()
        {
            var (w, ruler, _) = Ruler(0.3);
            var p = WorldPhysics.Build(w, Geometry, null);
            var store = new RobotTwin.CoreSim.Analysis.Recording.ChannelStore();
            var poses = RobotTwin.CoreSim.Analysis.AnalysisRun.PoseRecorder(w, store);
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            store.BeginSample(p.Scene.Time);
            RobotTwin.CoreSim.Analysis.AnalysisRun.RecordPoses(p, store, poses, w);
            var pieces = p.FlexPieceStresses(ruler.Id)!;
            var s = p.FlexStateOf(ruler.Id)!.Value;
            _out.WriteLine("pieces (MPa): " + string.Join(" ", pieces.Select(x => (x / 1e6).ToString("F2", System.Globalization.CultureInfo.InvariantCulture))) + $"; the body's {s.EquivalentStress / 1e6:F2}");
            Assert.Equal(s.EquivalentStress, pieces[0], 6);
            for (int i = 1; i < pieces.Length; i++) Assert.True(pieces[i] <= pieces[i - 1] * 1.02 + 1e3, $"piece {i} carries no more than the one nearer the clamp");
            Assert.True(pieces[^1] < 0.05 * pieces[0], "its free tip carries next to nothing");
            for (int i = 0; i < pieces.Length; i++) Assert.Equal(pieces[i] / 1e6, store.Find("flexs/" + ruler.Id + "/" + i)![0], 9);
        }

        /// <summary>RW_FLEX_WORLD_SAVE=&lt;file.rwworld&gt;: a 0.5 m steel strip held at one end with a weight at its tip, to run in the app.</summary>
        [Fact]
        public void AWorldWithAFlexibleStripCanBeSaved()
        {
            var w = new WorldDocument();
            var strip = w.AddBody("box", 0.5, 0.025, 0.001, new WorldPose { Z = 0.3 }, "steel");
            strip.Name = "Çelik şerit";
            strip.IsStatic = true;
            strip.MassKg = 7850 * 0.5 * 0.025 * 0.001;
            strip.Parameters[WorldPhysics.FlexKey] = "true";
            strip.Parameters[WorldPhysics.FlexSegmentsKey] = "16";
            var weight = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.24, Z = 0.3 - 0.0205 }, "steel");
            weight.MassKg = 0.05;
            w.Joints.Add(new WorldJoint { Id = "uc", Kind = WorldJointKind.Fixed, ObjectA = weight.Id, ObjectB = strip.Id, AnchorX = 0.24, AnchorZ = 0.3 });
            var again = WorldDocument.FromJson(w.ToJson());
            Assert.Equal("true", again.Find(strip.Id)!.Parameters[WorldPhysics.FlexKey]);
            if (Environment.GetEnvironmentVariable("RW_FLEX_WORLD_SAVE") is { Length: > 0 } save) w.Save(save);
        }

        [Fact]
        public void TheRootStaysClampedAndAHangingMassPullsTheTip()
        {
            var (w, ruler, mass) = Ruler(0.3);
            // 20 g hung at the tip by a fixed joint: the tip load F·L³/(3·E·I) adds to the sag
            var weight = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = L / 2 - 0.005, Z = 0.5 - 0.0105 }, "steel");
            weight.MassKg = 0.020;
            w.Joints.Add(new WorldJoint { Id = "j1", Kind = WorldJointKind.Fixed, ObjectA = weight.Id, ObjectB = ruler.Id, AnchorX = L / 2 - 0.005, AnchorZ = 0.5 });
            var steel = StructuralMaterial.For("steel");
            double ei = steel.E * B * H * H * H / 12, mu = mass / L;
            double expected = mu * 9.81 * Math.Pow(L, 4) / (8 * ei) + 0.020 * 9.81 * Math.Pow(L - 0.005, 2) * (3 * L - (L - 0.005)) / (6 * ei);

            var p = WorldPhysics.Build(w, Geometry, null);
            double z0 = p.FlexTip(ruler.Id)!.Value.Z;
            var root = p.PoseOf(ruler.Id)!.Value.Position;
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            double sag = z0 - p.FlexTip(ruler.Id)!.Value.Z;
            _out.WriteLine($"tip sag with 20 g: {sag * 1000:F2} mm (theory {expected * 1000:F2})");
            ValidationRecord.Row("flex.ruler-20g", expected * 1000, sag * 1000, "mm", 2, 1);   // [d21-1b]
            Assert.True((p.PoseOf(ruler.Id)!.Value.Position - root).Length < 1e-6, "the clamped end stays");
            Assert.InRange(sag, expected * 0.95, expected * 1.05);
        }
    }
}
