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
    }
}
