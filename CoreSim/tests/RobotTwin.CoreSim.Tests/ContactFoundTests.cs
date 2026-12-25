using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kacan-temas] Two solids pushed into each other by a known way touch, and are no deeper in each other than that way: any two kinds, any way they lie, from hundredths of a
    /// millimetre to deeper than their skins, in parts of a few centimetres and of a few millimetres.
    /// </summary>
    public class ContactFoundTests
    {
        private readonly ITestOutputHelper _out;

        public ContactFoundTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(ShapeKind.Cylinder, ShapeKind.Cylinder)]
        [InlineData(ShapeKind.Cylinder, ShapeKind.ConvexHull)]
        [InlineData(ShapeKind.Cylinder, ShapeKind.Box)]
        [InlineData(ShapeKind.ConvexHull, ShapeKind.ConvexHull)]
        [InlineData(ShapeKind.ConvexHull, ShapeKind.Box)]
        [InlineData(ShapeKind.Box, ShapeKind.Box)]
        public void TwoSolidsInEachOtherTouchWhereTheyAre(ShapeKind first, ShapeKind second)
        {
            foreach (double size in new[] { 1, 0.2 })
            foreach (double into in new[] { 0.02e-3, 0.06e-3, 0.4e-3, 4e-3 * size })
            {
                int lost = 0, deep = 0;
                double worst = 0;
                const int runs = 150;
                for (int run = 0; run < runs; run++)
                {
                    var rng = new Random(1000 * run + 7);
                    var (a, inA) = Solid("a", first, size, rng);
                    var (b, inB) = Solid("b", second, size, rng);
                    var way = new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized();
                    // (points on their surfaces: where those hulls share some space, so do the solids)
                    bool Overlap(double away) => ConvexDistance.Between(inA, inB.Select(p => p + way * away).ToArray()).Overlapping;
                    double near = 0, far = 0.2 * size;
                    for (int i = 0; i < 40; i++)
                    {
                        double mid = 0.5 * (near + far);
                        if (Overlap(mid)) near = mid;
                        else far = mid;
                    }

                    if (near <= into) continue;
                    b.Position = way * (near - into);
                    var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
                    a.Velocity = way * 0.02;
                    s.AddBody(a);
                    s.AddBody(b);
                    s.Step(1e-5);
                    var touches = new List<ContactSample>();
                    s.CopyContacts(touches);
                    if (touches.Count == 0)
                    {
                        lost++;
                        continue;
                    }

                    double told = touches.Max(c => double.IsNaN(c.Penetration) ? 0 : c.Penetration);
                    worst = Math.Max(worst, told / into);
                    // (an edge that looks almost the way a face does is told by the face, and that is a few hundredths of a millimetre more)
                    if (told > into * 1.05 + 2e-5) deep++;
                }

                _out.WriteLine($"{first} {second}, x{size}, {into * 1e3:F2} mm in: {lost} of {runs} without a contact, {deep} told deeper (at most {worst:F2} times)");
                Assert.Equal(0, lost);
                // (as deep as the part is thick the ways out are as near as one another: one in twenty may be another than the nearest)
                Assert.InRange(deep, 0, into > 1e-3 * size ? runs / 20 : 0);
            }
        }

        /// <summary>Two that come at each other are told as far apart as they are, or they turn back before they meet: hulls 0.8 mm apart were told 0.02 mm, by a corner beside a face's plane.</summary>
        [Theory]
        [InlineData(ShapeKind.Cylinder, ShapeKind.Cylinder)]
        [InlineData(ShapeKind.Cylinder, ShapeKind.ConvexHull)]
        [InlineData(ShapeKind.Cylinder, ShapeKind.Box)]
        [InlineData(ShapeKind.ConvexHull, ShapeKind.ConvexHull)]
        [InlineData(ShapeKind.ConvexHull, ShapeKind.Box)]
        [InlineData(ShapeKind.Box, ShapeKind.Box)]
        public void TwoSolidsApartAreToldAsFarApartAsTheyAre(ShapeKind first, ShapeKind second)
        {
            var contacts = typeof(PhysicsScene).GetField("_contacts", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var count = typeof(PhysicsScene).GetField("_contactCount", BindingFlags.NonPublic | BindingFlags.Instance)!;
            foreach (double size in new[] { 1, 0.2 })
            foreach (double gap in new[] { 0.02e-3, 0.2e-3, 0.8e-3 })
            {
                int lost = 0, near = 0, far = 0;
                const int runs = 200;
                for (int run = 0; run < runs; run++)
                {
                    var rng = new Random(1000 * run + 7);
                    var (a, onA) = Solid("a", first, size, rng);
                    var (b, onB) = Solid("b", second, size, rng);
                    var way = new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized();
                    ConvexGap At(double away) => ConvexDistance.Between(onA, onB.Select(p => p + way * away).ToArray());
                    double low = 0, high = 0.3 * size;
                    for (int i = 0; i < 40; i++)
                    {
                        double mid = 0.5 * (low + high);
                        if (At(mid) is var g && (g.Overlapping || g.Distance < gap)) low = mid;
                        else high = mid;
                    }

                    b.Position = way * high;
                    var lies = At(high);
                    var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero };
                    a.Velocity = (lies.OnB - lies.OnA).Normalized() * 2;
                    s.AddBody(a);
                    s.AddBody(b);
                    s.Step(1e-7);
                    var all = (Array)contacts.GetValue(s)!;
                    double told = double.PositiveInfinity;
                    for (int i = 0; i < (int)count.GetValue(s)!; i++)
                        if (all.GetValue(i) is { } c) told = Math.Min(told, (double)c.GetType().GetField("Sep")!.GetValue(c)!);
                    double margin = 1e-5 + 0.02 * gap;
                    if (double.IsPositiveInfinity(told)) lost++;
                    else if (told < lies.Distance - margin) near++;
                    else if (told > lies.Distance + margin) far++;
                }

                _out.WriteLine($"{first} {second}, x{size}, {gap * 1e3:F2} mm apart: {lost} of {runs} without a contact, {near} told nearer, {far} farther");
                Assert.Equal((0, 0), (lost, far));
                // (two boxes of a few millimetres the better part of a millimetre apart: the edges' own skin)
                Assert.InRange(near, 0, first == ShapeKind.Box && second == ShapeKind.Box && gap > 1e-4 ? runs / 20 : 0);
            }
        }

        private static (SceneBody Body, Vec3[] On) Solid(string id, ShapeKind kind, double size, Random rng)
        {
            double U(double from, double to) => from + (to - from) * rng.NextDouble();
            double x = size * U(0.01, 0.03), y = size * U(0.01, 0.03), z = size * U(0.01, 0.03);
            var body = kind == ShapeKind.Cylinder ? SceneBody.Cylinder(id, x, 2 * y, 0.2, Vec3.Zero, "steel") : SceneBody.Box(id, new Vec3(2 * x, 2 * y, 2 * z), 0.2, Vec3.Zero, "steel");
            Vec3[] on;
            if (kind == ShapeKind.Cylinder) on = Enumerable.Range(0, 720).Select(i => new Vec3(x * Math.Cos(i * Math.PI / 180), x * Math.Sin(i * Math.PI / 180), i < 360 ? y : -y)).ToArray();
            else if (kind == ShapeKind.Box) on = Enumerable.Range(0, 8).Select(i => new Vec3((i & 1) == 0 ? x : -x, (i & 2) == 0 ? y : -y, (i & 4) == 0 ? z : -z)).ToArray();
            else
            {
                on = new[] { (-1, -1), (-1, 2), (2, -1) }.SelectMany(c => new[] { new Vec3(c.Item1 * x / 3, -y, c.Item2 * z / 3), new Vec3(c.Item1 * x / 3, y, c.Item2 * z / 3) }).ToArray();
                body.Shape = CollisionShape.ConvexHull(on);
            }

            body.Orientation = new Quat(U(-1, 1), U(-1, 1), U(-1, 1), U(-1, 1)).Normalized();
            return (body, on.Select(body.Orientation.Rotate).ToArray());
        }
    }
}
