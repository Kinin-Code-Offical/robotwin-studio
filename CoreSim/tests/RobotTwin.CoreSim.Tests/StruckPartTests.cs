using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirilma-salinim] A struck part's sections carry what it has had the time to bend to: against beam theory's own modes, and, where
    /// the blow is slow, against the balance of a rigid body.
    /// </summary>
    public class StruckPartTests
    {
        private readonly ITestOutputHelper _out;

        public StruckPartTests(ITestOutputHelper output) => _out = output;

        private static MeshModel Box(Vec3 size, Vec3 at = default)
        {
            var m = new MeshModel();
            for (int k = 0; k < 8; k++) m.Vertices.Add(at + new Vec3((k & 1) == 0 ? -size.X / 2 : size.X / 2, (k & 2) == 0 ? -size.Y / 2 : size.Y / 2, (k & 4) == 0 ? -size.Z / 2 : size.Z / 2));
            foreach (var f in new[] { new[] { 0, 2, 3, 1 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 6, 7, 3 }, new[] { 0, 4, 6, 2 }, new[] { 1, 3, 7, 5 } })
                m.Indices.AddRange(new[] { f[0], f[1], f[2], f[0], f[2], f[3] });
            return m;
        }

        private static readonly PartingStrength Unbreakable = new PartingStrength(1e30, 0, 1, double.NaN);

        private static StruckPart Of(SectionChain chain, StructuralMaterial m, params StruckPart.Other[] others) => new StruckPart(chain, m.E, m.Nu, Unbreakable, others.ToList());

        /// <summary>A part along x in as many slices as a blow of that length needs.</summary>
        private static SectionChain Cut(MeshModel mesh, double mass, StructuralMaterial m, double lasts, params Vec3[] at)
        {
            int count = SectionChain.Of(mesh, Vec3.UnitX, mass, m.Density, SectionChain.Fewest)!.For(lasts, m.E, m.Density);
            return SectionChain.Of(mesh, Vec3.UnitX, mass, m.Density, count, at)!;
        }

        /// <summary>
        /// [kacik-bag] An end held against moving and turning is held the same wherever on it the joint stands, and in whichever order its six ties come. A joint beside
        /// the middle (that of a piece broken off lengthwise) made them pull ten times harder at every other step, with no end to it.
        /// </summary>
        [Fact]
        public void WhereOnAnEndItsJointStandsChangesNothing()
        {
            var m = StructuralMaterial.For("MDF");
            var size = new Vec3(0.032, 0.0063, 0.0059);
            var mesh = Box(size);
            double mass = m.Density * size.X * size.Y * size.Z, spring = 3.3e5, shortest = 4e-4;
            var chain = Cut(mesh, mass, m, shortest, new Vec3(-size.X / 2, 0, 0), new Vec3(size.X / 2 - 0.004, 0, 0));
            (double Peak, double Force, double Moment) Struck(Vec3 joint, bool backwards)
            {
                var part = Of(chain, m, new StruckPart.Other(0.001, new Vec3(size.X / 2 - 0.004, 0.001, 0.006), Mat3.Identity * 1e-8));
                var ways = new[] { Vec3.UnitZ, Vec3.UnitY, Vec3.UnitX };
                for (int i = 0; i < 3; i++) part.Tie(StruckPart.Part, StruckPart.Ground, joint, ways[backwards ? 2 - i : i]);
                for (int i = 0; i < 3; i++) part.Hold(StruckPart.Part, StruckPart.Ground, joint, ways[backwards ? 2 - i : i]);
                part.Touch(StruckPart.Part, 0, new Vec3(size.X / 2 - 0.004, 0.001, size.Z / 2), -Vec3.UnitZ, -Vec3.UnitZ, spring, 0, 0.31);
                var o = part.Run(shortest, toTheEnd: true)!.Value;
                return (o.Peak, o.Load.Force.Length, o.Load.Moment.Length);
            }

            var (peak, force, moment) = Struck(new Vec3(-size.X / 2, 0, 0), false);
            _out.WriteLine($"in the middle: {peak:0.000} N, through the section {force:0.000} N and {moment * 1000:0.000} N·mm");
            Assert.InRange(peak, 0.1, 100);
            foreach (var joint in new[] { new Vec3(-size.X / 2, 0, size.Z / 2), new Vec3(-size.X / 2, size.Y / 2, -size.Z / 2), new Vec3(-size.X / 2, 0.02, 0.03) })
                foreach (bool backwards in new[] { false, true })
                {
                    var (p, f, t) = Struck(joint, backwards);
                    _out.WriteLine($"at ({joint.Y * 1000:0.0}, {joint.Z * 1000:0.0}) mm{(backwards ? ", backwards" : "")}: {p:0.000} N, {f:0.000} N, {t * 1000:0.000} N·mm");
                    Assert.Equal(1, p / peak, 3);
                    Assert.Equal(1, f / force, 3);
                    Assert.Equal(1, t / moment, 3);
                }
        }

        /// <summary>ẍ + w²x = g(t), stepped finely: shares nothing with the code under test.</summary>
        private static double Swung(double w, double t, Func<double, double> g)
        {
            int n = 20 + (int)(t * w * 60);
            double x = 0, v = 0, h = t / n;
            for (int i = 0; i < n; i++)
            {
                double a = g((i + 0.5) * h);
                v += (a - w * w * x) * h / 2;
                x += v * h;
                v += (a - w * w * x) * h / 2;
            }

            return x;
        }

        /// <summary>A free bar that comes down flat with its middle on an edge: its modes on the contact's spring, stepped by themselves, for a soft and a hard one.</summary>
        [Theory]
        [InlineData(2e5)]
        [InlineData(2e6)]
        [InlineData(2e7)]
        public void ABarLandingOnAnEdgeBendsAsBeamTheorySays(double spring)
        {
            const double L = 0.3, b = 0.02, t = 0.006, V = 2;
            var steel = StructuralMaterial.For("ÇELİK");
            double ei = steel.E * b * t * t * t / 12, line = steel.Density * b * t, mass = line * L, lasts = Math.PI * Math.Sqrt(mass / spring);

            var z = Enumerable.Range(0, 40).Select(i => i == 0 ? 4.730040745 : (4 * i + 3) * Math.PI / 2).ToArray();
            var w = z.Select(x => x * x / (L * L) * Math.Sqrt(ei / line)).ToArray();
            // φ at the middle and φ″ there, scaled to ∫ρA·φ² = 1 (for the long ones the hyperbolic ones cancel: cosh − σ·sinh → e^−z/2)
            double S(double x) => x > 30 ? 1 : (Math.Cosh(x) - Math.Cos(x)) / (Math.Sinh(x) - Math.Sin(x));
            double Hyp(double x) => x > 30 ? Math.Exp(-x / 2) : Math.Cosh(x / 2) - S(x) * Math.Sinh(x / 2);
            var at = z.Select(x => (Hyp(x) + Math.Cos(x / 2) - S(x) * Math.Sin(x / 2)) / Math.Sqrt(mass)).ToArray();
            var bent = z.Select(x => (Hyp(x) - Math.Cos(x / 2) + S(x) * Math.Sin(x / 2)) / Math.Sqrt(mass) * x * x / (L * L)).ToArray();
            double y = 0, v = V, most = 0, push = 0, h = 2 * Math.PI / w[^1] / 60, until = lasts + 2 * Math.PI / w[0];
            var q = new double[z.Length];
            var qd = new double[z.Length];
            for (double now = 0; now < until; now += h)
            {
                double deep = y;
                for (int i = 0; i < z.Length; i++) deep -= at[i] * q[i];
                double f = spring * Math.Max(0, deep), m = 0;
                push = Math.Max(push, f);
                v -= f / mass * h;
                y += v * h;
                for (int i = 0; i < z.Length; i++)
                {
                    qd[i] += (at[i] * f - w[i] * w[i] * q[i]) * h;
                    q[i] += qd[i] * h;
                    m += ei * bent[i] * q[i];
                }

                most = Math.Max(most, Math.Abs(m));
            }

            double theory = most * 6 / (b * t * t);
            var chain = Cut(Box(new Vec3(L, b, t)), mass, steel, lasts, new Vec3(0, 0, -t / 2));
            var part = Of(chain, steel);
            part.Touch(StruckPart.Part, StruckPart.Ground, new Vec3(0, 0, -t / 2), Vec3.UnitZ, Vec3.UnitZ, spring, 0, V);
            var got = part.Run(lasts, toTheEnd: true)!.Value;
            _out.WriteLine($"k {spring:0e0}: {got.Load.Tension / 1e6:0.0} MPa of {theory / 1e6:0.0}, pushed {got.Peak:0} N of {push:0} (rigid {V * Math.Sqrt(spring * mass):0}); {chain.Sections.Length} sections, {got.Steps} steps, at {got.When * 1e6:0} µs, {got.At.Centre.X * 1000:0.0} mm");
            Assert.InRange(got.Load.Tension / theory, 0.95, 1.05);
            if (spring < 1e7) Assert.InRange(got.Peak / push, 0.97, 1.03);   // (a hard one's first push is over in a tenth of the rigid one's time)
        }

        /// <summary>
        /// A glass strip lying on two edges, a ball on its middle: it bends down on them and may come off them. Against its symmetric free modes
        /// with its own rise and fall, the ball and the two edges each a spring that only pushes, stepped by themselves.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(10)]
        public void AStripOnTwoEdgesBendsUnderABall(double times)
        {
            const double L = 0.24, b = 0.04, t = 0.004, V = 1.654, half = 0.095;
            double ball = 0.0327 * times;
            var glass = StructuralMaterial.For("CAM");
            double ei = glass.E * b * t * t * t / 12, line = glass.Density * b * t, mass = line * L, both = ball * mass / (ball + mass), lasts = 75e-6 * Math.Sqrt(times), spring = both * Math.Pow(Math.PI / lasts, 2), under = 4e6;

            var z = Enumerable.Range(0, 40).Select(i => i == 0 ? 4.730040745 : (4 * i + 3) * Math.PI / 2).ToArray();
            var w = z.Select(x => x * x / (L * L) * Math.Sqrt(ei / line)).ToArray();
            // a symmetric free mode s from the middle (u = s/L): cos(z·u)/cos(z/2) + cosh(z·u)/cosh(z/2), ∫² = L/2·… by its sum
            double Shape(double x, double u) => Math.Cos(x * u) / Math.Cos(x / 2) + Math.Cosh(x * u) / Math.Cosh(x / 2);
            double Bend(double x, double u) => x * x / (L * L) * (-Math.Cos(x * u) / Math.Cos(x / 2) + Math.Cosh(x * u) / Math.Cosh(x / 2));
            var size = z.Select(x => { double sum = 0; for (int i = 0; i < 4000; i++) { double f = Shape(x, (i + 0.5) / 8000); sum += f * f / 4000; } return Math.Sqrt(sum * mass); }).ToArray();
            double[] mid = z.Select((x, i) => Shape(x, 0) / size[i]).ToArray(), side = z.Select((x, i) => Shape(x, half / L) / size[i]).ToArray(), bent = z.Select((x, i) => Bend(x, 0) / size[i]).ToArray();
            double h = 2 * Math.PI / w[^1] / 40, fall = 0, falls = V, strip = 0, strips = 0, most = 0, when = 0, push = 0;
            var q = new double[z.Length];
            var qd = new double[z.Length];
            for (double now = 0; now < 12e-3; now += h)
            {
                double middle = strip, edge = strip;
                for (int i = 0; i < z.Length; i++) (middle, edge) = (middle + mid[i] * q[i], edge + side[i] * q[i]);
                double f = spring * Math.Max(0, fall - middle), g = 2 * under * Math.Max(0, edge), m = 0;   // (two edges, each as far from the middle)
                push = Math.Max(push, f);
                falls -= f / ball * h;
                fall += falls * h;
                strips += (f - g) / mass * h;
                strip += strips * h;
                for (int i = 0; i < z.Length; i++)
                {
                    qd[i] += (mid[i] * f - side[i] * g - w[i] * w[i] * q[i]) * h;
                    q[i] += qd[i] * h;
                    m += ei * bent[i] * q[i];
                }

                if (Math.Abs(m) > most) (most, when) = (Math.Abs(m), now);
            }

            double theory = most * 6 / (b * t * t);
            var chain = Cut(Box(new Vec3(L, b, t)), mass, glass, lasts, new Vec3(0, 0, t / 2));
            var part = Of(chain, glass, new StruckPart.Other(ball, new Vec3(0, 0, t / 2 + 0.01), Mat3.Identity * (0.4 * ball * 1e-4)));
            part.Touch(StruckPart.Part, 0, new Vec3(0, 0, t / 2), -Vec3.UnitZ, -Vec3.UnitZ, spring, 0, V);
            foreach (double x in new[] { -half, half }) part.Touch(StruckPart.Part, StruckPart.Ground, new Vec3(x, 0, -t / 2), Vec3.UnitZ, Vec3.UnitZ, under, 0);
            var got = part.Run(lasts, toTheEnd: true)!.Value;
            _out.WriteLine($"{ball * 1000:0} g: {got.Load.Tension / 1e6:0.0} MPa at {got.When * 1e6:0} µs of {theory / 1e6:0.0} at {when * 1e6:0}; pushed {got.Peak:0} N of {push:0}; {chain.Sections.Length} sections, {got.Steps} steps, at {got.At.Centre.X * 1000:0.0} mm");
            if (times == 1) ValidationRecord.Row("fracture.strip-ball", theory / 1e6, got.Load.Tension / 1e6, "MPa", 1);
            Assert.InRange(got.Load.Tension / theory, 0.92, 1.05);
        }

        /// <summary>
        /// A bar fixed in a heavy block that lands: the block's stop reaches the bar through its root alone. The root's moment against the
        /// cantilever's modes under the block's own deceleration.
        /// </summary>
        [Theory]
        [InlineData(0.2)]
        [InlineData(1.0)]
        [InlineData(4.0)]
        public void ABarOnABlockThatLandsBendsAtItsRoot(double swings)
        {
            const double L = 0.2, b = 0.01, V = 1, heavy = 500;
            var steel = StructuralMaterial.For("ÇELİK");
            double ei = steel.E * b * b * b * b / 12, line = steel.Density * b * b, mass = line * L;
            var z = new[] { 1.875104069, 4.694091133, 7.854757438, 10.99554073, 14.13716839, 17.27875953, 20.42035225 };
            var w = z.Select(x => x * x / (L * L) * Math.Sqrt(ei / line)).ToArray();
            double lasts = swings * 2 * Math.PI / w[0], own = Math.PI / lasts, spring = heavy * own * own;

            // φ = cosh − cos − σ(sinh − sin): φ″ = β²(cosh + cos − σ(sinh + sin)), ∫φ²dx = L, ∫φdx = 2σ/β; at its first section, a twenty-fifth of it from the root
            double near = 0.04 * L;
            double Root(double t)
            {
                double m = 0;
                for (int i = 0; i < z.Length; i++)
                {
                    double s = (Math.Cosh(z[i]) + Math.Cos(z[i])) / (Math.Sinh(z[i]) + Math.Sin(z[i])), beta = z[i] / L, at = beta * near;
                    double bent = Math.Cosh(at) + Math.Cos(at) - s * (Math.Sinh(at) + Math.Sin(at));
                    m += ei * bent * beta * beta * (2 * s / beta / L) * Swung(w[i], t, u => u < lasts ? V * own * Math.Sin(own * u) : 0);
                }

                return m;
            }

            double most = 0, until = lasts + Math.PI / w[0] * 1.1;
            for (int k = 1; k <= 400; k++) most = Math.Max(most, Math.Abs(Root(until * k / 400)));
            double theory = most * 6 / (b * b * b);

            var chain = Cut(Box(new Vec3(L, b, b)), mass, steel, lasts);
            var root = new Vec3(-L / 2, 0, 0);
            var part = Of(chain, steel, new StruckPart.Other(heavy, root, Mat3.Identity * 1e6));
            foreach (var n in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
            {
                part.Tie(StruckPart.Part, 0, root, n);
                part.Hold(StruckPart.Part, 0, root, n);
            }

            part.Touch(0, StruckPart.Ground, root, Vec3.UnitZ, Vec3.UnitZ, spring, 0, V);
            var got = part.Run(lasts, toTheEnd: true)!.Value;
            _out.WriteLine($"{swings} swings: {got.Load.Tension / 1e6:0.0} MPa at {(got.At.Centre.X - root.X) * 1000:0.0} mm, by theory {theory / 1e6:0.0}; {chain.Sections.Length} sections, {got.Steps} steps");
            Assert.InRange(got.At.Centre.X - root.X, 0, 1.01 * near);
            Assert.InRange(got.Load.Tension / theory, 0.95, 1.05);
        }

        /// <summary>A crooked part pushed slowly: every section carries what a rigid body's balance gives it.</summary>
        [Fact]
        public void ASlowPushIsTheRigidBodysBalance()
        {
            // an arm with a heavy end, pushed askew beside its middle
            var mesh = new MeshModel();
            foreach (var box in new[] { Box(new Vec3(0.2, 0.01, 0.012)), Box(new Vec3(0.04, 0.05, 0.03), new Vec3(0.12, 0.02, 0)) })
            {
                int from = mesh.Vertices.Count;
                mesh.Vertices.AddRange(box.Vertices);
                mesh.Indices.AddRange(box.Indices.Select(i => i + from));
            }

            var m = StructuralMaterial.For("PLA");
            var mp = MassProperties.FromMesh(mesh, m.Density);
            for (int i = 0; i < mesh.Vertices.Count; i++) mesh.Vertices[i] -= mp.CenterOfMass;
            var chain = SectionChain.Of(mesh, Vec3.UnitX, mp.Mass, m.Density, 16)!;
            Assert.Equal(mp.Mass, chain.SliceMass.Sum(), 12);
            var part = Of(chain, m);
            Vec3 point = new Vec3(-0.03, 0.004, 0.006) - new Vec3(mp.CenterOfMass.X, 0, 0), way = new Vec3(0.3, 0.2, -1).Normalized();
            const double lasts = 0.5, V = 0.01;
            double give = 1 / mp.Mass + point.Cross(way).Dot(mp.Inertia.Inverse() * point.Cross(way)), spring = Math.PI * Math.PI / (lasts * lasts) / give;
            part.Touch(StruckPart.Part, StruckPart.Ground, point, way, way, spring, 0, V);
            var got = part.Run(lasts, toTheEnd: true)!.Value;

            var force = way * got.Peak;
            var loads = new List<(Vec3, Vec3, Vec3)> { (point, force, Vec3.Zero) };
            var spinning = mp.Inertia.Inverse() * point.Cross(force);
            (double Used, SolidSection At) most = (0, chain.Sections[0]);
            foreach (var s in chain.Sections.Where((_, i) => chain.Parts[i]))
            {
                var (f, mo) = SolidSections.Through(s, loads, force / mp.Mass, Vec3.Zero, spinning, Vec3.Zero);
                var load = s.Of(f, mo, Unbreakable);
                if (load.Tension > most.Used) most = (load.Tension, s);
            }

            _out.WriteLine($"{got.Load.Tension / 1e3:0.000} kPa at {got.At.Centre.X * 1000:0.0} mm, rigid {most.Used / 1e3:0.000} at {most.At.Centre.X * 1000:0.0}; pushed {got.Peak:0.0000} N of {V * Math.Sqrt(spring / give):0.0000}; {got.Steps} steps");
            Assert.Same(most.At, got.At);
            Assert.InRange(got.Load.Tension / most.Used, 0.98, 1.02);
            Assert.InRange(got.Peak / (V * Math.Sqrt(spring / give)), 0.98, 1.01);
        }
    }
}
