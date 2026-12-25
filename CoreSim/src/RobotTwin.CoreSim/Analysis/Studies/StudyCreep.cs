using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>
    /// [sunme] A creep study's law and time (docs/gelistirici/tasarim/sunme-calismasi.md): Norton–Bailey's
    /// ε̇_c = A·exp(−Q/(R·T))·σⁿ·tᵐ with A in SI (1/(Paⁿ·s^(m+1))), the part at one temperature for a number of hours, the
    /// answer kept at <see cref="Frames"/> moments besides t = 0. Sources give A for MPa and hours: <see cref="FromMegapascalHours"/>
    /// is the one place that converts it.
    /// </summary>
    public sealed class StudyCreep
    {
        /// <summary>The coefficient A (1/(Paⁿ·s^(m+1))) at <see cref="ReferenceCelsius"/>.</summary>
        public double A { get; set; }

        /// <summary>The stress exponent n (≥ 1).</summary>
        public double N { get; set; } = 1;

        /// <summary>The time exponent m (−1 &lt; m ≤ 0; negative in primary creep, 0 in steady creep).</summary>
        public double M { get; set; }

        /// <summary>Activation energy Q (J/mol); 0: the law does not change with temperature.</summary>
        public double ActivationEnergy { get; set; }

        /// <summary>The temperature A was measured at (°C); needed when <see cref="ActivationEnergy"/> is given.</summary>
        public double? ReferenceCelsius { get; set; }

        /// <summary>The part's temperature during the study (°C), the same everywhere.</summary>
        public double Celsius { get; set; } = 20;

        /// <summary>How long the loads are held (h).</summary>
        public double Hours { get; set; } = 1000;

        /// <summary>How many moments after t = 0 the answer is kept at (spaced evenly in log time).</summary>
        public int Frames { get; set; } = 20;

        public const double ZeroCelsius = 273.15;

        /// <summary>A given for stress in MPa and time in hours, in SI: A·10^(−6n)·3600^(−(m+1)).</summary>
        public static double FromMegapascalHours(double a, double n, double m) => a * Math.Pow(1e-6, n) * Math.Pow(3600, -(m + 1));

        /// <summary>A in SI back for stress in MPa and time in hours (as <see cref="FromMegapascalHours"/> undoes).</summary>
        public static double ToMegapascalHours(double a, double n, double m) => a * Math.Pow(1e6, n) * Math.Pow(3600, m + 1);

        /// <summary>The law in the core's form.</summary>
        /// <param name="solid">[katman-calisma] How much of a print is solid: what is there bears the more for it.</param>
        public NortonBailey Law(double solid = 1) => new NortonBailey(A / Math.Pow(solid, N), N, M, ActivationEnergy, ReferenceCelsius is { } r ? r + ZeroCelsius : double.NaN);

        public double Kelvin => Celsius + ZeroCelsius;

        public double Seconds => Hours * 3600;

        /// <summary>
        /// [sunme] The load over time: its factor from each hour on (h, factor), held until the next; 1 before the first. Null:
        /// the load held as it is.
        /// </summary>
        public System.Collections.Generic.List<StudyLoadStep>? LoadHistory { get; set; }

        /// <summary>A study's law from a material's measured one (<see cref="StructuralMaterial.Creep"/>); null when it has none.</summary>
        public static StudyCreep? From(StructuralMaterial material) => material.Creep is { } law
            ? new StudyCreep { A = law.A, N = law.N, M = law.M, ActivationEnergy = law.ActivationEnergy, ReferenceCelsius = double.IsFinite(law.ReferenceK) ? law.ReferenceK - ZeroCelsius : (double?)null }
            : null;

        /// <summary>The law's and the time's faults, as the pre-check says them (empty when it can run).</summary>
        public static string[] Faults(StudyCreep? c)
        {
            if (c == null || !(c.A > 0) || !double.IsFinite(c.A)) return new[] { "Sünme yasası yok." };
            var list = new System.Collections.Generic.List<string>();
            if (!(c.N >= 1) || !double.IsFinite(c.N)) list.Add("Sünme üssü n geçersiz.");
            if (!(c.M > -1 && c.M <= 0)) list.Add("Sünme zaman üssü m geçersiz.");
            if (!(c.ActivationEnergy >= 0) || !double.IsFinite(c.ActivationEnergy)) list.Add("Sünme etkinleşme enerjisi geçersiz.");
            else if (c.ActivationEnergy > 0 && c.ReferenceCelsius == null) list.Add("Sünmede referans sıcaklığı yok.");
            if (!(c.Hours > 0) || !double.IsFinite(c.Hours)) list.Add("Sünme süresi yok.");
            if (!(c.Celsius > -ZeroCelsius) || !double.IsFinite(c.Celsius)) list.Add("Sünme sıcaklığı geçersiz.");
            if (c.LoadHistory != null && c.LoadHistory.Any(h => !(h.Hours >= 0) || !double.IsFinite(h.Hours) || !double.IsFinite(h.Factor))) list.Add("Sünme yük tablosunda geçersiz bir satır var.");
            return list.ToArray();
        }

        public StudyCreep Clone()
        {
            var c = (StudyCreep)MemberwiseClone();
            c.LoadHistory = LoadHistory?.Select(h => new StudyLoadStep(h.Hours, h.Factor)).ToList();
            return c;
        }
    }
}
