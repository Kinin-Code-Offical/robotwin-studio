using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuz-donusu] A round glass is 24 flat faces to the solver, and the water in it goes round as in a round one. Pushed by the nearest face alone, what came to a seam was turned by 15° in one
    /// step and lost sin² 15° of its energy into the next face: stirred water stood after a second, and water at rest was thrown to and fro across the seams at 20 mm/s.
    /// </summary>
    public class FacetedGlassTests
    {
        private readonly ITestOutputHelper _out;

        public FacetedGlassTests(ITestOutputHelper output) => _out = output;

        private const double S = 0.0035, H = 0.042, Inner = 0.033, Wall = 0.004;

        private static double FromWall(Vec3 at, int faces)
        {
            double step = 2 * Math.PI / faces, facing = Math.Round(Math.Atan2(at.Y, at.X) / step) * step;
            return Inner - at.X * Math.Cos(facing) - at.Y * Math.Sin(facing);
        }

        private static (PhysicsScene Scene, LiquidBody Water) Glass(int faces, double step)
        {
            double half = Math.PI / faces, corner = Inner / Math.Cos(half), outer = (Inner + Wall) / Math.Cos(half);
            Vec3 At(double r, int seam, double z) => new Vec3(r * Math.Cos((2 * seam + 1) * half), r * Math.Sin((2 * seam + 1) * half), z);
            var pieces = Enumerable.Range(0, faces).Select(k => CollisionShape.ConvexHull((
                from seam in new[] { k - 1, k } from r in new[] { corner, outer } from z in new[] { -Wall, 0.09 }
                select At(r, seam, z)).ToList(), 8)).ToList();
            pieces.Add(CollisionShape.ConvexHull(Enumerable.Range(0, faces).SelectMany(k => new[] { At(corner, k, -Wall), At(corner, k, 0) }).ToList(), 2 * faces));
            var scene = new PhysicsScene { GroundEnabled = false };
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(2 * outer, 2 * outer, 0.2)), Pieces = pieces.ToArray(), IsStatic = true, Material = "glass" });
            var water = new LiquidBody("w", LiquidKind.Water, S) { SleepEnabled = false, AirDrag = false, MaxStep = step };
            water.Add(LiquidBody.Lattice(new Vec3(-corner, -corner, 0), new Vec3(corner, corner, H + 1e-9), S, p => FromWall(p, faces) > 0.45 * S));
            water.Settle(scene);
            return (scene, water);
        }

        /// <summary>Water going round at 10 rad/s: the friction of floor and wall would leave it 96 % after half a second. It was 42 and 36 %, in steps of 1 and 3 ms.</summary>
        [Theory]
        [InlineData(1e-3)]
        [InlineData(3e-3)]
        public void WhatIsStirredGoesOnRound(double step)
        {
            var (scene, water) = Glass(24, step);
            for (double t = 0; t < 0.2; t += step) water.Step(scene, step);
            for (int i = 0; i < water.Count; i++) water.SetVelocity(i, water.Velocity(i) + new Vec3(0, 0, 10).Cross(water.Position(i)));
            double Turning() => Enumerable.Range(0, water.Count).Sum(i => water.Position(i).Cross(water.Velocity(i)).Z);
            double first = Turning();
            for (double t = 0; t < 0.5; t += step) water.Step(scene, step);
            double kept = Turning() / first;
            _out.WriteLine($"steps of {step * 1000:F0} ms: {kept:P1} of its turning kept after half a second");
            Assert.InRange(kept, 0.64, 1);
        }

        /// <summary>Water at rest: along the walls nothing is thrown sideways.</summary>
        [Theory]
        [InlineData(16)]
        [InlineData(24)]
        public void TheSeamsLeaveStillWaterAlone(int faces)
        {
            const double step = 3e-3;
            var (scene, water) = Glass(faces, step);
            double sum = 0;
            int n = 0;
            for (int k = 0; k < 450; k++)
            {
                water.Step(scene, step);
                if (k < 300) continue;
                for (int i = 0; i < water.Count; i++)
                {
                    var p = water.Position(i);
                    if (FromWall(p, faces) > S || p.Z > H - 3 * S) continue;
                    double along = (p.X * water.Velocity(i).Y - p.Y * water.Velocity(i).X) / Math.Sqrt(p.X * p.X + p.Y * p.Y);
                    sum += along * along;
                    n++;
                }
            }

            double speed = Math.Sqrt(sum / n);
            _out.WriteLine($"{faces} faces: what lies at the wall moves along it at {speed * 1000:F1} mm/s");
            Assert.InRange(speed, 0, 0.009);
        }

        /// <summary>A block's edge is no wall that turns, though what lies nearest it has a normal that goes round it little by little; a round peg's seams are.</summary>
        [Theory]
        [InlineData(4, false)]
        [InlineData(8, false)]
        [InlineData(24, true)]
        public void ASharpEdgeIsNoWallThatTurns(int faces, bool turns)
        {
            var peg = CollisionShape.ConvexHull((from k in Enumerable.Range(0, faces) from z in new[] { -0.02, 0.02 }
                select new Vec3(0.012 * Math.Cos(2 * Math.PI * k / faces), 0.012 * Math.Sin(2 * Math.PI * k / faces), z)).ToList(), 2 * faces);
            var water = new LiquidBody("w", LiquidKind.Water, S);
            Assert.Equal(turns, water.HasWallsThatTurn(new SceneBody { Shape = peg, IsStatic = true, Material = "glass" }));
        }
    }
}
