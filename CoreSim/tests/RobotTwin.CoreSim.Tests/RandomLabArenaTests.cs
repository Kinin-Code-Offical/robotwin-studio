using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-lab] Boxes, balls, cylinders and wedges thrown about in a walled pen with a step and a ramp in it: nothing they do
    /// among themselves gives them energy, none leaves through a wall or sinks into anything, no contact rubs harder than its load
    /// lets it, and in the end they all lie still. (It found a box beside a heavier one let through a wall by 16 mm: with every
    /// contact of the two let go, none was asked whether it closed.)
    /// </summary>
    public class RandomLabArenaTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabArenaTests(ITestOutputHelper output) => _out = output;

        private static readonly string[] Stuff = { "steel", "wood", "PLA", "rubber", "aluminium", "glass" };

        private const double Half = 0.25;

        internal static PhysicsScene Make(int seed)
        {
            var rng = new Random(9000 + seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var s = new PhysicsScene { AirDensity = 0 };
            SceneBody Fixed(string id, Vec3 size, Vec3 at, string material)
            {
                var b = s.AddBody(SceneBody.Box(id, size, 10, at, material));
                b.IsStatic = true;
                return b;
            }

            Fixed("floor", new Vec3(1, 1, 0.1), new Vec3(0, 0, -0.05), Stuff[rng.Next(Stuff.Length)]);
            string wall = Stuff[rng.Next(Stuff.Length)];
            Fixed("east", new Vec3(0.1, 0.7, 3), new Vec3(Half + 0.05, 0, 1.5), wall);
            Fixed("west", new Vec3(0.1, 0.7, 3), new Vec3(-Half - 0.05, 0, 1.5), wall);
            Fixed("north", new Vec3(0.7, 0.1, 3), new Vec3(0, Half + 0.05, 1.5), wall);
            Fixed("south", new Vec3(0.7, 0.1, 3), new Vec3(0, -Half - 0.05, 1.5), wall);
            Fixed("step", new Vec3(0.12, 0.2, 0.05), new Vec3(-Half + 0.06, 0.1, 0.025), Stuff[rng.Next(Stuff.Length)]);
            var ramp = Fixed("ramp", new Vec3(0.2, 0.15, 0.02), new Vec3(0.12, -0.15, 0.03), Stuff[rng.Next(Stuff.Length)]);
            ramp.Orientation = Quat.FromAxisAngle(Vec3.UnitY, U(-0.35, 0.35));
            int n = 4 + rng.Next(6);
            for (int i = 0; i < n; i++)
            {
                double a = U(0.02, 0.05), b = U(0.02, 0.05), c = U(0.01, 0.05), mass = U(0.02, 0.5);
                var at = new Vec3(U(-0.12, 0.12), U(-0.12, 0.12), 0.12 + 0.09 * i);
                string m = Stuff[rng.Next(Stuff.Length)], id = "b" + i;
                var body = rng.Next(4) switch
                {
                    0 => SceneBody.Box(id, new Vec3(a, b, c), mass, at, m),
                    1 => SceneBody.Sphere(id, a / 2, mass, at, m),
                    2 => SceneBody.Cylinder(id, a / 2, b, mass, at, m),
                    _ => Wedge(id, a, b, c, mass, at, m)
                };
                body.DragArea = Vec3.Zero;
                body.Orientation = Quat.FromAxisAngle(new Vec3(U(-1, 1), U(-1, 1), U(-1, 1) + 1e-3).Normalized(), U(0, 3));
                body.Velocity = new Vec3(U(-2, 2), U(-2, 2), U(-1, 1));
                body.AngularVelocity = new Vec3(U(-20, 20), U(-20, 20), U(-20, 20));
                s.AddBody(body);
            }

            return s;
        }

        /// <summary>A wedge: a box's lower half cut along its diagonal, as a hull about its own centre.</summary>
        private static SceneBody Wedge(string id, double a, double b, double c, double mass, Vec3 at, string material)
        {
            var corners = new List<Vec3>();
            foreach (double y in new[] { -b / 2, b / 2 })
            {
                corners.Add(new Vec3(-a / 3, y, -c / 3));
                corners.Add(new Vec3(2 * a / 3, y, -c / 3));
                corners.Add(new Vec3(-a / 3, y, 2 * c / 3));
            }

            var body = SceneBody.Box(id, new Vec3(a, b, c), mass, at, material);
            body.Shape = CollisionShape.ConvexHull(corners.ToArray());
            // a right prism's inertia about its own axes, its product of inertia left out: the body stays a lawful one
            body.Inertia = new Vec3(mass * (b * b / 12 + c * c / 18), mass * (a * a + c * c) / 18, mass * (b * b / 12 + a * a / 18));
            return body;
        }

        private static double Energy(PhysicsScene s)
        {
            double e = 0;
            foreach (var b in s.Bodies)
            {
                if (b.IsStatic) continue;
                var w = b.Orientation.InverseRotate(b.AngularVelocity);
                e += 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * (b.Inertia.X * w.X * w.X + b.Inertia.Y * w.Y * w.Y + b.Inertia.Z * w.Z * w.Z) + b.Mass * 9.81 * b.Position.Z;
            }

            return e;
        }

        [Fact]
        public void WhatIsThrownIntoThePenStaysInItAndGainsNothing()
        {
            var gains = new List<(double Gain, int Seed, double At)>();
            var deep = new List<(double Depth, int Seed, string Who)>();
            var past = new List<(double Past, int Seed, string Who)>();
            var escaped = new List<string>();
            var list = new List<ContactSample>();
            for (int seed = 0; seed < 50; seed++)
            {
                var s = Make(seed);
                double weight = s.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass) * 9.81, least = Energy(s), start = least, gain = 0, gainAt = 0, most = 0, rub = 0;
                string who = "", rubber = "";
                for (int i = 0; i < 3000; i++)
                {
                    s.Step(1e-3);
                    double e = Energy(s);
                    if ((e - least) / start > gain) (gain, gainAt) = ((e - least) / start, i * 1e-3);
                    least = Math.Min(least, e);
                    list.Clear();
                    s.CopyContacts(list);
                    foreach (var g in list.GroupBy(c => (c.A, c.B)))
                    {
                        double load = g.Sum(c => c.NormalForce), t = g.Aggregate(Vec3.Zero, (f, c) => f + c.Friction).Length;
                        double over = g.Key.B == null ? 0 : (t - s.PairOf(g.Key.A.MaterialIndex, g.Key.B.MaterialIndex).StaticFriction * load) / weight;
                        if (over > rub) (rub, rubber) = (over, $"{g.Key.A.Id}-{g.Key.B?.Id} at {i}");
                        double d = g.Max(c => c.Penetration);
                        if (d > most) (most, who) = (d, $"{g.Key.A.Id} ({g.Key.A.Shape?.Kind})-{g.Key.B?.Id} ({g.Key.B?.Shape?.Kind}) at {i}");
                    }
                }

                gains.Add((gain, seed, gainAt));
                deep.Add((most, seed, who));
                past.Add((rub, seed, rubber));
                foreach (var b in s.Bodies.Where(b => !b.IsStatic))
                {
                    if (Math.Abs(b.Position.X) > Half || Math.Abs(b.Position.Y) > Half || b.Position.Z < 0) escaped.Add($"seed {seed} {b.Id} ({b.Shape?.Kind}) at {b.Position.X:F3} {b.Position.Y:F3} {b.Position.Z:F3}");
                }
            }

            foreach (var g in gains.OrderByDescending(g => g.Gain).Take(5)) _out.WriteLine($"gain {g.Gain:P3} seed {g.Seed} by {g.At:F3} s");
            foreach (var g in deep.OrderByDescending(g => g.Depth).Take(5)) _out.WriteLine($"deep {g.Depth * 1000:F3} mm seed {g.Seed} {g.Who}");
            foreach (var g in past.OrderByDescending(g => g.Past).Take(3)) _out.WriteLine($"past {g.Past:E1} of the weight seed {g.Seed} {g.Who}");
            foreach (var e in escaped.Take(10)) _out.WriteLine("escaped " + e);
            Assert.Empty(escaped);
            Assert.True(gains.Max(g => g.Gain) < 0.002, "energy from nowhere");
            Assert.True(past.Max(g => g.Past) < 1e-3, "friction past its load");
            Assert.True(deep.Max(g => g.Depth) < 1e-3, "one body in another");
        }

        /// <summary>Left alone, every pen comes to rest: the last to do so are balls spinning on the spot.</summary>
        [Fact]
        public void EveryPenComesToRest()
        {
            var restless = new List<(double Moved, double Spin, string Who)>();
            for (int seed = 0; seed < 8; seed++)
            {
                var s = Make(seed);
                for (int i = 0; i < 18000; i++) s.Step(1e-3);
                var at = s.Bodies.ToDictionary(b => b, b => b.Position);
                for (int i = 0; i < 2000; i++) s.Step(1e-3);
                foreach (var b in s.Bodies.Where(b => !b.IsStatic)) restless.Add(((b.Position - at[b]).Length, b.AngularVelocity.Length, $"seed {seed} {b.Id} ({b.Shape?.Kind})"));
            }

            foreach (var g in restless.OrderByDescending(g => g.Moved).Take(3)) _out.WriteLine($"moved {g.Moved * 1e6:F2} um in the last two seconds, {g.Spin:F2} rad/s: {g.Who}");
            Assert.True(restless.Max(g => g.Moved) < 1e-4, "one still moves after eighteen seconds");
        }
    }
}
