using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-cad] Screw threads and standard parts: the diameters of ISO 724, the volume worked out from the profile, a bolt that
    /// sits in its nut without cutting into it and locks when it is moved along, and every size of every standard part a closed
    /// solid with the standard's outside measures.
    /// </summary>
    public class ScrewThreadTests
    {
        private readonly ITestOutputHelper _out;

        public ScrewThreadTests(ITestOutputHelper output) => _out = output;

        private static double Radius(Vec3 v) => Math.Sqrt(v.X * v.X + v.Y * v.Y);

        private static PolyMesh Part(string template, params (string Key, double Value)[] values)
        {
            var spec = RobotParts.CreateSpec(template);
            foreach (var (key, value) in values) spec.Set(key, value);
            return RobotParts.Build(spec);
        }

        [Theory]
        [InlineData("M3", 2.675, 2.459, 2.387)]
        [InlineData("M6", 5.350, 4.917, 4.773)]
        [InlineData("M10", 9.026, 8.376, 8.160)]
        [InlineData("M20", 18.376, 17.294, 16.933)]
        public void TheDiametersAreIso724s(string size, double pitchDiameter, double nutMinor, double root)
        {
            var s = ScrewThread.Find(size)!;
            Assert.Equal(pitchDiameter, ScrewThread.PitchDiameter(s.D, s.Pitch), 3);
            Assert.Equal(nutMinor, ScrewThread.MinorDiameter(s.D, s.Pitch), 3);
            Assert.Equal(root, ScrewThread.RootDiameter(s.D, s.Pitch), 3);
            var bar = ScrewThread.Bar(s.D, s.Pitch, 10 * s.Pitch, 48);
            Assert.True(bar.IsClosed);
            var inside = bar.Vertices.Where(v => v.Z > 2 * s.Pitch && v.Z < 8 * s.Pitch).Select(Radius).ToList();
            Assert.Equal(s.D / 2, inside.Max(), 6);
            Assert.InRange(inside.Min() - root / 2, -1e-3, 1e-3);
        }

        [Theory]
        [InlineData(6, 1)]
        [InlineData(10, 1.25)]
        [InlineData(30, 3.5)]
        public void TheVolumeIsTheProfiles(double d, double pitch)
        {
            const int n = 96;
            double a = ScrewThread.Tap(d, pitch, 10 * pitch, n).Volume();
            // one turn of the nut's profile: its core, its crest, and the two flanks (a cone's frustum each)
            double r1 = ScrewThread.MinorDiameter(d, pitch) / 2, r2 = d / 2, run = (r2 - r1) * Math.Tan(Math.PI / 6), crest = pitch / 8;
            double turn = Math.PI * (r2 * r2 * crest + 2 * run * (r1 * r1 + r1 * r2 + r2 * r2) / 3 + r1 * r1 * (pitch - crest - 2 * run));
            double polygon = Math.Sin(2 * Math.PI / n) / (2 * Math.PI / n);
            _out.WriteLine($"M{d} × {pitch}: {a:0.000} mm³, profile {10 * turn * polygon:0.000}");
            Assert.InRange(a / (10 * turn * polygon), 0.999, 1.001);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(6)]
        [InlineData(10)]
        public void ABoltSitsInItsNutAndLocksAlongIt(double d)
        {
            var s = ScrewThread.Find(d)!;
            var nut = Part("hex-nut", ("d", d), ("clr", 0.04 * s.Pitch));
            var bolt = Part("threaded-rod", ("d", d), ("l", 12 * s.Pitch), ("clr", 0.04 * s.Pitch));
            PolyMesh Moved(double along, double turn) => bolt.Transformed(Affine.Translate(new Vec3(0, 0, along - 4 * s.Pitch)) * Affine.Rotate(Vec3.UnitZ, turn));
            double Into(double along, double turn) => Math.Abs(Csg.Intersection(nut, Moved(along, turn)).Volume());
            double seated = Into(0, 0), screwed = Into(0.25 * s.Pitch, 90), pulled = Into(0.25 * s.Pitch, 0), across = Into(0.5 * s.Pitch, 0);
            _out.WriteLine($"M{d}: seated {seated:0.0000}, turned in a quarter {screwed:0.0000}, pulled a quarter pitch {pulled:0.00}, half a pitch {across:0.00} mm³");
            Assert.True(seated < 1e-6);
            Assert.True(screwed < 1e-6);   // a quarter turn takes it a quarter of the pitch along
            Assert.True(pulled > 0.5 * s.Pitch);
            Assert.True(across > pulled);
        }

        [Fact]
        public void EveryStandardPartIsClosedInEverySize()
        {
            foreach (var t in RobotParts.All.Where(t => t.Category == "fastener" || t.Id == "ball-bearing"))
            {
                var sizes = t.Params.FirstOrDefault(p => p.Choices != null);
                foreach (var (value, name) in sizes?.Choices ?? new List<(double, string)> { (8, "8"), (1.2, "1,2"), (33, "33") })
                foreach (double real in t.Params.Any(p => p.Key == "thread") ? new[] { 1.0, 0 } : new[] { 0.0 })
                {
                    var spec = RobotParts.CreateSpec(t.Id);
                    spec.Set(sizes?.Key ?? "d", value);
                    if (t.Params.Any(p => p.Key == "thread")) spec.Set("thread", real);
                    var m = RobotParts.Build(spec);
                    Assert.True(m.IsClosed, $"{t.Id} {name} thread {real}");
                    Assert.True(m.Volume() > 0, $"{t.Id} {name} thread {real}");
                }
            }
        }

        [Fact]
        public void TheStandardsMeasuresHold()
        {
            // an M6 × 20 hexagon bolt: 10 across the flats, a 4 mm head, 20 mm under it
            var b = Part("hex-bolt", ("d", 6), ("l", 20)).Bounds;
            Assert.Equal(10, b.Size.Y, 3);
            Assert.Equal(4, b.Max.Z, 6);
            Assert.Equal(-20, b.Min.Z, 6);
            // an M3 × 10 cap screw: Ø5.5 × 3 head; with 6 mm of thread the shank above it is Ø3
            var cap = Part("cap-screw", ("d", 3), ("l", 10), ("b", 6));
            Assert.Equal(5.5, cap.Bounds.Size.X, 3);
            Assert.Equal(3, cap.Bounds.Max.Z, 6);
            Assert.Contains(cap.Vertices, v => Math.Abs(v.Z + 4) < 1e-6 && Math.Abs(Radius(v) - 1.5) < 1e-6);
            // an M3 × 10 flat head: 10 mm with its head, Ø6.72 at the top
            var flat = Part("flat-screw", ("d", 3), ("l", 10)).Bounds;
            Assert.Equal(10, flat.Size.Z, 6);
            Assert.Equal(6.72, flat.Size.X, 3);
            // a 608 bearing: 8 × 22 × 7
            var bearing = Part("ball-bearing", ("no", 608));
            Assert.Equal(22, bearing.Bounds.Size.X, 2);
            Assert.Equal(7, bearing.Bounds.Size.Z, 6);
            Assert.Equal(4, bearing.Vertices.Min(Radius), 2);
            // a light bolt weighs what a threaded one does
            double threaded = Part("hex-bolt", ("d", 8), ("l", 40)).Volume(), light = Part("hex-bolt", ("d", 8), ("l", 40), ("thread", 0)).Volume();
            _out.WriteLine($"M8 × 40: {threaded:0.0} mm³ with its thread, {light:0.0} without");
            Assert.InRange(light / threaded, 0.98, 1.02);
        }

        [Fact]
        public void ADieAndATapCutTheThreadIntoAPart()
        {
            // an M8 thread on a Ø8 bar and in a block: what is left is the bolt's and the nut's volume over the same length
            var bar = PrimitiveBuilder.Cylinder(4, 20, 48).Translate(new Vec3(0, 0, 10));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var cut = Csg.Difference(bar, ScrewThread.Die(8, 1.25, 10, 32).Translate(new Vec3(0, 0, 12)));
            long die = watch.ElapsedMilliseconds;
            Assert.True(cut.IsClosed);
            var block = PrimitiveBuilder.Box(20, 20, 10).Translate(new Vec3(0, 0, 5));
            watch.Restart();
            var tapped = Csg.Difference(block, ScrewThread.Tap(8, 1.25, 12, 32).Translate(new Vec3(0, 0, -1)));
            long tap = watch.ElapsedMilliseconds;
            Assert.True(tapped.IsClosed);
            double gone = 4000 - tapped.Volume(), tool = ScrewThread.Tap(8, 1.25, 10, 32).Volume();
            double away = bar.Volume() - cut.Volume(), solid = Math.PI * 16 * 8, screw = ScrewThread.Bar(8, 1.25, 8, 96).Volume();
            _out.WriteLine($"die {die} ms, took {away:0.0} mm³ of {solid - screw:0.0}; tap {tap} ms, took {gone:0.0} mm³ of {tool:0.0}");
            Assert.InRange(gone / tool, 0.995, 1.005);
            Assert.InRange(away, 0.9 * (solid - screw), 1.1 * (solid - screw));
        }

        [Fact]
        public void ThreadsCutAtAnyPlaceAndSlantLeaveAClosedPart()
        {
            // a thread runs out of a face at a grazing angle somewhere on every turn's end: the slivers there are as thin as the weld
            var r = new Random(11);
            double U(double a, double b) => a + (b - a) * r.NextDouble();
            string[] sizes = { "M2", "M2.5", "M3", "M4", "M5", "M6", "M8" };
            int cut = 0;
            for (int k = 0; k < 14; k++)
            {
                var m = PrimitiveBuilder.Box(U(40, 200), U(30, 80), U(3, 12));
                var b = m.Bounds;
                for (int i = 0; i < 2; i++)
                {
                    var at = new Vec3(U(b.Min.X + 6, -6) + i * b.Size.X / 2, U(b.Min.Y + 6, b.Max.Y - 6), b.Max.Z);
                    var frame = Affine.Translate(at) * Affine.Rotate(Vec3.UnitX, r.Next(3) == 0 ? U(-20, 20) : 0) * Affine.Rotate(Vec3.UnitZ, U(0, 360));
                    var tool = HoleWizard.Tools(new DrillSpec { Size = sizes[r.Next(7)], Type = HoleType.Threaded }, b.Size.Z * 1.3 + 3).Single().Transform(frame);
                    double before = m.Volume();
                    m = Csg.Difference(m, tool);
                    cut++;
                    Assert.True(m.IsClosed, $"plate {k}, hole {i}: not closed");
                    Assert.True(m.Volume() < before);
                }
            }

            _out.WriteLine($"{cut} threaded holes, every part closed");
        }
    }
}
