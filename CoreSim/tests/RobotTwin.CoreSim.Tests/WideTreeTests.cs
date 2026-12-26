using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [genis-agac] A ray goes down a mesh's tree four boxes at a time and meets what it meets going down it two by two, to the last
    /// bit: random surfaces, slivers, flat sheets and boxes lying on one another, with rays from outside, from within, along the axes,
    /// in the faces' own planes and at their edges.
    /// </summary>
    public class WideTreeTests
    {
        private static MeshModel Mesh(string kind, int seed)
        {
            var r = new Random(seed);
            var m = new MeshModel();
            Vec3 At(double size) => new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, r.NextDouble() - 0.5) * size;
            void Triangle(Vec3 a, Vec3 b, Vec3 c)
            {
                int k = m.Vertices.Count;
                m.Vertices.Add(a);
                m.Vertices.Add(b);
                m.Vertices.Add(c);
                m.AddTriangle(k, k + 1, k + 2);
            }

            void Box(Vec3 lo, Vec3 hi)
            {
                int k = m.Vertices.Count;
                for (int c = 0; c < 8; c++) m.Vertices.Add(new Vec3((c & 1) == 0 ? lo.X : hi.X, (c & 2) == 0 ? lo.Y : hi.Y, (c & 4) == 0 ? lo.Z : hi.Z));
                foreach (var (a, b, c, d) in new[] { (0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5) })
                {
                    m.AddTriangle(k + a, k + b, k + c);
                    m.AddTriangle(k + a, k + c, k + d);
                }
            }

            switch (kind)
            {
                case "loose":
                    for (int i = 0; i < 300; i++)
                    {
                        var a = At(0.2);
                        Triangle(a, a + At(0.03), a + At(0.03));
                    }

                    break;
                case "slivers":
                    for (int i = 0; i < 200; i++)
                    {
                        var a = At(0.2);
                        var d = At(0.2);
                        Triangle(a, a + d, a + d + At(1e-5));
                    }

                    break;
                case "sheet":   // every face in one plane: boxes with no thickness
                    for (int x = 0; x < 12; x++)
                    for (int y = 0; y < 12; y++)
                    {
                        Vec3 P(int i, int j) => new Vec3(i * 0.01, j * 0.01, 0.02);
                        Triangle(P(x, y), P(x + 1, y), P(x + 1, y + 1));
                        Triangle(P(x, y), P(x + 1, y + 1), P(x, y + 1));
                    }

                    break;
                case "boxes":   // boxes standing on one another and some twice in the same place: faces that lie in one another
                    for (int i = 0; i < 30; i++)
                    {
                        var lo = new Vec3(r.Next(5), r.Next(5), r.Next(5)) * 0.02;
                        var hi = lo + new Vec3(1 + r.Next(2), 1 + r.Next(2), 1 + r.Next(2)) * 0.02;
                        Box(lo, hi);
                        if (i % 4 == 0) Box(lo, hi);
                    }

                    break;
                case "one":
                    Triangle(new Vec3(0, 0, 0), new Vec3(0.1, 0, 0), new Vec3(0, 0.1, 0));
                    break;
                case "nothing":   // triangles without a surface
                    for (int i = 0; i < 20; i++)
                    {
                        var a = At(0.1);
                        Triangle(a, a, a);
                    }

                    break;
            }

            return m;
        }

        private static IEnumerable<(Vec3 From, Vec3 Way, double Reach)> Rays(MeshModel m, int seed, int count)
        {
            var r = new Random(seed);
            var b = m.Bounds;
            var axes = new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, -Vec3.UnitX, -Vec3.UnitY, -Vec3.UnitZ };
            for (int i = 0; i < count; i++)
            {
                var corner = m.Vertices[r.Next(m.Vertices.Count)];
                var inside = b.Min + new Vec3(b.Size.X * r.NextDouble(), b.Size.Y * r.NextDouble(), b.Size.Z * r.NextDouble());
                var from = (i % 4) switch { 0 => inside, 1 => corner, _ => inside + new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, r.NextDouble() - 0.5) };
                var way = (i % 5) switch { 0 => axes[r.Next(6)], 1 => corner - from, 2 => new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, 0), _ => inside - from + new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, r.NextDouble() - 0.5) * 0.1 };
                yield return (from, way, (i % 7) switch { 0 => 0.05, 1 => double.PositiveInfinity, 2 => double.MaxValue, _ => 10 });
            }
        }

        [Theory]
        [InlineData("loose")]
        [InlineData("slivers")]
        [InlineData("sheet")]
        [InlineData("boxes")]
        [InlineData("one")]
        [InlineData("nothing")]
        public void ARayMeetsTheSameFaceFourBoxesAtATime(string kind)
        {
            int met = 0;
            for (int seed = 1; seed <= 6; seed++)
            {
                var mesh = Mesh(kind, seed);
                foreach (bool fine in new[] { false, true })
                {
                    var bvh = new MeshBvh(mesh, fine);
                    foreach (var (from, way, reach) in Rays(mesh, seed + 100, 4000))
                    foreach (bool cull in new[] { false, true })
                    {
                        bool wide = bvh.Raycast(from, way, reach, out var a, cull), narrow;
                        RayHit b;
                        MeshBvh.Narrow = true;
                        try
                        {
                            narrow = bvh.Raycast(from, way, reach, out b, cull);
                        }
                        finally
                        {
                            MeshBvh.Narrow = false;
                        }

                        Assert.Equal(narrow, wide);
                        if (!wide) continue;
                        met++;
                        Assert.Equal((b.Triangle, Bits(b.Distance), Bits(b.U), Bits(b.V)), (a.Triangle, Bits(a.Distance), Bits(a.U), Bits(a.V)));
                        Assert.Equal(b.Point, a.Point);
                        Assert.Equal(b.Normal, a.Normal);
                    }
                }
            }

            if (kind != "nothing") Assert.True(met > 500, $"only {met} rays met anything");
            else Assert.Equal(0, met);
        }

        private static long Bits(double v) => BitConverter.DoubleToInt64Bits(v);

        /// <summary>The nearest of every triangle asked alone, and no nearer one missed: the tree leaves nothing out.</summary>
        [Theory]
        [InlineData("loose")]
        [InlineData("boxes")]
        [InlineData("sheet")]
        public void TheNearestOfAllIsTheOneMet(string kind)
        {
            var mesh = Mesh(kind, 3);
            var bvh = new MeshBvh(mesh);
            var alone = Enumerable.Range(0, mesh.TriangleCount).Select(t =>
            {
                var (a, b, c) = mesh.Triangle(t);
                var one = new MeshModel();
                one.Vertices.Add(a);
                one.Vertices.Add(b);
                one.Vertices.Add(c);
                one.AddTriangle(0, 1, 2);
                return new MeshBvh(one);
            }).ToArray();
            foreach (var (from, way, reach) in Rays(mesh, 9, 1500))
            {
                double nearest = double.PositiveInfinity;
                foreach (var t in alone)
                    if (t.Raycast(from, way, reach, out var h)) nearest = Math.Min(nearest, h.Distance);
                bool any = bvh.Raycast(from, way, reach, out var hit);
                Assert.Equal(nearest < double.PositiveInfinity, any);
                if (any) Assert.Equal(nearest, hit.Distance);
            }
        }
    }
}
