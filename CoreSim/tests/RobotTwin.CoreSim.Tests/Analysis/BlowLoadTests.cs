using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [darbe-yuku] A blow's force is its own, for as long as it lasts, not a mean over the step it fell in; and the part it strikes
    /// answers with its own swing.
    /// </summary>
    public sealed class BlowLoadTests
    {
        private readonly ITestOutputHelper _out;

        public BlowLoadTests(ITestOutputHelper output) => _out = output;

        private static AnalysisSettings Settings(WorldDocument w, AccuracyPreset accuracy, double duration = 0.4) => new AnalysisSettings
        {
            Preset = AnalysisPreset.Custom, Duration = duration, OutputRate = 200, Accuracy = accuracy, Firmware = false, Stress = true, StressObjects = w.Objects.Select(o => o.Id).ToList(),
            StressInstants = 12, StressTargetCells = 400, StressMethod = "tet"
        };

        private static LoadSample Hardest(AnalysisResult r, string id) => r.Loads[id].OrderByDescending(l => l.Magnitude).First();

        /// <summary>[render-bellek] What a run's solves took goes back to the system: the call asked for a collection the runtime refuses, and nothing did.</summary>
        [Fact]
        public void ARunsMemoryGoesBack()
        {
            const int block = 1 << 20;
            static void Fill()
            {
                var arrays = new List<double[]>();
                for (int i = 0; i < 40; i++) arrays.Add(new double[block]);
                GC.KeepAlive(arrays);
            }

            Fill();
            long before = GC.GetGCMemoryInfo().TotalCommittedBytes;
            Fill();
            AnalysisRun.ReturnMemory();
            long after = GC.GetGCMemoryInfo(GCKind.FullBlocking).TotalCommittedBytes;
            _out.WriteLine($"{before / 1e6:0} MB, {after / 1e6:0} MB after");
            Assert.True(after < 200e6 + GC.GetTotalMemory(false) * 2, $"{after / 1e6:0} MB kept, {GC.GetTotalMemory(false) / 1e6:0} MB alive");
        }

        /// <summary>
        /// [render-bellek] A mass that strikes a body of three modes, once or as the body swings back into it: pressed and long after, each mode
        /// is where the same law stepped ten times finer has it, and of the time after the push no row is kept.
        /// </summary>
        [Theory]
        [InlineData(0.02, 0.35, 0.02)]
        [InlineData(0.2, 0.1, 0.4)]
        [InlineData(1.5, 0.1, 0.6)]
        public void ABodyStruckSwingsOnByItself(double mass, double low, double pressed)
        {
            double[] own = { 2 * Math.PI * 150, 2 * Math.PI * 900, 2 * Math.PI * 4000 }, takes = { 3 * low / 0.35, 2, 1.5 };
            const double speed = 1, spring = 4e6;
            double force = speed * Math.Sqrt(spring * mass), lasts = Math.PI * Math.Sqrt(mass / spring);
            var held = own.Select((w, i) => takes[i] * force / (w * w)).ToArray();
            double give = own.Select((w, i) => takes[i] * takes[i] / (w * w)).Sum() + 1e-8, k = 1 / (1 / spring + 1e-8);
            var course = new StressJob.Course(0, lasts, own, held, speed, mass, force, give, spring, 1);

            double h = 2 * Math.PI / own[2] / 2000, x = 0, v = speed, last = 0, end = 3 * course.Until, worst = 0;
            double[] q = new double[3], qd = new double[3], most = new double[3], off = new double[3];
            int touches = 0;
            bool on = false;
            for (int s = 1; s * h < end; s++)
            {
                double f = k * Math.Max(0, x - q.Select((y, i) => takes[i] * y).Sum());
                if (f > 0 && !on) touches++;
                on = f > 0;
                if (on) last = s * h;
                v -= f / mass * h;
                x += v * h;
                for (int i = 0; i < 3; i++)
                {
                    qd[i] += (takes[i] * f - own[i] * own[i] * q[i]) * h;
                    q[i] += qd[i] * h;
                    most[i] = Math.Max(most[i], Math.Abs(q[i]));
                }

                if (s % 97 != 0) continue;
                Assert.True(course.Raw(s * h, out double share, out var ways));
                worst = Math.Max(worst, Math.Abs(share - f / force));
                for (int i = 0; i < 3; i++) off[i] = Math.Max(off[i], Math.Abs(ways[i] - q[i]));
            }

            _out.WriteLine($"{touches} touches, the last at {last * 1000:0.00} ms of {course.Until * 1000:0.0}; share off {worst:0.000}, modes off {string.Join(" ", off.Select((o, i) => (o / most[i]).ToString("0.0000")))}; {course.Kept} numbers");
            Assert.True(last < pressed * end);
            Assert.True(worst < 0.1);   // the march gives a step's force as it stood at its start
            for (int i = 0; i < 3; i++) Assert.True(off[i] < 0.05 * most[i], $"mode {i}: {off[i] / most[i]}");
            Assert.True(course.Kept < 4 * (last / (2 * Math.PI / own[2] / 40) + 10) * 4);
        }

        /// <summary>
        /// A free bar struck on its middle by half a sine, as short as its first bending swing, shorter and longer: its far side's largest
        /// stress against beam theory's modes (Euler–Bernoulli, free ends) over what the same push held gives, F·L/8 at the middle.
        /// </summary>
        [Theory]
        [InlineData(0.3)]
        [InlineData(0.8)]
        [InlineData(2.5)]
        public void AFreeBarStruckOnItsMiddleSwingsAsBeamTheorySays(double swings)
        {
            const double L = 0.3, b = 0.01, F = 1000;
            var steel = StructuralMaterial.For("ÇELİK");
            double ei = steel.E * b * b * b * b / 12, mass = steel.Density * b * b, f1 = 4.730040745 * 4.730040745 / (2 * Math.PI * L * L) * Math.Sqrt(ei / mass), lasts = swings / f1;

            // beam theory: the symmetric free–free modes, φ at the middle and EI·φ″ there
            double Moment(double t)
            {
                double m = F * L / 8 * LoadSample.Pulse(t, lasts);
                foreach (double z in new[] { 4.730040745, 10.99560784, 17.27875966, 23.5619449, 29.8451302 })
                {
                    double s = (Math.Cosh(z) - Math.Cos(z)) / (Math.Sinh(z) - Math.Sin(z)), h = z / 2, w = z * z / (L * L) * Math.Sqrt(ei / mass);
                    double at = Math.Cosh(h) + Math.Cos(h) - s * (Math.Sinh(h) + Math.Sin(h)), bent = Math.Cosh(h) - Math.Cos(h) - s * (Math.Sinh(h) - Math.Sin(h));
                    // ∫φ² = L for these shapes; a mode's own share of the moment is −EI·φ″·q
                    double q = at * F / (mass * L * w * w), ahead = Swung(w, t) - LoadSample.Pulse(t, lasts);
                    m += -ei * bent * z * z / (L * L) * q * ahead;
                }

                return m;
            }

            double Swung(double w, double t)
            {
                // ẍ + w²x = w²·sin(πt/T), stepped finely: no closed form shared with the code under test
                double x = 0, v = 0, h = t / 4000;
                for (int i = 0; i < 4000; i++)
                {
                    double g = LoadSample.Pulse((i + 0.5) * h, lasts);
                    v += (g - x) * w * w * h / 2;
                    x += v * h;
                    v += (g - x) * w * w * h / 2;
                }

                return x;
            }

            double most = 0, until = lasts + 1 / f1;
            for (int k = 1; k <= 400; k++) most = Math.Max(most, Math.Abs(Moment(until * k / 400)));
            double theory = most * 6 / (b * b * b), held = F * L / 8 * 6 / (b * b * b);

            var part = new PartGeometry { ObjectId = "O1", Name = "çubuk", Solid = Solid.Box(new Vec3(L, b, b)), MaterialName = "ÇELİK", Size = new Vec3(L, b, b) * 0.5, Mass = mass * L };
            var ls = new LoadSample { Time = 1, Mass = part.Mass, BlowAt = lasts / 2 };
            ls.Touches.Add(-Vec3.UnitZ);
            foreach (double y in new[] { -b / 2, b / 2 })
            {
                ls.Loads.Add((new Vec3(0, y, b / 2), -Vec3.UnitZ * (F / 2), LoadSample.KindContact));
                ls.TouchOf.Add(1);
                ls.Blows.Add(new LoadSample.Blow(-Vec3.UnitZ * (F / 2), lasts, 0));
            }

            var r = StressJob.Run(part, new AnalysisSettings { StressMethod = "auto", StressElementSize = 0.005, StressInstants = 1 }, new[] { ls }, default);
            Assert.Equal("tet", r.Method);   // a slender part's swing is solved on its mesh
            int far = Enumerable.Range(0, r.Nodes.Length / 3).OrderBy(n => Math.Abs(r.Nodes[3 * n]) + Math.Abs(r.Nodes[3 * n + 1]) + Math.Abs(r.Nodes[3 * n + 2] + b / 2)).First();
            double got = r.Frames[0].VonMises[far];
            _out.WriteLine($"{swings} swings ({lasts * 1e6:0} µs of {1e6 / f1:0}): {got / 1e6:0.0} MPa, beam theory {theory / 1e6:0.0}; held {held / 1e6:0.0}");
            _out.WriteLine(string.Join(Environment.NewLine, r.Notes.Where(n => n.StartsWith("Darbe"))));
            ValidationRecord.Row($"fem.blow-{swings:0.0}".Replace(',', '.'), theory / 1e6, got / 1e6, "MPa", 1);
            Assert.InRange(got / theory, 0.95, 1.05);
        }

        /// <summary>
        /// A free bar that comes down flat with its middle on an edge: it bends before the edge can stop it, so it is pressed less and for
        /// longer than a rigid one. Its far side's largest stress against a beam's modes on the contact's spring, stepped here by themselves.
        /// </summary>
        [Theory]
        [InlineData(2e5)]
        [InlineData(2e6)]
        public void ABarLandingOnAnEdgeGivesWayAsABeamOnASpringDoes(double spring)
        {
            const double L = 0.3, b = 0.02, t = 0.006, V = 2;
            var steel = StructuralMaterial.For("ÇELİK");
            double ei = steel.E * b * t * t * t / 12, line = steel.Density * b * t, mass = line * L, lasts = Math.PI * Math.Sqrt(mass / spring), rigid = V * Math.Sqrt(spring * mass);

            var z = new[] { 4.730040745, 10.99560784, 17.27875966, 23.5619449, 29.8451302, 36.1283155, 42.4115008 };
            var w = z.Select(x => x * x / (L * L) * Math.Sqrt(ei / line)).ToArray();
            double S(double x) => (Math.Cosh(x) - Math.Cos(x)) / (Math.Sinh(x) - Math.Sin(x));
            var at = z.Select(x => (Math.Cosh(x / 2) + Math.Cos(x / 2) - S(x) * (Math.Sinh(x / 2) + Math.Sin(x / 2))) / Math.Sqrt(mass)).ToArray();
            var bent = z.Select(x => (Math.Cosh(x / 2) - Math.Cos(x / 2) - S(x) * (Math.Sinh(x / 2) - Math.Sin(x / 2))) / Math.Sqrt(mass) * x * x / (L * L)).ToArray();
            double h = 2e-8, d = 0, v = V, theory = 0, most = 0;
            var q = new double[z.Length];
            var qd = new double[z.Length];
            for (int s = 0; s < 1_000_000; s++)
            {
                double deep = d - Enumerable.Range(0, z.Length).Sum(i => at[i] * q[i]), f = spring * Math.Max(0, deep), m = f * L / 8;
                most = Math.Max(most, f);
                v -= f / mass * h;
                d += v * h;
                for (int i = 0; i < z.Length; i++)
                {
                    qd[i] += (at[i] * f - w[i] * w[i] * q[i]) * h;
                    q[i] += qd[i] * h;
                    m += -ei * bent[i] * (q[i] - at[i] * f / (w[i] * w[i]));
                }

                theory = Math.Max(theory, Math.Abs(m) * 6 / (b * t * t));
            }

            var part = new PartGeometry { ObjectId = "O1", Name = "çubuk", Solid = Solid.Box(new Vec3(L, b, t)), MaterialName = "ÇELİK", Size = new Vec3(L, b, t) * 0.5, Mass = mass };
            var ls = new LoadSample { Time = 1, Mass = part.Mass, BlowAt = lasts / 2 };
            ls.Touches.Add(Vec3.UnitZ);
            foreach (double y in new[] { -b / 2, b / 2 })
            {
                ls.Loads.Add((new Vec3(0, y, -t / 2), Vec3.UnitZ * (rigid / 2), LoadSample.KindContact));
                ls.TouchOf.Add(1);
                ls.Blows.Add(new LoadSample.Blow(Vec3.UnitZ * (rigid / 2), lasts, 0, V, mass / 2));
            }

            var r = StressJob.Run(part, new AnalysisSettings { StressMethod = "auto", StressElementSize = 0.005, StressInstants = 1 }, new[] { ls }, default);
            int far = Enumerable.Range(0, r.Nodes.Length / 3).OrderBy(n => Math.Abs(r.Nodes[3 * n]) + Math.Abs(r.Nodes[3 * n + 1]) + Math.Abs(r.Nodes[3 * n + 2] - t / 2)).First();
            double got = r.Frames[0].VonMises[far];
            _out.WriteLine($"spring {spring:0.0e0}: {got / 1e6:0.0} MPa, beam theory {theory / 1e6:0.0}; pressed {most:0} N, rigid {rigid:0} N for {lasts * 1e6:0} µs ({rigid * L / 8 * 6 / (b * t * t) / 1e6:0} MPa)");
            _out.WriteLine(string.Join(Environment.NewLine, r.Notes.Where(n => n.StartsWith("Darbe"))));
            ValidationRecord.Row(spring < 1e6 ? "fem.blow-soft" : "fem.blow-hard", theory / 1e6, got / 1e6, "MPa", 1);
            Assert.InRange(got / theory, 0.93, 1.07);
        }

        /// <summary>
        /// A steel ball on a steel plate: the load on both is Hertz's peak (Johnson, Contact Mechanics, 11.2), whatever the step; what
        /// lies under the plate has not felt it by then; and the stress is the same at every step.
        /// </summary>
        [Fact]
        public void ABallsBlowIsHertzsPeakAtEveryStep()
        {
            var loads = new List<double>();
            var stress = new List<double>();
            foreach (var accuracy in new[] { AccuracyPreset.Fast, AccuracyPreset.Fine })
            {
                var w = new WorldDocument();
                var plate = w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose(), "ÇELİK");
                var ball = w.AddBody("sphere", 0.03, 0.03, 0.03, new WorldPose { X = 0.02, Z = 0.12 }, "ÇELİK");
                var r = AnalysisRun.Run(w, Settings(w, accuracy, 0.2));
                var on = Hardest(r, plate.Id);
                var blow = on.Blows.Where(x => x.Time > 0).OrderByDescending(x => x.Force.Length).First();
                var steel = StructuralMaterial.For("ÇELİK");
                double v = Math.Sqrt(2 * 9.81 * 0.1), m1 = r.Loads[ball.Id][0].Mass, m2 = on.Mass, m = m1 * m2 / (m1 + m2), es = steel.E / (1 - steel.Nu * steel.Nu) / 2;
                double deep = Math.Pow(15 * m * v * v / (16 * es * Math.Sqrt(0.015)), 0.4), peak = 4.0 / 3 * es * Math.Sqrt(0.015) * Math.Pow(deep, 1.5);
                double under = on.Loads.Where(l => l.Point.Z < 0).Sum(l => l.Force.Z);
                loads.Add(blow.Force.Length);
                stress.Add(r.Stress.First(s => s.ObjectId == plate.Id).Critical!.MaxVonMises);
                _out.WriteLine($"{accuracy}: {blow.Force.Length:0} N for {blow.Time * 1e6:0} µs (Hertz {peak:0}); under the plate {under:0} N; {stress[^1] / 1e6:0.0} MPa");
                Assert.InRange(blow.Force.Length / peak, 0.95, 1.08);   // the plate is struck off its middle: it turns, and is lighter there
                Assert.InRange(under, 0, 0.25 * peak);
                Assert.Equal(on.Loads.Count, on.Blows.Count);
            }

            Assert.InRange(loads[0] / loads[1], 0.98, 1.02);
            Assert.InRange(stress[0] / stress[1], 0.95, 1.05);
        }

        /// <summary>A box landing on two corners, one a millisecond after the other: in a long step both fall in it, in short ones in two; the stress is the same.</summary>
        [Fact]
        public void TwoCornersLandingInTurnStrainABoxTheSameAtEveryStep()
        {
            var stress = new List<double>();
            foreach (var accuracy in new[] { AccuracyPreset.Fast, AccuracyPreset.Standard, AccuracyPreset.Reference })
            {
                var w = new WorldDocument();
                var box = w.AddBody("box", 0.1, 0.05, 0.03, new WorldPose { Z = 0.5, Roll = 20, Pitch = 10 }, "PLA");
                var r = AnalysisRun.Run(w, Settings(w, accuracy));
                stress.Add(r.Stress[0].Critical!.MaxVonMises);
                var on = Hardest(r, box.Id);
                _out.WriteLine($"{accuracy}: {stress[^1] / 1e6:0.00} MPa, {on.Magnitude:0} N; {string.Join("; ", on.Blows.Where(b => b.Time > 0).Select(b => $"{b.Force.Length:0} N from {b.From * 1e3:0.00} ms"))}");
                // the corners are on the box, where it is when its loads are written
                Assert.All(on.Loads.Where((_, k) => on.TouchOf[k] > 0), l => Assert.InRange(Math.Abs(l.Point.Z), 0.0145, 0.0155));
            }

            Assert.InRange(stress.Max() / stress.Min(), 1, 1.05);
        }

        /// <summary>A light tap on a part that carries a lot: what it carries is not multiplied as the tap is.</summary>
        [Fact]
        public void ATapDoesNotMultiplyWhatAPartCarries()
        {
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.1, 0.1, 0.05, new WorldPose(), "ALÜMİNYUM");
            w.AddBody("box", 0.1, 0.1, 0.2, new WorldPose { Z = 0.05 }, "ÇELİK");   // 15.7 kg on it
            w.AddBody("sphere", 0.01, 0.01, 0.01, new WorldPose { Z = 0.35 }, "ÇELİK");
            var r = AnalysisRun.Run(w, Settings(w, AccuracyPreset.Standard, 0.4));
            double carried = r.Loads[block.Id].Last().Magnitude, most = r.Loads[block.Id].Where(l => l.Time > 0.05).Max(l => l.Magnitude);
            _out.WriteLine($"carries {carried:0} N, hardest {most:0} N");
            Assert.InRange(most / carried, 1, 1.5);
        }

        /// <summary>A light stiff part's blow has the same peak at any substep, half a sine's over its own contact time.</summary>
        [Fact]
        public void ALightPartsBlowDoesNotHangOnTheSubstep()
        {
            var peaks = new List<double>();
            foreach (double substep in new[] { 1e-3, 2.5e-4, 5e-5 })
            {
                var w = new WorldDocument();
                var chip = w.AddBody("box", 0.006, 0.006, 0.004, new WorldPose { Z = 0.2 }, "ÇELİK");
                using var run = new WorldRunner(w, new RunnerOptions { Firmware = false }, null);
                var scene = run.Physics!.Scene;
                scene.MaxSubstep = substep;
                var body = scene.FindBody(chip.Id)!;
                double peak = 0, lasts = 0, impulse = 0;
                for (int i = 0; i < 300; i++)
                {
                    run.Step(1e-3);
                    if (body.PeakImpactForce > peak) (peak, lasts, impulse) = (body.PeakImpactForce, body.PeakImpactDuration, body.PeakImpactImpulse);
                }

                _out.WriteLine($"{substep * 1e6:0} µs: {peak:0.0} N for {lasts * 1e6:0} µs, {impulse * 1e3:0.000} mN·s");
                Assert.Equal(Math.PI / 2 * impulse / lasts, peak, 6);
                peaks.Add(peak);
            }

            Assert.InRange(peaks.Max() / peaks.Min(), 1, 1.1);
        }

        /// <summary>
        /// A body that lands on a light foot fixed under it strikes as it does in one piece: its blow was timed by the foot's own gram,
        /// and pressed ten times as hard.
        /// </summary>
        [Fact]
        public void ALightFootStrikesWithWhatStandsOnIt()
        {
            var got = new List<(double Force, double Time)>();
            foreach (bool apart in new[] { false, true })
            {
                var w = new WorldDocument();
                var foot = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { Z = 0.2 }, "PLA");
                var block = w.AddBody("box", 0.06, 0.06, 0.06, new WorldPose { Z = 0.21 }, "ÇELİK");
                if (apart) w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = foot.Id, ObjectB = block.Id, AnchorZ = 0.21 });
                else w.Objects.Remove(foot);
                if (!apart) block.Material = "PLA";
                if (!apart) block.MassKg = 0.06 * 0.06 * 0.06 * 7850 + 0.00124;
                using var run = new WorldRunner(w, new RunnerOptions { Firmware = false }, null);
                var body = run.Physics!.Scene.FindBody(apart ? foot.Id : block.Id)!;
                double force = 0, lasts = 0, impulse = 0;
                for (int i = 0; i < 800 && !(force > 0); i++)
                {
                    run.Step(5e-4);
                    if (body.PeakImpactForce > force) (force, lasts, impulse) = (body.PeakImpactForce, body.PeakImpactDuration, body.PeakImpactImpulse);
                }

                _out.WriteLine($"{(apart ? "on a foot" : "in one")}: {force:0} N for {lasts * 1e6:0} µs, {impulse * 1e3:0.0} mN·s");
                got.Add((force, lasts));
            }

            Assert.InRange(got[1].Time / got[0].Time, 0.7, 1.4);
            Assert.InRange(got[1].Force / got[0].Force, 0.7, 1.4);
        }

        /// <summary>A saved run keeps its loads' blows.</summary>
        /// <summary>
        /// [darbe-levha] A 20 mm steel ball dropped 50 mm on a flexible steel plate: Hertz's contact on a plate that runs from a force at F/Z,
        /// Z = 8·√(D·ρ·h), stepped here (Zener 1941). A plate a millimetre thick takes a nineteenth of the blow on a thick block.
        /// </summary>
        [Theory]
        [InlineData(0.001)]
        [InlineData(0.003)]
        [InlineData(0.006)]
        public void AThinPlateRunsFromABallsBlow(double thickness)
        {
            var w = new WorldDocument();
            var plate = w.AddBody("box", 0.3, 0.3, thickness, new WorldPose { Z = 0.5 }, "ÇELİK");
            plate.IsStatic = true;
            plate.Parameters[WorldPhysics.FlexKey] = "1";
            var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { Z = 0.5 + thickness / 2 + 0.01 + 0.05 }, "ÇELİK");
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.Single(b => b.Id == ball.Id);
            double force = 0, v = 0, m = body.Mass;
            for (int i = 0; i < 1200 && force == 0; i++)
            {
                p.Advance(1e-4, null);
                (force, v) = (body.PeakImpactForce, body.PeakImpactSpeed);
            }

            var steel = StructuralMaterial.For("ÇELİK");
            double z = 8 * Math.Sqrt(steel.E * Math.Pow(thickness, 3) / (12 * (1 - steel.Nu * steel.Nu)) * steel.Density * thickness);
            double k = 4.0 / 3 * steel.E / (2 * (1 - steel.Nu * steel.Nu)) * Math.Sqrt(0.01), pressed = 0, speed = v, peak = 0, hard = 0;
            for (int hardOne = 0; hardOne < 2; hardOne++)
            {
                (pressed, speed) = (0, v);
                for (double t = 0; t < 2e-4 && pressed >= 0; t += 2e-9)
                {
                    double f = k * Math.Pow(pressed, 1.5);
                    if (hardOne == 1) hard = Math.Max(hard, f);
                    else peak = Math.Max(peak, f);
                    speed -= f / m * 2e-9;
                    pressed += (speed - (hardOne == 1 ? 0 : f / z)) * 2e-9;
                }
            }

            _out.WriteLine($"{thickness * 1000} mm: {force:F0} N at {v:F2} m/s; Zener's {peak:F0}, on a thick block {hard:F0}, Z·v {z * v:F0}");
            Assert.InRange(force / peak, 0.85, 1.15);
        }

        [Fact]
        public void ASavedRunKeepsItsBlows()
        {
            var r = new AnalysisResult();
            var ls = new LoadSample { Time = 0.5, BlowAt = 1e-4 };
            ls.Loads.Add((Vec3.UnitX, Vec3.UnitZ * 80, LoadSample.KindContact));
            ls.TouchOf.Add(1);
            ls.Touches.Add(Vec3.UnitZ);
            ls.Blows.Add(new LoadSample.Blow(Vec3.UnitZ * 100, 3e-4, 5e-5, 2, 0.03));
            r.Loads["O1"] = new List<LoadSample> { ls };
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-blow-" + Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path).Loads["O1"].Single();
                Assert.Equal(1e-4, back.BlowAt);
                Assert.Equal(new LoadSample.Blow(Vec3.UnitZ * 100, 3e-4, 5e-5, 2, 0.03), back.Blows.Single());
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }
    }
}
