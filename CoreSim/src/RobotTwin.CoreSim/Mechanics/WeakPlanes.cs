using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [katman-dayanimi] The planes a material comes apart along: between the layers of a print or of plywood (one plane, across the way they
    /// are stacked), or along the grain of a wood (every plane the fibres lie in).
    /// </summary>
    public sealed class WeakPlanes
    {
        private const int Turns = 36;   // the planes along the fibres looked at, 5° apart: a stress's hardest is met to 0.2 %

        public WeakPlanes(bool layers, Vec3 axis, double opens, double slides, double energy)
        {
            Layers = layers;
            Axis = axis.Normalized();
            Opens = opens;
            Slides = slides;
            Energy = energy;
            _one = (Math.Abs(Axis.X) < 0.6 ? Vec3.UnitX : Vec3.UnitY).Cross(Axis).Normalized();
            _two = Axis.Cross(_one);
        }

        /// <summary>A material's planes, its layers stacked or its fibres run along <paramref name="axis"/>; null for one as strong every way.</summary>
        internal static WeakPlanes? Of(Analysis.Fem.StructuralMaterial m, Vec3 axis) =>
            m.Grain == Analysis.Fem.MaterialGrain.None ? null : new WeakPlanes(m.Grain == Analysis.Fem.MaterialGrain.Layers, axis, m.OpensShare, m.SlidesShare, m.SplitEnergy);

        private readonly Vec3 _one, _two;   // two ways across the axis, at right angles

        /// <summary>[yarim-catlak] The planes a crack has gone part of the way along, by their normals, and how much of each is left.</summary>
        internal IReadOnlyList<(Vec3 Normal, double Left)>? Cracked { get; private set; }

        internal WeakPlanes With(IReadOnlyList<(Vec3 Normal, double Left)>? opened) => new WeakPlanes(Layers, Axis, Opens, Slides, Energy) { Cracked = opened };

        /// <summary>How much of the plane across <paramref name="q"/> still holds, as a section across <paramref name="section"/> asks it: one that is the section itself has its cracks of its own.</summary>
        internal double Left(Vec3 q, Vec3 section)
        {
            double left = 1;
            if (Cracked == null || Math.Abs(q.Dot(section)) > 0.9999) return left;
            foreach (var (normal, held) in Cracked)
                if (Math.Abs(normal.Dot(q)) > 0.998) left = Math.Min(left, held);
            return left;
        }

        /// <summary>True: layers stacked along <see cref="Axis"/>; false: fibres that run along it (the body's frame).</summary>
        public bool Layers { get; }

        public Vec3 Axis { get; }

        /// <summary>What such a plane bears, pulled open and slid along, as shares of the strength along the layers or the fibres.</summary>
        public double Opens { get; }

        public double Slides { get; }

        /// <summary>What parting it takes (J/m²).</summary>
        public double Energy { get; }

        public double Least => Math.Min(1, Math.Min(Opens, Slides) * (Cracked?.Min(c => c.Left) ?? 1));

        /// <summary>The same planes, for a check against another strength of the material (what it flows at).</summary>
        internal WeakPlanes Against(double share) => new WeakPlanes(Layers, Axis, Opens / share, Slides / share, Energy) { Cracked = Cracked };

        /// <summary>The same planes in a frame whose axes these three are.</summary>
        internal WeakPlanes In(Vec3 x, Vec3 y, Vec3 z) => new WeakPlanes(Layers, new Vec3(Axis.Dot(x), Axis.Dot(y), Axis.Dot(z)), Opens, Slides, Energy);

        internal static bool Same(WeakPlanes? a, WeakPlanes? b) =>
            a == null || b == null ? a == b : a.Layers == b.Layers && a.Opens == b.Opens && a.Slides == b.Slides && Math.Abs(a.Axis.Dot(b.Axis)) > 1 - 1e-9;

        /// <summary>The plane a section's own pull opens most, by its normal: the layers', or the one the fibres lie in nearest to the section; zero where it lies across the fibres.</summary>
        internal Vec3 Opened(Vec3 normal)
        {
            if (Layers) return Axis;
            var across = normal - Axis * normal.Dot(Axis);
            return across.LengthSquared < 1e-6 ? Vec3.Zero : across.Normalized();
        }

        /// <summary>A stress (xx yy zz xy yz zx from <paramref name="o"/>) times a direction.</summary>
        private static Vec3 On(double[] s, int o, Vec3 q) =>
            new Vec3(s[o] * q.X + s[o + 3] * q.Y + s[o + 5] * q.Z, s[o + 3] * q.X + s[o + 1] * q.Y + s[o + 4] * q.Z, s[o + 5] * q.X + s[o + 4] * q.Y + s[o + 2] * q.Z);

        /// <summary>
        /// How near these planes are to giving under the stress at a point, of a material as strong as this along them: (σ/Z)² + (τ/S)² = 1 parts
        /// one, σ pulling it open and τ sliding it; pressed, it only slides. And the one nearest to it, by its normal.
        /// </summary>
        internal double At(double[] s, int o, double strength, out Vec3 across)
        {
            double open = Opens * strength, slide = Slides * strength;
            if (Layers)
            {
                across = Axis;
                var t = On(s, o, Axis);
                double pull = t.Dot(Axis), slid = (t - Axis * pull).LengthSquared;
                pull = Math.Max(0, pull) / open;
                return Math.Sqrt(pull * pull + slid / (slide * slide));
            }

            Vec3 one = On(s, o, _one), two = On(s, o, _two);
            double s11 = one.Dot(_one), s22 = two.Dot(_two), s12 = one.Dot(_two), a1 = one.Dot(Axis), a2 = two.Dot(Axis), most = -1;
            int at = 0;
            for (int k = 0; k < Turns; k++)
            {
                var (c, d) = Way[k];
                double pull = Math.Max(0, s11 * c * c + s22 * d * d + 2 * s12 * c * d) / open;
                double round = (s22 - s11) * c * d + s12 * (c * c - d * d), along = a1 * c + a2 * d;
                double v = pull * pull + (round * round + along * along) / (slide * slide);
                if (v > most) (most, at) = (v, k);
            }

            across = _one * Way[at].C + _two * Way[at].S;
            return Math.Sqrt(most);
        }

        private static readonly (double C, double S)[] Way = Ways();

        private static (double, double)[] Ways()
        {
            var ways = new (double, double)[Turns];
            for (int k = 0; k < Turns; k++) ways[k] = (Math.Cos(k * Math.PI / Turns), Math.Sin(k * Math.PI / Turns));
            return ways;
        }

        /// <summary>
        /// The factor on the stress <paramref name="grown"/>, added to <paramref name="held"/>, at which the first of these planes parts: (σ/Z)² + (τ/S)² = 1 is
        /// a quadratic in it, one while the plane is pulled open and one while it is pressed, and just one of their roots lies in its own part.
        /// </summary>
        internal double Factor(double[]? held, double[] grown, int o, double strength)
        {
            double open = Opens * strength, slide = Slides * strength, best = double.PositiveInfinity;
            for (int k = 0; k < (Layers ? 1 : Turns); k++)
            {
                var q = Layers ? Axis : _one * Way[k].C + _two * Way[k].S;
                Vec3 h = held == null ? Vec3.Zero : On(held, o, q), g = On(grown, o, q);
                double ph = h.Dot(q), pg = g.Dot(q);
                Vec3 sh = (h - q * ph) / slide, sg = (g - q * pg) / slide;
                (ph, pg) = (ph / open, pg / open);
                double c0 = sh.LengthSquared - 1, b0 = sh.Dot(sg), a0 = sg.LengthSquared, now = Math.Max(0, ph);
                if (c0 + now * now >= 0) return 0;
                double root = Root(a0 + pg * pg, b0 + ph * pg, c0 + ph * ph);
                if (!(ph + root * pg >= 0) || double.IsInfinity(root)) root = Root(a0, b0, c0);
                best = Math.Min(best, root);
            }

            return best;

            static double Root(double a, double b, double c)
            {
                double under = b * b - a * c;
                return a > 1e-24 && under >= 0 && (-b + Math.Sqrt(under)) / a is var x && x >= 0 ? x : double.PositiveInfinity;
            }
        }

        /// <summary>The planes whose wear is counted: the layers', or twelve along the fibres, 15° apart.</summary>
        internal Vec3[] Counted()
        {
            if (Layers) return new[] { Axis };
            var planes = new Vec3[12];
            for (int k = 0; k < planes.Length; k++) planes[k] = _one * Math.Cos(k * Math.PI / 12) + _two * Math.Sin(k * Math.PI / 12);
            return planes;
        }

        /// <summary>
        /// The stress on one of the planes as the whole material would feel it: what pulls it open over its share, what slides it over its own (and
        /// √3, so that von Mises' of it over the strength is <see cref="At"/>). Pressed, it stays shut.
        /// </summary>
        internal void Felt(double[] s, int o, Vec3 q, double[] into, int at)
        {
            var t = On(s, o, q);
            double pull = t.Dot(q);
            var slid = (t - q * pull) * (1 / (Math.Sqrt(3) * Slides));
            pull = Math.Max(0, pull) / Opens;
            into[at] = pull * q.X * q.X + 2 * slid.X * q.X;
            into[at + 1] = pull * q.Y * q.Y + 2 * slid.Y * q.Y;
            into[at + 2] = pull * q.Z * q.Z + 2 * slid.Z * q.Z;
            into[at + 3] = pull * q.X * q.Y + slid.X * q.Y + slid.Y * q.X;
            into[at + 4] = pull * q.Y * q.Z + slid.Y * q.Z + slid.Z * q.Y;
            into[at + 5] = pull * q.Z * q.X + slid.Z * q.X + slid.X * q.Z;
        }
    }
}
