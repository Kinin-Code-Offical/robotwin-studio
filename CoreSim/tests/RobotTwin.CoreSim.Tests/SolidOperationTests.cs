using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kati-hiz] Union, difference and intersection of random solids judged from outside: the result is closed, its volumes add up, and a point is
    /// in it when the point's places in the two solids say so.
    /// </summary>
    public class SolidOperationTests
    {
        private static PolyMesh Turned(PolyMesh m, double a, double b, Vec3 to)
        {
            double c = Math.Cos(a), s = Math.Sin(a), d = Math.Cos(b), e = Math.Sin(b);
            for (int i = 0; i < m.Vertices.Count; i++)
            {
                var v = m.Vertices[i];
                var w = new Vec3(c * v.X - s * v.Y, s * v.X + c * v.Y, v.Z);
                m.Vertices[i] = new Vec3(w.X, d * w.Y - e * w.Z, e * w.Y + d * w.Z) + to;
            }

            return m;
        }

        private static PolyMesh Any(Random r)
        {
            double x = 0.01 + 0.02 * r.NextDouble(), y = 0.01 + 0.02 * r.NextDouble();
            int seg = 8 + 4 * r.Next(12);
            var m = r.Next(7) switch
            {
                0 => PrimitiveBuilder.Box(x, y, 0.02),
                1 => PrimitiveBuilder.Cylinder(x / 2, y, seg),
                2 => PrimitiveBuilder.Sphere(x / 1.5, seg, 4 + seg / 2),
                3 => PrimitiveBuilder.Torus(x, y / 3, seg, 6 + seg / 3),
                4 => PrimitiveBuilder.Wedge(x, y, 0.015),
                5 => PrimitiveBuilder.Tube(x, x / 2, y, seg),
                _ => PrimitiveBuilder.Cone(x / 2, x / 5, y, seg)
            };
            return r.Next(4) == 0
                ? m
                : Turned(m, 6 * r.NextDouble(), 6 * r.NextDouble(), new Vec3(0.02 * r.NextDouble() - 0.01, 0.02 * r.NextDouble() - 0.01, 0.02 * r.NextDouble() - 0.01));
        }

        /// <summary>Whether a point is in a closed solid, by the solid angle its faces are seen under; null within a hair of the surface.</summary>
        private static bool? Inside(MeshModel m, Vec3 p)
        {
            double sum = 0;
            for (int i = 0; i < m.Indices.Count; i += 3)
            {
                Vec3 a = m.Vertices[m.Indices[i]] - p, b = m.Vertices[m.Indices[i + 1]] - p, c = m.Vertices[m.Indices[i + 2]] - p;
                double la = a.Length, lb = b.Length, lc = c.Length;
                var n = (b - a).Cross(c - a);
                if (n.Length > 0 && Math.Abs(n.Normalized().Dot(a)) < 2e-5 && Math.Min(la, Math.Min(lb, lc)) < 2e-2) return null;
                sum += 2 * Math.Atan2(a.Dot(b.Cross(c)), la * lb * lc + a.Dot(b) * lc + b.Dot(c) * la + c.Dot(a) * lb);
            }

            return Math.Abs(sum) > 2 * Math.PI;
        }

        private static string? Wrong(PolyMesh a, PolyMesh b, Random r)
        {
            PolyMesh both = Csg.Union(a, b), less = Csg.Difference(a, b), shared = Csg.Intersection(a, b);
            foreach (var (name, m) in new[] { ("union", both), ("difference", less), ("intersection", shared) })
                if (!m.IsEmpty && !m.IsClosed) return name + " is open";
            double va = a.Volume(), vb = b.Volume(), room = 1e-5 * (va + vb);
            if (Math.Abs(both.Volume() + shared.Volume() - va - vb) > room || Math.Abs(less.Volume() + shared.Volume() - va) > room)
                return $"volumes do not add up: {va} and {vb} gave {both.Volume()}, {less.Volume()}, {shared.Volume()}";
            MeshModel ma = a.Triangulate(), mb = b.Triangulate(), mu = both.Triangulate(), md = less.Triangulate(), ms = shared.Triangulate();
            var box = a.Bounds;
            for (int i = 0; i < 12; i++)
            {
                var p = box.Min + new Vec3(box.Size.X * r.NextDouble(), box.Size.Y * r.NextDouble(), box.Size.Z * r.NextDouble());
                if (!(Inside(ma, p) is { } ina) || !(Inside(mb, p) is { } inb)) continue;
                if (Inside(mu, p) is { } u && u != (ina || inb)) return $"{p} in the union: {u}";
                if (Inside(md, p) is { } d && d != (ina && !inb)) return $"{p} in the difference: {d}";
                if (Inside(ms, p) is { } s && s != (ina && inb)) return $"{p} in the intersection: {s}";
            }

            return null;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void RandomSolidsGiveClosedSolidsWithTheRightPointsInThem(int seed)
        {
            var wrong = new List<string>();
            for (int i = 0; i < 60; i++)
            {
                var r = new Random(1000 * seed + i);
                PolyMesh a = Any(r), b = Any(r);
                if (Wrong(a, b, r) is { } first) wrong.Add($"{i}: {first}");
                // and what came of it is worked on again
                var made = Csg.Union(a, b);
                if (Wrong(made, Any(r), r) is { } then) wrong.Add($"{i} again: {then}");
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        [Fact]
        public void ASolidWhollyInsideAddsNothing()
        {
            // where a wall met the ball's ends at a small notch, part of the ball stayed: 7 of these 60 came out up to 2.2 % too big
            for (int i = 0; i < 60; i++)
            {
                var r = new Random(i);
                double size = 0.018 + 0.002 * r.NextDouble();
                var round = Turned(PrimitiveBuilder.Sphere(size, 16 + r.Next(10), 8 + r.Next(6)), 6 * r.NextDouble(), 6 * r.NextDouble(),
                    new Vec3(0.002 * r.NextDouble(), 0.002 * r.NextDouble(), 0.002 * r.NextDouble()));
                var body = Csg.Union(round, PrimitiveBuilder.Cylinder(0.008 + 0.006 * r.NextDouble(), 0.03, 12 + r.Next(40)));
                var ball = PrimitiveBuilder.Sphere(0.6 * size, 16 + r.Next(10), 8 + r.Next(6));
                double volume = body.Volume();
                Assert.Equal(volume, Csg.Union(body, ball).Volume(), volume * 1e-6);
                Assert.Equal(ball.Volume(), Csg.Intersection(body, ball).Volume(), volume * 1e-6);
                Assert.Equal(volume - ball.Volume(), Csg.Difference(body, ball).Volume(), volume * 1e-6);
            }
        }

        [Theory]
        [InlineData(256)]
        [InlineData(1024)]
        public void AFinelyFacetedBarIsDrilledIntoAClosedSolidOfFewFaces(int sides)
        {
            var bar = PrimitiveBuilder.Cylinder(0.02, 0.06, sides);
            var bit = Turned(PrimitiveBuilder.Cylinder(0.012, 0.08, sides), 0.2, 1.3, new Vec3(0.002, 0.03, 0.03));
            var made = Csg.Difference(bar, bit);
            Assert.True(made.IsClosed);
            Assert.InRange(made.Faces.Count, sides, 2 * sides);   // not the thousands of strips each side was cut into
            Assert.Equal(bar.Volume() - Csg.Intersection(bar, bit).Volume(), made.Volume(), 1e-5 * bar.Volume());
        }

        /// <summary>[temiz-ag] A bored plate has its own corners and its bores' circles, and no corner where a cut's plane ran on to an edge.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(0.001)]
        public void ABoredPlateHasNoCornersButItsOwnAndItsBores(double scale)
        {
            var plate = PrimitiveBuilder.Box(60, 40, 30);
            var bores = new[]
            {
                PrimitiveBuilder.Cylinder(5, 40, 32).Translate(new Vec3(-18, 0, 0)),
                PrimitiveBuilder.Cylinder(3, 60, 32).Transform(Affine.Translate(new Vec3(12, 0, 0)) * Affine.Rotate(new Vec3(1, 0, 0), 90)),
                PrimitiveBuilder.Cylinder(2, 40, 24).Translate(new Vec3(-3, 11, 0))
            };
            foreach (var m in bores.Append(plate))
                for (int i = 0; i < m.Vertices.Count; i++) m.Vertices[i] *= scale;
            int corners = 8;
            double volume = plate.Volume();
            foreach (var bore in bores)
            {
                volume -= Csg.Intersection(plate, bore).Volume();
                plate = Csg.Difference(plate, bore);
                corners += bore.Vertices.Count;
                Assert.True(plate.IsClosed);
                Assert.Equal(corners, plate.Vertices.Count);
                Assert.Equal(volume, plate.Volume(), 1e-9 * volume);
            }
        }

        /// <summary>
        /// [kati-kayik] Two solids whose faces are flush but for a millionth to a hundredth of a millimetre: closed, and the volumes add up. The first
        /// row's pairs came open every time, for what was left thinner than the weld, or for a repair judged by the open one's own volume.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NearlyFlushSolidsStayWhole(bool known)
        {
            int[] once =
            {
                50246, 30477, 10558, 70694, 40785, 1253, 11177, 31096, 1966, 51518, 71692, 32028, 71926, 12134, 2862, 92191, 3052, 12478,   // much of the volume missing
                20021, 108, 20144, 221, 40202, 40249, 388, 70252, 90290, 80361, 20384, 60376
            };
            var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
            System.Threading.Tasks.Parallel.ForEach(known ? once : Enumerable.Range(3000000, 1000), seed =>
            {
                var r = new Random(seed);
                PolyMesh a = OnTheGrid(r), b = OnTheGrid(r);
                double size = new[] { a.Bounds.Size, b.Bounds.Size }.Max(s => Math.Max(s.X, Math.Max(s.Y, s.Z)));
                Vec3 lo = a.Bounds.Min, hi = a.Bounds.Max, from = b.Bounds.Min, to = b.Bounds.Max;
                double Along(double al, double ah, double bl, double bh) => r.Next(5) switch { 0 => ah - bh, 1 => al - bl, 2 => ah - bl, 3 => 0, _ => (r.NextDouble() - 0.5) * size };
                double x = Along(lo.X, hi.X, from.X, to.X), y = Along(lo.Y, hi.Y, from.Y, to.Y), z = Along(lo.Z, hi.Z, from.Z, to.Z);
                double by = Math.Pow(10, -6.5 + 5 * r.NextDouble());
                var way = new Vec3(r.Next(-1, 2), r.Next(-1, 2), r.Next(-1, 2));
                if (r.Next(3) == 0) way = new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, r.NextDouble() - 0.5);
                b.Translate(new Vec3(x, y, z) + way * by);
                double va = a.Volume(), vb = b.Volume(), room = 1e-5 * Math.Max(va, vb) + 4e-6 * size * size * size;
                double Of(BooleanOp op, PolyMesh p, PolyMesh q)
                {
                    var m = Csg.Apply(p, q, op);
                    if (!m.IsEmpty && !m.IsClosed) wrong.Add($"{seed}: {op} is open");
                    return m.IsEmpty ? 0 : m.Volume();
                }

                double both = Of(BooleanOp.Union, a, b), shared = Of(BooleanOp.Intersection, a, b), less = Of(BooleanOp.Difference, a, b), rest = Of(BooleanOp.Difference, b, a);
                if (Math.Abs(both + shared - va - vb) > room || Math.Abs(less + shared - va) > room || Math.Abs(rest + shared - vb) > room)
                    wrong.Add($"{seed}: {va:R} and {vb:R} mm³ give a union of {both:R}, {shared:R} shared, {less:R} and {rest:R} left");
            });
            Assert.True(wrong.IsEmpty, string.Join(Environment.NewLine, wrong));
        }

        /// <summary>A solid of whole millimetres: its faces meet another's exactly.</summary>
        private static PolyMesh OnTheGrid(Random r)
        {
            int n = new[] { 3, 4, 5, 6, 8, 12, 16, 24, 32, 48 }[r.Next(10)];
            double a = r.Next(3, 31), b = r.Next(3, 31), c = r.Next(3, 31);
            return r.Next(6) switch
            {
                0 => PrimitiveBuilder.Box(a, b, c),
                1 or 2 => PrimitiveBuilder.Cylinder(a / 2, c, n),
                3 => PrimitiveBuilder.Sphere(a / 2, Math.Max(6, n), Math.Max(4, n / 2)),
                4 => PrimitiveBuilder.Cone(a / 2, b / 4, c, n),
                _ => PrimitiveBuilder.Torus(a, Math.Min(a / 3, 3), Math.Max(8, n), Math.Max(6, n / 2))
            };
        }

        /// <summary>[desen-tek] Tools cut at once give what they give one after the other, those that run into each other too.</summary>
        [Theory]
        [InlineData(BooleanOp.Difference)]
        [InlineData(BooleanOp.Union)]
        public void ManyToolsAtOnceAreTheToolsOneByOne(BooleanOp op)
        {
            var plate = PrimitiveBuilder.Box(200, 200, 10);
            var tools = Enumerable.Range(0, 36).Select(i => PrimitiveBuilder.Cylinder(4, 30, 32).Translate(new Vec3(-75 + 30 * (i % 6), -75 + 30 * (i / 6), 0))).ToList();
            tools.Add(PrimitiveBuilder.Cylinder(4, 30, 32).Translate(new Vec3(-70, -74, 0)));   // into the first one
            tools.Add(PrimitiveBuilder.Cylinder(4, 30, 32).Translate(new Vec3(-66, -73, 0)));   // and into that
            var one = plate;
            foreach (var t in tools) one = Csg.Apply(one, t, op);
            var all = Csg.Apply(plate, tools, op);
            Assert.True(one.IsClosed && all.IsClosed);
            Assert.Equal(one.Volume(), all.Volume(), 1e-9 * one.Volume());
            Assert.Equal(one.Vertices.Count, all.Vertices.Count);
        }

        /// <summary>
        /// [temiz-ag] A fillet on a block's edge takes the same strip whatever was joined to the block or cut out of it before. A boss that
        /// reaches the block's side left its face in pieces, the edge in as many, and the fillet there was a few slivers in an open body.
        /// </summary>
        [Theory]
        [InlineData(10, 10)]   // the boss reaches the side
        [InlineData(10, 9)]
        [InlineData(12, 10)]   // and runs over it
        [InlineData(0, 6)]
        public void AFilletTakesTheSameStripWhateverWasDoneBefore(double at, double radius)
        {
            var block = PrimitiveBuilder.Box(40, 30, 12);
            var steps = new List<PolyMesh> { block };
            steps.Add(Csg.Union(steps[^1], PrimitiveBuilder.Cylinder(radius, 20, 32).Translate(new Vec3(at, 0, 8))));
            steps.Add(Csg.Difference(steps[^1], PrimitiveBuilder.Box(12, 12, 8).Translate(new Vec3(-12, 0, 6))));
            steps.Add(Csg.Difference(steps[^1], PrimitiveBuilder.Cylinder(1.6, 40, 40).Translate(new Vec3(-12, 9, 0))));
            double strip = 0;
            foreach (var part in steps)
            {
                var o = new ModelObject();
                o.SetMesh(part.Clone());
                var edges = part.Edges().Where(e => new[] { e.A, e.B }.All(v => Math.Abs(part.Vertices[v].Y + 15) < 1e-9 && Math.Abs(part.Vertices[v].Z - 6) < 1e-9)).Select(e => (e.A, e.B)).ToList();
                Assert.Single(edges);
                ModelFeatures.AddBevel(o, part, edges, 3, 6);
                var made = o.LocalMesh();
                Assert.True(made.IsClosed);
                if (strip == 0) strip = part.Volume() - made.Volume();
                Assert.True(strip > 70);
                Assert.Equal(strip, part.Volume() - made.Volume(), 1e-6);
            }
        }

        [Fact]
        public void AStripWithNoWidthIsTakenOut()
        {
            // a cube with a strip along one edge: to the edge's middle, on to its end, and back
            var cube = PrimitiveBuilder.Box(1, 1, 1);
            var f = cube.Faces[0];
            int a = f[0], b = f[1], mid = cube.AddVertex((cube.Vertices[a] + cube.Vertices[b]) * 0.5);
            for (int i = 0; i < cube.Faces.Count; i++)
            {
                var g = cube.Faces[i].ToList();
                int at = Enumerable.Range(0, g.Count).FirstOrDefault(k => (g[k] == a && g[(k + 1) % g.Count] == b) || (g[k] == b && g[(k + 1) % g.Count] == a), -1);
                if (at < 0) continue;
                g.Insert(at + 1, mid);
                cube.Faces[i] = g.ToArray();
            }

            Assert.True(cube.IsClosed);
            int faces = cube.Faces.Count;
            cube.Faces.Add(new[] { a, mid, b, mid });
            Assert.True(cube.Unfold() > 0);
            Assert.True(cube.IsClosed);
            Assert.Equal(faces, cube.Faces.Count);

            // two faces back to back
            cube.Faces.Add(new[] { a, mid, f[2] });
            cube.Faces.Add(new[] { f[2], mid, a });
            Assert.True(cube.Unfold() > 0);
            Assert.True(cube.IsClosed);
            Assert.Equal(faces, cube.Faces.Count);
            Assert.Equal(0, cube.Unfold());
        }
    }
}
