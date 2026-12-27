using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [tolerans-analiz] ISO 286's limits of size: the standard tolerance grades IT5–IT11 and the fundamental deviations of
    /// the common shafts (d, e, f, g, h, js, k, m, n, p) and holes (D, E, F, G, H, JS), sizes to 500 mm, from ISO 286-2's
    /// tables (µm). A hole letter of A–H mirrors its shaft's: EI = −es.
    /// </summary>
    public static class IsoFits
    {
        // size ranges (mm, upper ends)
        private static readonly double[] Upper = { 3, 6, 10, 18, 30, 50, 80, 120, 180, 250, 315, 400, 500 };

        // IT5 … IT11, µm
        private static readonly int[,] It =
        {
            { 4, 6, 10, 14, 25, 40, 60 }, { 5, 8, 12, 18, 30, 48, 75 }, { 6, 9, 15, 22, 36, 58, 90 }, { 8, 11, 18, 27, 43, 70, 110 },
            { 9, 13, 21, 33, 52, 84, 130 }, { 11, 16, 25, 39, 62, 100, 160 }, { 13, 19, 30, 46, 74, 120, 190 }, { 15, 22, 35, 54, 87, 140, 220 },
            { 18, 25, 40, 63, 100, 160, 250 }, { 20, 29, 46, 72, 115, 185, 290 }, { 23, 32, 52, 81, 130, 210, 320 }, { 25, 36, 57, 89, 140, 230, 360 },
            { 27, 40, 63, 97, 155, 250, 400 }
        };

        // shafts' upper deviation es (d–h) and lower deviation ei (k–p, k for IT4–IT7), µm
        private static readonly Dictionary<char, int[]> Shaft = new Dictionary<char, int[]>
        {
            ['d'] = new[] { -20, -30, -40, -50, -65, -80, -100, -120, -145, -170, -190, -210, -230 },
            ['e'] = new[] { -14, -20, -25, -32, -40, -50, -60, -72, -85, -100, -110, -125, -135 },
            ['f'] = new[] { -6, -10, -13, -16, -20, -25, -30, -36, -43, -50, -56, -62, -68 },
            ['g'] = new[] { -2, -4, -5, -6, -7, -9, -10, -12, -14, -15, -17, -18, -20 },
            ['h'] = new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            ['k'] = new[] { 0, 1, 1, 1, 2, 2, 2, 3, 3, 4, 4, 4, 5 },
            ['m'] = new[] { 2, 4, 6, 7, 8, 9, 11, 13, 15, 17, 20, 21, 23 },
            ['n'] = new[] { 4, 8, 10, 12, 15, 17, 20, 23, 27, 31, 34, 37, 40 },
            ['p'] = new[] { 6, 12, 15, 18, 22, 26, 32, 37, 43, 50, 56, 62, 68 }
        };

        /// <summary>The standard tolerance (m) of grade IT<paramref name="grade"/> (5–11) at a size (m).</summary>
        public static double Grade(double size, int grade)
        {
            if (grade < 5 || grade > 11) throw new ArgumentOutOfRangeException(nameof(grade), "IT5 … IT11");
            return It[Range(size), grade - 5] * 1e-6;
        }

        private static int Range(double size)
        {
            double mm = size * 1000;
            if (!(mm > 0) || mm > 500) throw new ArgumentOutOfRangeException(nameof(size), "0 … 500 mm");
            int k = 0;
            while (mm > Upper[k]) k++;
            return k;
        }

        /// <summary>
        /// The lower and upper deviations (m) of a tolerance class at a size: "H7" a hole, "g6" a shaft (the letter's case
        /// tells which), "js6"/"JS7" symmetric.
        /// </summary>
        public static (double Lower, double Upper) Deviations(double size, string tolerance)
        {
            if (string.IsNullOrWhiteSpace(tolerance)) throw new ArgumentException("a tolerance class: H7, g6, …");
            tolerance = tolerance.Trim();
            int digits = 0;
            while (digits < tolerance.Length && char.IsLetter(tolerance[digits])) digits++;
            string letter = tolerance.Substring(0, digits);
            if (!int.TryParse(tolerance.Substring(digits), out int grade)) throw new ArgumentException("'" + tolerance + "': a letter and a grade, as H7 or g6");
            double it = Grade(size, grade);
            if (letter == "js" || letter == "JS") return (-it / 2, it / 2);
            if (letter.Length != 1) throw new ArgumentException("'" + tolerance + "': the shafts d, e, f, g, h, js, k, m, n, p and holes D, E, F, G, H, JS");
            char c = letter[0];
            bool hole = char.IsUpper(c);
            char s = char.ToLowerInvariant(c);
            if (!Shaft.TryGetValue(s, out var row) || (hole && s > 'h')) throw new ArgumentException("'" + tolerance + "': the shafts d, e, f, g, h, js, k, m, n, p and holes D, E, F, G, H, JS");
            if (s == 'k' && (grade < 4 || grade > 7)) row = new int[13];   // k's ei is 0 outside IT4–IT7
            double fundamental = row[Range(size)] * 1e-6;
            if (hole) return (0.0 - fundamental, -fundamental + it);   // EI = −es (never −0)
            return s <= 'h' ? (fundamental - it, fundamental) : (fundamental, fundamental + it);
        }

        /// <summary>A fit "H7/g6" at a size: the clearance's least and largest (m; negative an interference).</summary>
        public static (double Min, double Max, string Kind) Fit(double size, string fit)
        {
            var parts = (fit ?? string.Empty).Split('/');
            if (parts.Length != 2) throw new ArgumentException("a fit as hole/shaft: H7/g6");
            var h = Deviations(size, parts[0]);
            var s = Deviations(size, parts[1]);
            double min = h.Lower - s.Upper, max = h.Upper - s.Lower;
            return (min, max, min >= 0 ? "clearance" : max <= 0 ? "interference" : "transition");
        }
    }

    /// <summary>[tolerans-analiz] One dimension of a chain: its nominal, its limits, the way it adds and how it spreads.</summary>
    public sealed class StackDimension
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>Nominal length (m) and its lower and upper deviations (m).</summary>
        public double Nominal { get; set; }

        public double Lower { get; set; }

        public double Upper { get; set; }

        /// <summary>+1 when it adds to the gap, −1 when it takes from it.</summary>
        public int Direction { get; set; } = 1;

        /// <summary>"normal" (its limits ±3σ about their middle) or "uniform" (anywhere between them alike).</summary>
        public string Distribution { get; set; } = "normal";

        /// <summary>Linear expansion (1/K) and its temperature (°C): it grows by Nominal·α·(T − 20 °C), ISO 1's reference.</summary>
        public double Alpha { get; set; }

        public double TemperatureC { get; set; } = 20;

        public double Middle => Nominal + (Lower + Upper) / 2 + Nominal * Alpha * (TemperatureC - 20);

        public double Sigma => Distribution == "uniform" ? (Upper - Lower) / Math.Sqrt(12) : (Upper - Lower) / 6;
    }

    /// <summary>
    /// [tolerans-analiz] A chain of dimensions closing on a gap: worst case (every dimension at the limit that hurts),
    /// root sum of squares (independent dimensions: the gap's σ² = Σσᵢ², ±3σ), and Monte Carlo (each dimension drawn from
    /// its distribution, seeded). Each dimension first grows by its thermal expansion from 20 °C.
    /// </summary>
    public sealed class ToleranceStack
    {
        public List<StackDimension> Dimensions { get; } = new List<StackDimension>();

        public double Nominal => Dimensions.Sum(d => d.Direction * (d.Nominal + d.Nominal * d.Alpha * (d.TemperatureC - 20)));

        public double Mean => Dimensions.Sum(d => d.Direction * d.Middle);

        public (double Min, double Max) WorstCase
        {
            get
            {
                double half = Dimensions.Sum(d => (d.Upper - d.Lower) / 2);
                return (Mean - half, Mean + half);
            }
        }

        public double Sigma => Math.Sqrt(Dimensions.Sum(d => d.Sigma * d.Sigma));

        /// <summary>The share of assemblies whose gap falls under <paramref name="limit"/> (m), the normal law at the RSS σ.</summary>
        public double ShareBelow(double limit) => Sigma > 0 ? 0.5 * Erfc((Mean - limit) / (Sigma * Math.Sqrt(2))) : Mean < limit ? 1 : 0;

        /// <summary>The share of assemblies whose gap is under the least or over the most it may be (m); a side without a limit takes none.</summary>
        public double ShareOutside(double? least, double? most) =>
            Math.Min(1, (least is { } l ? ShareBelow(l) : 0) + (most is { } m ? Sigma > 0 ? 0.5 * Erfc((m - Mean) / (Sigma * Math.Sqrt(2))) : Mean > m ? 1 : 0 : 0));

        /// <summary>What a dimension brings of the gap's spread: its part of σ².</summary>
        public double ShareOf(StackDimension d) => Sigma > 0 ? d.Sigma * d.Sigma / (Sigma * Sigma) : 0;

        /// <summary>Monte Carlo: the gaps of <paramref name="runs"/> assemblies drawn with <paramref name="seed"/>.</summary>
        public double[] Sample(int runs, int seed)
        {
            var rng = new Random(seed);
            var gaps = new double[runs];
            for (int r = 0; r < runs; r++)
            {
                double gap = 0;
                foreach (var d in Dimensions)
                {
                    double x = d.Distribution == "uniform"
                        ? d.Lower + rng.NextDouble() * (d.Upper - d.Lower)
                        : (d.Lower + d.Upper) / 2 + d.Sigma * Gauss(rng);
                    gap += d.Direction * (d.Middle - (d.Lower + d.Upper) / 2 + x);
                }

                gaps[r] = gap;
            }

            return gaps;
        }

        private static double Gauss(Random rng)
        {
            double u1 = 1 - rng.NextDouble(), u2 = rng.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        /// <summary>The complementary error function (Numerical Recipes' erfcc, |error| under 1.2·10⁻⁷).</summary>
        public static double Erfc(double x)
        {
            double z = Math.Abs(x), t = 1 / (1 + 0.5 * z);
            double r = t * Math.Exp(-z * z - 1.26551223 + t * (1.00002368 + t * (0.37409196 + t * (0.09678418 + t * (-0.18628806 + t * (0.27886807
                + t * (-1.13520398 + t * (1.48851587 + t * (-0.82215223 + t * 0.17087277)))))))));
            return x >= 0 ? r : 2 - r;
        }
    }
}
