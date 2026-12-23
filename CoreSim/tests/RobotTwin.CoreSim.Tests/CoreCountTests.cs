using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cekirdek-sayisi] How many cores there are to share the work decides how long a world takes, and nothing of what happens in it:
    /// the same motion, bit for bit, with none to share with, with one and with a full team. With none the bodies used to be solved as
    /// one island whatever joined them, and a blow on one jointed part was settled together with every other in the scene: a
    /// factory cell's suction cup stood 1.5·10⁻¹⁰ m apart between one core and four.
    /// </summary>
    public class CoreCountTests
    {
        private readonly ITestOutputHelper _out;

        public CoreCountTests(ITestOutputHelper output) => _out = output;

        /// <summary>What <paramref name="run"/> gives with so many threads to share the work, the caller's own among them.</summary>
        internal static T WithCores<T>(int cores, Func<T> run)
        {
            var before = WorkTeam.Mine;
            WorkTeam.Mine = WorkTeam.Wide(cores);
            try
            {
                return run();
            }
            finally
            {
                WorkTeam.Mine = before;
            }
        }

        private static List<double> State(PhysicsScene scene) => scene.Bodies.SelectMany(b => new[]
        {
            b.Position.X, b.Position.Y, b.Position.Z, b.Orientation.W, b.Orientation.X, b.Orientation.Y, b.Orientation.Z,
            b.Velocity.X, b.Velocity.Y, b.Velocity.Z, b.AngularVelocity.X, b.AngularVelocity.Y, b.AngularVelocity.Z
        }).ToList();

        /// <summary>Hinged hammers that strike a post one after the other, and boxes that lie on the floor beside them.</summary>
        private static List<double> Hammers()
        {
            var scene = new PhysicsScene { GroundMaterial = "wood" };
            for (int k = 0; k < 5; k++)
            {
                double y = 0.4 * k;
                var post = SceneBody.Box($"post{k}", new Vec3(0.04, 0.04, 0.2), 1, new Vec3(0.03, y, 0.1), "steel");
                post.IsStatic = true;
                scene.AddBody(post);
                var arm = SceneBody.Box($"arm{k}", new Vec3(0.02, 0.02, 0.18), 0.2, new Vec3(-0.012, y, 0.21), "steel");
                arm.AngularVelocity = new Vec3(0, -(0.8 + 0.3 * k), 0);
                scene.AddBody(arm);
                scene.AddJoint(JointKind.Hinge, arm, null, new Vec3(-0.012, y, 0.3), Vec3.UnitY);
            }

            for (int k = 0; k < 12; k++) scene.AddBody(SceneBody.Box($"box{k}", new Vec3(0.05, 0.05, 0.05), 0.1, new Vec3(-0.6, 0.1 * k, 0.0251), "wood"));
            for (int i = 0; i < 400; i++) scene.Step(2e-3);
            return State(scene);
        }

        [Fact]
        public void HammersThatStrikeMoveTheSameWhateverTheNumberOfCores() => Same(Hammers);

        [Fact]
        public void AFactoryCellMovesTheSameWhateverTheNumberOfCores() => Same(() =>
        {
            using var r = new WorldRunner(FactoryCell.Build(), new RunnerOptions { Firmware = false });
            r.Step(5);   // (the arm has picked a carton up and set it down)
            return State(r.Physics.Scene);
        });

        private void Same(Func<List<double>> run)
        {
            var one = WithCores(1, run);
            Assert.DoesNotContain(one, x => !double.IsFinite(x));
            foreach (int cores in new[] { 2, 4, 8 })
            {
                var many = WithCores(cores, run);
                double worst = one.Zip(many, (a, b) => Math.Abs(a - b)).Max();
                _out.WriteLine($"{cores} cores: at most {worst:G3} from one core");
                Assert.Equal(one, many);
            }
        }
    }
}
