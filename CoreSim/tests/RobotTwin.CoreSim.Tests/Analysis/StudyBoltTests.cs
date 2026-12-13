using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [civata-onyuk] A bolt's clamping force on a part: a sleeve between its head and the part under it is squeezed by F/A and
    /// shortens by F·L/(E·A); in a plate each ring carries the whole force and the pair leaves nothing; in a blind hole the
    /// thread pulls what the ring is pressed with.
    /// </summary>
    public class StudyBoltTests
    {
        private readonly ITestOutputHelper _out;

        public StudyBoltTests(ITestOutputHelper output) => _out = output;

        private static int[] Wall(PolyMesh part, double radius) => Enumerable.Range(0, part.Faces.Count)
            .Where(f => Math.Abs(part.FaceNormal(f).Z) < 0.01 && part.FacePoints(f).All(v => Math.Abs(Math.Sqrt(v.X * v.X + v.Y * v.Y) - radius) < 0.01)).ToArray();

        private static Vec3 Total(double[] f, Func<int, bool> where) => Enumerable.Range(0, f.Length / 3).Where(where).Aggregate(Vec3.Zero, (s, i) => s + new Vec3(f[3 * i], f[3 * i + 1], f[3 * i + 2]));

        [Fact]
        public void ASleeveIsSqueezedByItsBoltAsTheorySays()
        {
            const double F = 5000, L = 0.03;
            var sleeve = PrimitiveBuilder.Tube(10, 5.5, 30, 64);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 1.5 };
            study.Loads.Add(new StudyLoad { Kind = StudyLoad.Bolt, Magnitude = F, Radius = 11, Faces = Wall(sleeve, 5.5).ToList() });
            Assert.True(study.Free);
            Assert.True(PartStudyRunner.Check(sleeve, study).Ready);
            var r = PartStudyRunner.Run(sleeve, study);
            double area = sleeve.Volume() * 1e-9 / L, E = StructuralMaterial.For("ÇELİK").E, sigma = F / area, shorter = F * L / (E * area);
            double middle = Enumerable.Range(0, r.Nodes.Length).Where(i => Math.Abs(r.Nodes[i].Z) < 0.002).Average(i => r.VonMises[i]);
            double Z(double z) => Enumerable.Range(0, r.Nodes.Length).Where(i => Math.Abs(r.Nodes[i].Z - z) < 1e-6).Average(i => r.Displacement[3 * i + 2]);
            double got = Z(-L / 2) - Z(L / 2);
            _out.WriteLine($"stress {middle / 1e6:F2} MPa, F/A {sigma / 1e6:F2}; shorter by {got * 1e6:F3} um, FL/EA {shorter * 1e6:F3}; left over {r.Applied[0].Force.Length:E1} N, {r.Applied[0].Moment.Length:E1} N·m");
            Assert.InRange(middle / sigma, 0.97, 1.05);
            Assert.InRange(got / shorter, 0.97, 1.05);
            Assert.True(r.Applied[0].Force.Length < 1e-6 * F && r.Applied[0].Moment.Length < 1e-6 * F * L);
        }

        [Fact]
        public void EachRingCarriesTheWholeForceAndAThreadPullsItsWall()
        {
            // a Ø10 hole through a 10 mm disc, its head's ring 15.5 mm across
            var plate = PrimitiveBuilder.Tube(20, 5, 10, 64);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 1.5 };
            study.Loads.Add(new StudyLoad { Kind = StudyLoad.Bolt, Magnitude = 4000, Faces = Wall(plate, 5).ToList() });
            var (nodes, f) = PartStudyRunner.LoadField(plate, study);
            Vec3 top = Total(f, i => nodes[i].Z > 0.0049), low = Total(f, i => nodes[i].Z < -0.0049), all = Total(f, _ => true);
            double widest = Enumerable.Range(0, nodes.Length).Where(i => Math.Abs(f[3 * i + 2]) > 1e-9).Max(i => Math.Sqrt(nodes[i].X * nodes[i].X + nodes[i].Y * nodes[i].Y));
            _out.WriteLine($"top {top}, underneath {low}, together {all}; as far as {widest * 1000:F2} mm from the axis");
            Assert.Equal(-4000, top.Z, 3);
            Assert.Equal(4000, low.Z, 3);
            Assert.True(all.Length < 1e-6);
            Assert.InRange(widest, 0.0065, 0.0105);

            // the same hole closed at its bottom: a 20 mm rod with a Ø10 hole 10 mm deep, the wall pulled up, the ring pressed down
            var cup = Cup(20, 5, 20, 10, 64);
            Assert.True(cup.IsClosed);
            study.Loads[0].Faces = Wall(cup, 5).ToList();
            (nodes, f) = PartStudyRunner.LoadField(cup, study);
            top = Total(f, i => nodes[i].Z > 0.0199 && nodes[i].X * nodes[i].X + nodes[i].Y * nodes[i].Y > 5.2e-3 * 5.2e-3);
            all = Total(f, _ => true);
            _out.WriteLine($"blind hole: ring {top}, together {all}");
            Assert.InRange(top.Z, -4000, -2500);   // the ring's edge at the hole is shared with the wall
            Assert.True(all.Length < 1e-6);
        }

        /// <summary>A rod (z 0 … height) with a round hole from its top.</summary>
        private static PolyMesh Cup(double outer, double hole, double height, double deep, int n)
        {
            var m = new PolyMesh();
            int[] Circle(double r, double z) => Enumerable.Range(0, n).Select(i => m.AddVertex(new Vec3(r * Math.Cos(2 * Math.PI * i / n), r * Math.Sin(2 * Math.PI * i / n), z))).ToArray();
            int[] ob = Circle(outer, 0), ot = Circle(outer, height), it = Circle(hole, height), ib = Circle(hole, height - deep);
            m.Faces.Add(ob.Reverse().ToArray());
            m.Faces.Add(ib.ToArray());
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                m.Faces.Add(new[] { ob[i], ob[j], ot[j], ot[i] });
                m.Faces.Add(new[] { ot[i], ot[j], it[j], it[i] });
                m.Faces.Add(new[] { it[i], it[j], ib[j], ib[i] });
            }

            return m;
        }
    }
}
