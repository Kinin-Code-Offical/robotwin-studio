using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yan-yana] Two cylinders pressed into each other are as deep as their shortest way apart, and that way has a closed form for each
    /// direction: what the two reach along it, less how far their middles are. No contact goes deeper than the shortest of them, and one
    /// says it. Two rollers side by side, their ends past one another by a tenth of their length, were pushed apart along their length: 6.5 mm
    /// at once for 0.4.
    /// </summary>
    public class CylinderPairTests
    {
        private readonly ITestOutputHelper _out;

        public CylinderPairTests(ITestOutputHelper output) => _out = output;

        private readonly record struct Pair(double Ra, double Ha, double Rb, double Hb, Vec3 Axis, Vec3 At)
        {
            /// <summary>How deep they are in each other along a direction (the first one lies along x at the origin).</summary>
            public double Along(Vec3 n)
            {
                static double Reach(Vec3 axis, double r, double half, Vec3 n)
                {
                    double c = Math.Abs(axis.Dot(n));
                    return half * c + r * Math.Sqrt(Math.Max(0, 1 - c * c));
                }

                return Reach(Vec3.UnitX, Ra, Ha, n) + Reach(Axis, Rb, Hb, n) - Math.Abs(n.Dot(At));
            }
        }

        [Fact]
        public void NoContactOfTwoCylindersGoesDeeperThanTheirShortestWayApart()
        {
            var rng = new Random(5);
            var contacts = new List<ContactSample>();
            double worst = 0;
            string at = "";
            int met = 0;
            for (int k = 0; k < 20000; k++)
            {
                double R() => 0.008 + 0.015 * rng.NextDouble();
                double H() => 0.004 + 0.03 * rng.NextDouble();
                double S(double wide) => wide * (rng.NextDouble() - 0.5);
                var axis = new Vec3(1, S(0.3), S(0.1)).Normalized();
                var p = new Pair(R(), H(), R(), H(), axis, default);
                // beside each other with their sides a little into one another, anywhere along their length
                double turn = 2 * Math.PI * rng.NextDouble(), pressed = 3e-4 * rng.NextDouble();
                var aside = new Vec3(0, Math.Cos(turn), Math.Sin(turn));
                p = p with { At = Vec3.UnitX * S(2 * (p.Ha + p.Hb)) + aside * (p.Ra + p.Rb - pressed) };
                // (the shortest of the ways a side, an end or a rim may take; any one of them is a bound on the depth)
                double shortest = Math.Min(p.Along(Vec3.UnitX), Math.Min(p.Along(axis), p.Along(aside)));
                for (int i = 0; i < 64; i++)
                {
                    double t = Math.PI * i / 64;
                    shortest = Math.Min(shortest, p.Along(new Vec3(0, Math.Cos(t), Math.Sin(t))));
                }

                if (!(shortest > 0 && shortest < 6e-4)) continue;   // (what a blow leaves; deeper ones need not find the very shortest)
                var scene = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false };
                scene.Bodies.Add(Cylinder("a", p.Ra, p.Ha, Vec3.Zero, Vec3.UnitX, aside * 0.1));
                scene.Bodies.Add(Cylinder("b", p.Rb, p.Hb, p.At, axis, Vec3.Zero));
                scene.Step(1e-7);
                contacts.Clear();
                scene.CopyContacts(contacts);
                if (contacts.Count == 0) continue;
                met++;
                double over = contacts.Max(c => c.Penetration) - shortest;
                if (over <= worst) continue;
                worst = over;
                at = $"pair {k}: {(over + shortest) * 1000:F2} mm deep for {shortest * 1000:F2}, their ends past one another by {p.Along(Vec3.UnitX) * 1000:F1} mm";
            }

            _out.WriteLine($"{met} pairs met, at worst {worst * 1000:F3} mm too deep; {at}");
            Assert.True(met > 3000, $"{met} pairs met");
            Assert.True(worst < 3e-4, at);
        }

        /// <summary>
        /// [kose-yeri] A cylinder's rim across a box's edge, touching within 10 µm: along any direction n the two are n·d less what each reaches apart, and how far they are is the most of
        /// it over all directions. Their contact, told by their cores a skin inside them, was up to 12 µm deeper than that.
        /// [linux-kenar-izi] And one in a few thousand 3 to 8 µm still, another one after a nudge of a picometre: the way was right to a ten thousandth of a radian, on arms of 30 mm.
        /// </summary>
        [Theory]
        [InlineData(7)]
        [InlineData(12)]
        [InlineData(22)]
        [InlineData(42)]
        public void ARimAcrossAnEdgeIsAsFarAsTheirBestWaySays(int seed)
        {
            var rng = new Random(seed);
            double U() => rng.NextDouble();
            Vec3 Any()
            {
                while (true)
                {
                    var v = new Vec3(2 * U() - 1, 2 * U() - 1, 2 * U() - 1);
                    if (v.Length < 1 && v.Length > 0.05) return v.Normalized();
                }
            }

            var contacts = new List<ContactSample>();
            int met = 0;
            double worst = 0;
            string at = "";
            for (int k = 0; k < 1500; k++)
            {
                double x = 0.006 + 0.03 * U(), y = 0.006 + 0.03 * U(), z = 0.006 + 0.03 * U(), r = 0.003 + 0.015 * U(), half = 0.003 + 0.015 * U();
                Quat qa = Quat.FromAxisAngle(Any(), 6 * U()), qb = Quat.FromAxisAngle(Any(), 6 * U());
                double Apart(Vec3 d, Vec3 n)
                {
                    Vec3 a = qa.InverseRotate(n), b = qb.InverseRotate(n);
                    return n.Dot(d) - (Math.Abs(a.X) * x + Math.Abs(a.Y) * y + Math.Abs(a.Z) * z) / 2 - Math.Sqrt(b.X * b.X + b.Y * b.Y) * r - Math.Abs(b.Z) * half;
                }

                (double Apart, Vec3 Way) Best(Vec3 d, Vec3 n)
                {
                    double most = Apart(d, n), was = most;
                    for (double step = 0.3; step > 1e-6;)
                    {
                        Vec3 u = (Math.Abs(n.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX).Cross(n).Normalized(), w = n.Cross(u), from = n;
                        for (int i = 0; i < 16; i++)
                        {
                            var m = (from + (u * Math.Cos(i * Math.PI / 8) + w * Math.Sin(i * Math.PI / 8)) * step).Normalized();
                            if (Apart(d, m) is var e && e > most) (most, n) = (e, m);
                        }

                        if (!(most > was)) step /= 2;
                        was = most;
                    }

                    return (most, n);
                }

                Vec3 towards = Any(), way = towards;
                double far = 0.08, wanted = 1e-5 * (2 * U() - 1), apart = 1;
                for (int i = 0; i < 20 && Math.Abs(apart - wanted) > 5e-8; i++)
                {
                    if (i > 0) far -= (apart - wanted) / Math.Max(0.05, way.Dot(towards));
                    (apart, way) = Best(towards * far, way);
                }

                if (Math.Abs(apart - wanted) > 1e-7) continue;
                var scene = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false };
                var box = SceneBody.Box("box", new Vec3(x, y, z), 0.02, towards * far, "steel");
                box.Orientation = qa;
                scene.AddBody(box);
                var tube = SceneBody.Cylinder("tube", r, 2 * half, 0.02, Vec3.Zero, "steel");
                tube.Orientation = qb;
                scene.AddBody(tube);
                scene.Step(1e-7);
                contacts.Clear();
                scene.CopyContacts(contacts);
                if (contacts.Count != 1) continue;   // (more: a face or a side on another)
                var n1 = contacts[0].Normal.Dot(way) < 0 ? contacts[0].Normal * -1 : contacts[0].Normal;
                apart = Math.Max(apart, Best(towards * far, n1).Apart);
                met++;
                double over = contacts[0].Penetration + apart;
                if (over <= worst) continue;
                worst = over;
                at = $"pair {k}: {contacts[0].Penetration * 1e6:F2} µm deep for {-apart * 1e6:F2}";
            }

            _out.WriteLine($"{met} pairs met, at worst {worst * 1e6:F2} µm too deep; {at}");
            Assert.True(met > 100, $"{met} pairs met");
            Assert.True(worst < 3e-6, at);
        }

        private static SceneBody Cylinder(string id, double radius, double half, Vec3 at, Vec3 axis, Vec3 velocity)
        {
            var across = Vec3.UnitZ.Cross(axis);
            return new SceneBody(id)
            {
                Shape = CollisionShape.Cylinder(radius, 2 * half),
                Mass = 1,
                Inertia = new Vec3(1e-4, 1e-4, 1e-4),
                Position = at,
                Orientation = Quat.FromAxisAngle(across.Normalized(), Math.Atan2(across.Length, axis.Z)),
                Velocity = velocity
            };
        }

        /// <summary>
        /// [kose-yeri] A cylinder leaning on its rim tips over a disc's end as over a box's top, wherever on it: ω² = 2·m·g·(h₀ − h) / (I + m·r²) about its corner. Beside the disc's middle
        /// its rim was looked for towards that middle, and what bore it stood 0.2 to 3.3 mm from its corner: it tipped 7 to 15 % off.
        /// </summary>
        [Theory]
        [InlineData(20, 0.01)]
        [InlineData(40, 0.01)]
        [InlineData(40, 0.03)]
        [InlineData(60, 0.03)]
        public void ACylinderTipsOverADiscsEndAsOverABox(double tiltDegrees, double aside)
        {
            const double R = 0.0065, Long = 0.0125, Mass = 0.005, Top = 1;
            double tilt = tiltDegrees * Math.PI / 180;
            double High(double lean) => R * Math.Sin(lean) + Long / 2 * Math.Cos(lean);
            (double[] Leans, double Off) Tips(SceneBody under)
            {
                var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false, MaxSubstep = 1.25e-4 };
                under.IsStatic = true;
                s.AddBody(under);
                var rod = s.AddBody(SceneBody.Cylinder("rod", R, Long, Mass, new Vec3(0.003, aside, Top + High(tilt)), "steel"));
                rod.Orientation = Quat.FromAxisAngle(Vec3.UnitY, tilt) * Quat.FromAxisAngle(Vec3.UnitZ, 0.4);
                double about = Mass * (3 * R * R + Long * Long) / 12 + Mass * (R * R + Long * Long / 4), off = 0;
                var leans = new List<double>();
                for (int i = 1; i <= 40; i++)
                {
                    s.Step(1e-3);
                    double lean = Math.Acos(Math.Min(1, Math.Abs(rod.Orientation.Rotate(Vec3.UnitZ).Z)));
                    if (lean < 0.05 || lean > 1.5) break;   // it stands, or lies
                    leans.Add(lean);
                    if (i > 5) off = Math.Max(off, Math.Abs(rod.AngularVelocity.Length / Math.Sqrt(2 * Mass * -s.Gravity.Z * (High(tilt) - High(lean)) / about) - 1));
                }

                return (leans.ToArray(), off);
            }

            var box = Tips(SceneBody.Box("under", new Vec3(0.1, 0.1, 0.02), 1, new Vec3(0, 0, Top - 0.01), "wood"));
            var disc = Tips(SceneBody.Cylinder("under", 0.05, 0.02, 1, new Vec3(0, 0, Top - 0.01), "wood"));
            double apart = box.Leans.Zip(disc.Leans, (x, y) => Math.Abs(x - y)).Max();
            _out.WriteLine($"{tiltDegrees}°, {aside * 1e3:F0} mm beside the middle: {box.Off * 100:F2} % off the closed form on the box, {disc.Off * 100:F2} % on the disc; {apart:E1} rad apart");
            Assert.True(box.Leans.Length > 30 && Math.Abs(disc.Leans[^1] - tilt) > 0.05, "it tips");
            Assert.True(disc.Off < 0.03, $"{disc.Off * 100:F1} % off the closed form");
            Assert.True(apart < 1e-5, $"{apart} rad from how it goes on the box");
        }
    }
}
