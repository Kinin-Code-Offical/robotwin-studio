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

        /// <summary>
        /// The pen of a seed. <paramref name="kind"/>: "plain"; "uneven", masses from 5 g to 5 kg; "linked", every second body
        /// fastened to the one before it by a hinge, a slide, a ball joint or a weld.
        /// </summary>
        internal static PhysicsScene Make(int seed, string kind = "plain")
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
                double a = U(0.02, 0.05), b = U(0.02, 0.05), c = U(0.01, 0.05), mass = kind == "uneven" ? 0.005 * Math.Pow(1000, rng.NextDouble()) : U(0.02, 0.5);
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
                if (kind != "linked" || i % 2 == 0) continue;
                // the two meet halfway, one over the other, and set off together
                var before = s.Bodies[^2];
                body.Position = before.Position + new Vec3(0, 0, 0.065);
                body.Velocity = before.Velocity;
                body.AngularVelocity = before.AngularVelocity = Vec3.Zero;
                var joint = rng.Next(4) switch { 0 => JointKind.Hinge, 1 => JointKind.Slider, 2 => JointKind.Ball, _ => JointKind.Fixed };
                s.AddJoint(joint, body, before, before.Position + new Vec3(0, 0, 0.0325), rng.Next(2) == 0 ? Vec3.UnitZ : Vec3.UnitX, "j" + i);
                if (joint == JointKind.Slider)
                {
                    s.Joints[^1].Lower = -0.01;
                    s.Joints[^1].Upper = 0.02;
                }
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

        // [karisim-uzak] 315: a part wedged between the wall and the ramp was squeezed by 816 kN there, and thrown out at 12 km/s
        [Theory]
        [InlineData("plain")]
        [InlineData("uneven")]
        [InlineData("linked")]
        [InlineData("linked", 315)]
        [InlineData("linked", 2273)]   // [birakilan-surtunme] a ball thrown off two floors at one height by what it no longer rubbed with: 2.2 %
        [InlineData("plain", 457)]   // [sikisan-yigin] a glass rod wedged the same way, by 1.4 MN
        public void WhatIsThrownIntoThePenStaysInItAndGainsNothing(string kind, int only = -1)
        {
            var gains = new List<(double Gain, int Seed, double At)>();
            var deep = new List<(double Depth, int Seed, string Who)>();
            var past = new List<(double Past, int Seed, string Who)>();
            var squeezed = new List<(double Times, int Seed, string Who)>();
            var escaped = new List<string>();
            var list = new List<ContactSample>();
            for (int seed = Math.Max(0, only); seed < (only < 0 ? 50 : only + 1); seed++)
            {
                var s = Make(seed, kind);
                double weight = s.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass) * 9.81, least = Energy(s), start = least, gain = 0, gainAt = 0, most = 0, rub = 0;
                string who = "", rubber = "", wedged = "";
                double squeeze = 0;
                for (int i = 0; i < 3000; i++)
                {
                    // what those that move can give in a substep: a part at rest is struck by all of it at most, there and back
                    double blow = 2 * s.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass * (b.Velocity.Length + b.AngularVelocity.Length * b.EffectiveShape!.BoundingRadius)) / s.MaxSubstep;
                    s.Step(1e-3);
                    double e = Energy(s);
                    list.Clear();
                    s.CopyContacts(list);
                    if ((e - least) / start > gain) (gain, gainAt) = ((e - least) / start, i * 1e-3);
                    // (a ball landing on a roller a seventieth of its mass presses it 1.5 mm into the floor, and has a part of its
                    // energy back as that springs out: the least is the least with nothing pressed in)
                    if (kind == "plain" || !list.Any(c => c.Penetration > 2e-4)) least = Math.Min(least, e);
                    foreach (var g in list.GroupBy(c => (c.A, c.B)))
                    {
                        double load = g.Sum(c => c.NormalForce), t = g.Aggregate(Vec3.Zero, (f, c) => f + c.Friction).Length;
                        double over = g.Key.B == null ? 0 : (t - s.PairOf(g.Key.A.MaterialIndex, g.Key.B.MaterialIndex).StaticFriction * load) / weight;
                        if (over > rub) (rub, rubber) = (over, $"{g.Key.A.Id}-{g.Key.B?.Id} at {i}");
                        double d = g.Max(c => c.Penetration), lighter = 1 / (1 / g.Key.A.Mass + (g.Key.B == null || g.Key.B.IsStatic ? 0 : 1 / g.Key.B.Mass));
                        double springs = weight + blow + lighter * Math.Pow(2 * Math.PI * s.ContactHertz, 2) * d;   // [levha-yuk] two parts are one spring of their mass
                        if (g.Key.A.Velocity.Length < 0.01 && load > squeeze * springs) (squeeze, wedged) = (load / springs, $"{g.Key.A.Id}-{g.Key.B?.Id} at {i} ({load / weight:G3} times the weight of all)");
                        if (d > most) (most, who) = (d, $"{g.Key.A.Id} ({g.Key.A.Shape?.Kind})-{g.Key.B?.Id} ({g.Key.B?.Shape?.Kind}) at {i}");
                    }
                }

                gains.Add((gain, seed, gainAt));
                deep.Add((most, seed, who));
                past.Add((rub, seed, rubber));
                squeezed.Add((squeeze, seed, wedged));
                foreach (var b in s.Bodies.Where(b => !b.IsStatic))
                {
                    if (Math.Abs(b.Position.X) > Half || Math.Abs(b.Position.Y) > Half || b.Position.Z < 0) escaped.Add($"seed {seed} {b.Id} ({b.Shape?.Kind}) at {b.Position.X:F3} {b.Position.Y:F3} {b.Position.Z:F3}");
                }
            }

            foreach (var g in gains.OrderByDescending(g => g.Gain).Take(5)) _out.WriteLine($"{kind} gain {g.Gain:P3} seed {g.Seed} by {g.At:F3} s");
            foreach (var g in deep.OrderByDescending(g => g.Depth).Take(5)) _out.WriteLine($"{kind} deep {g.Depth * 1000:F3} mm seed {g.Seed} {g.Who}");
            foreach (var g in past.OrderByDescending(g => g.Past).Take(3)) _out.WriteLine($"{kind} past {g.Past:E1} of the weight seed {g.Seed} {g.Who}");
            foreach (var g in squeezed.OrderByDescending(g => g.Times).Take(3)) _out.WriteLine($"{kind} squeezed {g.Times:G3} times what springs would, seed {g.Seed} {g.Who}");
            foreach (var e in escaped.Take(10)) _out.WriteLine($"{kind} escaped {e}");
            Assert.Empty(escaped);
            // (two balls on a hinge thrown off a wall tumble at 226 rad/s, 0.2 rad a step)
            Assert.True(gains.Max(g => g.Gain) < (kind == "linked" ? 0.01 : 0.002), "energy from nowhere");
            Assert.True(past.Max(g => g.Past) < 1e-3, "friction past its load");
            // [karisim-uzak] (what rests is held by about what it weighs, a wedged part by its contacts' springs, as far as it is in, and by what strikes it: without the blows one pen in 150
            // is past 8 by a part at rest that something falls on)
            Assert.True(squeezed.Max(g => g.Times) < 8, "a part at rest squeezed by what nothing gives");
            // (a corner that comes down spinning goes over 1 mm in, in 3 plain pens of 500, 4 uneven ones and no linked one; the worst of 2000 uneven ones is the
            // 45th here, a box of 9 g that a ball of 4 kg drives into the ramp at 3 m/s: 3.6 mm for a step, and no energy gained)
            Assert.True(deep.Max(g => g.Depth) < (kind == "uneven" ? 4e-3 : 1.5e-3), "one body in another");
            Assert.True(deep.Count(g => g.Depth > 1.5e-3) <= 1, "several bodies in others");
        }

        /// <summary>Left alone, every pen comes to rest: the last to do so are balls spinning on the spot, and a roller spinning on its rim as a coin does (19 s).</summary>
        [Fact]
        public void EveryPenComesToRest()
        {
            var restless = new List<(double Moved, double Spin, string Who)>();
            for (int seed = 0; seed < 8; seed++)
            {
                var s = Make(seed);
                for (int i = 0; i < 22000; i++) s.Step(1e-3);
                var at = s.Bodies.ToDictionary(b => b, b => b.Position);
                for (int i = 0; i < 2000; i++) s.Step(1e-3);
                foreach (var b in s.Bodies.Where(b => !b.IsStatic)) restless.Add(((b.Position - at[b]).Length, b.AngularVelocity.Length, $"seed {seed} {b.Id} ({b.Shape?.Kind})"));
            }

            foreach (var g in restless.OrderByDescending(g => g.Moved).Take(3)) _out.WriteLine($"moved {g.Moved * 1e6:F2} um in the last two seconds, {g.Spin:F2} rad/s: {g.Who}");
            Assert.True(restless.Max(g => g.Moved) < 1e-4, "one still moves after twenty-two seconds");
        }
    }
}
