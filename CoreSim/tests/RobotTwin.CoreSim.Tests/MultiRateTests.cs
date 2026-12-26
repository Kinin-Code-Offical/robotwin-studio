using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// [cok-oranli] Islands at their own substeps (Mechanics/PhysicsScene.MultiRate.cs): the flexible bodies' template run
    /// with them and without, its bodies where they end up and the time it took; with them the same world twice is the
    /// same to the bit.
    /// </summary>
    [Collection("Alone")]
    public class MultiRateTests
    {
        /// <summary>
        /// [motor-itisi] A motor turning a body beside something quick, in the scene's own steps and in the quick one's: what its torque did to
        /// the body is told once, however many substeps the others take. Told for each rate it was twice the torque in the body's loads.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMotorsPushIsToldOnceBesideAQuickerIsland(bool rates)
        {
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero, MultiRate = rates };
            var slow = s.AddBody(SceneBody.Box("slow", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(0, 0, 1)));
            var shaft = s.AddJoint(JointKind.Hinge, slow, null, new Vec3(0, 0, 1), Vec3.UnitZ, "shaft");
            shaft.MotorTorque = 1e-3;
            var quick = s.AddBody(SceneBody.Box("quick", new Vec3(0.02, 0.02, 0.02), 0.01, new Vec3(1, 0, 1)));
            quick.SubstepLimit = 1e-4;
            quick.AngularVelocity = new Vec3(0, 20, 0);
            for (int i = 0; i < 20; i++)
            {
                s.Step(1e-3);
                Assert.Equal(1e-3, shaft.MotorPush.Dot(shaft.WorldAxis), 9);
            }

            Assert.Equal(rates, s.MultiRateFactor > 1);
            Assert.Equal(1e-3 * 0.02 / slow.Inertia.Z, slow.AngularVelocity.Z, 9);
        }

        private readonly ITestOutputHelper _out;

        public MultiRateTests(ITestOutputHelper output) => _out = output;

        private (Dictionary<string, Vec3> Where, double Seconds, int Factor, int Fine) Run(bool multiRate, double seconds)
        {
            bool was = WorldPhysics.MultiRateDefault;
            WorldPhysics.MultiRateDefault = multiRate;
            try
            {
                var w = WorldCatalog.Build("esnek-govdeler", PartLibrary.Default)!;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                var clock = Stopwatch.StartNew();
                int factor = 1, fine = 0;
                for (double t = 0; t < seconds - 1e-9; t += 0.05)
                {
                    r.Step(0.05);
                    factor = Math.Max(factor, r.Physics!.Scene.MultiRateFactor);
                    fine = Math.Max(fine, r.Physics.Scene.MultiRateFineBodies);
                }

                var where = new Dictionary<string, Vec3>();
                foreach (var o in w.Objects)
                    if (r.TryGetBody(o.Id, out var s)) where[o.Id] = s.Position;
                return (where, clock.Elapsed.TotalSeconds, factor, fine);
            }
            finally
            {
                WorldPhysics.MultiRateDefault = was;
            }
        }

        [Fact]
        public void TheFlexibleBodiesTemplateRunsFasterAtItsIslandsRatesAndEndsWhereItDid()
        {
            var one = Run(false, 2);
            var multi = Run(true, 2);
            var again = Run(true, 2);
            double worst = 0;
            string worstId = "";
            foreach (var kv in one.Where)
            {
                double d = (multi.Where[kv.Key] - kv.Value).Length;
                if (d > worst)
                {
                    worst = d;
                    worstId = kv.Key;
                }
            }

            _out.WriteLine($"2 s of the flexible bodies: one rate {one.Seconds:F2} s, its islands' rates {multi.Seconds:F2} s ({multi.Fine} bodies on the fine substep, {multi.Factor} of them a coarse one); farthest apart {worst * 1000:F2} mm ({worstId})");
            Assert.True(multi.Factor > 1, "the flexible bodies' islands took the fine substep alone");
            foreach (var kv in multi.Where) Assert.Equal(kv.Value, again.Where[kv.Key]);   // the same world twice: the same to the bit
            Assert.True(worst < 0.005, "the bodies end within 5 mm of where one rate leaves them");
            Assert.True(multi.Seconds < one.Seconds, "it is faster");
        }

        /// <summary>
        /// [hiz-degisimi] A pile pressed while the scene went at one rate, then let go and at rest beside a finer body, comes to a rate no other body has: it goes on from what its parts
        /// press each other with now. It was given what they had pressed with under the load, and stirred at 0.06 mm/s.
        /// </summary>
        [Theory]
        [InlineData(2)]
        [InlineData(4)]
        public void APileAtRestLiesStillAsItsRateChanges(int parts)
        {
            var s = new PhysicsScene { AirDensity = 0, MultiRate = true };
            var random = new Random(3);
            var pile = new List<SceneBody>();
            for (int i = 0; i < parts; i++)
                pile.Add(s.AddBody(SceneBody.Box($"part{i}", new Vec3(0.02, 0.02, 0.02), 0.01 + 0.02 * random.NextDouble(),
                    new Vec3((random.NextDouble() - 0.5) * 0.004, (random.NextDouble() - 0.5) * 0.004, 0.01 + 0.02 * i), "steel")));
            var finer = s.AddBody(SceneBody.Box("finer", new Vec3(0.02, 0.02, 0.02), 0.003, new Vec3(5, 0, 0.01), "steel"));
            void Go(int steps, double press)
            {
                for (int i = 0; i < steps; i++)
                {
                    pile[parts - 1].Force = new Vec3(0, 0, -press);
                    s.Step(1e-3);
                }
            }

            Go(200, 100);
            finer.SubstepLimit = 1e-4;
            Go(100, 100);
            Go(200, 0);
            Assert.True(s.MultiRateFactor > 1, "the two go at rates of their own");
            foreach (var part in pile) part.SubstepLimit = 2.5e-4;
            double fastest = 0;
            for (int i = 0; i < 100; i++)
            {
                Go(1, 0);
                foreach (var part in pile) fastest = Math.Max(fastest, part.Velocity.Length);
            }

            _out.WriteLine($"{parts} parts: {fastest * 1e3:G3} mm/s at most after the change");
            Assert.InRange(fastest, 0, 1e-7);
        }
    }
}
