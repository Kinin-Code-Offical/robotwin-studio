using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kose-derinlik] A block that spins as it comes down on an edge turns one corner in while another turns away: no corner of either goes into the other before it is met.</summary>
    public class SweptCornerTests
    {
        private readonly ITestOutputHelper _out;

        public SweptCornerTests(ITestOutputHelper output) => _out = output;

        /// <summary>How far the deepest corner of one is inside the other.</summary>
        private static double Inside(SceneBody one, SceneBody other)
        {
            double most = 0;
            foreach (var corner in one.Shape!.Verts)
            {
                var p = other.Orientation.InverseRotate(one.Position + one.Orientation.Rotate(corner) - other.Position);
                most = Math.Max(most, other.Shape!.Planes.Min(f => f.Offset - f.Normal.Dot(p)));
            }

            return most;
        }

        [Theory]
        [InlineData(60, 3.5e-4)]
        [InlineData(130, 2.5e-4)]
        [InlineData(250, 3e-4)]
        public void NoCornerTurnsInUnmet(double spin, double most)
        {
            var deep = new List<(double Deep, int Seed)>();
            for (int seed = 0; seed < 150; seed++)
            {
                var rng = new Random(700 + seed);
                double U(double a, double b) => a + (b - a) * rng.NextDouble();
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                var ridge = s.AddBody(SceneBody.Box("ridge", new Vec3(0.2, 0.15, 0.02), 10, new Vec3(0, 0, 0), "wood"));
                ridge.IsStatic = true;
                ridge.Orientation = Quat.FromAxisAngle(Vec3.UnitY, U(-0.6, 0.6));
                var block = s.AddBody(SceneBody.Box("block", new Vec3(U(0.02, 0.05), U(0.02, 0.05), U(0.01, 0.05)), 0.1, new Vec3(U(-0.11, 0.11), U(-0.08, 0.08), 0.12), "PLA"));
                block.DragArea = Vec3.Zero;
                block.Orientation = Quat.FromAxisAngle(new Vec3(U(-1, 1), U(-1, 1), U(-1, 1) + 1e-3).Normalized(), U(0, 3));
                block.AngularVelocity = new Vec3(U(-1, 1), U(-1, 1), U(-1, 1) + 1e-3).Normalized() * spin;
                double in0 = 0;
                for (int i = 0; i < 200; i++)
                {
                    s.Step(1e-3);
                    in0 = Math.Max(in0, Math.Max(Inside(block, ridge), Inside(ridge, block)));
                }

                deep.Add((in0, seed));
            }

            deep.Sort((a, b) => b.Deep.CompareTo(a.Deep));
            _out.WriteLine($"{spin} rad/s: the deepest {string.Join(", ", deep.Take(4).Select(d => $"{d.Deep * 1e3:F3} mm (seed {d.Seed})"))}; the middle one {deep[deep.Count / 2].Deep * 1e6:F0} µm");
            Assert.True(deep[0].Deep < most, $"{deep[0].Deep * 1e3:F3} mm in, seed {deep[0].Seed}");
        }

        /// <summary>
        /// [kiymik-kose] A splinter 2 mm thin and 4 cm long knocks about between two blocks in empty space. A corner of it that would turn in is held on its way, which gives it nothing: held by that corner
        /// it turned another way for a substep, and had up to a tenth more energy after it.
        /// </summary>
        [Theory]
        [InlineData(500)]
        [InlineData(1000)]
        public void ASplinterHeldOnItsWayGainsNothing(double spin)
        {
            var random = new Random(11);
            double Any(double most) => (2 * random.NextDouble() - 1) * most;
            for (int trial = 0; trial < 300; trial++)
            {
                var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero };
                var chip = SceneBody.Box("chip", new Vec3(0.002, 0.015, 0.04), 3e-3, new Vec3(Any(1e-4), Any(1e-4), Any(1e-4)), "glass");
                chip.Orientation = Quat.FromAxisAngle(new Vec3(Any(1), Any(1), Any(1)).Normalized(), Any(3));
                chip.AngularVelocity = new Vec3(Any(1), Any(1), Any(1)).Normalized() * spin;
                chip.Velocity = new Vec3(Any(10), Any(1), Any(1));
                s.Bodies.Add(chip);
                foreach (int side in new[] { -1, 1 }) s.Bodies.Add(SceneBody.Box("block" + side, new Vec3(0.1, 0.1, 0.1), 0.25, new Vec3(side * 0.0725, Any(2e-3), Any(2e-3)), "glass"));
                foreach (var b in s.Bodies) b.LinearDrag = b.AngularDrag = 0;
                Vec3 Momentum() => s.Bodies.Aggregate(Vec3.Zero, (sum, b) => sum + b.LinearMomentum);
                double began = s.KineticEnergy(), now = began;
                var p0 = Momentum();
                for (int i = 0; i < 40; i++)
                {
                    s.Step(5e-4);
                    double next = s.KineticEnergy();
                    Assert.True(next <= now + 1e-3 * began, $"trial {trial}, step {i}: {now * 1e3:G6} mJ became {next * 1e3:G6}");
                    now = next;
                }

                Assert.True((Momentum() - p0).Length < 1e-12 + 1e-9 * p0.Length, $"trial {trial}: momentum off by {(Momentum() - p0).Length:E1}");
            }
        }
    }
}
