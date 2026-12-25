using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [levha-yuk] What each of several supports bears. Statics alone does not say it from the fourth on (from the third in a line): the supports' give does, and like supports
    /// give alike. Under a rigid part the loads are then a plane over where the supports stand, F = a + b·x + c·y with the forces and moments in balance.
    /// </summary>
    public class SupportLoadTests
    {
        private readonly ITestOutputHelper _out;

        public SupportLoadTests(ITestOutputHelper output) => _out = output;

        /// <summary>A 2 kg beam, 1 m long, on posts or on balls across from each other: at (x), its middle over nought. The middle one of three bore 0.43 to 0.54 of it, not a third.</summary>
        [Theory]
        [InlineData("posts", "-0.45 0 0.45")]
        [InlineData("balls", "-0.45 0 0.45")]
        [InlineData("posts", "-0.45 -0.225 0 0.225 0.45")]
        [InlineData("balls", "-0.45 -0.225 0 0.225 0.45")]
        [InlineData("posts", "-0.4 0 0.2 0.45")]
        [InlineData("balls", "-0.4 0 0.2 0.45")]
        [InlineData("posts", "-0.45 -0.44 -0.43 0.3")]
        public void ARigidBeamBearsOnLikeSupportsAsOnLikeSprings(string kind, string at)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            var top = s.AddBody(SceneBody.Box("beam", new Vec3(1.0, 0.04, 0.02), 2, new Vec3(0, 0, 0.05), "steel"));
            var under = new List<(double X, double Y, double Deep, SceneBody[] Parts)>();
            foreach (double x in at.Split(' ').Select(x => double.Parse(x, CultureInfo.InvariantCulture)))
                if (kind == "posts") under.Add((x, 0, 0.02, new[] { s.AddBody(SceneBody.StaticBox("post", new Vec3(0.02, 0.04, 0.02), new Vec3(x, 0, 0.03), Quat.Identity, "steel")) }));
                else under.Add((x, 0, 0, new[] { Ball(s, x, -0.012, 0.03, 1, true), Ball(s, x, 0.012, 0.03, 1, true) }));
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            Assert.InRange(Worst(s, top, under, kind), 0, 0.001);
        }

        /// <summary>A plate on four to nine posts or balls anywhere under it, where all of them bear.</summary>
        [Fact]
        public void APlateBearsOnSupportsAnywhereAsOnLikeSprings()
        {
            double worst = 0;
            int judged = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var rng = new Random(seed);
                var s = new PhysicsScene { AirDensity = 0 };
                double a = 0.1 + 0.3 * rng.NextDouble(), b = 0.1 + 0.3 * rng.NextDouble(), t = 0.005 + 0.03 * rng.NextDouble();
                var top = s.AddBody(SceneBody.Box("plate", new Vec3(a, b, t), 0.2 + 3 * rng.NextDouble(), new Vec3(0, 0, 0.04 + t / 2), "steel"));
                var under = new List<(double X, double Y, double Deep, SceneBody[] Parts)>();
                int n = 4 + rng.Next(6);
                for (int tries = 0; under.Count < n && tries < 1000; tries++)
                {
                    double x = (rng.NextDouble() - 0.5) * (a - 0.024), y = (rng.NextDouble() - 0.5) * (b - 0.024);
                    if (under.Any(u => Math.Abs(u.X - x) < 0.024 && Math.Abs(u.Y - y) < 0.024)) continue;
                    if (rng.Next(2) == 0) under.Add((x, y, 0, new[] { Ball(s, x, y, 0.03, 1, true) }));
                    else under.Add((x, y, 0.01, new[] { s.AddBody(SceneBody.StaticBox("post", new Vec3(0.02, 0.02, 0.02), new Vec3(x, y, 0.03), Quat.Identity, "steel")) }));
                }

                if (Shares(under).Any(f => f < 0.01) || Least(under) < 0) continue;   // (one would have to pull, or a post's corner)
                for (int i = 0; i < 1000; i++) s.Step(1e-3);
                judged++;
                worst = Math.Max(worst, Worst(s, top, under, $"{seed}: {n}"));
            }

            _out.WriteLine($"{judged} plates, {worst:P3} of the weight off at most");
            Assert.InRange(judged, 20, 60);
            Assert.InRange(worst, 0, 0.001);
        }

        /// <summary>A box, a ball, a flat plate and a pole lie in the ground alike, by g/(2πf)²: the spring is of the part's own mass.</summary>
        [Theory]
        [InlineData("box")]
        [InlineData("ball")]
        [InlineData("plate")]
        [InlineData("pole")]
        public void APartLiesInTheGroundByItsOwnSpring(string kind)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            var (part, up) = kind switch
            {
                "ball" => (SceneBody.Sphere("ball", 0.02, 0.3, new Vec3(0, 0, 0.02), "steel"), 0.02),
                "plate" => (SceneBody.Box("plate", new Vec3(0.3, 0.2, 0.004), 1, new Vec3(0, 0, 0.002), "steel"), 0.002),
                "pole" => (SceneBody.Box("pole", new Vec3(0.02, 0.03, 0.4), 1, new Vec3(0, 0, 0.2), "steel"), 0.2),
                _ => (SceneBody.Box("box", new Vec3(0.05, 0.05, 0.05), 0.5, new Vec3(0, 0, 0.025), "steel"), 0.025),
            };
            s.AddBody(part);
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            double sunk = up - part.Position.Z, spring = 9.80665 / Math.Pow(2 * Math.PI * s.ContactHertz, 2);
            _out.WriteLine($"{kind}: {sunk * 1e6:F4} um in, {spring * 1e6:F4} by its spring");
            Assert.InRange(sunk, 0.999 * spring, 1.001 * spring);
        }

        /// <summary>
        /// [masa-yuk] A table on four light legs with a weight anywhere on it: each leg bears the like springs' share, and goes on bearing it. The contacts on both sides of a light part under a
        /// heavy one were solved as one rigid system, which leaves it open who bears what: a leg was off by an eighth of the whole weight and its load wandered by a twentieth a second.
        /// </summary>
        [Theory]
        [InlineData(0.02, 0.5)]
        [InlineData(0.02, 5)]
        [InlineData(0.05, 5)]
        [InlineData(0.2, 5)]
        public void ATablesLightLegsBearTheirShares(double leg, double top)
        {
            double worst = 0, wanders = 0;
            for (int seed = 0; seed < 6; seed++)
            {
                var r = new Random(seed);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                var s = new PhysicsScene { AirDensity = 0 };
                var legs = new SceneBody[4];
                double x = U(0.12, 0.2), y = U(0.08, 0.15);
                for (int i = 0; i < 4; i++)
                    legs[i] = s.AddBody(SceneBody.Box("leg" + i, new Vec3(0.03, 0.03, 0.3), leg, new Vec3(i < 2 ? -x : x, i % 2 == 0 ? -y : y, 0.15), "wood"));
                s.AddBody(SceneBody.Box("top", new Vec3(0.5, 0.4, 0.02), top, new Vec3(0, 0, 0.31), "wood"));
                double wx = U(-0.08, 0.08), wy = U(-0.05, 0.05), weight = 0.6 * top;
                s.AddBody(SceneBody.Box("weight", new Vec3(0.04, 0.04, 0.04), weight, new Vec3(wx, wy, 0.34), "steel"));
                for (int i = 0; i < 2000; i++) s.Step(1e-3);
                var touches = new List<ContactSample>();
                double[] Bears()
                {
                    touches.Clear();
                    s.CopyContacts(touches);
                    return legs.Select(l => touches.Where(c => c.A == l && c.B == null).Sum(c => c.NormalForce) / 9.80665).ToArray();
                }

                // four square feet: like springs at their corners
                double all = top + weight, xx = 4 * (x * x + 0.015 * 0.015), yy = 4 * (y * y + 0.015 * 0.015);
                double Share(int i) => leg + all / 4 + weight * wx * (i < 2 ? -x : x) / xx + weight * wy * (i % 2 == 0 ? -y : y) / yy;
                var first = Bears();
                for (int k = 0; k < 10; k++)
                {
                    for (int i = 0; i < 50; i++) s.Step(1e-3);
                    var now = Bears();
                    for (int i = 0; i < 4; i++)
                    {
                        worst = Math.Max(worst, Math.Abs(now[i] - Share(i)) / all);
                        wanders = Math.Max(wanders, Math.Abs(now[i] - first[i]) / all);
                    }
                }
            }

            _out.WriteLine($"legs of {leg} kg under {1.6 * top} kg: a leg's load at most {worst:P2} of the weight off, wanders by {wanders:E1} of it in half a second");
            Assert.InRange(worst, 0, 0.004);
            Assert.InRange(wanders, 0, 1e-6);
        }

        private static SceneBody Ball(PhysicsScene s, double x, double y, double z, double mass, bool still)
        {
            var ball = SceneBody.Sphere("ball", 0.01, mass, new Vec3(x, y, z), "steel");
            ball.IsStatic = still;
            return s.AddBody(ball);
        }

        /// <summary>The most a support bears more or less than its share, in the weight.</summary>
        private double Worst(PhysicsScene s, SceneBody top, List<(double X, double Y, double Deep, SceneBody[] Parts)> under, string what)
        {
            var touches = new List<ContactSample>();
            s.CopyContacts(touches);
            var bears = under.Select(u => touches.Where(c => u.Parts.Contains(c.A) || u.Parts.Contains(c.B)).Sum(c => c.NormalForce) / (top.Mass * 9.80665)).ToArray();
            var share = Shares(under);
            _out.WriteLine($"{what}: " + string.Join("  ", bears.Select((b, i) => $"{b:F4} ({share[i]:F4})")));
            return bears.Select((b, i) => Math.Abs(b - share[i])).Max();
        }

        /// <summary>What each bears of a weight over nought: the plane whose forces and moments balance it (the least squares of like springs, a post's at its corners).</summary>
        private static double[] Shares(List<(double X, double Y, double Deep, SceneBody[] Parts)> under)
        {
            var (mx, my, b, c) = Plane(under);
            return under.Select(u => 1.0 / under.Count + b * (u.X - mx) + c * (u.Y - my)).ToArray();
        }

        /// <summary>The least a post's corner or a ball bears, as a share of what one of all alike would.</summary>
        private static double Least(List<(double X, double Y, double Deep, SceneBody[] Parts)> under)
        {
            var (mx, my, b, c) = Plane(under);
            return under.Min(u => 1.0 / under.Count + b * (u.X - mx) + c * (u.Y - my) - (u.Deep > 0 ? Math.Abs(b) * 0.01 + Math.Abs(c) * u.Deep : 0));
        }

        private static (double Mx, double My, double B, double C) Plane(List<(double X, double Y, double Deep, SceneBody[] Parts)> under)
        {
            int n = under.Count;
            double[] wide = new double[n], deep = new double[n];   // (what the points of one add to the second moments)
            for (int i = 0; i < n; i++)
            {
                if (under[i].Parts.Length > 1) deep[i] = 0.012 * 0.012;
                else if (under[i].Deep > 0) (wide[i], deep[i]) = (0.01 * 0.01, under[i].Deep * under[i].Deep);
            }

            double mx = under.Average(u => u.X), my = under.Average(u => u.Y);
            double xx = under.Sum(u => (u.X - mx) * (u.X - mx)) + wide.Sum(), yy = under.Sum(u => (u.Y - my) * (u.Y - my)) + deep.Sum();
            double xy = under.Sum(u => (u.X - mx) * (u.Y - my)), det = xx * yy - xy * xy;
            return (mx, my, (-mx * yy + my * xy) / det, (-my * xx + mx * xy) / det);
        }
    }
}
