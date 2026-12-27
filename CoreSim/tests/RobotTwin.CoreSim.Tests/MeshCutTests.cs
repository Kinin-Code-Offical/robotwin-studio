using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>Bisect, slice, loop cut, solidify and edge extrude of the modeller.</summary>
    public sealed class MeshCutTests
    {
        private static void Closed(PolyMesh m, string what)
        {
            var topo = m.Topology();
            Assert.True(topo.IsClosed, $"{what} is not closed: {topo}");
        }

        private static PolyMesh Box() => PrimitiveBuilder.RoundedBox(60, 40, 20, 0, 1, false);

        [Fact]
        public void BisectCutAddsALoopAndKeepsTheSolid()
        {
            var m = Box();
            double v0 = m.Volume();
            var c = m.Bounds.Center;
            var r = MeshCut.Bisect(m, c, Vec3.UnitZ);
            Closed(m, "cut box");
            Assert.Equal(10, m.Faces.Count);          // four side faces split in two
            Assert.Equal(4, r.Vertices.Count);         // the new edge loop
            Assert.All(r.Vertices, v => Assert.Equal(c.Z, m.Vertices[v].Z, 9));
            Assert.Equal(v0, m.Volume(), 6);
        }

        [Fact]
        public void BisectClearAndFillLeavesAClosedHalf()
        {
            var m = Box();
            double v0 = m.Volume();
            var c = m.Bounds.Center;
            MeshCut.Bisect(m, c, Vec3.UnitZ, null, BisectMode.ClearPositive, fill: true);
            Closed(m, "lower half");
            Assert.Equal(v0 / 2, m.Volume(), 6);
            Assert.All(m.Vertices, p => Assert.True(p.Z <= c.Z + 1e-9));
        }

        [Fact]
        public void ObliqueSliceOfASphereGivesTwoClosedPiecesOfTheWholeVolume()
        {
            var s = PrimitiveBuilder.Sphere(25, 32, 16);
            double v0 = s.Volume();
            var (a, b) = MeshCut.Slice(s, new Vec3(3, -2, 5), new Vec3(1, 2, 3));
            Closed(a, "front piece");
            Closed(b, "back piece");
            Assert.Equal(v0, a.Volume() + b.Volume(), 6);
            Assert.True(a.Volume() > 0 && b.Volume() > 0);
        }

        [Fact]
        public void SlicingATubeKeepsTheBoreOpen()
        {
            var t = PrimitiveBuilder.Tube(20, 12, 50, 32);
            double v0 = t.Volume();
            var c = t.Bounds.Center;
            var (top, bottom) = MeshCut.Slice(t, c, Vec3.UnitZ);
            Closed(top, "top");
            Closed(bottom, "bottom");
            Assert.Equal(v0 / 2, top.Volume(), 4);
            Assert.Equal(v0 / 2, bottom.Volume(), 4);
            // a filled bore would add the inner disc: π·12²·25 ≈ 11 310 mm³
            Assert.True(Math.Abs(bottom.Volume() - v0 / 2) < 1);
        }

        [Fact]
        public void ConcaveFacesCrossedSeveralTimesAreSplitAlongChords()
        {
            // a U-shaped prism: its top and bottom faces are crossed four times by a plane across both arms
            var u = new List<Vec2>
            {
                new Vec2(0, 0), new Vec2(30, 0), new Vec2(30, 40), new Vec2(20, 40),
                new Vec2(20, 10), new Vec2(10, 10), new Vec2(10, 40), new Vec2(0, 40)
            };
            var m = PrimitiveBuilder.Extrude(u, new List<List<Vec2>>(), 8);
            double v0 = m.Volume();
            var (a, b) = MeshCut.Slice(m, new Vec3(0, 25, 0), Vec3.UnitY);
            Closed(a, "two arm tips");
            Closed(b, "base");
            Assert.Equal(v0, a.Volume() + b.Volume(), 6);
            Assert.Equal(2 * 10 * 15 * 8, a.Volume(), 6);
        }

        [Fact]
        public void KnifeOnSelectedFacesKeepsNeighboursWatertight()
        {
            var m = Box();
            int top = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).Z > 0.9);
            var c = m.Bounds.Center;
            MeshCut.Bisect(m, c, Vec3.UnitX, new[] { top });
            Closed(m, "knifed box");
            Assert.Equal(7, m.Faces.Count);           // only the top face split
        }

        [Fact]
        public void LoopCutSplitsTheRingOfQuads()
        {
            var m = Box();
            double v0 = m.Volume();
            int top = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).Z > 0.9);
            var f = m.Faces[top];
            var (edges, faces) = MeshCut.EdgeRing(m, f[0], f[1]);
            Assert.Equal(4, faces.Count);
            Assert.Equal(4, edges.Count);
            var r = MeshCut.LoopCut(m, f[0], f[1], 3);
            Closed(m, "loop cut box");
            Assert.Equal(6 + 4 * 3, m.Faces.Count);
            Assert.Equal(12, r.Vertices.Count);
            Assert.Equal(v0, m.Volume(), 6);
        }

        [Fact]
        public void SolidifyGivesAnOpenBoxEvenWalls()
        {
            var m = Box();
            int top = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).Z > 0.9);
            MeshEdit.DeleteFaces(m, new[] { top });
            MeshCut.Solidify(m, 2);
            Closed(m, "tray");
            Assert.Equal(60 * 40 * 20 - 56 * 36 * 18, m.Volume(), 4);
        }

        [Fact]
        public void ShellOpensTheChosenFacesAndGivesTheRestAWall()
        {
            // [shell] SolidWorks' Shell: the top and one side opened, 2 mm walls
            var m = Box();
            int top = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).Z > 0.9);
            int side = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).X > 0.9);
            MeshCut.Shell(m, new[] { top, side }, 2);
            Closed(m, "shell");
            Assert.Equal(60 * 40 * 20 - 58 * 36 * 18, m.Volume(), 4);
            Assert.Empty(MeshCut.Shell(Box(), Enumerable.Range(0, 6), 2).Vertices);   // every face open: nothing left to shell
        }

        [Fact]
        public void SolidifyHollowsAClosedBody()
        {
            var m = Box();
            MeshCut.Solidify(m, 2);
            Closed(m, "hollow box");
            Assert.Equal(60 * 40 * 20 - 56 * 36 * 16, m.Volume(), 4);
        }

        [Fact]
        public void BevelOfOneEdgeCutsAChamferPrism()
        {
            var m = Box();
            // the top edge running along X at the front (y = -20)
            var e = m.Edges().First(x =>
            {
                var a = m.Vertices[x.A];
                var b = m.Vertices[x.B];
                return a.Z > 9 && b.Z > 9 && a.Y < -19 && b.Y < -19;
            });
            var r = MeshCut.Bevel(m, new[] { e }, 3);
            Closed(m, "one chamfer");
            Assert.Equal(7, m.Faces.Count);
            Assert.Single(r.Faces);
            Assert.Equal(60 * 40 * 20 - 3 * 3 / 2.0 * 60, m.Volume(), 6);
        }

        [Fact]
        public void BevelOfAllEdgesAddsCornerPatches()
        {
            var m = Box();
            double v0 = m.Volume();
            MeshCut.Bevel(m, m.Edges(), 2);
            Closed(m, "chamfered box");
            Assert.Equal(6 + 12 + 8, m.Faces.Count);
            // all twelve chamfer prisms, less their overlaps at the eight corners
            double prisms = 2 * 2 / 2.0 * 4 * (60 + 40 + 20);
            Assert.True(m.Volume() < v0 - prisms + 8 * 8 && m.Volume() > v0 - prisms, "volume " + m.Volume());
        }

        [Fact]
        public void RoundingAnEdgeTakesAQuarterCircleOff()
        {
            // [fillet] one top edge rounded with 8 segments: the corner square less the arc's sector, along the edge
            var m = Box();
            var e = m.Edges().First(x =>
            {
                var a = m.Vertices[x.A];
                var b = m.Vertices[x.B];
                return a.Z > 9 && b.Z > 9 && a.Y < -19 && b.Y < -19;
            });
            const int n = 8;
            const double r = 3;
            MeshCut.Bevel(m, new[] { e }, r, n);
            Closed(m, "one fillet");
            double sector = 0.5 * r * r * n * Math.Sin(Math.PI / 2 / n);   // the 8-sided quarter circle
            Assert.Equal(60 * 40 * 20 - (r * r - sector) * 60, m.Volume(), 6);
            // every arc point is r from the fillet's axis (the line 3 mm in from both faces)
            var axisY = -20 + r;
            var axisZ = 10 - r;
            foreach (var v in m.Vertices.Where(v => v.Y < axisY - 1e-9 && v.Z > axisZ + 1e-9))
                Assert.Equal(r, Math.Sqrt((v.Y - axisY) * (v.Y - axisY) + (v.Z - axisZ) * (v.Z - axisZ)), 6);
        }

        [Fact]
        public void RoundingEveryEdgeKeepsTheBodyClosed()
        {
            var m = Box();
            double v0 = m.Volume();
            MeshCut.Bevel(m, m.Edges(), 2, 6);
            Closed(m, "rounded box");
            double chamferedLoss = 2 * 2 / 2.0 * 4 * (60 + 40 + 20);
            Assert.True(m.Volume() < v0 && m.Volume() > v0 - chamferedLoss, "a fillet takes less than a chamfer of the same set-back: " + m.Volume());
        }

        /// <summary>
        /// [ic-kenar] The inner edge of a bracket made as a person makes one: a loop cut near a plate's end, the piece beyond it
        /// drawn up, the edge between rounded or chamfered. The web gets the closed form's metal and the body stays closed, also
        /// when the bevel is wider than one of the two walls is thick.
        /// </summary>
        [Theory]
        [InlineData(2, 1)]
        [InlineData(5, 1)]
        [InlineData(2, 4)]
        [InlineData(5, 4)]
        [InlineData(10, 4)]
        public void TheInnerEdgeOfABracketTakesItsClosedForm(double width, int segments)
        {
            var m = PrimitiveBuilder.RoundedBox(60, 24, 6, 0, 1, false);
            double top = m.Bounds.Max.Z;
            var along = m.Edges().First(e => Math.Abs(m.Vertices[e.A].X - m.Vertices[e.B].X) > 1);
            var cut = MeshCut.LoopCut(m, along.A, along.B, 1, 0.8);
            double x = cut.Vertices.Average(v => m.Vertices[v].X);
            int end = Enumerable.Range(0, m.Faces.Count).Where(f => m.FaceNormal(f).Z > 0.9).OrderBy(f => Math.Min(Math.Abs(m.FaceCenter(f).X - 30), Math.Abs(m.FaceCenter(f).X + 30))).First();
            MeshEdit.ExtrudeFaces(m, new[] { end }, 22);
            Closed(m, "bracket");
            double before = m.Volume();
            bool On(int v) => Math.Abs(m.Vertices[v].X - x) < 1e-6 && Math.Abs(m.Vertices[v].Z - top) < 1e-6;
            var inner = m.Edges().Where(e => On(e.A) && On(e.B)).ToList();
            Assert.Single(inner);
            MeshCut.Bevel(m, inner, width, segments);
            Closed(m, "bracket with its inner edge bevelled");
            // the corner square less a quarter turn of a regular 4n-gon
            double turn = Math.PI / 2 / segments, web = width * width - segments * width * width * Math.Sin(turn) / 2;
            Assert.Equal(before + web * 24, m.Volume(), 6);
        }

        [Fact]
        public void BevelOfTwoEdgesMeetingAtACornerStaysClosed()
        {
            var m = Box();
            var top = m.Edges().Where(x => m.Vertices[x.A].Z > 9 && m.Vertices[x.B].Z > 9).ToList();
            var corner = top.First();
            var pair = top.Where(x => x.A == corner.A || x.B == corner.A).Take(2).ToList();
            Assert.Equal(2, pair.Count);
            MeshCut.Bevel(m, pair, 4);
            Closed(m, "two chamfers");
            Assert.Equal(8, m.Faces.Count);
        }

        /// <summary>
        /// [pah-kose] What chamfers and fillets take away, against its closed form: along an edge with corners in its middle, half an edge,
        /// round an L (whose inner corner turns the other way), up to that corner, round a cylinder's rim and a bore's mouth. A rim of 64
        /// sides lost 3 mm³ of 117, the L's chamfer went out of the part at its inner corner, and a fillet's arcs did not meet there.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(6)]
        public void BevelsTakeWhatTheirClosedFormSays(int segments)
        {
            var box = PrimitiveBuilder.Box(40, 30, 12);
            bool Front(Vec3 p) => Math.Abs(p.Y + 15) < 1e-9 && Math.Abs(p.Z - 6) < 1e-9;
            Takes("a whole edge", box, Front, 3, 40 * Strip(3));
            Takes("corners in its middle", WithCorners(box, -11, 3, 4.5), Front, 3, 40 * Strip(3));
            Takes("the same in triangles", Triangles(WithCorners(box, 3)), Front, 3, 40 * Strip(3));
            Takes("half of it", WithCorners(box, 3), p => Front(p) && p.X > 2, 3, 17 * Strip(3));
            var ell = Prism(new[] { (0.0, 0.0), (40, 0), (40, 20), (20, 20), (20, 40), (0, 40) }, 12);
            Takes("round an L", ell, p => p.Z > 11.9, 2, Rim(d => (40 - 2 * d) * (40 - 2 * d) - 400, 2));
            Takes("up to its inner corner", ell, p => p.Z > 11.9 && Math.Abs(p.Y - 20) < 1e-9, 2, 20 * Strip(2));
            foreach (int n in new[] { 16, 64, 256 })
            {
                double flat = 10 * Math.Cos(Math.PI / n), area = 50 * n * Math.Sin(2 * Math.PI / n);
                Takes($"a rim of {n} sides", PrimitiveBuilder.Cylinder(10, 20, n), p => p.Z > 9.9, 2, Rim(d => area * Math.Pow(1 - d / flat, 2), 2));
                var plate = Csg.Difference(PrimitiveBuilder.Box(60, 60, 10), PrimitiveBuilder.Cylinder(10, 40, n));
                Takes($"a bore of {n} sides", plate, p => p.Z > 4.9 && Math.Abs(p.X) < 15 && Math.Abs(p.Y) < 15, 2, -Rim(d => area * Math.Pow(1 + d / flat, 2), 2));
            }

            // the upright corners of a bored plate, whose faces lie in pieces round its bores
            var bored = Csg.Difference(box, PrimitiveBuilder.Cylinder(6, 40, 48));
            foreach (double x in new[] { -4.0, 4 })
            {
                var pin = PrimitiveBuilder.Cylinder(2, 40, 24);
                for (int i = 0; i < pin.Vertices.Count; i++) pin.Vertices[i] += new Vec3(3 * x, 9, 0);
                bored = Csg.Difference(bored, pin);
            }

            foreach (int sx in new[] { -1, 1 })
                Takes("an upright corner by the bores", bored, p => Math.Abs(p.X - 20 * sx) < 1e-9 && Math.Abs(p.Y - 15) < 1e-9, 3, 12 * Strip(3));

            void Takes(string what, PolyMesh part, Func<Vec3, bool> on, double width, double expected)
            {
                var m = part.Clone();
                MeshCut.Bevel(m, m.Edges().Where(e => on(m.Vertices[e.A]) && on(m.Vertices[e.B])).ToList(), width, segments);
                Closed(m, what);
                Assert.Equal(expected, part.Volume() - m.Volume(), 1e-6 * expected);
            }

            // the profile at a height z over the strip's lower line: how far in from the side it is
            IEnumerable<(double Z, double In)> Profile(double w) => Enumerable.Range(0, segments + 1).Select(i => (double)i / segments * Math.PI / 2)
                .Select(t => (w * Math.Sin(t), w - w * Math.Cos(t)));

            double Strip(double w) => w * w / 2 - Profile(w).Zip(Profile(w).Skip(1), (a, b) => (b.Z - a.Z) * (w - (a.In + b.In) / 2)).Sum() + w * w / 2;

            // of a body whose section at a set-back d has the area A(d): exact for sections that are quadratic in it
            double Rim(Func<double, double> a, double w) => w * a(0) - Profile(w).Zip(Profile(w).Skip(1), (p, q) => (q.Z - p.Z) * (a(p.In) + 4 * a((p.In + q.In) / 2) + a(q.In)) / 6).Sum();
        }

        private static PolyMesh Prism((double X, double Y)[] outline, double height)
        {
            var m = new PolyMesh();
            int n = outline.Length;
            foreach (double z in new[] { 0, height })
                foreach (var (x, y) in outline) m.Vertices.Add(new Vec3(x, y, z));
            m.Faces.Add(Enumerable.Range(0, n).Reverse().ToArray());
            m.Faces.Add(Enumerable.Range(n, n).ToArray());
            for (int k = 0; k < n; k++) m.Faces.Add(new[] { k, (k + 1) % n, n + (k + 1) % n, n + k });
            return m;
        }

        /// <summary>The box with corners put in the middle of its front top edge, in both its faces.</summary>
        private static PolyMesh WithCorners(PolyMesh box, params double[] at)
        {
            var m = box.Clone();
            foreach (double x in at)
            {
                int v = m.AddVertex(new Vec3(x, -15, 6));
                for (int f = 0; f < m.Faces.Count; f++)
                    for (int k = 0; k < m.Faces[f].Length; k++)
                    {
                        Vec3 a = m.Vertices[m.Faces[f][k]], b = m.Vertices[m.Faces[f][(k + 1) % m.Faces[f].Length]];
                        if (Math.Abs(a.Y + 15) + Math.Abs(b.Y + 15) + Math.Abs(a.Z - 6) + Math.Abs(b.Z - 6) > 1e-9 || (a.X - x) * (b.X - x) >= 0) continue;
                        m.Faces[f] = m.Faces[f].Take(k + 1).Append(v).Concat(m.Faces[f].Skip(k + 1)).ToArray();
                        break;
                    }
            }

            return m;
        }

        private static PolyMesh Triangles(PolyMesh m)
        {
            var t = m.Clone();
            t.Faces.Clear();
            for (int f = 0; f < m.Faces.Count; f++)
            {
                var c = Triangulator.TriangulatePolygon(m.Faces[f].Select(v => m.Vertices[v]).ToList(), m.FaceNormal(f));
                for (int k = 0; k + 2 < c.Count; k += 3) t.Faces.Add(new[] { m.Faces[f][c[k]], m.Faces[f][c[k + 1]], m.Faces[f][c[k + 2]] });
            }

            return t;
        }

        [Theory]
        [InlineData(1, -0.5, 0.25)]
        [InlineData(1, 0.9, 0.95)]
        [InlineData(3, 0.4, 0.35)]
        public void ALoopCutSlidesAlongItsEdges(int cuts, double slide, double first)
        {
            // [tut-surukle] every edge of the ring is cut at the same share of it, counted from the same side
            var m = PrimitiveBuilder.Box(40, 40, 40);
            double before = m.Volume();
            var f = m.Faces[0];
            Vec3 a = m.Vertices[f[0]], way = m.Vertices[f[1]] - a;
            var r = MeshCut.LoopCut(m, f[0], f[1], cuts, slide);
            Assert.Equal(4 * cuts, r.Vertices.Count);
            Assert.True(m.IsClosed);
            Assert.Equal(before, m.Volume(), 6);
            var shares = r.Vertices.Select(v => Math.Round((m.Vertices[v] - a).Dot(way) / way.Dot(way), 9)).Distinct().OrderBy(x => x).ToList();
            Assert.Equal(cuts, shares.Count);
            Assert.Equal(first, shares[0], 9);
        }

        [Fact]
        public void LoopSelectionFollowsTheLoopCut()
        {
            var m = Box();
            int top = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).Z > 0.9);
            var f = m.Faces[top];
            var cut = MeshCut.LoopCut(m, f[0], f[1], 1);
            // the new loop runs round the box: four vertices with four edges each
            var a = cut.Vertices[0];
            int b = m.Edges().Where(e => e.A == a || e.B == a).Select(e => e.A == a ? e.B : e.A).First(cut.Vertices.Contains);
            var loop = MeshSelect.EdgeLoop(m, a, b);
            Assert.Equal(4, loop.Count);
            Assert.True(loop.All(cut.Vertices.Contains));
            var fresh = Box();
            var ff = fresh.Faces[top];
            Assert.Equal(4, MeshSelect.FaceLoop(fresh, ff[0], ff[1]).Count);
        }

        [Fact]
        public void LinkedGrowAndShrinkWorkOnPieces()
        {
            var m = Box();
            var other = Box().Translate(new Vec3(100, 0, 0));
            m.Append(other);
            var linked = MeshSelect.Linked(m, new[] { 0 });
            Assert.Equal(8, linked.Count);
            var one = new HashSet<int> { 0 };
            var grown = MeshSelect.Grow(m, one);
            Assert.Equal(7, grown.Count);               // a box corner touches three faces: all but the far corner
            Assert.Contains(0, MeshSelect.Shrink(m, grown));    // shrinking the grown set keeps the start corner
            Assert.Empty(MeshSelect.Shrink(m, one));
        }

        [Fact]
        public void EdgeExtrudeGrowsAnOpenBorder()
        {
            var m = new PolyMesh();
            int a = m.AddVertex(new Vec3(0, 0, 0)), b = m.AddVertex(new Vec3(10, 0, 0));
            int c = m.AddVertex(new Vec3(10, 10, 0)), d = m.AddVertex(new Vec3(0, 10, 0));
            m.AddFace(a, b, c, d);
            var r = MeshCut.ExtrudeEdges(m, new[] { (c, d) });
            Assert.Equal(2, r.Vertices.Count);
            foreach (int v in r.Vertices) m.Vertices[v] += new Vec3(0, 10, 0);
            Assert.Equal(2, m.Faces.Count);
            // the new quad faces the same way as the first one
            Assert.True(m.FaceNormal(1).Z > 0.99);
            Assert.Equal(200, m.FaceArea(0) + m.FaceArea(1), 9);
        }
    }
}
