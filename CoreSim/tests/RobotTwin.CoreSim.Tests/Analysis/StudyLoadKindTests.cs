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
    /// [fem-yukler] Each kind of load of a strength study against its closed form, and what it put on the mesh against what was
    /// asked: the nodal forces' total and moment.
    /// </summary>
    public class StudyLoadKindTests
    {
        private readonly ITestOutputHelper _out;

        public StudyLoadKindTests(ITestOutputHelper output) => _out = output;

        private static int Face(PolyMesh part, Vec3 n) => Enumerable.Range(0, part.Faces.Count).OrderByDescending(f => part.FaceNormal(f).Dot(n)).First();

        private static PartStudyResult Run(PolyMesh part, PartStudy study)
        {
            var check = PartStudyRunner.Check(part, study);
            Assert.True(check.Ready, string.Join("; ", check.Errors));
            return PartStudyRunner.Run(part, study);
        }

        private void Same(Vec3 asked, Vec3 got, double tolerance, string what)
        {
            _out.WriteLine($"{what}: {got.X:G6}, {got.Y:G6}, {got.Z:G6} (asked {asked.X:G6}, {asked.Y:G6}, {asked.Z:G6})");
            Assert.True((asked - got).Length <= tolerance, $"{what} {(asked - got).Length:G3} off");
        }

        /// <summary>A 100 × 10 × 10 mm steel bar held at its −X end.</summary>
        private static (PolyMesh Bar, PartStudy Study) Cantilever(double size = 2.5)
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = size };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitX) } });
            return (bar, study);
        }

        [Fact]
        public void ABarHangingUnderFiveG()
        {
            // held on rollers at its top, hanging along −X with 5 g: σ = ρ·a·L at the top, the end down by ρ·a·L²/2E
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitX) }, Y = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitY) }, X = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(bar, -Vec3.UnitZ) }, X = false, Y = false });
            study.Loads.Add(new StudyLoad { Kind = StudyLoad.Acceleration, Magnitude = 5 * 9.81, X = 1, Z = 0 });
            var r = Run(bar, study);
            var steel = StructuralMaterial.For("ÇELİK");
            double sigma = steel.Density * 5 * 9.81 * 0.1, down = sigma * 0.1 / (2 * steel.E);
            int end = Enumerable.Range(0, r.Nodes.Length).OrderByDescending(i => r.Nodes[i].X).First();
            _out.WriteLine($"σ {r.MaxVonMises:F0} Pa (ρaL {sigma:F0}); the end {r.Displacement[3 * end] * 1e9:F3} nm (ρaL²/2E {down * 1e9:F3})");
            Assert.InRange(r.MaxVonMises / sigma, 0.98, 1.02);
            Assert.InRange(r.Displacement[3 * end] / down, 0.995, 1.005);
            Same(new Vec3(steel.Density * 1e-5 * 5 * 9.81, 0, 0), r.Applied[0].Force, 1e-9, "total");
        }

        [Fact]
        public void ASpinningRingCarriesItsHoopStress()
        {
            // a steel ring (46 to 50 mm) turning at 10 000 rev/min about its own axis, on a pad soft enough to hold nothing: its
            // wall carries ρ·ω²·(a² + a·b + b²)/3 on average (a thin ring's ρ·ω²·r²), and it grows by σ·r/E
            var ring = PrimitiveBuilder.Tube(50, 46, 5, 120);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Supports.Add(new StudySupport { Faces = Enumerable.Range(0, ring.Faces.Count).Where(f => ring.FaceNormal(f).Z < -0.9).ToList(), Stiffness = 0.5 });
            study.Loads.Add(new StudyLoad { Kind = StudyLoad.Spin, Magnitude = 10000, X = 0, Y = 0, Z = 1 });
            var r = Run(ring, study);
            var steel = StructuralMaterial.For("ÇELİK");
            double w = 10000 * 2 * Math.PI / 60, hoop = steel.Density * w * w * (0.05 * 0.05 + 0.05 * 0.046 + 0.046 * 0.046) / 3, grow = hoop * 0.048 / steel.E;
            double mean = r.VonMises.Average();
            double radial = Enumerable.Range(0, r.Nodes.Length).Average(i => (r.Nodes[i].X * r.Displacement[3 * i] + r.Nodes[i].Y * r.Displacement[3 * i + 1]) / Math.Sqrt(r.Nodes[i].X * r.Nodes[i].X + r.Nodes[i].Y * r.Nodes[i].Y));
            _out.WriteLine($"σ {mean / 1e6:F3} MPa (theory {hoop / 1e6:F3}), grew {radial * 1e6:F3} µm ({grow * 1e6:F3}); {r.Elements} elements, {r.Iterations} iterations");
            Assert.InRange(mean / hoop, 0.94, 1.02);   // the nodes' mean of a few elements through the wall (0.968 at 1.5 mm)
            Assert.InRange(radial / grow, 0.98, 1.02);
            Same(Vec3.Zero, r.Applied[0].Force, 1e-3, "a balanced ring's total");

            // the axis 10 mm off the ring's own: its whole mass pulls out by m·ω²·e
            study.Loads[0].At = new double[] { 10, 0, 0 };
            var (nodes, f) = PartStudyRunner.LoadField(ring, study, 0);
            double pull = Enumerable.Range(0, nodes.Length).Sum(i => f[3 * i]);
            study.Loads.Add(new StudyLoad { Kind = StudyLoad.Acceleration, Magnitude = 1, X = 1, Z = 0 });
            double mass = PartStudyRunner.LoadField(ring, study, 1).Force.Sum();   // the mesh's own: its facets cut a little of the ring off
            _out.WriteLine($"10 mm off: {pull:F3} N (−m·ω²·e {-mass * w * w * 0.01:F3})");
            Assert.InRange(pull / (-mass * w * w * 0.01), 0.99, 1.01);
        }

        [Fact]
        public void AWallThinnerThanItsElementsIsRefusedOrMeshedFiner()
        {
            // a 2 mm wall: with 2 mm elements most of the ring fell through the mesh and the rest was solved as if it were the part
            var ring = PrimitiveBuilder.Tube(50, 48, 5, 48);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2 };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(ring, -Vec3.UnitZ) } });
            study.Loads.Add(new StudyLoad { Kind = StudyLoad.Acceleration, Magnitude = 9.81, Z = -1 });
            Assert.Contains("eleman boyunu", Assert.Throws<InvalidOperationException>(() => PartStudyRunner.LoadField(ring, study)).Message);

            // the automatic size goes down until the mesh fills the ring: its weight is the whole ring's
            study.ElementSize = 0;
            var (nodes, f) = PartStudyRunner.LoadField(ring, study);
            double weight = -Enumerable.Range(0, nodes.Length).Sum(i => f[3 * i + 2]), whole = StructuralMaterial.For("ÇELİK").Density * ring.Volume() * 1e-9 * 9.81;
            _out.WriteLine($"weight {weight:F4} N of {whole:F4}, {nodes.Length} nodes");
            Assert.InRange(weight / whole, 0.9, 1.01);
        }

        [Fact]
        public void ATorqueTwistsAShaft()
        {
            // a 20 mm steel shaft held at its bottom, 100 N·m on its top: τ = T·r/J at the surface (von Mises √3·τ), T·L/(G·J) of twist
            var shaft = PrimitiveBuilder.Cylinder(10, 100, 48);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 4 };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(shaft, -Vec3.UnitZ) } });
            study.Loads.Add(new StudyLoad { Faces = { Face(shaft, Vec3.UnitZ) }, Kind = StudyLoad.Torque, Magnitude = 100, Z = 1 });
            var r = Run(shaft, study);
            var steel = StructuralMaterial.For("ÇELİK");
            double J = Math.PI / 2 * 1e-8, G = steel.E / (2 * (1 + steel.Nu)), tau = 100 * 0.01 / J;
            double lo = r.Nodes.Min(p => p.Z), hi = r.Nodes.Max(p => p.Z);
            double Twist(double z) => Enumerable.Range(0, r.Nodes.Length).Where(i => Math.Abs(r.Nodes[i].Z - z) < 1e-6 && Math.Sqrt(r.Nodes[i].X * r.Nodes[i].X + r.Nodes[i].Y * r.Nodes[i].Y) > 5e-3)
                .Average(i => (r.Nodes[i].X * r.Displacement[3 * i + 1] - r.Nodes[i].Y * r.Displacement[3 * i]) / (r.Nodes[i].X * r.Nodes[i].X + r.Nodes[i].Y * r.Nodes[i].Y));
            double twist = Twist(hi), free = 100 * 0.1 / (G * J);
            var outer = Enumerable.Range(0, r.Nodes.Length).Where(i => Math.Abs(r.Nodes[i].Z - (lo + hi) / 2) < 0.02 && Math.Sqrt(r.Nodes[i].X * r.Nodes[i].X + r.Nodes[i].Y * r.Nodes[i].Y) > 0.0098).Average(i => r.VonMises[i]);
            _out.WriteLine($"twist {twist * 1e3:F3} mrad (TL/GJ {free * 1e3:F3}), surface {outer / 1e6:F2} MPa (√3·Tr/J {Math.Sqrt(3) * tau / 1e6:F2})");
            Assert.InRange(twist / free, 0.98, 1.03);
            Assert.InRange(outer / (Math.Sqrt(3) * tau), 0.95, 1.05);
            Same(new Vec3(0, 0, 100), r.Applied[0].Moment, 1e-6, "moment");
            Same(Vec3.Zero, r.Applied[0].Force, 1e-6, "total");
        }

        [Fact]
        public void ARemoteLoadBendsACantileverAsItsArmDoes()
        {
            // 100 N down, 200 mm past the tip: the tip goes down F·L³/3E·I + F·a·L²/2E·I and the root carries F·(L + a)
            var (bar, study) = Cantilever();
            study.Loads.Add(new StudyLoad { Faces = { Face(bar, Vec3.UnitX) }, Kind = StudyLoad.Remote, Magnitude = 100, Z = -1 });
            Assert.False(PartStudyRunner.Check(bar, study).Ready);   // where it acts is not said yet
            var tip = bar.FaceCenter(Face(bar, Vec3.UnitX));
            study.Loads[0].At = new[] { tip.X + 200, tip.Y, tip.Z };
            var r = Run(bar, study);
            var steel = StructuralMaterial.For("ÇELİK");
            double I = 0.01 * 1e-6 / 12, L = 0.1, down = 100 * L * L * L / (3 * steel.E * I) + 100 * 0.2 * L * L / (2 * steel.E * I);
            int end = Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - tip * 0.001).Length).First();
            double mid = Enumerable.Range(0, r.Nodes.Length).Where(i => Math.Abs(r.Nodes[i].X - (tip.X * 0.001 - 0.05)) < 1e-6).Max(i => r.VonMises[i]), sigma = 100 * 0.25 * 0.005 / I;
            _out.WriteLine($"tip {-r.Displacement[3 * end + 2] * 1e6:F2} µm ({down * 1e6:F2}), mid-span {mid / 1e6:F2} MPa (M·c/I {sigma / 1e6:F2})");
            Assert.InRange(-r.Displacement[3 * end + 2] / down, 0.98, 1.02);
            Assert.InRange(mid / sigma, 0.98, 1.02);
            Same(new Vec3(0, 0, -100), r.Applied[0].Force, 1e-6, "total");
            Same((tip + new Vec3(200, 0, 0)).Cross(new Vec3(0, 0, -100)) * 0.001, r.Applied[0].Moment, 1e-6, "moment");
        }

        [Fact]
        public void APointLoadStaysInItsRadius()
        {
            // 200 N pressed on the top, 70 mm from the root, over 4 mm: all of it inside the radius, and the bar bends as under F at 70 mm
            var (bar, study) = Cantilever();
            var top = bar.FaceCenter(Face(bar, Vec3.UnitZ));
            var root = bar.FaceCenter(Face(bar, -Vec3.UnitX));
            var at = new Vec3(root.X + 70, top.Y, top.Z);
            study.Loads.Add(new StudyLoad { Kind = StudyLoad.Point, At = new[] { at.X, at.Y, at.Z }, Radius = 4, Magnitude = 200, Z = -1 });
            var r = Run(bar, study);
            var steel = StructuralMaterial.For("ÇELİK");
            double I = 0.01 * 1e-6 / 12, a = 0.07, L = 0.1, down = 200 * a * a * (3 * L - a) / (6 * steel.E * I);
            int end = Enumerable.Range(0, r.Nodes.Length).OrderBy(i => (r.Nodes[i] - new Vec3(root.X + 100, root.Y, root.Z) * 0.001).Length).First();
            _out.WriteLine($"tip {-r.Displacement[3 * end + 2] * 1e6:F2} µm (F·a²(3L − a)/6EI {down * 1e6:F2}), peak {r.MaxVonMises / 1e6:F1} MPa, {r.Applied[0].Nodes} nodes");
            Assert.InRange(-r.Displacement[3 * end + 2] / down, 0.97, 1.03);
            Same(new Vec3(0, 0, -200), r.Applied[0].Force, 1e-6, "total");
            Same((at * 0.001).Cross(new Vec3(0, 0, -200)), r.Applied[0].Moment, 1e-6, "moment");
            var (nodes, f) = PartStudyRunner.LoadField(bar, study, 0);
            double far = Enumerable.Range(0, nodes.Length).Where(i => Math.Abs(f[3 * i + 2]) > 1e-9).Max(i => (nodes[i] - at * 0.001).Length);
            Assert.True(far < 0.004 + 0.0036, $"a loaded node {far * 1000:F1} mm away");   // an element's edge past the radius at most
        }

        [Fact]
        public void APinPushesHalfOfItsHoleInACosine()
        {
            // 1000 N along +X on a 20 mm hole through a 10 mm plate: p₀·cos θ with p₀ = 2F/(π·R·L) on the +X half, nothing on the other
            var hub = PrimitiveBuilder.Tube(25, 10, 10, 96);
            var hole = Enumerable.Range(0, hub.Faces.Count).Where(f => Math.Abs(hub.FaceNormal(f).Z) < 0.1 && new Vec3(hub.FaceCenter(f).X, hub.FaceCenter(f).Y, 0).Length < 11).ToList();
            var wall = RoundWall.Of(hub, hole);
            Assert.NotNull(wall);
            Assert.InRange(wall!.Value.Radius, 9.95, 10.05);
            Assert.InRange(Math.Abs(wall.Value.Axis.Z), 0.999999, 1.000001);
            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(hub, -Vec3.UnitZ) } });
            study.Loads.Add(new StudyLoad { Faces = hole, Kind = StudyLoad.Bearing, Magnitude = 1000, X = 1, Z = 0 });
            Assert.True(PartStudyRunner.Check(hub, study).Ready, string.Join("; ", PartStudyRunner.Check(hub, study).Errors));
            var (nodes, f) = PartStudyRunner.LoadField(hub, study, 0);
            var force = Vec3.Zero;
            var moment = Vec3.Zero;
            double back = 0, front = 0, p0 = 2 * 1000 / (Math.PI * 0.01 * 0.01);
            for (int i = 0; i < nodes.Length; i++)
            {
                var v = new Vec3(f[3 * i], f[3 * i + 1], f[3 * i + 2]);
                force += v;
                moment += (nodes[i] - wall.Value.Centre * 0.001).Cross(v);
                double angle = Math.Atan2(nodes[i].Y, nodes[i].X) * 180 / Math.PI;
                if (Math.Abs(angle) > 100) back += v.Length;
                if (Math.Abs(angle) < 30) front += v.X;
            }

            // the push between ±30°: ∫ p₀·cos²θ·R·L dθ
            double share = p0 * 0.01 * 0.01 * (Math.PI / 6 + Math.Sin(Math.PI / 3) / 2);
            _out.WriteLine($"±30° carries {front:F1} N ({share:F1}), the back half {back:F4} N");
            Same(new Vec3(1000, 0, 0), force, 1e-6, "total");
            Same(Vec3.Zero, moment, 1e-6, "moment about the hole's middle");
            Assert.InRange(front / share, 0.93, 1.07);
            Assert.True(back < 20, $"{back} N on the far half");

            // a flat face is no hole
            study.Loads[0].Faces = new() { Face(hub, Vec3.UnitZ) };
            Assert.False(PartStudyRunner.Check(hub, study).Ready);
        }
    }
}
