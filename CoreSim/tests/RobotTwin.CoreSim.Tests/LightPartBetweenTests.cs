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
    /// [sikisan-enerji] A light part struck between a heavy one and the floor: nothing here drives anything, so nothing may gain. What came down at 0.14 m/s went up at 0.36, for the blow's push
    /// was given a second time as a load that is carried; and 155 g went 2 mm into 10 g, for the blow was left half solved.
    /// </summary>
    public class LightPartBetweenTests
    {
        private readonly ITestOutputHelper _out;

        public LightPartBetweenTests(ITestOutputHelper output) => _out = output;

        private static MeshModel Lathe((double R, double Z)[] outline, int sides)
        {
            var mesh = new MeshModel();
            int m = outline.Length;
            for (int i = 0; i < sides; i++)
                foreach (var (r, z) in outline) mesh.AddVertex(new Vec3(r * Math.Cos(2 * Math.PI * i / sides), r * Math.Sin(2 * Math.PI * i / sides), z));
            for (int i = 0; i < sides; i++)
                for (int k = 0; k < m; k++)
                {
                    int a = i * m + k, b = i * m + (k + 1) % m, c = (i + 1) % sides * m + k, d = (i + 1) % sides * m + (k + 1) % m;
                    mesh.AddTriangle(a, c, b);
                    mesh.AddTriangle(b, c, d);
                }

            return mesh;
        }

        /// <summary>A part of a kind, <paramref name="mass"/> heavy and about <paramref name="size"/> across.</summary>
        private static SceneBody Part(string id, string kind, double mass, double size)
        {
            double r = 0.6 * size, h = 0.4 * size, p = 0.1 * r;
            switch (kind)
            {
                case "box": return SceneBody.Box(id, new Vec3(size, 1.5 * size, 0.7 * size), mass, default, "wood");
                case "cylinder": return SceneBody.Cylinder(id, r, 2 * h, mass, default, "plastic");
            }

            var mesh = Lathe(kind == "tube"
                ? new[] { (0.7 * r, -h), (r, -h), (r, h), (0.7 * r, h) }
                : new[] { (0.2 * r, -0.3 * h), (0.75 * r, -0.3 * h), (0.75 * r, -h), (r - p, -h), (r, p - h), (r, h - p), (r - p, h), (0.75 * r, h), (0.75 * r, 0.3 * h), (0.2 * r, 0.3 * h) }, 32);
            double volume = SceneBody.FromMesh(id, mesh, 1000, concave: true).Mass / 1000;
            return SceneBody.FromMesh(id, mesh, mass / volume, material: "plastic", maxHullVertices: 64, concave: true);
        }

        private static Vec3 Any(Random r) => new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, r.NextDouble() - 0.5);

        [Theory]
        [InlineData("box", "wheel")]
        [InlineData("wheel", "tube")]
        [InlineData("tube", "tube")]
        [InlineData("box", "box")]
        [InlineData("cylinder", "box")]
        public void ItThrowsNothingUp(string light, string heavy)
        {
            const int Falls = 400;
            var most = new double[Falls];
            Parallel.For(0, Falls, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            {
                var r = new Random(k);
                var s = new PhysicsScene { AirDensity = 0 };
                SceneBody a = Part("light", light, 0.01, 0.02), b = Part("heavy", heavy, 0.1, 0.03);
                a.Orientation = Quat.FromAxisAngle(Any(r).Normalized(), 6 * r.NextDouble());
                b.Orientation = Quat.FromAxisAngle(Any(r).Normalized(), 6 * r.NextDouble());
                a.Position = new Vec3(0, 0, 0.02 + 0.02 * r.NextDouble());
                b.Position = new Vec3((r.NextDouble() - 0.5) * 0.02, (r.NextDouble() - 0.5) * 0.02, 0.08);
                a.AngularVelocity = Any(r) * 60;
                b.AngularVelocity = Any(r) * 40;
                b.Velocity = new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, -1.5 * r.NextDouble());
                s.AddBody(a);
                s.AddBody(b);
                double was = Energy(s);
                for (int i = 0; i < 500; i++)
                {
                    s.Step(1e-3);
                    double now = Energy(s);
                    most[k] = Math.Max(most[k], now - was);
                    was = now;
                }
            });
            _out.WriteLine($"a {heavy} on a {light}: the most gained in a step {most.Max() * 1e6:F1} uJ (fall {Array.IndexOf(most, most.Max())}); more than 1 uJ in {most.Count(x => x > 1e-6)} of {Falls}");
            Assert.True(most.Max() < 1e-4, $"{most.Max() * 1e6:F0} uJ from nothing in fall {Array.IndexOf(most, most.Max())}");   // (their blows are of 50 to 130 mJ)
        }

        private static double Energy(PhysicsScene s) => s.KineticEnergy() + s.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass * 9.80665 * b.Position.Z);

        /// <summary>Eight boxes 2 mm over each other, each twice as heavy as the one under it: what their springs give back as they land is little of what they fell with.</summary>
        [Fact]
        public void ATowerHeavyAtItsTopLandsWithoutRattling()
        {
            var s = new PhysicsScene { AirDensity = 0 };
            for (int i = 0; i < 8; i++) s.AddBody(SceneBody.Box("b" + i, new Vec3(0.05, 0.05, 0.02), 0.01 * Math.Pow(2, i), new Vec3(0, 0, 0.012 + 0.022 * i), "wood"));
            double first = Energy(s), was = first, gained = 0;
            for (int i = 0; i < 1500; i++)
            {
                s.Step(1e-3);
                double now = Energy(s);
                gained += Math.Max(0, now - was);
                was = now;
            }

            _out.WriteLine($"it lost {(first - was) * 1e3:F1} mJ, and gained {gained * 1e3:F2} on the way; its top at {s.Bodies[^1].Position.Z * 1e3:F3} mm");
            Assert.True(gained < 0.1 * (first - was), $"{gained * 1e3:F1} mJ gained of {(first - was) * 1e3:F1}");
            Assert.InRange(s.Bodies[^1].Position.Z, 0.1498, 0.15);
        }
    }
}
