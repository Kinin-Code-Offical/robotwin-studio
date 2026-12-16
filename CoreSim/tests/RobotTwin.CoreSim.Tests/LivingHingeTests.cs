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
    /// [canli-mentese] A living hinge against the beam it is: an 80 × 20 × 2 mm strip with a band 0.4 mm thick and 1.5 mm
    /// long across its middle. Its half hanging from the other bends the band by M/k, k = E·w·t³/(12·L); folded far, the band
    /// carries the elastic-plastic section's moment σy·w·t²/4·(1 − (κy/κ)²/3) and springs back by M/k when let go. A PLA
    /// band tears where its outer layer passes PLA's elongation at break (t·θ/(2L) = 6 %: 26°); an ABS one folded to 60° and
    /// back cracks through after as many folds as ABS's strain-life gives; polypropylene's lasts the design guides' million.
    /// </summary>
    public class LivingHingeTests
    {
        private readonly ITestOutputHelper _out;

        public LivingHingeTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.08, W = 0.02, T = 0.002, Band = 0.0015, Thin = 0.0004;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.01, Shape = "box" };

        /// <summary>A strip of <paramref name="material"/> held at its −x half, its band across the middle flush with its upper face.</summary>
        private static (WorldPhysics Physics, WorldObject Strip, LivingHinge Hinge, SceneBody Lid) Strip(string material, bool gravity)
        {
            var w = new WorldDocument();
            var strip = w.AddBody("box", L, W, T, new WorldPose { Z = 0.5 }, material);
            strip.MassKg = StructuralMaterial.For(material).Density * L * W * T;
            strip.IsStatic = true;   // its first piece held
            strip.Parameters[WorldPhysics.HingeAtKey] = "0";
            strip.Parameters[WorldPhysics.HingeThicknessKey] = "0.0004";
            strip.Parameters[WorldPhysics.HingeLengthKey] = "0.0015";
            var p = WorldPhysics.Build(w, Geometry, null);
            if (!gravity) p.Scene.Gravity = Vec3.Zero;
            var hinge = Assert.Single(p.LivingHingesOf(strip.Id)!);
            var lid = p.Scene.Bodies.Single(b => b.Id == strip.Id + ":menteşe1");
            return (p, strip, hinge, lid);
        }

        private static double Deg(double rad) => rad * 180 / Math.PI;

        /// <summary>
        /// [canli-mentese] Held at one half, the other half's weight bends the polypropylene band by M/k (2.7 mrad), well
        /// inside its elastic range, k = E·w·t³/(12·L) = 0.107 N·m/rad.
        /// </summary>
        [Fact]
        public void TheFreeHalfBendsTheBandByItsWeightOverItsStiffness()
        {
            var (p, strip, hinge, lid) = Strip("PP", gravity: true);
            var pp = StructuralMaterial.For("PP");
            double k = pp.E * W * Thin * Thin * Thin / (12 * Band);
            Assert.Equal(k, hinge.Stiffness, 9);
            Assert.True(WorldPhysics.IsHinged(strip));
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            var anchor = hinge.Joint.WorldAnchor;
            double lever = lid.Position.X - anchor.X, moment = lid.Mass * 9.81 * lever;
            _out.WriteLine($"angle {hinge.Angle * 1000:F3} mrad, weight's moment {moment:E3} N·m over k {k:F4}: {-moment / k * 1000:F3} mrad; band moment {hinge.Moment:E3}; yielded {hinge.Yielded}");
            Assert.False(hinge.Yielded);
            Assert.True(hinge.Angle < 0, "it sags away from the face its band is flush with");
            ValidationRecord.Row("hinge.sag", moment / k * 1000, -hinge.Angle * 1000, "mrad", 3, 1);   // [d21-1b]
            Assert.InRange(hinge.Angle / (-moment / k), 0.98, 1.02);
            Assert.InRange(hinge.Moment / -moment, 0.98, 1.02);
            Assert.True((lid.Position - p.Scene.Bodies.Single(b => b.Id == strip.Id).Position).Length < L, "the pieces stay joined at the band");
        }

        /// <summary>
        /// [canli-mentese] Folded to 90°, the polypropylene band is yielded nearly through: it carries the elastic-plastic
        /// section's moment, and let go it springs back by M/k only, to about 76°: a living hinge keeps the fold it was given.
        /// Folded on toward 200°, the lid closes on the other half and stops there.
        /// </summary>
        [Fact]
        public void AFoldedBandCarriesItsPlasticMomentAndKeepsItsSet()
        {
            var (p, _, hinge, _) = Strip("PP", gravity: false);
            var pp = StructuralMaterial.For("PP");
            var j = hinge.Joint;
            j.Drive = JointDrive.Position;
            j.Stiffness = 5;
            j.Damping = 0.005;
            for (int i = 1; i <= 1500; i++)
            {
                j.TargetAngle = Math.PI / 2 * Math.Min(1, i / 1000.0);
                p.Advance(1e-3, null);
            }

            double theta = hinge.Angle, kappa = theta / Band, kappaY = 2 * pp.Yield / (pp.E * Thin);
            double plastic = pp.Yield * W * Thin * Thin / 4 * (1 - kappaY * kappaY / (kappa * kappa) / 3);
            double expectedSet = theta - hinge.Moment / hinge.Stiffness;
            _out.WriteLine($"folded {Deg(theta):F2}°: moment {hinge.Moment:E4} N·m against the section's {plastic:E4}; strain {hinge.Strain:P1}; set {Deg(hinge.SetAngle):F2}°");
            Assert.True(hinge.Yielded);
            ValidationRecord.Row("hinge.plastic", plastic * 1000, hinge.Moment * 1000, "mN·m", 3);   // [d21-1b]
            Assert.InRange(hinge.Moment / plastic, 0.99, 1.01);

            // let go slowly, as a finger does (let go at once, the lid swings back past its set and yields the band the
            // other way: 72° instead of 76°)
            for (int i = 1; i <= 1000; i++)
            {
                j.MaxTorque = 0.05 * (1 - i / 1000.0);
                p.Advance(1e-3, null);
            }

            j.Drive = JointDrive.None;
            j.MaxTorque = double.PositiveInfinity;
            for (int i = 0; i < 500; i++) p.Advance(1e-3, null);
            _out.WriteLine($"let go: rests at {Deg(hinge.Angle):F2}° (springs back by M/k to {Deg(expectedSet):F2}°)");
            ValidationRecord.Cells("hinge.set", new ValidationRecord.Cell(Deg(expectedSet), "0.00", "°"), new ValidationRecord.Cell(Deg(hinge.Angle), "0.00", "°"),   // [d21-1b]
                new ValidationRecord.Cell(Deg(hinge.Angle) - Deg(expectedSet), "+0.00", "°"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(Deg(hinge.Angle), Deg(expectedSet) - 0.5, Deg(expectedSet) + 0.5);
            Assert.InRange(Deg(hinge.Angle), 70, 80);

            // folded on, the lid meets the other half's upper face (pressed with no more than a fingertip's 0.1 N·m)
            j.Drive = JointDrive.Position;
            j.MaxTorque = 0.1;
            double open = 180;
            for (int i = 1; i <= 1500; i++)
            {
                j.TargetAngle = expectedSet + (200 * Math.PI / 180 - expectedSet) * Math.Min(1, i / 1000.0);
                p.Advance(1e-3, null);
                if (i > 1100) open = Math.Min(open, Deg(hinge.Angle));
            }

            _out.WriteLine($"driven toward 200°: stops at {Deg(hinge.Angle):F1}°, strain {hinge.Strain:P1}, broken {hinge.Broken}; closed, it stays at {open:F1}° or more");
            Assert.InRange(Deg(hinge.Angle), 178, 181);
            Assert.InRange(open, 177, 181);   // [mentese-sekme] it slammed shut and opened by up to 29° over and over

            Assert.False(hinge.Broken, "polypropylene folds flat without tearing");
        }

        /// <summary>
        /// [canli-mentese] A PLA band of the same size tears where its outer layer passes PLA's elongation at break (6 %):
        /// θ = 2·L·ε/t = 25.8°. Its pieces come apart.
        /// </summary>
        [Fact]
        public void APlaBandTearsWhereItsOuterLayerPassesItsElongation()
        {
            var (p, _, hinge, _) = Strip("PLA", gravity: false);
            var pla = StructuralMaterial.For("PLA");
            var j = hinge.Joint;
            j.Drive = JointDrive.Position;
            j.Stiffness = 5;
            j.Damping = 0.005;
            double tore = double.NaN;
            PhysicsEvent? torn = null;
            for (int i = 1; i <= 1200 && !hinge.Broken; i++)
            {
                j.TargetAngle = Math.PI / 2 * Math.Min(1, i / 1000.0);
                p.Advance(1e-3, null);
                if (hinge.Broken) tore = hinge.Angle;
                torn ??= p.Scene.PendingEvents.FirstOrDefault(e => e.Code == EventCodes.LivingHingeTorn);
            }

            double expected = 2 * Band * pla.Elongation / Thin;
            _out.WriteLine($"tore at {Deg(tore):F2}° (2·L·ε/t = {Deg(expected):F2}°): {torn?.English}");
            Assert.Equal("tore", hinge.BrokenBy);
            Assert.NotNull(torn);
            Assert.True(j.Broken);
            ValidationRecord.Cells("hinge.tear", new ValidationRecord.Cell(Deg(expected), "0.00", "°"), new ValidationRecord.Cell(Deg(tore), "0.00", "°"),   // [d21-1b]
                new ValidationRecord.Cell(Deg(tore) - Deg(expected), "+0.00", "°"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(Deg(tore), Deg(expected), Deg(expected) + 0.5);
        }

        /// <summary>
        /// [canli-mentese] An ABS band folded to 60° and back again and again (5 % outer strain each way past its yield)
        /// cracks through by fatigue after as many folds as ABS's strain-life gives at that amplitude (a few); a polypropylene
        /// band folded the same way is not hurt. On polypropylene's strain-life, a 0.4 mm band folded flat (180°) lasts the
        /// design guides' million folds and one 0.8 mm thick a thousand or so.
        /// </summary>
        [Fact]
        public void AnAbsBandFoldedOverAndOverCracksAfterItsStrainLife()
        {
            (LivingHinge Hinge, double Seconds) Fold(string material)
            {
                var (p, _, hinge, _) = Strip(material, gravity: false);
                var j = hinge.Joint;
                j.Drive = JointDrive.Position;
                j.Stiffness = 5;
                j.Damping = 0.005;
                double t = 0;
                for (int i = 1; i <= 4000 && !hinge.Broken; i++)
                {
                    t = i * 1e-3;
                    j.TargetAngle = Math.PI / 6 * (1 - Math.Cos(2 * Math.PI * t / 0.4));   // 0 → 60° → 0 every 0.4 s
                    p.Advance(1e-3, null);
                }

                return (hinge, t);
            }

            var (abs, seconds) = Fold("ABS");
            double life = Fatigue.StrainLife(StructuralMaterial.For("ABS"), abs.PeakStrain / 2);
            _out.WriteLine($"ABS: {abs.BrokenBy} after {abs.Cycles:F1} folds ({seconds:F2} s), peak strain {abs.PeakStrain:P1}: its strain-life {life:F2} folds");
            Assert.Equal("fatigue", abs.BrokenBy);
            Assert.InRange(life, 2, 8);
            ValidationRecord.Cells("hinge.fatigue", new ValidationRecord.Cell(life, "0.00"), new ValidationRecord.Cell(abs.Cycles, "0.0"),   // [d21-1b]
                new ValidationRecord.Cell(abs.Cycles - life, "+0.00"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(abs.Cycles, life - 0.75, life + 0.75);

            var (pp, _) = Fold("PP");
            _out.WriteLine($"PP: {pp.Cycles:F1} folds, damage {pp.Damage:E2}, broken {pp.Broken}");
            Assert.False(pp.Broken);
            Assert.InRange(pp.Cycles, 9.5, 10.5);
            Assert.True(pp.Damage < 1e-4);

            var material = StructuralMaterial.For("PP");
            double flat = Fatigue.StrainLife(material, Thin * Math.PI / (2 * Band) / 2), thick = Fatigue.StrainLife(material, 0.0008 * Math.PI / (2 * Band) / 2);
            _out.WriteLine($"PP folded flat: 0.4 mm lasts {flat:E2} folds, 0.8 mm {thick:E2}");
            Assert.InRange(flat, 1e6, 3e6);
            Assert.InRange(thick, 300, 5000);
        }

        /// <summary>
        /// [canli-mentese] A recording keeps the folded pieces (the replay folds the part as it was) and each band's fold,
        /// moment, strain and fatigue; the pieces are drawn meeting at the band, each its whole length.
        /// </summary>
        [Fact]
        public void ARecordingKeepsTheFoldedPiecesAndTheBands()
        {
            var w = new WorldDocument();
            var strip = w.AddBody("box", L, W, T, new WorldPose { Z = 0.5 }, "PP");
            strip.MassKg = StructuralMaterial.For("PP").Density * L * W * T;
            strip.IsStatic = true;
            strip.Parameters[WorldPhysics.HingeAtKey] = "-0.02; 0.02";   // two bands: three pieces
            var sizes = WorldPhysics.FlexPieceSizes(strip)!;
            Assert.Equal(new[] { 0.02, 0.04, 0.02 }, sizes.Select(s => Math.Round(s.X, 9)).ToArray());
            var p = WorldPhysics.Build(w, Geometry, null);
            Assert.Equal(2, p.LivingHingesOf(strip.Id)!.Count);
            var drawn = p.FlexPiecesLocal(strip.Id)!;
            Assert.Equal(-0.03, drawn[0].Position.X, 9);   // the drawn pieces' middles, though their solids stop short of the bands
            Assert.Equal(0.03, drawn[2].Position.X, 9);
            var store = new RobotTwin.CoreSim.Analysis.Recording.ChannelStore();
            var poses = RobotTwin.CoreSim.Analysis.AnalysisRun.PoseRecorder(w, store);
            for (int i = 0; i < 600; i++)
            {
                p.Advance(1e-3, null);
                if (i % 100 != 99) continue;
                store.BeginSample(p.Scene.Time);
                RobotTwin.CoreSim.Analysis.AnalysisRun.RecordPoses(p, store, poses, w);
            }

            int last = store.Count - 1;
            var recorded = RobotTwin.CoreSim.Analysis.AnalysisRun.RecordedFlexPieces(store, strip.Id, last)!;
            var live = p.FlexPiecesLocal(strip.Id)!;
            Assert.Equal(3, recorded.Count);
            for (int i = 0; i < live.Count; i++) Assert.True((live[i].Position - recorded[i].Position).Length < 1e-12);
            var second = p.LivingHingesOf(strip.Id)![1];
            Assert.Equal(second.Angle * 180 / Math.PI, store.Find("hinge/" + strip.Id + "/2/angle")![last], 9);
            Assert.Equal(second.Moment, store.Find("hinge/" + strip.Id + "/2/moment")![last], 9);
            Assert.True(second.Angle < 0, "the free piece sags");
        }

        /// <summary>
        /// [canli-mentese] Rainflow counted as the strain comes: a fold and back is one cycle, a small wobble inside a big
        /// fold does not split it, and the damage is the cycles' over their strain-life.
        /// </summary>
        [Fact]
        public void TheStrainIsCountedIntoCyclesAsItComes()
        {
            var m = StructuralMaterial.For("ABS");
            var c = new StrainCycles(m);
            foreach (double v in new[] { 0.0, 0.05, 0.1, 0.05, 0.0, 0.05, 0.1, 0.05, 0.0 }) c.Add(v);
            Assert.Equal(2, c.Cycles, 9);
            Assert.Equal(2 / Fatigue.StrainLife(m, 0.05), c.Damage, 9);

            // a wobble 0.06 → 0.05 → 0.08 on the way up: a small cycle, the big fold still 0 → 0.1
            var d = new StrainCycles(m);
            foreach (double v in new[] { 0.0, 0.06, 0.05, 0.1, 0.0 }) d.Add(v);
            Assert.Equal(1 / Fatigue.StrainLife(m, 0.005) + 1 / Fatigue.StrainLife(m, 0.05), d.Damage, 9);
        }
    }
}
