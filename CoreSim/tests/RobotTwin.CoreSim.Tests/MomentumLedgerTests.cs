using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [enerji-momentum] The bodies' momentum books: free bodies colliding keep their total, a box falling onto the floor
    /// takes from gravity what the floor gives back, a pendulum on a fixed bearing and a car on its wheels leave nothing
    /// unbooked.
    /// </summary>
    public class MomentumLedgerTests
    {
        private readonly ITestOutputHelper _out;

        public MomentumLedgerTests(ITestOutputHelper output) => _out = output;

        private void Print(string label, MomentumBalance m)
        {
            _out.WriteLine($"{label}: Δp {m.NowLinear - m.StartLinear}, unbooked {m.UnaccountedLinear} N·s of {m.TotalLinear:G4}; ΔL {m.NowAngular - m.StartAngular}, unbooked {m.UnaccountedAngular} of {m.TotalAngular:G4}");
            foreach (var (s, l, a) in m.Sources.Where(x => x.Linear.Length > 0 || x.Angular.Length > 0)) _out.WriteLine($"   {s}: {l} N·s, {a} N·m·s");
        }

        [Fact]
        public void FreeBodiesCollidingKeepTheirMomentum()
        {
            var scene = new PhysicsScene { Gravity = Vec3.Zero };
            var a = scene.AddBody(SceneBody.Box("a", new Vec3(0.05, 0.05, 0.05), 1.0, new Vec3(0, 0, 1)));
            var b = scene.AddBody(SceneBody.Box("b", new Vec3(0.05, 0.05, 0.05), 3.0, new Vec3(0.3, 0.02, 1)));
            a.Velocity = new Vec3(2, 0, 0);
            a.AngularVelocity = new Vec3(0, 0, 3);
            var start = scene.BodiesMomentum();
            for (int i = 0; i < 400; i++) scene.Step(1e-3);
            var end = scene.BodiesMomentum();
            _out.WriteLine($"p {start.Linear} → {end.Linear}; L {start.Angular} → {end.Angular}; b moves {b.Velocity}");
            Assert.True(b.Velocity.X > 0.1, "they met");
            Assert.InRange((end.Linear - start.Linear).Length, 0, 1e-9);
            // the angular momentum about the origin within 0.1 %: the off-centre hit's impulses, taken at the substep's start
            Assert.InRange((end.Angular - start.Angular).Length, 0, 1e-3 * start.Angular.Length);
            ValidationRecord.Row("mom.free-collision", 0, (end.Linear - start.Linear).Length / start.Linear.Length * 100, "%", 6, 0);
            Assert.InRange(scene.MomentumFrom(MomentumSource.Ground).Length, 0, 0);
        }

        [Fact]
        public void AFallingBoxTakesFromGravityWhatTheFloorGivesBack()
        {
            var w = new WorldDocument();
            var floor = w.AddBody("box", 1, 1, 0.02, new WorldPose());
            floor.IsStatic = true;
            var box = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.3, Roll = 20 }, "ÇELİK");
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            for (int i = 0; i < 1500; i++) r.Step(1e-3);
            var m = r.Physics!.MomentumBalance();
            Print("box", m);
            var gravity = m.Sources.Single(s => s.Source == MomentumSource.Gravity).Linear;
            var ground = m.Sources.Single(s => s.Source == MomentumSource.Ground).Linear;
            Assert.True(ground.Z > 0.8 * -gravity.Z, "the floor gave back what gravity gave, once it stopped");
            Assert.InRange(m.UnaccountedLinear.Length, 0, 1e-6 * m.TotalLinear);
            ValidationRecord.Row("mom.falling-box", 0, m.UnaccountedLinear.Length / m.TotalLinear * 100, "%", 6, 0);
        }

        [Fact]
        public void APendulumOnAFixedBearingLeavesNothingUnbooked()
        {
            var w = WorldExamples.Pendulum(PartLibrary.Default);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            for (int i = 0; i < 2000; i++) r.Step(1e-3);
            var m = r.Physics!.MomentumBalance();
            Print("pendulum", m);
            Assert.InRange(m.UnaccountedLinear.Length, 0, 1e-6 * m.TotalLinear);
            Assert.InRange(m.UnaccountedAngular.Length, 0, 1e-2 * m.TotalAngular);
        }

        [Fact]
        public void ACarOnItsWheelsLeavesNothingUnbooked()
        {
            var w = WorldCatalog.Build("motor-wheel", PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            for (int i = 0; i < 2000; i++) r.Step(1e-3);
            var m = r.Physics!.MomentumBalance();
            Print("motor-wheel", m);
            Assert.InRange(m.UnaccountedLinear.Length, 0, 1e-3 * m.TotalLinear);
        }

        /// <summary>
        /// [enerji-momentum] The cables' own books: each wire's momentum change is what its sources gave it (the solver's
        /// stretch and bending push particle on particle and leave none), and at each plug the wire and the part take equal
        /// and opposite pushes, a hanging wire's weight included and a wire inside a welded car pushing its frame.
        /// </summary>
        [Theory]
        [InlineData("servo-arm")]
        [InlineData("car")]
        public void TheCablesBooksCloseAndTheirPlugsActAndReact(string which)
        {
            var w = which == "car" ? WorldExamples.CarDetailed(PartLibrary.Default) : WorldCatalog.Build(which, PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true });
            for (int i = 0; i < 2000; i++) r.Step(1e-3);
            var m = r.Physics!.MomentumBalance();
            Assert.NotEmpty(m.Cables);
            Vec3 weight = Vec3.Zero, onParts = Vec3.Zero;
            foreach (var c in m.Cables)
            {
                var b = c.Book;
                _out.WriteLine($"{which} {c.CableId}: unbooked {c.Unaccounted.Length * 1e6:F3} µN·s of {c.Total * 1000:F2} mN·s; gap at A {b.GapA.Length * 1e6:F3}, at B {b.GapB.Length * 1e6:F3} µN·s; the parts took {(b.PullA + b.PullB) * 1000} mN·s, its weight {b.Gravity * 1000} mN·s");
                Assert.True(c.Unaccounted.Length <= 1e-4 * c.Total + 1e-9, $"{c.CableId}: {c.Unaccounted.Length} N·s unbooked");
                Assert.True(b.GapA.Length <= 1e-4 * c.Total + 1e-9 && b.GapB.Length <= 1e-4 * c.Total + 1e-9, $"{c.CableId}: the plugs' pushes are not equal and opposite");
                weight += b.Gravity;
                onParts += b.PullA + b.PullB;
            }

            Assert.True(m.UnaccountedLinear.Length <= 1e-3 * m.TotalLinear);
            Assert.True(onParts.Z < -0.05 * -weight.Z, "the parts hold some of the wires' weight");
        }

        [Fact]
        public void TheOutsideRowSplitsByItsSites()
        {
            // a 1 kg box pushed along the floor by a constant 6 N for 1 s (past its static friction: it slides, never sleeps): the push is the Outside row, by its site
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose(), "ÇELİK");
            box.MassKg = 1;
            box.Parameters[WorldPhysics.ConstantForceKey] = "6,0,0";
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            for (int i = 0; i < 1000; i++) r.Step(1e-3);
            var m = r.Physics!.MomentumBalance();
            Print("pushed box", m);
            foreach (var (site, l, a) in m.OutsideSites) _out.WriteLine($"   site {site}: {l} N·s");
            var outside = m.Sources.Single(s => s.Source == MomentumSource.Outside).Linear;
            var push = m.OutsideSites.Single(s => s.Linear.Length > 0).Linear;
            Assert.InRange(outside.X, 5.99, 6.01);   // 6 N for 1 s
            Assert.InRange((outside - push).Length, 0, 1e-3 * outside.Length);
            Assert.InRange(m.UnaccountedLinear.Length, 0, 1e-6 * m.TotalLinear);
        }

        private void Print(MediumBooks l)
        {
            string V(Vec3 v) => $"({v.X * 1000:F3}, {v.Y * 1000:F3}, {v.Z * 1000:F3})";
            _out.WriteLine($"{l.Name}: Δp {V(l.NowLinear - l.StartLinear)} mN·s; gravity {V(l.Gravity)}, moving {V(l.Moving)}, fixed {V(l.Fixed)}, ground {V(l.Ground)}, air {V(l.Air)}, pushed {V(l.Pushed)}, carried {V(l.Carried)}; " +
                           $"unbooked {V(l.Unaccounted)} of {l.Total * 1000:F3}; mass {l.StartMass * 1000:F2} → {l.NowMass * 1000:F2} g (in {l.Added * 1000:F2}, taken {l.Taken * 1000:F2}, boiled {l.Evaporated * 1000:F2}, fallen {l.Fallen * 1000:F2}; unbooked {l.UnaccountedMass * 1000:F4})");
        }

        /// <summary>A closed box of six plates half full of water, drifting in space and jolted from outside.</summary>
        private static (WorldPhysics P, System.Collections.Generic.List<SceneBody> Box) FreeBox(bool divergenceFree = false)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            const double S = 0.06, T = 0.005;
            var parts = new[]
            {
                w.AddBody("box", S + 2 * T, S + 2 * T, T, new WorldPose { Z = 0.5 - S / 2 - T / 2 }, "PLA"),
                w.AddBody("box", S + 2 * T, S + 2 * T, T, new WorldPose { Z = 0.5 + S / 2 + T / 2 }, "PLA"),
                w.AddBody("box", T, S + 2 * T, S, new WorldPose { X = -S / 2 - T / 2, Z = 0.5 }, "PLA"),
                w.AddBody("box", T, S + 2 * T, S, new WorldPose { X = S / 2 + T / 2, Z = 0.5 }, "PLA"),
                w.AddBody("box", S, T, S, new WorldPose { Y = -S / 2 - T / 2, Z = 0.5 }, "PLA"),
                w.AddBody("box", S, T, S, new WorldPose { Y = S / 2 + T / 2, Z = 0.5 }, "PLA"),
            };
            for (int k = 1; k < parts.Length; k++) w.Joints.Add(new WorldJoint { Id = "W" + k, Kind = WorldJointKind.Fixed, ObjectA = parts[k].Id, ObjectB = parts[0].Id });
            var water = w.AddBody("box", S * 0.98, S * 0.98, S * 0.5, new WorldPose { Z = 0.5 - S / 4 }, "PLA");
            water.Name = "Su";
            water.Parameters["liquid"] = "water";
            water.MassKg = 998.2 * S * S * 0.5 * 0.98 * 0.98;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null, new WorldPhysics.LiquidQuality { DivergenceFree = divergenceFree });
            p.Scene.GroundEnabled = false;
            p.Scene.AirDensity = 0;
            return (p, parts.Select(x => p.Scene.FindBody(x.Id)!).ToList());
        }

        /// <summary>
        /// [enerji-momentum] The other side of the liquid's coupling: a box of water drifting in space, jolted, sloshes; what
        /// the water gains is what its walls pushed it (the bodies' liquid push with its sign turned), within a few tenths of
        /// a per cent. The walls' viscous drag is among those pushes: unbooked, 1.9 % of them went to neither side.
        /// [sivi-kose-itis] So is the third wall's push on a particle in a corner of the box (up to 0.3 % of them).
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AJoltedBoxOfWaterInSpaceKeepsItsBooks(bool divergenceFree)
        {
            var (p, box) = FreeBox(divergenceFree);
            foreach (var b in box) b.Velocity = new Vec3(0.3, 0, 0.1);
            for (int i = 0; i < 400; i++)
            {
                p.Advance(1e-3, null);
                if (i == 50) foreach (var b in box) b.Velocity = new Vec3(-0.3, 0.2, 0);   // a jolt from outside
            }

            var m = p.MomentumBalance();
            var l = m.Media.Single();
            Print(l);
            var push = m.OutsideSites.Single(s => s.Site == "sıvı itişi").Linear;
            _out.WriteLine($"the water's push on the box {push.X * 1000:F3}, {push.Y * 1000:F3}, {push.Z * 1000:F3} mN·s");
            Assert.True(l.Moving.Length > 5e-3, "the walls pushed the water");
            Assert.InRange(l.Unaccounted.Length, 0, 0.0025 * l.Total);
            Assert.InRange((l.Moving + push).Length, 0, 0.005 * l.Moving.Length);   // equal and opposite
            Assert.Equal(0, l.Gravity.Length);
        }

        /// <summary>
        /// [enerji-momentum] Water standing in the glass of the "su-bardagi" template for half a second: gravity's 0.94 N·s
        /// down, what the glass (on its servo) and the floor gave back up, and nothing else: unbooked under 0.01 %.
        /// </summary>
        [Fact]
        public void WaterStandingInAGlassTakesFromItsWallsWhatGravityGives()
        {
            var w = WorldExamples.GlassPour(PartLibrary.Default);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Liquids[0].Body.SleepEnabled = false;   // (still water falls asleep, and what sleeps books nothing)
            for (int i = 0; i < 500; i++) p.Advance(1e-3, null);
            var l = p.MomentumBalance().Media.Single();
            Print(l);
            double weight = l.NowMass * 9.81 * 0.499;   // the books open after the first step
            Assert.InRange(-l.Gravity.Z, 0.99 * weight, 1.01 * weight);
            Assert.InRange((l.Moving + l.Fixed + l.Ground + l.Gravity).Length, 0, 0.01 * weight);
            Assert.InRange(l.Unaccounted.Length, 0, 1e-4 * l.Total);
            Assert.InRange(Math.Abs(l.UnaccountedMass), 0, 1e-12);
        }

        /// <summary>
        /// [enerji-momentum] A tap pouring 1 L/min into a tray for half a second: the mass books carry what came, its momentum
        /// books what it brought with it (Q·ρ·v down), and they close.
        /// </summary>
        [Fact]
        public void ATapsLiquidComesIntoTheBooksWithItsMassAndMomentum()
        {
            var w = new WorldDocument();
            var tray = w.AddBody("box", 0.2, 0.2, 0.01, new WorldPose(), "PLA");
            tray.IsStatic = true;
            var tap = w.AddBody("box", 0.02, 0.02, 0.01, new WorldPose { Z = 0.15 }, "PLA");
            tap.Name = "Musluk";
            tap.Parameters["liquid"] = "water";
            tap.Parameters["liquid.flow"] = "1";
            tap.Parameters["liquid.flow.dir"] = "-z";
            tap.Parameters["liquid.empty"] = "true";
            tap.Parameters["liquid.spacing"] = "0.003";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 500; i++) p.Advance(1e-3, null);
            var l = p.MomentumBalance().Media.Single();
            Print(l);
            Assert.True(l.Added > 0.005, "the tap poured");
            Assert.InRange(Math.Abs(l.UnaccountedMass), 0, 1e-12);
            Assert.True(l.Carried.Z < 0, "it came moving down");
            Assert.InRange(l.Unaccounted.Length, 0, 0.005 * l.Total);
        }

        /// <summary>
        /// [e-toprak] Liquid soaking into the ground leaves its books as soaked, apart from what a pump takes; with both, the
        /// mass is all accounted for.
        /// </summary>
        [Fact]
        public void SoakedLiquidIsBookedApartFromTaken()
        {
            var water = new LiquidBody("w", LiquidKind.Water, 0.002);
            var points = Enumerable.Range(0, 100).Select(i => new Vec3(0.002 * (i % 10), 0.002 * (i / 10), 0)).ToList();
            water.Add(points);
            double start = water.TotalMass, m = water.Mass;
            int taken = water.Take(new Vec3(0, 0, 0), 0.0045, 3, 9.81, out _);
            int soaked = water.Soak(new Vec3(0.018, 0.018, 0), 0.0045, 5, 9.81, out _);
            _out.WriteLine($"taken {taken}, soaked {soaked}; books: taken {water.Book.Taken:G4} kg, soaked {water.Book.Soaked:G4} kg");
            Assert.Equal(3, taken);
            Assert.Equal(5, soaked);
            Assert.Equal(3 * m, water.Book.Taken, 12);
            Assert.Equal(5 * m, water.Book.Soaked, 12);
            Assert.Equal(start - water.Book.Taken - water.Book.Soaked, water.TotalMass, 12);
        }

        /// <summary>
        /// [enerji-momentum] A water rocket's books: its thrust is the jet's push, its mass leaving carries the momentum it had
        /// at the bottle's own speed (Δm·v, booked as the mass change), and with both the bottle's momentum is all accounted
        /// for; the water and air that went out of its nozzle is the mass it lost.
        /// </summary>
        [Fact]
        public void AWaterRocketsMomentumAndMassAreAllAccountedFor()
        {
            var w = WorldExamples.WaterRocket(PartLibrary.Default);
            var bottle = w.Objects.First(o => o.Name.Contains("PET"));
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            var m = p.MomentumBalance();
            Print("water rocket", m);
            var massChange = m.Sources.Single(s => s.Source == MomentumSource.MassChange).Linear;
            var vessel = m.Vessels.Single(v => v.ObjectId == bottle.Id);
            _out.WriteLine($"mass change {massChange} N·s; bottle {vessel.StartMass * 1000:F1} g → {vessel.NowMass * 1000:F1} g, out of its nozzle {vessel.Expelled * 1000:F1} g, unaccounted {vessel.Unaccounted * 1e6:F3} mg");
            Assert.True(vessel.Expelled > 0.3, "its water went out");
            Assert.InRange(vessel.Unaccounted, -1e-6 * vessel.StartMass, 1e-6 * vessel.StartMass);
            Assert.True(massChange.Length > 0, "the mass it lost carried momentum");
            Assert.InRange(m.UnaccountedLinear.Length, 0, 0.01 * m.TotalLinear);
        }
    }
}
