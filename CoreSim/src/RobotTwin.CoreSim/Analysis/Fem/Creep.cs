using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [sunme] Norton–Bailey creep: ε̇_c = A·exp(−Q/(R·T))·σⁿ·tᵐ (time hardening), the steady creep of metals (m = 0) and the
    /// primary creep of polymers (m &lt; 0). Under a constant stress and temperature its strain is the closed form
    /// A·e^(−Q/RT)·σⁿ·t^(m+1)/(m + 1); under a stress that changes it is stepped in strain hardening, the rate taken at the
    /// time that the strain already reached would have needed at the present stress (the usual rule for varying loads).
    /// </summary>
    public sealed class NortonBailey
    {
        public const double GasConstant = 8.314462618;

        public NortonBailey(double a, double n, double m = 0, double activationEnergy = 0, double referenceTemperatureK = double.NaN)
        {
            A = a;
            N = n;
            M = m;
            ActivationEnergy = activationEnergy;
            ReferenceK = referenceTemperatureK;
        }

        /// <summary>The coefficient (1/(Pa^n·s^(m+1))) at <see cref="ReferenceK"/> (or as given, without a temperature law).</summary>
        public double A { get; }
        public double N { get; }
        public double M { get; }

        /// <summary>Activation energy Q (J/mol); 0 for none.</summary>
        public double ActivationEnergy { get; }

        public double ReferenceK { get; }

        /// <summary>The coefficient at a temperature (K): A·exp(−Q/R·(1/T − 1/T_ref)).</summary>
        public double CoefficientAt(double kelvin) =>
            ActivationEnergy > 0 && double.IsFinite(ReferenceK) ? A * Math.Exp(-ActivationEnergy / GasConstant * (1 / kelvin - 1 / ReferenceK)) : A;

        /// <summary>The creep strain after a time t (s) at a constant stress (Pa) and temperature (K).</summary>
        public double StrainAt(double stress, double seconds, double kelvin = double.NaN) =>
            CoefficientAt(kelvin) * Math.Pow(Math.Abs(stress), N) * Math.Pow(seconds, M + 1) / (M + 1) * Math.Sign(stress);

        /// <summary>
        /// One step of strain hardening: the creep strain after dt (s) at a stress (Pa) and temperature (K) from the creep strain
        /// <paramref name="strain"/> already reached.
        /// </summary>
        public double Step(double strain, double stress, double dt, double kelvin = double.NaN)
        {
            double c = CoefficientAt(kelvin) * Math.Pow(Math.Abs(stress), N) / (M + 1);
            if (!(c > 0)) return strain;
            // the time at which this stress would have reached |strain|, then on by dt
            double t0 = Math.Pow(Math.Abs(strain) / c, 1 / (M + 1));
            double next = c * Math.Pow(t0 + dt, M + 1);
            return Math.Sign(stress == 0 ? strain : stress) * next;
        }
    }

    /// <summary>
    /// [sunme] Linear viscoelasticity as a Prony series (a generalised Maxwell solid): relaxation modulus
    /// E(t) = E∞ + Σ Eᵢ·e^(−t/τᵢ). One Maxwell arm with no E∞ is a Maxwell fluid, one arm beside a spring a standard linear
    /// solid. The stress under any strain history is stepped exactly for a strain linear within each step (Simo's recursive
    /// update of each arm's internal stress: hᵢ ← e^(−Δt/τᵢ)·hᵢ + Eᵢ·τᵢ/Δt·(1 − e^(−Δt/τᵢ))·Δε). Kelvin–Voigt creep
    /// ε(t) = σ/E·(1 − e^(−t/τ)), τ = η/E, is its own closed form.
    /// </summary>
    public sealed class PronySeries
    {
        private readonly List<(double E, double Tau)> _arms = new List<(double, double)>();
        private double[] _h = Array.Empty<double>();
        private double _strain;

        public PronySeries(double longTerm) => LongTerm = longTerm;

        /// <summary>E∞ (Pa): what is left once everything has relaxed.</summary>
        public double LongTerm { get; }

        public IReadOnlyList<(double E, double Tau)> Arms => _arms;

        public PronySeries Arm(double modulus, double tau)
        {
            _arms.Add((modulus, tau));
            _h = new double[_arms.Count];
            return this;
        }

        /// <summary>The instantaneous modulus E∞ + Σ Eᵢ.</summary>
        public double Instant
        {
            get
            {
                double e = LongTerm;
                foreach (var a in _arms) e += a.E;
                return e;
            }
        }

        /// <summary>E(t).</summary>
        public double Relaxation(double t)
        {
            double e = LongTerm;
            foreach (var a in _arms) e += a.E * Math.Exp(-t / a.Tau);
            return e;
        }

        public double Strain => _strain;

        /// <summary>The stress (Pa) after a step dt (s) in which the strain went linearly to <paramref name="strain"/>.</summary>
        public double Step(double strain, double dt)
        {
            double de = strain - _strain;
            double stress = LongTerm * strain;
            for (int i = 0; i < _arms.Count; i++)
            {
                var (e, tau) = _arms[i];
                double decay = Math.Exp(-dt / tau);
                double x = dt / tau, share = x < 1e-4 ? 1 - x / 2 + x * x / 6 : (1 - decay) / x;   // (1 − e^(−x))/x without cancelling
                _h[i] = decay * _h[i] + e * share * de;
                stress += _h[i];
            }

            _strain = strain;
            return stress;
        }

        /// <summary>
        /// [sunme] The creep compliance J(t) (1/Pa) at the given moments (s, rising): the strain under a unit stress held from
        /// t = 0, 1/E₀ at once and then as the arms relax: each small step solves the stress's update (linear in the step's
        /// strain) for the strain that keeps the stress at one. Steps a fortieth of the shortest relaxation time at most.
        /// </summary>
        public double[] CreepCompliance(IReadOnlyList<double> times)
        {
            int n = _arms.Count;
            var h = new double[n];
            double e0 = Instant, strain = 1 / e0, t = 0;
            for (int i = 0; i < n; i++) h[i] = _arms[i].E * strain;
            double shortest = double.PositiveInfinity;
            foreach (var a in _arms) shortest = Math.Min(shortest, a.Tau);
            var j = new double[times.Count];
            for (int k = 0; k < times.Count; k++)
            {
                double span = times[k] - t;
                int steps = span <= 0 ? 0 : (int)Math.Min(200000, Math.Max(20, Math.Ceiling(span / (shortest / 40))));
                for (int s = 0; s < steps; s++)
                {
                    double dt = span / steps, held = 0, stiff = LongTerm;
                    for (int i = 0; i < n; i++)
                    {
                        var (e, tau) = _arms[i];
                        double decay = Math.Exp(-dt / tau), x = dt / tau, share = x < 1e-4 ? 1 - x / 2 + x * x / 6 : (1 - decay) / x;
                        held += decay * h[i] - e * share * strain;
                        stiff += e * share;
                    }

                    // 1 = E∞·ε' + Σ (decayᵢ·hᵢ + Eᵢ·shareᵢ·(ε' − ε))
                    double next = (1 - held) / stiff;
                    for (int i = 0; i < n; i++)
                    {
                        var (e, tau) = _arms[i];
                        double decay = Math.Exp(-dt / tau), x = dt / tau, share = x < 1e-4 ? 1 - x / 2 + x * x / 6 : (1 - decay) / x;
                        h[i] = decay * h[i] + e * share * (next - strain);
                    }

                    strain = next;
                }

                t = Math.Max(t, times[k]);
                j[k] = strain;
            }

            return j;
        }

        /// <summary>Kelvin–Voigt creep strain under a stress σ held from t = 0: σ/E·(1 − e^(−t·E/η)).</summary>
        public static double KelvinVoigtCreep(double stress, double modulus, double viscosity, double t) => stress / modulus * (1 - Math.Exp(-t * modulus / viscosity));

        /// <summary>Maxwell creep strain under a stress held from t = 0: σ/E + σ·t/η.</summary>
        public static double MaxwellCreep(double stress, double modulus, double viscosity, double t) => stress / modulus + stress * t / viscosity;
    }
}
