using System;
using System.Collections.Generic;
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
    /// [ic-cekisme] A body at rest on rough ground carries its weight and no more: the points it stands on do not push against each
    /// other, whatever the substep and however well they stick (Mechanics/PhysicsScene.SelfStress.cs).
    /// </summary>
    public class SelfStressTests
    {
        private readonly ITestOutputHelper _out;

        public SelfStressTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("Karton kutu 2")]
        [InlineData("Trafik konisi")]
        public void ALightPartOnMudCarriesItsWeightAtAnyStep(string name)
        {
            var worst = new List<double>();
            foreach (double h in new[] { 5e-4, 1e-4, 5e-5 })
            {
                var w = WorldCatalog.Build("arazi-parkuru", PartLibrary.Default)!;
                w.Objects.RemoveAll(o => o.Name != name);
                w.Joints.Clear();
                w.Cables.Clear();
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                var s = r.Physics!.Scene;
                s.MaxSubstep = h;
                s.Iterations = 24;
                s.SleepEnabled = false;
                s.KeepStepContacts = true;
                double top = 0, weight = s.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass) * 9.81;
                for (int i = 0; i < 300; i++)
                {
                    r.Step(0.001);
                    if (i < 100) continue;   // it has landed by then
                    var list = new List<ContactSample>();
                    s.CopyStepContacts(list);
                    top = Math.Max(top, list.Max(c => c.ForceOnA.Length));
                }

                _out.WriteLine($"{name}, substep {h * 1e6:0} µs: hardest point {top:0.000} N of {weight:0.000} N");
                Assert.True(top < 0.75 * weight, $"{top:0.0} N on one point of a part of {weight:0.0} N");
                worst.Add(top);
            }

            Assert.True(worst.Max() < 1.05 * worst.Min(), $"{worst.Min():0.000} … {worst.Max():0.000} N by the step alone");
        }

        [Fact]
        public void ABlockOnTwoLeaningPlatesPushesThemNoHarderThanItHasTo()
        {
            // each end on a plate leaning its own way; rubber would hold each with its whole weight sideways
            var rng = new Random(3);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            double most = 0;
            for (int k = 0; k < 30; k++)
            {
                var s = new PhysicsScene { GroundEnabled = false, KeepStepContacts = true };
                double mass = U(0.1, 5);
                var block = SceneBody.Box("block", new Vec3(0.2, U(0.03, 0.1), 0.04), mass, new Vec3(0, 0, 0.0255), "rubber");
                s.AddBody(block);
                foreach (int side in new[] { -1, 1 })
                {
                    var tilt = Quat.FromAxisAngle(Vec3.UnitY, U(-3, 3) * Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitX, U(-3, 3) * Math.PI / 180);
                    var plate = SceneBody.Box("plate" + side, new Vec3(0.06, 0.2, 0.02), 1, new Vec3(side * 0.08, 0, -0.01), "rubber");
                    plate.IsStatic = true;
                    plate.Orientation = tilt;
                    s.AddBody(plate);
                }

                for (int i = 0; i < 2000; i++) s.Step(0.001);
                var list = new List<ContactSample>();
                s.CopyStepContacts(list);
                var sum = list.Aggregate(Vec3.Zero, (a, c) => a + (ReferenceEquals(c.A, block) ? c.ForceOnA : -c.ForceOnA));
                double weight = mass * 9.81;
                Assert.True((sum - new Vec3(0, 0, weight)).Length < 0.02 * weight, $"{k}: the points carry {sum} N of {weight:0.00} N");
                // what each plate gives sideways: all it has to give is what brings the block's own weight to rest
                var sides = list.GroupBy(c => ReferenceEquals(c.A, block) ? c.B : c.A).Select(g => g.Aggregate(Vec3.Zero, (a, c) => a + (ReferenceEquals(c.A, block) ? c.ForceOnA : -c.ForceOnA))).ToList();
                foreach (var f in sides)
                    most = Math.Max(most, new Vec3(f.X, f.Y, 0).Length / f.Z);
            }

            _out.WriteLine($"30 blocks on two plates: a plate pushes sideways with {most:P1} of what it carries at most");
            Assert.True(most < 0.1);
        }
    }
}
