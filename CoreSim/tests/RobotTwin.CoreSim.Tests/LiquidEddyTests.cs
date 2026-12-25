using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [su-akmazligi] How thick the solver itself makes the liquid: a known fault, open. Sloshing, a tilted glass and a falling drop turn nothing and cannot show it. The pushes that
    /// carry the water's weight are some hundred times those that turn an eddy, and what they are off by acts as friction. The bounds hold it at its size of 25 December.
    /// </summary>
    public class LiquidEddyTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidEddyTests(ITestOutputHelper output) => _out = output;

        private static PhysicsScene Tank(double length, double width, double height)
        {
            const double t = 0.01;
            var scene = new PhysicsScene { GroundEnabled = false };
            void Wall(Vec3 at, Vec3 size) => scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = at, IsStatic = true, Material = "glass" });
            Wall(new Vec3(0, 0, -t / 2), new Vec3(length + 2 * t, width + 2 * t, t));
            foreach (int side in new[] { -1, 1 })
            {
                Wall(new Vec3(side * (length + t) / 2, 0, height / 2), new Vec3(t, width + 2 * t, height));
                Wall(new Vec3(0, side * (width + t) / 2, height / 2), new Vec3(length, t, height));
            }

            return scene;
        }

        /// <summary>
        /// One eddy as wide as its tank and as deep as its water (Taylor and Green's), 50 mm/s at its fastest: in water it would lose 0.3 % of its speed in 200 ms. Here it loses 36 %,
        /// as in a liquid some 300 times as thick.
        /// </summary>
        [Fact]
        public void AnEddyDiesNoSoonerThanItDid()
        {
            const double s = 0.0035, side = 15 * s, width = 7 * s, speed = 0.05;
            var scene = Tank(side, width, 0.08);
            var water = new LiquidBody("water", LiquidKind.Water, s) { SleepEnabled = false };
            water.Add(LiquidBody.Lattice(new Vec3(-side / 2, -width / 2, 0), new Vec3(side / 2, width / 2, side), s, _ => true));
            water.Settle(scene);
            for (int i = 0; i < 300; i++) water.Step(scene, 1e-3);
            double k = Math.PI / side;
            Vec3 Eddy(Vec3 p) => new Vec3(Math.Sin(k * (p.X + side / 2)) * Math.Cos(k * p.Z), 0, -Math.Cos(k * (p.X + side / 2)) * Math.Sin(k * p.Z));
            double Turns()
            {
                double along = 0, all = 0;
                for (int i = 0; i < water.Count; i++)
                {
                    var e = Eddy(water.Position(i));
                    along += e.Dot(water.Velocity(i));
                    all += e.Dot(e);
                }

                return along / all / speed;
            }

            for (int i = 0; i < water.Count; i++) water.SetVelocity(i, water.Velocity(i) + Eddy(water.Position(i)) * speed);
            double first = Turns(), late = 0;
            for (int i = 1; i <= 200; i++)
            {
                water.Step(scene, 1e-3);
                if (i > 180) late += Turns() / 20;
            }

            double nu = Math.Log(first / late) / 0.19 / (2 * k * k);
            _out.WriteLine($"after 200 ms {late / first:0.000} of its speed: as if the water were {nu * 1e6:0} times as thick");
            Assert.InRange(late / first, 0.55, 1.02);
        }

        /// <summary>
        /// A 20 mm cube moved through still water at 10 mm/s, all of it under water: water would hold it back with some 0.025 mN. The particles do with 2.4 mN, a thirtieth of its lift.
        /// </summary>
        [Fact]
        public void WhatIsMovedSlowlyThroughWaterIsHeldBackNoMoreThanItWas()
        {
            const double s = 0.0035, speed = 0.01, side = 0.02;
            var scene = Tank(0.1, 0.06, 0.08);
            var cube = scene.AddBody(new SceneBody
            {
                Shape = CollisionShape.Box(new Vec3(side, side, side)), Position = new Vec3(-0.01, 0, 0.025), IsStatic = true, IsKinematic = true, Material = "glass"
            });
            var water = new LiquidBody("water", LiquidKind.Water, s) { SleepEnabled = false };
            double clear = side / 2 + s / 2;
            water.Add(LiquidBody.Lattice(new Vec3(-0.05, -0.03, 0), new Vec3(0.05, 0.03, 0.05), s, p =>
            {
                var d = p - cube.Position;
                return Math.Abs(d.X) > clear || Math.Abs(d.Y) > clear || Math.Abs(d.Z) > clear;
            }));
            water.Settle(scene);
            for (int i = 0; i < 300; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
            }

            cube.Velocity = new Vec3(speed, 0, 0);
            double held = 0;
            int n = 0;
            var from = cube.Position;
            for (int i = 0; i < 2000; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                if (i < 500 || !water.LastForces.TryGetValue(cube, out var force)) continue;
                held -= force.X;
                n++;
            }

            held /= n;
            _out.WriteLine($"held back by {held * 1e6:0} uN over {(cube.Position - from).X * 1e3:0.0} mm");
            Assert.InRange((cube.Position - from).X, 0.0199, 0.0201);
            Assert.InRange(held, 0, 3.2e-3);
        }
    }
}
