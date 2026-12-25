using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kap-kosesi] A vessel made of pieces holds water as the same one put together from boards does. Along its edges, midway between two faces, the grid its distances are read from
    /// gave a wall across the corner that is not there: what stood there was pushed off it at 2 to 3 m/s, and particles shot through still water.
    /// </summary>
    public class VesselCornerTests
    {
        private readonly ITestOutputHelper _out;

        public VesselCornerTests(ITestOutputHelper output) => _out = output;

        private const double S = 0.004, L = 20 * S, W = 10 * S, H = 10 * S, Thick = 0.005, Tall = H + 0.04;

        /// <summary>The tank's floor and four walls: each one's middle and size, the tank's middle at 0 and its floor's top at 0.</summary>
        private static IEnumerable<(Vec3 At, Vec3 Size)> Boards()
        {
            yield return (new Vec3(0, 0, -Thick / 2), new Vec3(L + 2 * Thick, W + 2 * Thick, Thick));
            foreach (int side in new[] { -1, 1 })
            {
                yield return (new Vec3(side * (L + Thick) / 2, 0, Tall / 2), new Vec3(Thick, W + 2 * Thick, Tall));
                yield return (new Vec3(0, side * (W + Thick) / 2, Tall / 2), new Vec3(L, Thick, Tall));
            }
        }

        private static PhysicsScene OfBoards(Quat turn)
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            foreach (var (at, size) in Boards())
                scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = turn.Rotate(at), Orientation = turn, IsStatic = true, Material = "glass" });
            return scene;
        }

        private static PhysicsScene OfPieces(Quat turn)
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            var pieces = Boards().Select(b => CollisionShape.ConvexHull((
                from x in new[] { -0.5, 0.5 } from y in new[] { -0.5, 0.5 } from z in new[] { -0.5, 0.5 }
                select turn.Rotate(b.At + new Vec3(x * b.Size.X, y * b.Size.Y, z * b.Size.Z))).ToList(), 8)).ToArray();
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(L, L, Tall)), Pieces = pieces, IsStatic = true, Material = "glass" });
            return scene;
        }

        private static LiquidBody Water(IEnumerable<Vec3> at)
        {
            var water = new LiquidBody("w", LiquidKind.Water, S) { SleepEnabled = false, AirDrag = false };
            water.Add(at.ToList());
            return water;
        }

        private static IEnumerable<Vec3> Filled(Quat turn) =>
            LiquidBody.Lattice(new Vec3(-L / 2, -W / 2, 0), new Vec3(L / 2 + 1e-9, W / 2 + 1e-9, H + 1e-9), S, _ => true).Select(turn.Rotate);

        /// <summary>The same water, at the same places and speeds, one step on in the one tank and in the other; turned, for the grid lies along the tank's own frame.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(20)]
        [InlineData(41)]
        [InlineData(45)]
        public void ATankOfPiecesPushesItsWaterAsOneOfBoardsDoes(double degrees)
        {
            var turn = Quat.FromAxisAngle(Vec3.UnitZ, degrees * Math.PI / 180);
            PhysicsScene boards = OfBoards(turn), pieces = OfPieces(turn);
            var water = Water(Filled(turn));
            water.Settle(boards);
            double most = 0;
            for (int round = 0; round < 12; round++)
            {
                for (int i = 0; i < 10; i++)
                {
                    boards.Step(1e-3);
                    water.Step(boards, 1e-3);
                }

                var places = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                LiquidBody one = Water(places), other = Water(places);
                for (int i = 0; i < water.Count; i++)
                {
                    one.SetVelocity(i, water.Velocity(i));
                    other.SetVelocity(i, water.Velocity(i));
                }

                one.Step(boards, 1e-3);
                other.Step(pieces, 1e-3);
                var at = Enumerable.Range(0, other.Count).ToDictionary(other.ParticleId);
                for (int i = 0; i < one.Count; i++) most = Math.Max(most, (one.Velocity(i) - other.Velocity(at[one.ParticleId(i)])).Length);
            }

            _out.WriteLine($"turned by {degrees}°: after one step at most {most * 1000:F0} mm/s between the two");
            Assert.InRange(most, 0, 0.06);
        }

        /// <summary>Still water in a tank of pieces, as a world runs it and as a render does: under its surface nothing moves faster than the water quivers.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NothingShootsThroughStillWater(bool render)
        {
            var scene = OfPieces(Quat.Identity);
            var water = Water(Filled(Quat.Identity));
            if (render) (water.Iterations, water.CompressionTolerance, water.MaxStep) = (6, 0.01, 5e-4);
            water.Settle(scene);
            double fastest = 0;
            for (int i = 0; i < 700; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                if (i < 200) continue;
                for (int k = 0; k < water.Count; k++)
                    if (water.Position(k).Z < H - 2.5 * S) fastest = Math.Max(fastest, water.Velocity(k).Length);
            }

            _out.WriteLine($"{(render ? "a render" : "a world")}: the fastest under the surface {fastest * 1000:F0} mm/s");
            Assert.InRange(fastest, 0, 0.1);
        }
    }
}
