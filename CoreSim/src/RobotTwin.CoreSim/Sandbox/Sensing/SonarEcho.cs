using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [yanki-konisi] An ultrasonic module measures to the nearest thing whose echo it hears. Sound leaves in a wide beam and comes
    /// back only from where a surface faces the sensor: the places where the way to it is shortest among those round them (a
    /// wall's foot of the perpendicular, a pole's near line, an edge). Each such place sends back what its first Fresnel zone
    /// holds: the directions within a quarter wavelength of the shortest way, a solid angle Ω, give a pressure Ω/(π·λ) of the
    /// one at a metre. For a wide wall that is 1/(2d), the wall's mirror image; for a ball of radius a, a/(2d(d + a)); a thin
    /// pole gives less than a wall and a leaning wall gives none once its perpendicular leaves the beam. The beam is the 16 mm,
    /// 40 kHz transducers' (−6 dB at 27.5° each side, for the one that sends and the one that hears), the air takes its share
    /// (ISO 9613-1), and the weakest echo heard is a wide wall's at the module's range, 4 m. A world's modules and a vehicle's hear
    /// by it alike; what stands round them is asked through <see cref="Surface"/>.
    /// </summary>
    internal static class SonarEcho
    {
        /// <summary>How far the nearest surface is in a direction from the module (infinite: none), and its normal.</summary>
        public delegate double Surface(Vec3 way, out Vec3 normal);

        private const double Frequency = 40e3;
        private const double HalfAngle = 27.5 * Math.PI / 180;   // −6 dB of one transducer
        private const double Fan = 45 * Math.PI / 180;           // past it a wall 10 cm away is heard no more
        private const int Rays = 260;

        /// <summary>The fan's rays about +Z, each standing for the same solid angle, and those round each.</summary>
        private static readonly Lazy<(Vec3[] Ray, int[][] Round, double Step)> Fanned = new Lazy<(Vec3[], int[][], double)>(() =>
        {
            var ray = new Vec3[Rays];
            double cap = 1 - Math.Cos(Fan), golden = Math.PI * (3 - Math.Sqrt(5));
            for (int i = 0; i < Rays; i++)
            {
                double c = 1 - cap * (i + 0.5) / Rays, s = Math.Sqrt(1 - c * c);
                ray[i] = new Vec3(s * Math.Cos(i * golden), s * Math.Sin(i * golden), c);
            }

            double step = Math.Sqrt(2 * Math.PI * cap / Rays);
            double near = Math.Cos(1.6 * step);
            var round = ray.Select((u, i) => Enumerable.Range(0, Rays).Where(j => j != i && ray[j].Dot(u) > near).ToArray()).ToArray();
            return (ray, round, step);
        });

        /// <summary>How far off its axis (rad) a module can hear a thing at all, the rays' spacing with it.</summary>
        public static double Widest => Fan + 2 * Fanned.Value.Step;

        /// <summary>
        /// The echo a module looking along <paramref name="axis"/> hears first, when a wide wall is heard to <paramref name="rated"/> metres in
        /// air of <paramref name="air"/> °C: its distance (infinite: none) and the way to it.
        /// </summary>
        public static (double Range, Vec3 Way) First(Surface surface, Vec3 axis, double rated, double air)
        {
            var (fan, round, step) = Fanned.Value;
            var e1 = axis.AnyPerpendicular().Normalized();
            var e2 = axis.Cross(e1);
            var range = new double[fan.Length];
            var normal = new Vec3[fan.Length];
            Vec3 Way(int i) => e1 * fan[i].X + e2 * fan[i].Y + axis * fan[i].Z;
            for (int i = 0; i < fan.Length; i++) range[i] = surface(Way(i), out normal[i]);

            // a nearer ray beside it rules a place out only on the same surface: a glass's rim is nearer than the water in it
            bool Same(int i, int j)
            {
                if (range[i] - range[j] < 1.2 * step * range[j]) return true;
                var to = Way(j) * range[j] - Way(i) * range[i];
                return Math.Abs(normal[i].Dot(to)) < 0.3 * to.Length;
            }

            var places = new List<int>();
            for (int i = 0; i < fan.Length; i++)
            {
                if (double.IsPositiveInfinity(range[i])) continue;
                bool least = true;
                foreach (int j in round[i]) least &= range[i] < range[j] || (range[i] == range[j] ? i < j : !Same(i, j));
                if (least) places.Add(i);
            }

            places.Sort((a, b) => range[a] != range[b] ? range[a].CompareTo(range[b]) : a.CompareTo(b));
            double wave = RobotTwin.CoreSim.Sdk.Atmosphere.SpeedOfSound(air) / Frequency, loss = AirLoss(Frequency, air);
            double Heard(double r, double angle) => Math.Pow(10, -(2 * loss * r + 12 * (angle / HalfAngle) * (angle / HalfAngle)) / 20);
            double least0 = 0.95 / (2 * rated) * Heard(rated, 0);
            var seen = new List<Vec3>();
            double best = double.PositiveInfinity;
            var way = axis;
            foreach (int i in places)
            {
                if (range[i] > best * 1.05) break;   // a farther place cannot turn out nearer than the one heard
                double off = Math.Max(0, Math.Acos(Math.Min(1, fan[i].Z)) - 2 * step);
                if (Heard(range[i], off) / (2 * range[i]) < 0.7 * least0) continue;   // not even a wide wall there would be heard
                var u = Way(i);
                double r = Shortest(surface, ref u, range[i], step);
                double angle = Math.Acos(Math.Max(-1, Math.Min(1, u.Dot(axis))));
                if (angle > Fan || r <= 0 || r >= best || seen.Any(s => s.Dot(u) > 0.99995)) continue;
                seen.Add(u);
                if (FirstZone(surface, u, r, wave) / (Math.PI * wave) * Heard(r, angle) < least0) continue;
                (best, way) = (r, u);
            }

            return (best, way);
        }

        /// <summary>From a direction to the one round it in which the way to the surface is shortest.</summary>
        private static double Shortest(Surface surface, ref Vec3 u, double r, double step)
        {
            // a smooth surface says where: straight against its own normal
            for (int k = 0; k < 4; k++)
            {
                surface(u, out var n);
                var v = -n;
                if (v.LengthSquared < 0.5 || v.Dot(u) < 0.5) break;
                if (v.Dot(u) > 1 - 1e-12) return r;
                double t = surface(v, out _);
                if (!(t < r)) break;
                (u, r) = (v, t);
            }

            double s = step / 2;
            for (int moves = 0; s > 5e-4 && moves < 40;)
            {
                var e1 = u.AnyPerpendicular().Normalized();
                var e2 = u.Cross(e1);
                var from = u;
                for (int k = 0; k < 6; k++)
                {
                    var v = (from + e1 * (s * Math.Cos(k * Math.PI / 3)) + e2 * (s * Math.Sin(k * Math.PI / 3))).Normalized();
                    double t = surface(v, out _);
                    if (t < r - 1e-9) (u, r) = (v, t);
                }

                if (u.Dot(from) == from.Dot(from)) s /= 2;
                else moves++;
            }

            return r;
        }

        /// <summary>The solid angle round <paramref name="u"/> from which sound comes back within half a period of the first.</summary>
        private static double FirstZone(Surface surface, Vec3 u, double r, double wave)
        {
            var e1 = u.AnyPerpendicular().Normalized();
            var e2 = u.Cross(e1);
            double end = r + wave / 4, widest = Math.Min(0.6, 2 * Math.Sqrt(wave / (2 * r)));   // twice a flat wall's
            double Reach(double a)
            {
                var side = e1 * Math.Cos(a) + e2 * Math.Sin(a);
                bool Within(double x) => surface(u * Math.Cos(x) + side * Math.Sin(x), out _) <= end;
                if (Within(widest)) return widest;
                double lo = 0, hi = widest;
                for (int k = 0; k < 7; k++)
                {
                    double mid = (lo + hi) / 2;
                    if (Within(mid)) lo = mid;
                    else hi = mid;
                }

                return (lo + hi) / 2;
            }

            double Across(double a) => (Reach(a) + Reach(a + Math.PI)) / 2;
            // an ellipse: 1/x² goes round as a cosine of twice the angle, so three diameters give its axes, then each is measured
            double q0 = 1 / Math.Pow(Across(0), 2), q1 = 1 / Math.Pow(Across(Math.PI / 3), 2), q2 = 1 / Math.Pow(Across(2 * Math.PI / 3), 2);
            double b = (2 * q0 - q1 - q2) / 3, c = (q1 - q2) / Math.Sqrt(3), wide = 0.5 * Math.Atan2(-c, -b);
            return Math.PI * Across(wide) * Across(wide + Math.PI / 2);
        }

        /// <summary>What still air takes from a sound (dB/m) at half humidity: ISO 9613-1.</summary>
        private static double AirLoss(double frequency, double celsius)
        {
            double t = celsius + 273.15, f2 = frequency * frequency, w = t / 293.15;
            double h = 50 * Math.Pow(10, -6.8346 * Math.Pow(273.16 / t, 1.261) + 4.6151);   // % of water vapour
            double oxygen = 24 + 4.04e4 * h * (0.02 + h) / (0.391 + h);
            double nitrogen = Math.Pow(w, -0.5) * (9 + 280 * h * Math.Exp(-4.170 * (Math.Pow(w, -1 / 3.0) - 1)));
            return 8.686 * f2 * (1.84e-11 * Math.Sqrt(w)
                + Math.Pow(w, -2.5) * (0.01275 * Math.Exp(-2239.1 / t) / (oxygen + f2 / oxygen) + 0.1068 * Math.Exp(-3352.0 / t) / (nitrogen + f2 / nitrogen)));
        }
    }
}
