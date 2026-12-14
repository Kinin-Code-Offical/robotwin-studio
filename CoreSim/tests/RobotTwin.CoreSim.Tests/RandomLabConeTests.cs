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
    /// [hf-lab] No contact rubs harder than its load lets it: in every step of random worlds two bodies' friction on each other is
    /// within their static friction times what they press with, and one with no load has none.
    /// </summary>
    public class RandomLabConeTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabConeTests(ITestOutputHelper output) => _out = output;

        /// <summary>How far past μ·N the pair furthest past it is, as a share of the world's weight; and the step.</summary>
        private static double Past(PhysicsScene s, List<ContactSample> list, double weight)
        {
            list.Clear();
            s.CopyContacts(list);
            double most = 0;
            foreach (var pair in list.GroupBy(c => (c.A, c.B)))
            {
                // (a face's points and a tread's patch share their load: the whole pair's)
                double load = pair.Sum(c => c.NormalForce), rub = pair.Aggregate(Vec3.Zero, (f, c) => f + c.Friction).Length;
                double mu = pair.Key.B is { } b ? s.PairOf(pair.Key.A.MaterialIndex, b.MaterialIndex).StaticFriction : s.GroundProperties(pair.Key.A.MaterialIndex, pair.Key.A.Position.X, pair.Key.A.Position.Y).StaticFriction;
                most = Math.Max(most, (rub - mu * load) / weight);
            }

            return most;
        }

        [Theory]
        [InlineData("dropped")]
        [InlineData("linked")]
        public void NoPairRubsHarderThanItsLoadLetsIt(string family)
        {
            double worst = 0;
            int worstSeed = -1;
            var list = new List<ContactSample>();
            for (int seed = 0; seed < 60; seed++)
            {
                var w = family == "dropped" ? RandomLabTests.Make(seed) : RandomLabTests.MakeLinked(seed, out _, out _, out _);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                double weight = p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass) * 9.81;
                for (int i = 0; i < 1500; i++)
                {
                    p.Advance(1e-3, null);
                    double past = Past(p.Scene, list, weight);
                    if (past > worst) (worst, worstSeed) = (past, seed);
                }
            }

            _out.WriteLine($"{family}: friction past its load's by {worst:E1} of the world's weight at most (seed {worstSeed})");
            Assert.True(worst < 1e-3, $"seed {worstSeed}: {worst:E2}");
        }

        /// <summary>
        /// Cylinders rolled at a wall at any slant, without bounce: whatever they do there (the short ones rear up on their end and
        /// roll off when they come down), nothing hands them energy, and the long ones stay by it. A cylinder touching the wall with
        /// one end kept that point's friction when it came to lie along the wall, 0.06 N with no load: from rest it rolled off at
        /// 4 cm/s.
        /// </summary>
        [Fact]
        public void NothingPushesACylinderOffTheWallItRolledInto()
        {
            double worst = 0, back = 0, given = 0;
            int longOnes = 0, givenSeed = -1;
            var list = new List<ContactSample>();
            for (int seed = 0; seed < 80; seed++)
            {
                var rng = new Random(seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                double r = U(0.008, 0.03), length = U(1, 6) * r, mass = U(0.05, 0.6), yaw = U(0, 30) * Math.PI / 180, v = U(0.1, 0.6);
                var s = new PhysicsScene { AirDensity = 0 };
                var floor = s.AddBody(SceneBody.Box("floor", new Vec3(3, 3, 0.1), 10, new Vec3(0, 0, -0.05), "brass"));
                double reach = r * Math.Cos(yaw) + length / 2 * Math.Sin(yaw);
                var wall = s.AddBody(SceneBody.Box("wall", new Vec3(0.1, 3, 0.4), 10, new Vec3(0.05 + reach + 0.03, 0, 0.2), "glass"));
                floor.IsStatic = wall.IsStatic = true;
                s.SetPair("steel", "brass", new ContactProperties(0.4, 0.4, 0, 0.002, 1e8));
                s.SetPair("steel", "glass", new ContactProperties(0.5, 0.5, 0, 0.002, 1e8));
                var c = s.AddBody(SceneBody.Cylinder("c", r, length, mass, new Vec3(0, 0, r), "steel"));
                c.DragArea = Vec3.Zero;
                c.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, yaw) * Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                for (int i = 0; i < 50; i++) s.Step(1e-3);
                var along = new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0);
                c.Velocity = along * v;
                c.AngularVelocity = Vec3.UnitZ.Cross(along) * (v / r);
                double Energy()
                {
                    var w = c.Orientation.InverseRotate(c.AngularVelocity);
                    return 0.5 * mass * c.Velocity.LengthSquared + 0.5 * (c.Inertia.X * w.X * w.X + c.Inertia.Y * w.Y * w.Y + c.Inertia.Z * w.Z * w.Z) + mass * 9.81 * c.Position.Z;
                }

                double far = 0, start = Energy() - mass * 9.81 * r, least = double.PositiveInfinity;
                for (int i = 0; i < 2000; i++)
                {
                    s.Step(1e-3);
                    worst = Math.Max(worst, Past(s, list, mass * 9.81));
                    far = Math.Max(far, c.Position.X);
                    double e = Energy();
                    least = Math.Min(least, e);
                    if ((e - least) / start > given) (given, givenSeed) = ((e - least) / start, seed);
                }

                if (length < 4 * r) continue;
                longOnes++;
                back = Math.Max(back, far - c.Position.X);
            }

            _out.WriteLine($"80 cylinders: given {given:P3} of what they came with at most (seed {givenSeed}); {longOnes} long ones back from the wall by {back * 1000:F2} mm at most; friction past its load's by {worst:E1} of the weight");
            Assert.True(worst < 1e-3, $"{worst:E2}");
            Assert.True(given < 0.005, $"seed {givenSeed}: {given:P2}");
            Assert.True(back < 0.003, $"{back * 1000:F1} mm");
        }
    }
}
