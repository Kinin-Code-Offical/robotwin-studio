using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[kirik-yuzey] How a material's break looks: what its crack leaves behind.</summary>
    public enum BreakKind
    {
        /// <summary>Glass, acrylic: a mirror round where it began, then hackle that runs away from it, and a curl where bending pressed it.</summary>
        Glassy,

        /// <summary>A hard plastic, cast metal, fibre board: grains.</summary>
        Grainy,

        /// <summary>Wood, pultruded carbon, plywood, a laminate: fibres that part each at a place of its own.</summary>
        Fibrous,

        /// <summary>A metal that flows: dimples in the middle and a lip at 45° along its edge, right through where it is thin.</summary>
        Ductile,

        /// <summary>A tough plastic, rubber: torn.</summary>
        Torn
    }

    /// <summary>
    /// [kirik-yuzey] Where a crack goes through a section and what it leaves. It begins where the tension is the largest and runs across the largest
    /// principal tension: square to a bar that is pulled or bent, at 45° in a brittle one that is twisted. How rough it is, and of what shape, is
    /// the material's; how large its mirror is, the stress it broke at (σ·√r = A, A 2.7 times its toughness: glass 2 MPa·√m).
    /// </summary>
    internal sealed class CrackSurface
    {
        private readonly double _thick, _wide, _mirror, _deep, _along, _scale;
        private readonly (double U, double V) _from, _into, _thin;
        private readonly int _seed;
        private readonly bool _presses;
        private readonly double _wave;

        /// <summary>The ridges round a crack's origin.</summary>
        private const int Ridges = 56;

        public BreakKind Kind { get; }

        /// <summary>A point of its plane, the plane's normal and one direction in it (the body's frame), and the farthest it goes off it (m).</summary>
        public Vec3 Point { get; }

        public Vec3 Normal { get; }
        public Vec3 U { get; }
        public double Most { get; }

        /// <summary>Whether its shape hangs on how far the edge is (a metal's lips).</summary>
        public bool Edged => Kind == BreakKind.Ductile && !Slant;

        /// <summary>How long its triangles are for a surface of so many (m): splinters take more of them.</summary>
        public double Fine(double area, int shares) => Math.Sqrt(area / (Kind == BreakKind.Fibrous ? 2.5 * shares : shares));

        private CrackSurface(BreakKind kind, Vec3 point, Vec3 normal, Vec3 u, double thick, double wide, double mirror, (double, double) from, (double, double) into, (double, double) thin, double deep, bool presses, double along, double room, int seed, double wave = 0)
        {
            _wave = wave;
            (Kind, Point, Normal, U, _thick, _wide, _mirror, _from, _into, _thin, _deep, _presses, _along, _seed) = (kind, point, normal, u, thick, wide, mirror, from, into, thin, deep, presses, along, seed);
            double most = kind switch
            {
                BreakKind.Glassy => (0.07 + (presses ? 0.3 : 0)) * thick + wave,
                BreakKind.Grainy => 0.16 * thick,
                BreakKind.Fibrous => 0.06 * thick + Splinters,
                BreakKind.Ductile => (Slant ? 0.5 : Lip / thick) * thick + 0.06 * thick,
                _ => 0.2 * thick,
            };
            _scale = most > room && most > 0 ? Math.Max(0, room) / most : 1;
            Most = most * _scale;
        }

        /// <summary>What a material's break looks like, by its name (a project's own by what it is based on), else by how far it stretches.</summary>
        public static BreakKind KindOf(string? material)
        {
            switch (StructuralMaterial.KeyOf(material))
            {
                case "CAM" or "AKRİLİK" or "SERAMİK": return BreakKind.Glassy;
                case "AHŞAP" or "BALSA" or "KARBON" or "KONTRPLAK" or "FR4" or "KARTON": return BreakKind.Fibrous;
                case "MDF" or "ÇİNKO" or "PLA" or "BETON" or "KÖPÜK": return BreakKind.Grainy;
                case "ABS" or "PETG" or "PET" or "POM" or "PP" or "KAUÇUK" or "NAYLON" or "PTFE": return BreakKind.Torn;
            }

            var m = StructuralMaterial.For(material);
            return m.Elongation < 0.02 ? BreakKind.Glassy : m.Elongation < 0.08 ? BreakKind.Grainy : m.E > 10e9 ? BreakKind.Ductile : BreakKind.Torn;
        }

        /// <summary>
        /// The crack of a section under a load. <paramref name="grain"/>: the way its fibres run; <paramref name="room"/>: how far off the plane it may go (m);
        /// <paramref name="seed"/>: the same one breaks alike. <paramref name="tilts"/> false: straight across, whatever the load (a board's copper is cut so).
        /// </summary>
        public static CrackSurface Of(string material, SolidSection at, in SolidSection.Load load, Vec3 grain, double room, int seed, bool tilts = true)
        {
            var m = StructuralMaterial.For(material);
            var kind = KindOf(material);

            // the tension over the section, n + a·v − b·u, and where its outline has the most of it
            double pull = load.Force.Dot(at.Normal) / at.Area, mu = load.Moment.Dot(at.U), mv = load.Moment.Dot(at.V), det = at.Iuu * at.Ivv - at.Iuv * at.Iuv;
            double a = det > 0 ? (mu * at.Ivv + mv * at.Iuv) / det : 0, b = det > 0 ? (mv * at.Iuu + mu * at.Iuv) / det : 0;
            double Pull((double U, double V) p) => pull + a * p.V - b * p.U;
            double steep = Math.Sqrt(a * a + b * b);
            (double U, double V) from = (0, 0), into = steep > 0 ? (b / steep, -a / steep) : (0, 1);
            double deep = 0, least = pull, most = pull;
            if (at.Outline.Length > 0)
            {
                // (the middle of the edge that is pulled alike all along, not one of its corners)
                most = at.Outline.Max(Pull);
                least = at.Outline.Min(Pull);
                double near = most - 0.02 * Math.Max(1, most - least);
                var edge = at.Outline.Where(p => Pull(p) >= near).ToList();
                from = (edge.Average(p => p.U), edge.Average(p => p.V));
                deep = at.Outline.Max(p => (p.U - from.U) * into.U + (p.V - from.V) * into.V);
            }

            // a brittle one parts across the largest principal tension there; one that flows, along the section
            var normal = at.Normal;
            bool tilted = false;
            double twist = load.Moment.Dot(at.Normal);
            var across = load.Force - at.Normal * load.Force.Dot(at.Normal);
            if (tilts && (kind == BreakKind.Glassy || kind == BreakKind.Grainy) && m.Elongation < 0.08)
            {
                var arm = at.U * from.U + at.V * from.V;
                // (only twisted, it begins in the middle of a wide side: the shear is the largest there)
                if (Math.Abs(twist) > 0 && arm.Length < 1e-3 * Math.Sqrt(at.Area)) arm = Spread(at, true) < Spread(at, false) ? at.U * Spread(at, true) : at.V * Spread(at, false);
                var round = arm.Length > 0 ? at.Normal.Cross(arm).Normalized() * (at.TwistModulus > 0 ? twist / at.TwistModulus : 0) : Vec3.Zero;
                // (a shear force has none at the edge the bending pulls the most; where nothing bends it, all of it)
                var shear = round + across * ((steep > 0 ? 0 : 1.5) / at.Area);
                double tau = shear.Length, sigma = Math.Max(0, most);
                double turn = 0.5 * Math.Atan2(2 * tau, sigma);
                if (turn > 0.09)   // (under five degrees it is lost in the surface's own waves, and a box goes on as boxes)
                {
                    tilted = true;
                    normal = (at.Normal * Math.Cos(turn) + shear * (Math.Sin(turn) / tau)).Normalized();
                    if (Math.Abs(twist) > 0 && from == (0, 0)) from = (arm.Dot(at.U), arm.Dot(at.V));
                }
            }

            var point = tilted ? at.Centre + at.U * from.U + at.V * from.V : at.Centre;
            double tough = m.FractureToughness > 0 ? m.FractureToughness : Math.Sqrt(100 * m.E);
            double stress = Math.Max(load.Tension, 0.2 * m.Ultimate), mirror = Math.Pow(2.7 * tough / stress, 2);
            // (a hollow one, or a profile, is as thick as its wall)
            double thick = 2 * Math.Min(Spread(at, true), Spread(at, false)), wall = at.Around > 0 ? 2 * at.Area / at.Around : thick;
            if (wall < 0.45 * thick) thick = wall;
            double wide = 2 * Math.Max(Spread(at, true), Spread(at, false));
            var u = (at.U - normal * at.U.Dot(normal)).Normalized();
            var v = normal.Cross(u);
            // (the origin and the way in, on the crack's own plane)
            Vec3 start = at.Centre + at.U * from.U + at.V * from.V - point, inward = at.U * into.U + at.V * into.V, thin = Spread(at, true) < Spread(at, false) ? at.U : at.V;
            return new CrackSurface(kind, point, normal, u, thick, wide, mirror, (start.Dot(u), start.Dot(v)), (inward.Dot(u), inward.Dot(v)), (thin.Dot(u), thin.Dot(v)), deep, least < -0.3 * most, Math.Abs(normal.Dot(grain)), room, seed);
        }

        /// <summary>
        /// [kirik-yuzey] One of the cracks that run out from where a plate was struck: through its whole thickness, along <paramref name="out1"/> from
        /// <paramref name="point"/>; <paramref name="turns"/> the plate's normal. It began on the face away from the blow.
        /// </summary>
        public static CrackSurface Radial(string material, Vec3 point, Vec3 out1, Vec3 turns, double thick, double length, double stress, int seed)
        {
            var m = StructuralMaterial.For(material);
            double tough = m.FractureToughness > 0 ? m.FractureToughness : Math.Sqrt(100 * m.E), mirror = Math.Pow(2.7 * tough / Math.Max(stress, 0.2 * m.Ultimate), 2);
            return new CrackSurface(BreakKind.Glassy, point, turns.Cross(out1).Normalized(), out1, thick, length, mirror, (0, -thick / 2), (0, 1), (0, 1), thick, false, 0, length, seed, 0.02 * length);
        }

        /// <summary>How far the outline goes from the middle along one of its directions.</summary>
        private static double Spread(SolidSection at, bool u) => at.Outline.Length == 0 ? Math.Sqrt(at.Area) / 2 : at.Outline.Max(p => Math.Abs(u ? p.U : p.V));

        /// <summary>A lip's width: a fifth of the thickness; a sheet under 3 mm shears right through.</summary>
        private double Lip => 0.2 * _thick;

        private bool Slant => _thick < 3e-3;

        /// <summary>How long its splinters are: the fibres' ends lie as far apart as the part is thick, where it breaks across them.</summary>
        private double Splinters => 1.3 * _thick * _along * _along;

        /// <summary>How far the surface stands off its plane (m).</summary>
        public double Height(double u, double v, double edge)
        {
            double t = _thick, du = u - _from.U, dv = v - _from.V, far = Math.Sqrt(du * du + dv * dv);
            double into = _deep > 0 ? Math.Max(0, Math.Min(1, (du * _into.U + dv * _into.V) / _deep)) : 0;
            double h;
            switch (Kind)
            {
                case BreakKind.Glassy:
                {
                    // smooth to the mirror's edge, hackle from there: ridges that run away from the origin, the rougher the farther
                    double rough = Ease((far / _mirror - 1) / 4), turn = Math.Atan2(dv, du) / (2 * Math.PI) + 0.5;
                    h = 0.06 * t * rough * Noise(turn * Ridges, far / (0.9 * t), 1, Ridges) + 0.01 * t * Noise(u / (0.8 * t), v / (0.8 * t), 2);
                    if (_wave > 0) h = (h + _wave * Noise(u / (9 * _wave), 0.5, 4)) * Ease(u / (3 * t));   // a crack that runs out from a point wanders a little
                    else if (_presses) h += 0.3 * t * Square(Math.Max(0, (into - 0.55) / 0.45));   // the curl where bending presses
                    break;
                }

                case BreakKind.Grainy:
                    h = 0.1 * t * Layers(u / (0.5 * t), v / (0.5 * t), 3) + 0.05 * t * Noise(u / (0.12 * t), v / (0.12 * t), 7);
                    break;
                case BreakKind.Fibrous:
                {
                    // bundles of fibres, each with an end of its own; they tear long where they are pulled and short where they are pressed
                    double cell = Math.Max(0.12 * t, 0.03 * _wide);
                    h = Splinters * (1 - 0.7 * into * (_presses ? 1 : 0)) * Bundle(u / cell, v / cell) + 0.05 * t * Noise(u / (0.3 * t), v / (0.3 * t), 5);
                    break;
                }

                case BreakKind.Ductile:
                {
                    double dimples = 0.05 * t * Layers(u / (0.25 * t), v / (0.25 * t), 9);
                    if (Slant) h = Math.Max(-0.5 * t, Math.Min(0.5 * t, u * _thin.U + v * _thin.V)) + dimples;
                    else h = Math.Max(0, Lip - edge) + dimples * Ease(edge / Lip);
                    break;
                }

                default:
                    h = 0.14 * t * Layers(u / (0.7 * t), v / (0.7 * t), 13) + 0.05 * t * Noise(u / (0.15 * t), v / (0.15 * t), 17) * (1 - 0.5 * into);
                    break;
            }

            return h * _scale;
        }

        private static double Square(double x) => x * x;

        private static double Ease(double x)
        {
            x = Math.Max(0, Math.Min(1, x));
            return x * x * (3 - 2 * x);
        }

        /// <summary>Three layers of noise, each half as large and twice as fine; −1…1.</summary>
        private double Layers(double x, double y, int salt) => (Noise(x, y, salt) + 0.5 * Noise(2 * x, 2 * y, salt + 1) + 0.25 * Noise(4 * x, 4 * y, salt + 2)) / 1.75;

        /// <summary>Smooth noise between −1 and 1: a value at each whole place, eased between.</summary>
        private double Noise(double x, double y, int salt, int round = 0)
        {
            double fx = Math.Floor(x), fy = Math.Floor(y), tx = Ease(x - fx), ty = Ease(y - fy);
            int ix = (int)fx, iy = (int)fy, next = round > 0 && ix + 1 >= round ? 0 : ix + 1;   // (round a point it closes on itself)
            double a = Chance(ix, iy, salt), b = Chance(next, iy, salt), c = Chance(ix, iy + 1, salt), d = Chance(next, iy + 1, salt);
            return 2 * (a + (b - a) * tx + (c - a) * ty + (a - b - c + d) * tx * ty) - 1;
        }

        /// <summary>Where the bundle a place is in ends (−1…1, most near the middle, some far): nearly even over it, and steep between two of them.</summary>
        private double Bundle(double x, double y)
        {
            double sum = 0, all = 0;
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    int cx = ix + i, cy = iy + j;
                    double dx = cx + Chance(cx, cy, 21) - x, dy = cy + Chance(cx, cy, 22) - y, d = Math.Sqrt(dx * dx + dy * dy);
                    double at = 2 * Chance(cx, cy, 23) - 1, share = Math.Exp(-14 * d);
                    (sum, all) = (sum + share * at * Math.Abs(at), all + share);
                }

            return sum / all;
        }

        /// <summary>A number between 0 and 1 for a place, the same every time.</summary>
        private double Chance(int x, int y, int salt)
        {
            unchecked
            {
                uint h = (uint)_seed * 374761393u + (uint)x * 668265263u + (uint)y * 2147483647u + (uint)salt * 1274126177u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                h *= 2654435769u;
                return (h ^ (h >> 15)) / (double)uint.MaxValue;
            }
        }
    }
}
