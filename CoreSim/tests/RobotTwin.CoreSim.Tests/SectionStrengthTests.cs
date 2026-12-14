using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [canli-kirilma] A rigid solid's sections against the closed forms: a bar's, a tube's and an L's area, moments, plastic modulus and
    /// twist, the mass beyond a cut; and what a section carries: a cantilever's moment, a hanging bar's weight, a spun bar's pull.
    /// </summary>
    public class SectionStrengthTests
    {
        private readonly ITestOutputHelper _out;

        public SectionStrengthTests(ITestOutputHelper output) => _out = output;

        /// <summary>A prism along X from −l/2 to l/2 over an outline (counter-clockwise) in Y, Z, holes given clockwise.</summary>
        private static MeshModel Prism(double l, params (double Y, double Z)[][] loops)
        {
            var m = new MeshModel();
            void Quad(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
            {
                int k = m.Vertices.Count;
                m.Vertices.AddRange(new[] { a, b, c, d });
                m.Indices.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
            }

            foreach (var loop in loops)
                for (int i = 0; i < loop.Length; i++)
                {
                    var p = loop[i];
                    var q = loop[(i + 1) % loop.Length];
                    Quad(new Vec3(-l / 2, p.Y, p.Z), new Vec3(-l / 2, q.Y, q.Z), new Vec3(l / 2, q.Y, q.Z), new Vec3(l / 2, p.Y, p.Z));
                    // the end faces as fans from the axis: the parts outside the outline cancel
                    foreach (int end in new[] { -1, 1 })
                    {
                        int k = m.Vertices.Count;
                        var o = new Vec3(end * l / 2, 0, 0);
                        var a = new Vec3(end * l / 2, p.Y, p.Z);
                        var b = new Vec3(end * l / 2, q.Y, q.Z);
                        m.Vertices.AddRange(end > 0 ? new[] { o, a, b } : new[] { o, b, a });
                        m.Indices.AddRange(new[] { k, k + 1, k + 2 });
                    }
                }

            return m;
        }

        private static (double, double)[] Box(double b, double h) => new[] { (-b / 2, -h / 2), (b / 2, -h / 2), (b / 2, h / 2), (-b / 2, h / 2) };

        private static (double, double)[] Round(double r, bool hole = false) =>
            Enumerable.Range(0, 96).Select(i => 2 * Math.PI * (hole ? -i : i) / 96).Select(a => (r * Math.Cos(a), r * Math.Sin(a))).ToArray();

        private static SolidSection Middle(MeshModel mesh, double mass)
        {
            var s = SolidSections.Of(mesh, Quat.Identity, mass)!;
            return s.Sections.Where(x => Math.Abs(x.Normal.X) > 0.99).OrderBy(x => Math.Abs(x.Centre.X)).First();
        }

        [Fact]
        public void ABarsATubesAndAnLsSectionsAreTheHandbooks()
        {
            const double b = 0.02, h = 0.03, l = 0.3, r = 0.012, hole = 0.008;
            var bar = Middle(Prism(l, Box(b, h)), 2);
            Assert.Equal(b * h, bar.Area, 12);
            Assert.Equal(b * h * (b * b + h * h) / 12, bar.Iuu + bar.Ivv, 14);
            Assert.Equal(Math.Min(b * h * h, h * b * b) / 4, Math.Min(bar.Zu, bar.Zv), 12);
            Assert.Equal(Math.Max(b * h * h, h * b * b) / 4, Math.Max(bar.Zu, bar.Zv), 12);
            double share = (l / 2 - bar.Centre.X) / l;
            Assert.Equal(2 * share, bar.Mass, 9);
            Assert.Equal((l / 2 + bar.Centre.X) / 2, bar.MassCentre.X, 9);
            Assert.Equal(2 * share * (h * h + b * b) / 12, bar.Inertia.M00, 9);
            Assert.Equal(2 * share * (l * l * share * share + h * h) / 12, bar.Inertia.M11, 9);

            var tube = Middle(Prism(l, Round(r), Round(hole, true)), 1);
            Assert.InRange(tube.Area / (Math.PI * (r * r - hole * hole)), 0.998, 1.002);
            Assert.InRange(tube.Iuu / (Math.PI * (Math.Pow(r, 4) - Math.Pow(hole, 4)) / 4), 0.996, 1.004);
            Assert.InRange(tube.Zu / (4.0 / 3 * (r * r * r - hole * hole * hole)), 0.996, 1.004);

            // an L of two legs 40 × 5 mm: its centroid and its skew second moment
            var ell = Middle(Prism(l, new[] { (0.0, 0.0), (0.04, 0.0), (0.04, 0.005), (0.005, 0.005), (0.005, 0.04), (0.0, 0.04) }), 1);
            double a1 = 0.04 * 0.005, a2 = 0.035 * 0.005, cy = (a1 * 0.02 + a2 * 0.0025) / (a1 + a2), cz = (a1 * 0.0025 + a2 * 0.0225) / (a1 + a2);
            Assert.Equal(a1 + a2, ell.Area, 12);
            Assert.Equal(cy, ell.Centre.Y, 9);
            Assert.Equal(cz, ell.Centre.Z, 9);
            double skew = a1 * (0.02 - cy) * (0.0025 - cz) + a2 * (0.0025 - cy) * (0.0225 - cz);
            Assert.Equal(Math.Abs(skew), Math.Abs(ell.Iuv), 13);
        }

        /// <summary>A bar held at one end and loaded at the other parts at b·h²·σ/(6L) if it is brittle, at b·h²·σ/(4L) if it flows.</summary>
        [Theory]
        [InlineData(0.01, 6)]
        [InlineData(0.2, 4)]
        public void ACantileverPartsAtItsRootByTheHandbook(double elongation, double divisor)
        {
            const double b = 0.01, h = 0.006, l = 0.2, strength = 60e6;
            var sections = SolidSections.Of(Prism(l, Box(b, h)), Quat.Identity, 0.05)!;
            var m = new PartingStrength(strength, elongation, 3e9, 2e6);
            double load = b * h * h * strength / (divisor * l);
            // held at −l/2: the support's force and moment, the body at rest
            var loads = new List<(Vec3, Vec3, Vec3)>
            {
                (new Vec3(l / 2, 0, 0), new Vec3(0, 0, -load), Vec3.Zero), (new Vec3(-l / 2, 0, 0), new Vec3(0, 0, load), new Vec3(0, -load * l, 0))
            };
            var worst = sections.Worst(loads, Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero, m)!.Value;
            double arm = l / 2 - worst.Section.Centre.X;
            _out.WriteLine($"{(m.Brittle ? "brittle" : "ductile")}: {load:F2} N uses {worst.Load.Used:P1} of the section {arm * 1000:F0} mm from the load; the moment there {worst.Load.Moment.Length:F4} N·m");
            Assert.Equal(load * arm, worst.Load.Moment.Length, 9);
            Assert.InRange(arm / l, 0.95, 0.97);   // its section nearest the root
            Assert.InRange(worst.Load.Used / (arm / l), 0.99, 1.02);   // (the shear is the rest)
        }

        /// <summary>No load but its own mass: a bar hung by its end carries what is below, a bar spun about its middle what is outside.</summary>
        [Fact]
        public void ABarsOwnMassGoesThroughItsSections()
        {
            const double b = 0.01, h = 0.01, l = 0.4, mass = 0.3, g = 9.80665, spin = 80;
            var sections = SolidSections.Of(Prism(l, Box(b, h)), Quat.Identity, mass)!.Sections.Where(s => s.Normal.X > 0.99).ToList();
            foreach (var s in sections)
            {
                double beyond = (l / 2 - s.Centre.X) / l;
                // hung by its −x end, gravity along +x: the support pulls it back, nothing moves
                var (hung, _) = SolidSections.Through(s, new List<(Vec3, Vec3, Vec3)> { (new Vec3(-l / 2, 0, 0), new Vec3(-mass * g, 0, 0), Vec3.Zero) }, Vec3.Zero, Vec3.Zero, Vec3.Zero, new Vec3(g, 0, 0));
                Assert.Equal(mass * g * beyond, hung.X, 9);
                // falling free it carries nothing
                var (falling, _) = SolidSections.Through(s, new List<(Vec3, Vec3, Vec3)>(), new Vec3(g, 0, 0), Vec3.Zero, Vec3.Zero, new Vec3(g, 0, 0));
                Assert.Equal(0, falling.Length, 12);
                var (spun, _) = SolidSections.Through(s, new List<(Vec3, Vec3, Vec3)>(), Vec3.Zero, new Vec3(0, 0, spin), Vec3.Zero, Vec3.Zero);
                double x = s.Centre.X;
                Assert.Equal(mass / l * spin * spin * (l * l / 4 - x * x) / 2, spun.X, 7);
            }
        }
    }
}
