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
    }
}
