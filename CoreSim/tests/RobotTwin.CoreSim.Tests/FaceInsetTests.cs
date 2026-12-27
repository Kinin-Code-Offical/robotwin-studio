using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[ice-al-acik] Faces inset by any thickness (<see cref="FaceInset"/>): the solid stays closed and as large as it was.</summary>
    public class FaceInsetTests
    {
        private const double High = 5;

        /// <summary>A straight wall round an outline (counter-clockwise) with holes in it (clockwise), and the faces of its top.</summary>
        private static (PolyMesh Mesh, List<int> Top) Block(params List<Vec2>[] loops)
        {
            var m = new PolyMesh();
            var low = new List<List<int>>();
            var high = new List<List<int>>();
            foreach (var l in loops)
            {
                low.Add(l.ConvertAll(p => m.AddVertex(new Vec3(p.X, p.Y, 0))));
                high.Add(l.ConvertAll(p => m.AddVertex(new Vec3(p.X, p.Y, High))));
                for (int i = 0; i < l.Count; i++)
                {
                    int j = (i + 1) % l.Count;
                    m.Faces.Add(new[] { low[^1][i], low[^1][j], high[^1][j], high[^1][i] });
                }
            }

            foreach (var l in low) l.Reverse();
            m.Faces.AddRange(m.FillRings(new Vec3(0, 0, -1), low)!);
            int first = m.Faces.Count;
            m.Faces.AddRange(m.FillRings(Vec3.UnitZ, high)!);
            return (m, Enumerable.Range(first, m.Faces.Count - first).ToList());
        }

        private static double Area(PolyMesh m, IEnumerable<int> faces) => faces.Sum(m.FaceArea);

        private static double Area(List<Vec2> p) => Enumerable.Range(0, p.Count).Sum(i => p[i].Cross(p[(i + 1) % p.Count])) / 2;

        /// <summary>What is left of a convex outline, its sides cut off one after another a thickness in: a judge that knows of no corners meeting.</summary>
        private static double Left(List<Vec2> outline, double t)
        {
            var left = outline;
            for (int i = 0; i < outline.Count && left.Count > 0; i++)
            {
                var d = outline[(i + 1) % outline.Count] - outline[i];
                var n = new Vec2(-d.Y, d.X) * (1 / d.Length);
                double Over(Vec2 p) => n.Dot(p - outline[i]) - t;
                var next = new List<Vec2>();
                for (int k = 0; k < left.Count; k++)
                {
                    Vec2 a = left[k], b = left[(k + 1) % left.Count];
                    double u = Over(a), v = Over(b);
                    if (u >= 0) next.Add(a);
                    if ((u >= 0) != (v >= 0)) next.Add(a + (b - a) * (u / (u - v)));
                }

                left = next;
            }

            return left.Count < 3 ? 0 : Area(left);
        }

        private static List<Vec2> Ring(Random rnd, int corners, double least, double most, double x = 0, double y = 0, bool hole = false)
        {
            // (sides of every length: none shorter than a thousandth of a turn)
            var at = Enumerable.Range(0, corners).Select(i => (i + 0.003 + 0.994 * rnd.NextDouble()) * 2 * Math.PI / corners).ToList();
            var ring = at.ConvertAll(a =>
            {
                double r = least + (most - least) * rnd.NextDouble();
                return new Vec2(x + r * Math.Cos(a), y + r * Math.Sin(a));
            });
            if (hole) ring.Reverse();
            return ring;
        }

        private static void Sound(PolyMesh m, double volume, string what)
        {
            var topo = m.Topology();
            Assert.True(topo.IsClosed, what + ": " + topo);
            Assert.True(Math.Abs(m.Volume() - volume) <= 1e-8 * volume, $"{what}: volume {m.Volume():R} for {volume:R}");
        }

        [Fact]
        public void ASideShorterThanTheInsetGoes()
        {
            // 0.5 mm of chamfer at a corner of 20 × 20: past 0.43 mm the two sides beside it meet
            var (m, top) = Block(new List<Vec2> { new Vec2(0, 0), new Vec2(20, 0), new Vec2(20, 19.5), new Vec2(19.5, 20), new Vec2(0, 20) });
            double v = m.Volume();
            var r = MeshEdit.InsetFaces(m, top, 3);
            Sound(m, v, "inset");
            Assert.Equal(3, r.Applied, 12);
            Assert.Equal(4, m.Faces[Assert.Single(r.Faces)].Length);
            Assert.Equal(14 * 14, Area(m, r.Faces), 9);
            MeshEdit.ExtrudeFaces(m, r.Faces, -2);
            Sound(m, v - 2 * 14 * 14, "pocket");
        }

        [Fact]
        public void AFaceWithNoMoreRoomStopsTheInset()
        {
            var (m, top) = Block(new List<Vec2> { new Vec2(0, 0), new Vec2(20, 0), new Vec2(20, 10), new Vec2(0, 10) });
            double v = m.Volume();
            var r = MeshEdit.InsetFaces(m, top, 50);
            Sound(m, v, "used up");
            Assert.InRange(r.Applied, 4.99, 5);

            // a hole of 4 mm in it leaves 3 mm at the sides: the two borders have half of that each
            (m, top) = Block(new List<Vec2> { new Vec2(0, 0), new Vec2(20, 0), new Vec2(20, 10), new Vec2(0, 10) },
                new List<Vec2> { new Vec2(8, 3), new Vec2(8, 7), new Vec2(12, 7), new Vec2(12, 3) });
            v = m.Volume();
            r = MeshEdit.InsetFaces(m, top, 50);
            Sound(m, v, "met the hole");
            Assert.InRange(r.Applied, 1.49, 1.5);
            double t = r.Applied;
            Assert.Equal((20 - 2 * t) * (10 - 2 * t) - (4 + 2 * t) * (4 + 2 * t), Area(m, r.Faces), 9);
        }

        [Fact]
        public void AConvexFaceKeepsWhatIsFartherInThanTheInset()
        {
            var rnd = new Random(5);
            int met = 0;
            for (int n = 0; n < 400; n++)
            {
                // corners on an ellipse: convex, with sides of every length
                double wide = 5 + 20 * rnd.NextDouble(), deep = 5 + 20 * rnd.NextDouble();
                var ring = Ring(rnd, 3 + rnd.Next(22), 1, 1).ConvertAll(p => new Vec2(p.X * wide, p.Y * deep));
                var (m, top) = Block(ring);
                double v = m.Volume(), t = 0.4 * Math.Min(wide, deep) * rnd.NextDouble();
                var r = MeshEdit.InsetFaces(m, top, t);
                Sound(m, v, $"seed {n}, {t:0.###} mm");
                double left = Left(ring, r.Applied);
                Assert.True(Math.Abs(Area(m, r.Faces) - left) <= 1e-8 * Area(ring), $"seed {n}: {Area(m, r.Faces):R} for {left:R}");
                if (r.Applied < t) Assert.True(Left(ring, r.Applied * 1.0011) < 1e-3 * Area(ring), $"seed {n}: stopped at {r.Applied} of {t} with room left");
                else if (m.Faces[r.Faces[0]].Length < ring.Count) met++;
            }

            Assert.True(met > 60, met + " with sides that went");
        }

        [Fact]
        public void AFaceWithHolesLosesItsBordersLengthTimesTheInset()
        {
            var rnd = new Random(11);
            int stopped = 0, met = 0;
            for (int n = 0; n < 250; n++)
            {
                var loops = new List<List<Vec2>> { Ring(rnd, 8 + rnd.Next(30), 18, 22) };
                int holes = rnd.Next(4);
                for (int h = 0; h < holes; h++) loops.Add(Ring(rnd, 3 + rnd.Next(12), 1.5, 3, 8 * Math.Cos(h * 2.1), 8 * Math.Sin(h * 2.1), hole: true));
                var (m, top) = Block(loops.ToArray());
                double v = m.Volume(), whole = Area(m, top), t = 4 * rnd.NextDouble();
                double Border(PolyMesh of, List<int> faces) => of.BoundaryLoops(faces, out _).Sum(l => Enumerable.Range(0, l.Count).Sum(i => (of.Vertices[l[i]] - of.Vertices[l[(i + 1) % l.Count]]).Length));

                var all = m.Clone();
                var r = MeshEdit.InsetFaces(all, top, t);
                Sound(all, v, $"seed {n}, {t:0.###} mm");
                if (r.Applied < t) stopped++;
                if (Border(all, r.Faces) > 0 && all.BoundaryLoops(r.Faces, out _).Sum(l => l.Count) < loops.Sum(l => l.Count)) met++;

                // the area goes as the border's length does, step by step: a side going in between is second order
                const int steps = 40;
                double area = whole, before = Border(m, top);
                for (int s = 1; s <= steps; s++)
                {
                    var c = m.Clone();
                    var part = MeshEdit.InsetFaces(c, top, r.Applied * s / steps);
                    double length = Border(c, part.Faces);
                    area -= r.Applied / steps * (before + length) / 2;
                    before = length;
                }

                Assert.True(Math.Abs(area - Area(all, r.Faces)) < 2e-3 * whole, $"seed {n}: {Area(all, r.Faces)} for {area}");
            }

            Assert.True(stopped > 20 && met > 20, $"{stopped} stopped, {met} with sides that went");
        }

        [Fact]
        public void FacesOfADrilledSolidStayClosedAtAnyInset()
        {
            var box = PrimitiveBuilder.Box(20, 20, 20);
            var pin = PrimitiveBuilder.Cylinder(4, 40, 48);
            var m = Csg.Apply(box, pin, BooleanOp.Difference);
            double v = m.Volume();
            double height = m.Vertices.Max(p => p.Z);
            var top = Enumerable.Range(0, m.Faces.Count).Where(f => m.FaceNormal(f).Z > 0.9 && m.FaceCenter(f).Z > height - 0.01).ToList();
            foreach (double t in new[] { 0.1, 0.3, 1, 2, 3, 8 })
            {
                foreach (int f in top)
                {
                    var one = m.Clone();
                    var r = MeshEdit.InsetFaces(one, new[] { f }, t);
                    Sound(one, v, $"face {f}, {t} mm");
                    double area = Area(one, r.Faces);
                    MeshEdit.ExtrudeFaces(one, r.Faces, 3);
                    Sound(one, v + 3 * area, $"face {f}, {t} mm, extruded");
                }

                var each = m.Clone();
                MeshEdit.InsetFaces(each, top, t, individual: true);
                Sound(each, v, $"each by itself, {t} mm");
                var whole = m.Clone();
                var ring = MeshEdit.InsetFaces(whole, top, t);
                Sound(whole, v, $"the whole top, {t} mm");
                Assert.Equal(Math.Min(t, 6.0 / 2), ring.Applied, t < 3 ? 12 : 1);
            }
        }

        [Fact]
        public void FacesThatAreNotInOnePlaneStopBeforeOneTurnsOver()
        {
            var rnd = new Random(3);
            var ball = PrimitiveBuilder.Sphere(20, 24, 12);
            for (int n = 0; n < 200; n++)
            {
                var m = ball.Clone();
                var faces = Enumerable.Range(0, m.Faces.Count).Where(_ => rnd.NextDouble() < 0.02 + 0.3 * (n % 7) / 6.0).ToList();
                if (faces.Count == 0) continue;
                var r = MeshEdit.InsetFaces(m, faces, 0.2 + 5 * rnd.NextDouble(), individual: n % 2 == 0);
                Assert.True(m.IsClosed, $"seed {n}: {m.Topology()}");
                foreach (int f in r.Faces) Assert.True(m.FaceNormal(f).Dot(m.FaceCenter(f)) > 0, $"seed {n}: face {f} turned over");
            }
        }
    }
}
