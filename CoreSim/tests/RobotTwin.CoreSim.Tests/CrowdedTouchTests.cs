using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [birlikte-temas] Two assemblies set down in each other touch at a hundred places and can move in a few ways only. Their touches were solved one after the other, a hundred and
    /// twenty-eight rounds a pass, and came to no end: one millisecond took up to fourteen seconds, and an app that ran such a world stood still (Mechanics/PhysicsScene.Crowds.cs).
    /// </summary>
    public class CrowdedTouchTests
    {
        private readonly ITestOutputHelper _out;

        public CrowdedTouchTests(ITestOutputHelper output) => _out = output;

        /// <summary>A beam with rungs, hinged on a block, and another hinged to a gear, set down in the first at random: the work is counted, and they stand where their friction holds them.</summary>
        [Fact]
        public void TwoAssembliesSetInEachOtherTakeFewRounds()
        {
            var found = new (long Rounds, double Fastest, int Touches)[24];
            Parallel.For(0, found.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
            {
                var s = Beams(seed);
                double fastest = 0;
                int touches = 0;
                for (int i = 0; i < 10 && s.ChainRounds.Rows < 50000; i++)
                {
                    s.Step(1e-3);
                    touches = Math.Max(touches, s.ContactCount);
                    fastest = Math.Max(fastest, s.Bodies.Where(b => !b.IsStatic).Max(b => b.Velocity.Length));
                }

                found[seed] = (s.ChainRounds.Rows, fastest, touches);
            });

            for (int seed = 0; seed < found.Length; seed++) _out.WriteLine($"{seed}: {found[seed].Touches} touches, {found[seed].Rounds} rounds, {found[seed].Fastest:G3} m/s");
            Assert.InRange(found.Max(q => q.Rounds), 1, 20000);
            Assert.InRange(found.Sum(q => q.Rounds), 1, 40000);
            Assert.InRange(found.Max(q => q.Fastest), 0, 0.2);
        }

        /// <summary>
        /// Two plates of many feet, hinged to each other, on a slope, all their touches solved in one from the first round: friction holds them to its angle, and past it they slide at
        /// g·(sin α − μ·cos α). What slides lifts nothing: the feet bear the weight, no more.
        /// </summary>
        [Theory]
        [InlineData(0.9)]
        [InlineData(0.99)]
        [InlineData(1.05)]
        [InlineData(1.5)]
        [InlineData(4)]
        public void ManyFeetOnASlopeHoldAndSlideAsFrictionHasIt(double steep)
        {
            const double g = 9.80665, mu = 0.4;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, MultiRate = true, TogetherFrom = 0 };
            s.SetPair("steel", "PLA", new ContactProperties(mu, mu, 0, 0, 1e7));
            var floor = s.AddBody(SceneBody.Box("floor", new Vec3(4, 1, 0.1), 1, new Vec3(1.5, 0, -0.05), "steel"));
            floor.IsStatic = true;
            var plates = new[] { -1, 1 }.Select(side =>
            {
                var b = SceneBody.Box("plate" + side, new Vec3(0.06, 0.06, 0.01), 0.05, new Vec3(0, 0.032 * side, 0.005), "PLA");
                b.Pieces = (from x in Enumerable.Range(0, 3) from y in Enumerable.Range(0, 3) select CollisionShape.Box(new Vec3(0.01, 0.01, 0.01)).Translated(new Vec3(0.02 * (x - 1), 0.02 * (y - 1), 0))).ToArray();
                return s.AddBody(b);
            }).ToArray();
            s.AddJoint(JointKind.Hinge, plates[0], plates[1], new Vec3(0, 0, 0.005), Vec3.UnitX, "hinge");   // (about the way they slide: upright, it lets them fold as their feet share the weight)
            for (int i = 0; i < 100; i++) s.Step(1e-3);
            double slope = Math.Atan(steep * mu);
            s.Gravity = new Vec3(g * Math.Sin(slope), 0, -g * Math.Cos(slope));
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            double expected = steep <= 1 ? 0 : 0.2 * g * (Math.Sin(slope) - mu * Math.Cos(slope)), speed = plates.Average(b => b.Velocity.X);
            _out.WriteLine($"{steep} of its friction: {speed * 1000:F6} mm/s after 0.2 s, {expected * 1000:F6} by its law; {s.ContactCount} touches, up {plates.Max(b => b.Velocity.Z):G2} m/s");
            Assert.InRange(speed - expected, -1e-6, 1e-6);
            Assert.InRange(plates.Max(b => Math.Abs(b.Velocity.Z)), 0, 1e-9);
        }

        private static PhysicsScene Beams(int seed)
        {
            var rng = new Random(seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var s = new PhysicsScene { AirDensity = 0, MultiRate = true };
            s.AddBody(SceneBody.Box("floor", new Vec3(1, 1, 0.1), 1, new Vec3(0, 0, -0.05), "steel")).IsStatic = true;
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.04, 0.02, 0.026), 0.05, new Vec3(0, 0, 0.013), "PLA"));
            block.IsStatic = true;
            var held = s.AddBody(Beam("held", new Vec3(0.022, 0, 0.030)));
            s.AddJoint(JointKind.Hinge, held, block, new Vec3(0, 0, 0.030), Vec3.UnitZ, "on the block");
            var at = new Vec3(U(-1, 1) * 0.02, U(-1, 1) * 0.008, 0.030 - U(0, 1) * 0.012);
            var set = s.AddBody(Beam("set", at));
            var end = at + new Vec3(0.02, 0, -0.008);
            s.AddJoint(JointKind.Hinge, s.AddBody(Gear("gear", end)), set, end, Vec3.UnitZ, "on the beam");
            return s;
        }

        private static SceneBody Beam(string id, Vec3 at)
        {
            const double length = 0.064, width = 0.016, thick = 0.003, high = 0.006;
            var pieces = new List<CollisionShape>();
            foreach (int side in new[] { 1, -1 }) pieces.Add(CollisionShape.Box(new Vec3(length, thick, high)).Translated(new Vec3(0, side * (width - thick) / 2, 0)));
            for (int i = 0; i < 6; i++) pieces.Add(CollisionShape.Box(new Vec3(thick, width - 2 * thick, high)).Translated(new Vec3((length - thick) * (i / 5.0 - 0.5), 0, 0)));
            var b = SceneBody.Box(id, new Vec3(length, width, high), 0.008, at, "PLA");
            b.Pieces = pieces.ToArray();
            return b;
        }

        private static SceneBody Gear(string id, Vec3 at)
        {
            var pieces = new List<CollisionShape> { CollisionShape.Cylinder(0.009, 0.006) };
            for (int i = 0; i < 12; i++)
            {
                double c = Math.Cos(2 * Math.PI * i / 12), n = Math.Sin(2 * Math.PI * i / 12);
                pieces.Add(CollisionShape.ConvexHull((from e in new[] { 0.0085, 0.0125 }
                                                      from f in new[] { -0.00125, 0.00125 }
                                                      from z in new[] { -0.003, 0.003 }
                                                      select new Vec3(e * c - f * n, e * n + f * c, z)).ToList()));
            }

            var b = SceneBody.Cylinder(id, 0.012, 0.006, 0.004, at, "PLA");
            b.Pieces = pieces.ToArray();
            return b;
        }
    }
}
