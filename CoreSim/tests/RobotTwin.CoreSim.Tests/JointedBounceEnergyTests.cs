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
    /// [bagli-kazanc] Two parts on a hinge or a slide, thrown at the floor whirling. Nothing drives them, so no substep may leave them with more energy than it found. Three things did:
    /// a stop, a bearing's friction, pulled in a bounce ([cekmez-dayama]); an axis that went from one stop to the other and back as it was solved ([iki-dayama]); and a corner gave back more
    /// than it had taken, for a stop met while it was thrown back ([sekme-isi]).
    /// </summary>
    public class JointedBounceEnergyTests
    {
        private readonly ITestOutputHelper _out;

        public JointedBounceEnergyTests(ITestOutputHelper output) => _out = output;

        /// <summary>The pair of a seed: a steel box and a plastic one on a joint, whirling down.</summary>
        private static (PhysicsScene Scene, SceneBody[] Parts) Pair(int seed, JointKind kind, bool rubs)
        {
            var r = new Random(seed * 7919 + 13);
            double In(double a, double b) => a + (b - a) * r.NextDouble();
            var s = new PhysicsScene();
            var floor = SceneBody.Box("floor", new Vec3(2, 2, 0.1), 1, new Vec3(0, 0, -0.05), "aluminium");
            floor.IsStatic = true;
            s.AddBody(floor);
            var turn = Quat.FromAxisAngle(new Vec3(In(-1, 1), In(-1, 1), In(-1, 1)).Normalized(), In(0, 6));
            var a = s.AddBody(SceneBody.Box("a", new Vec3(In(0.016, 0.06), In(0.016, 0.06), In(0.016, 0.06)), In(0.05, 0.8), new Vec3(0, 0, 0.12), "steel"));
            var b = s.AddBody(SceneBody.Box("b", new Vec3(In(0.01, 0.04), In(0.01, 0.04), In(0.02, 0.08)), In(0.02, 0.4), new Vec3(0, 0, 0.12) + turn.Rotate(new Vec3(0, 0, In(0.04, 0.08))), "pla"));
            (a.Orientation, b.Orientation) = (turn, turn);
            var j = s.AddJoint(kind, a, b, b.Position, turn.Rotate(kind == JointKind.Slider ? Vec3.UnitZ : Vec3.UnitX));
            j.CollideConnected = false;
            double end = kind == JointKind.Slider ? 0.01 : 0.3;
            if (rubs) j.Friction = In(0.01, 0.5);
            else (j.Lower, j.Upper) = (-end, end);
            Vec3 v = new Vec3(In(-2, 2), In(-2, 2), In(-6, -1)), w = new Vec3(In(-60, 60), In(-60, 60), In(-60, 60));
            (a.Velocity, a.AngularVelocity) = (v, w);
            (b.Velocity, b.AngularVelocity) = (v + w.Cross(b.Position - a.Position), w);
            return (s, new[] { a, b });
        }

        private static double Energy(IEnumerable<SceneBody> parts)
        {
            double e = 0;
            foreach (var b in parts)
            {
                var w = b.Orientation.InverseRotate(b.AngularVelocity);
                e += 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * (b.Inertia.X * w.X * w.X + b.Inertia.Y * w.Y * w.Y + b.Inertia.Z * w.Z * w.Z) + b.Mass * 9.81 * b.Position.Z;
            }

            return e;
        }

        /// <summary>The most a substep of its first 0.15 s added, against the energy it was thrown with.</summary>
        private static (double Gain, double At) MostGained(int seed, JointKind kind, bool rubs)
        {
            var (s, parts) = Pair(seed, kind, rubs);
            double first = Energy(parts), was = first, most = 0, at = 0;
            for (int i = 1; i <= 300; i++)
            {
                s.Step(5e-4);
                double now = Energy(parts);
                if ((now - was) / first > most) (most, at) = ((now - was) / first, i * 0.5);
                was = now;
            }

            return (most, at);
        }

        [Theory]
        [InlineData(JointKind.Hinge, true, new[] { 1835, 250 })]         // 7.5 % and 0.58 % by a friction that pulled
        [InlineData(JointKind.Hinge, false, new[] { 1718, 472, 1764 })]   // 4.1 % by a stop that pulled, 185 % between two stops, 14 % given back past what was taken
        [InlineData(JointKind.Slider, false, new int[0])]
        public void NoSubstepAddsEnergyToAPairThatFalls(JointKind kind, bool rubs, int[] known)
        {
            var seeds = known.Concat(Enumerable.Range(0, 250)).ToArray();
            var gains = new (double Gain, double At)[seeds.Length];
            Parallel.For(0, seeds.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => gains[i] = MostGained(seeds[i], kind, rubs));
            foreach (var (g, seed) in gains.Zip(seeds).OrderByDescending(x => x.First.Gain).Take(4)) _out.WriteLine($"seed {seed}: {g.Gain * 100:G3} % at {g.At} ms");
            Assert.InRange(gains.Max(g => g.Gain), 0, 1e-3);
        }

        /// <summary>A blow's bounce asks a stop for a push only: hit while it stands against its end, a slide leaves it, and is not held on to it.</summary>
        [Fact]
        public void AStopDoesNotHoldOnToWhatTheFloorThrowsOffIt()
        {
            var s = new PhysicsScene();
            var floor = SceneBody.Box("floor", new Vec3(2, 2, 0.1), 1, new Vec3(0, 0, -0.05), "steel");
            floor.IsStatic = true;
            s.AddBody(floor);
            // a rod in a heavy block, hanging at the end of its way down: the floor meets the rod first, and the block goes on by itself
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.06, 0.06, 0.04), 1, new Vec3(0, 0, 0.1), "steel"));
            var rod = s.AddBody(SceneBody.Cylinder("rod", 0.005, 0.08, 0.05, new Vec3(0, 0, 0.05), "steel"));
            var j = s.AddJoint(JointKind.Slider, block, rod, rod.Position, Vec3.UnitZ);
            (j.Lower, j.Upper, j.CollideConnected) = (0, 0.03, false);
            block.Velocity = rod.Velocity = new Vec3(0, 0, -2);
            double most = Energy(new[] { block, rod }), before = most;
            for (int i = 0; i < 40 && !(rod.Velocity.Z > 0); i++) s.Step(5e-4);
            _out.WriteLine($"the block goes on at {block.Velocity.Z:F4} m/s, the rod at {rod.Velocity.Z:F4}; {before:F4} J before, {Energy(new[] { block, rod }):F4} after");
            // (steel on steel gives back 0.92 of the speed it met at, on the floor and on the ground at one height with it)
            Assert.InRange(rod.Velocity.Z / -block.Velocity.Z, 0.918, 0.922);
            Assert.InRange(block.Velocity.Z, -2.05, -1.99);
            Assert.InRange(Energy(new[] { block, rod }), 0, before);
        }
    }
}
