using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [malzeme-sicaklik] A material property against temperature, as factors of its value at 20 °C: straight between
    /// the points, the end point's value beyond them (<see cref="Covers"/> says when a temperature is past the table).
    /// </summary>
    public sealed class PropertyCurve
    {
        public PropertyCurve(string source, params (double T, double Factor)[] points)
        {
            if (points.Length == 0) throw new ArgumentException("a curve needs a point");
            Source = source;
            Points = points.OrderBy(p => p.T).ToArray();
        }

        /// <summary>Where the values come from (a standard, a handbook).</summary>
        public string Source { get; }

        public IReadOnlyList<(double T, double Factor)> Points { get; }

        public double Low => Points[0].T;
        public double High => Points[Points.Count - 1].T;

        public bool Covers(double tempC) => tempC >= Low - 1e-9 && tempC <= High + 1e-9;

        public double At(double tempC)
        {
            if (double.IsNaN(tempC)) return Points[0].Factor;
            if (tempC <= Low) return Points[0].Factor;
            if (tempC >= High) return Points[Points.Count - 1].Factor;
            int i = 1;
            while (Points[i].T < tempC) i++;
            var (t0, f0) = Points[i - 1];
            var (t1, f1) = Points[i];
            return f0 + (f1 - f0) * (tempC - t0) / (t1 - t0);
        }

        /// <summary>∫ factor dT from <paramref name="from"/> to <paramref name="to"/> (°C·factor), exact over the straight pieces.</summary>
        public double Integral(double from, double to)
        {
            if (to < from) return -Integral(to, from);
            if (to == from) return 0;
            // the break points between, and the ends
            var marks = new List<double> { from };
            foreach (var (t, _) in Points)
                if (t > from && t < to) marks.Add(t);
            marks.Add(to);
            double sum = 0;
            for (int k = 1; k < marks.Count; k++) sum += (marks[k] - marks[k - 1]) * (At(marks[k - 1]) + At(marks[k])) / 2;
            return sum;
        }

        /// <summary>
        /// [isi-kosesi] The temperature T a heat step ends at: ∫ factor dT from <paramref name="from"/> to T is
        /// <paramref name="given"/> − <paramref name="lost"/>·T (both over the capacity at 20 °C: what the step gives it, and what
        /// it loses for every degree it is warm). Exact, piece by piece of the table: the factor at the step's middle missed
        /// what a corner of the table inside the step holds (steel past 720 °C, by its Curie peak).
        /// </summary>
        public double After(double from, double given, double lost)
        {
            double t = from, left = given - lost * from;   // what is still to be stored between t and T, less what T loses more than t
            if (double.IsNaN(left)) return left;
            bool up = left > 0;
            for (int i = up ? 0 : Points.Count - 1; ; i += up ? 1 : -1)
            {
                bool last = up ? i >= Points.Count : i < 0;
                if (!last && (up ? Points[i].T <= t : Points[i].T >= t)) continue;
                double f0 = At(t), f1 = last ? f0 : Points[i].Factor, wide = last ? 0 : Points[i].T - t, slope = last ? 0 : (f1 - f0) / wide;
                double whole = last ? 0 : wide * ((f0 + f1) / 2 + lost);
                if (last || Math.Abs(whole) >= Math.Abs(left))
                {
                    double b = f0 + lost;
                    return t + 2 * left / (b + Math.Sqrt(Math.Max(0, b * b + 2 * slope * left)));
                }

                left -= whole;
                t = Points[i].T;
            }
        }
    }

    /// <summary>
    /// [malzeme-sicaklik] Published temperature curves, as factors of the 20 °C value.
    /// <para>Structural steel: EN 1993-1-2 (Eurocode 3, fire design), Table 3.1 reduction factors k_E,θ and k_y,θ;
    /// §3.4.1.2 specific heat, §3.4.1.3 conductivity, §3.4.1.1 thermal elongation (its derivative: the expansion
    /// coefficient, zero through the 750–860 °C phase change).</para>
    /// <para>Aluminium 6061-T6: typical yield and tensile strength at temperature after 10 000 h there (ASM Handbook Vol. 2,
    /// Properties of Wrought Aluminum Alloys), the modulus from the MMPDS 6061-T6 elastic modulus–temperature curve
    /// (approximate), the specific heat of aluminium from NIST-JANAF.</para>
    /// </summary>
    public static class TemperatureCurves
    {
        private const string Eurocode = "EN 1993-1-2";

        public static readonly PropertyCurve SteelE = new PropertyCurve(Eurocode,
            (20, 1), (100, 1), (200, 0.9), (300, 0.8), (400, 0.7), (500, 0.6), (600, 0.31), (700, 0.13), (800, 0.09), (900, 0.0675), (1000, 0.045), (1100, 0.0225), (1200, 0));

        public static readonly PropertyCurve SteelYield = new PropertyCurve(Eurocode,
            (20, 1), (100, 1), (200, 1), (300, 1), (400, 1), (500, 0.78), (600, 0.47), (700, 0.23), (800, 0.11), (900, 0.06), (1000, 0.04), (1100, 0.02), (1200, 0));

        public static readonly PropertyCurve SteelConductivity = new PropertyCurve(Eurocode,   // λ = 54 − 3.33·10⁻²·θ, 27.3 past 800 °C
            (20, 1), (100, 0.9501), (200, 0.8876), (300, 0.8252), (400, 0.7627), (500, 0.7003), (600, 0.6379), (700, 0.5754), (800, 0.5119), (1200, 0.5119));

        public static readonly PropertyCurve SteelSpecificHeat = new PropertyCurve(Eurocode,   // 425 + 0.773θ − 1.69·10⁻³θ² + 2.22·10⁻⁶θ³, the Curie peak at 735 °C
            (20, 1), (100, 1.1087), (200, 1.2045), (300, 1.2841), (400, 1.3776), (500, 1.5155), (600, 1.7279), (700, 2.2923), (720, 3.1571), (735, 11.3688), (750, 3.3720), (800, 1.8264), (900, 1.4789), (1200, 1.4779));

        public static readonly PropertyCurve SteelExpansion = new PropertyCurve(Eurocode,   // d(Δl/l)/dθ = 1.2·10⁻⁵ + 0.8·10⁻⁸θ; 0 while it changes phase; 2·10⁻⁵ past 860 °C
            (20, 1), (750, 1.4803), (751, 0), (860, 0), (861, 1.6447), (1200, 1.6447));

        public static readonly PropertyCurve AluminiumE = new PropertyCurve("MMPDS",
            (20, 1), (24, 1), (100, 0.97), (149, 0.93), (204, 0.88), (260, 0.82), (316, 0.74), (371, 0.66));

        public static readonly PropertyCurve AluminiumYield = new PropertyCurve("ASM Handbook Vol. 2",   // 276, 262, 214, 103, 34, 19, 12 MPa
            (20, 1), (24, 1), (100, 0.9493), (149, 0.7754), (204, 0.3732), (260, 0.1232), (316, 0.0688), (371, 0.0435));

        public static readonly PropertyCurve AluminiumUltimate = new PropertyCurve("ASM Handbook Vol. 2",   // 310, 290, 234, 131, 51, 32, 24 MPa
            (20, 1), (24, 1), (100, 0.9355), (149, 0.7548), (204, 0.4226), (260, 0.1645), (316, 0.1032), (371, 0.0774));

        public static readonly PropertyCurve AluminiumSpecificHeat = new PropertyCurve("NIST-JANAF",   // 0.897, 0.949, 0.997, 1.042 J/g·K at 300, 400, 500, 600 K
            (20, 1), (27, 1), (127, 1.058), (227, 1.1115), (327, 1.1617));
    }
}
