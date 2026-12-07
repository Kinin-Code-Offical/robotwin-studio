using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [sunme] Creep in a solved body: at each integration point of the stiffness (<see cref="ElasticModel.StiffnessRule"/>)
    /// the creep strain grows by Norton–Bailey's law at the point's von Mises stress (strain hardening on its equivalent creep
    /// strain ε̄_c), along the Prandtl–Reuss direction Δε_c = Δε̄_c·(3/2)·s/σ_vm, and goes back into the body as its initial
    /// strain (<see cref="ElasticModel.InitialStrain"/>, a point's own), which the next solve takes out of the stress: the
    /// stresses relax and spread as the material creeps, to the steady state the law has under the loads. Kept where the
    /// stiffness is integrated, the creep strain varies within an element as its strain does (held constant in a quadratic
    /// element, the part of the strain that varies in it never relaxed). Explicit in time, each step small enough that no
    /// point creeps more than a share of its elastic strain.
    /// </summary>
    public sealed class CreepFem
    {
        private readonly ElasticModel _model;
        private readonly NortonBailey _law;
        private readonly double[] _force;
        private readonly bool[] _fixed;
        private readonly double _kelvin;
        private readonly int _q;
        private readonly double[] _pointStress;
        private readonly double[] _pointKelvin;
        private readonly IReadOnlyList<(double Seconds, double Factor)>? _history;

        /// <summary>
        /// [sunme] <paramref name="history"/>: the load's factor from each moment on (s, factor; 1 before the first), held until
        /// the next. Where the model has a temperature field (<see cref="ElasticModel.NodeTemperature"/>, °C) each integration
        /// point creeps at its element's temperature, else at <paramref name="kelvin"/>.
        /// </summary>
        public CreepFem(ElasticModel model, NortonBailey law, double[] force, bool[] fixedDof, double kelvin = double.NaN,
            IReadOnlyList<(double Seconds, double Factor)>? history = null)
        {
            _history = history?.OrderBy(h => h.Seconds).ToList();
            _model = model;
            _law = law;
            _force = force;
            _fixed = fixedDof;
            _kelvin = kelvin;
            int ne = model.Mesh.Elements.Count;
            _q = model.StiffnessRule.Count;
            CreepStrain = new double[6 * _q * ne];
            Equivalent = new double[_q * ne];
            _pointStress = new double[6 * _q * ne];
            Stress = new double[6 * ne];
            _pointKelvin = new double[_q * ne];
            var temps = model.NodeTemperature;
            for (int e = 0; e < ne; e++)
            {
                double k = kelvin;
                if (temps != null)
                {
                    var el = model.Mesh.Elements[e];
                    k = (temps[el[0]] + temps[el[1]] + temps[el[2]] + temps[el[3]]) / 4 + 273.15;
                }

                for (int q = 0; q < _q; q++) _pointKelvin[_q * e + q] = k;
            }

            model.InitialStrain = CreepStrain;
            SolveNow();
        }

        /// <summary>The creep strain at each integration point (xx, yy, zz, xy, yz, zx; tensor shears): element e's point q at 6·(Q·e + q).</summary>
        public double[] CreepStrain { get; }

        /// <summary>The equivalent creep strain ε̄_c at each integration point (element e's point q at Q·e + q).</summary>
        public double[] Equivalent { get; }

        /// <summary>Each element's mean stress now (Pa; xx, yy, zz, xy, yz, zx), over its integration points.</summary>
        public double[] Stress { get; }

        public double[] Displacement { get; private set; } = Array.Empty<double>();

        /// <summary>The last solve: its nodal stress less what the creep strain carries, its von Mises and extremes.</summary>
        public FemSolution? Solution { get; private set; }

        public double Time { get; private set; }

        public int Steps { get; private set; }

        /// <summary>The largest share of its elastic strain (σ_vm/E) a point may creep in one step.</summary>
        public double StepShare { get; set; } = 0.1;

        public static double VonMises(double[] s, int o)
        {
            double a = s[o] - s[o + 1], b = s[o + 1] - s[o + 2], c = s[o + 2] - s[o];
            return Math.Sqrt(0.5 * (a * a + b * b + c * c) + 3 * (s[o + 3] * s[o + 3] + s[o + 4] * s[o + 4] + s[o + 5] * s[o + 5]));
        }

        /// <summary>[sunme] The load's factor at a moment (s).</summary>
        public double FactorAt(double seconds)
        {
            double factor = 1;
            if (_history == null) return factor;
            foreach (var (s, k) in _history)
            {
                if (s > seconds + 1e-9) break;
                factor = k;
            }

            return factor;
        }

        /// <summary>The next moment the load changes after <paramref name="seconds"/>, or ∞.</summary>
        private double NextChange(double seconds)
        {
            if (_history == null) return double.PositiveInfinity;
            foreach (var (s, _) in _history)
                if (s > seconds + 1e-9) return s;
            return double.PositiveInfinity;
        }

        private void SolveNow()
        {
            var f = (double[])_force.Clone();
            double factor = FactorAt(Time);
            if (factor != 1)
                for (int i = 0; i < f.Length; i++) f[i] *= factor;
            _model.AddInitialStrainLoad(f);
            Solution = _model.Solve(f, _fixed);
            Displacement = Solution.Displacement;
            var rule = _model.StiffnessRule;
            var strain = new double[6];
            var stress = new double[6];
            int ne = Stress.Length / 6;
            for (int e = 0; e < ne; e++)
            {
                double wsum = 0;
                for (int k = 0; k < 6; k++) Stress[6 * e + k] = 0;
                for (int q = 0; q < _q; q++)
                {
                    _model.PointStress(e, q, Displacement, strain, stress);
                    int o = 6 * (_q * e + q);
                    double w = rule[q].W;
                    wsum += w;
                    for (int k = 0; k < 6; k++)
                    {
                        _pointStress[o + k] = stress[k];
                        Stress[6 * e + k] += w * stress[k];
                    }
                }

                for (int k = 0; k < 6; k++) Stress[6 * e + k] /= wsum;
            }
        }

        /// <summary>Creeps on for <paramref name="duration"/> (s), in as many steps as the step share needs.</summary>
        public void Advance(double duration)
        {
            int np = Equivalent.Length;
            double modulus = _model.Material.E, left = duration;
            var next = new double[np];
            while (left > 1e-12 * duration)
            {
                double dt = Math.Min(left, Math.Max(1e-9, NextChange(Time) - Time));   // [sunme] not past a change of the load
                for (int tries = 0; tries < 60; tries++)
                {
                    double worst = 0;
                    for (int p = 0; p < np; p++)
                    {
                        double vm = VonMises(_pointStress, 6 * p);
                        next[p] = vm > 0 ? _law.Step(Equivalent[p], vm, dt, _pointKelvin[p]) : Equivalent[p];
                        if (vm > 0) worst = Math.Max(worst, (next[p] - Equivalent[p]) / (vm / modulus));
                    }

                    if (worst <= StepShare) break;
                    dt *= 0.9 * StepShare / worst;
                }

                for (int p = 0; p < np; p++)
                {
                    double d = next[p] - Equivalent[p];
                    if (!(d > 0)) continue;
                    int o = 6 * p;
                    double vm = VonMises(_pointStress, o), mean = (_pointStress[o] + _pointStress[o + 1] + _pointStress[o + 2]) / 3;
                    // Δε_c = Δε̄·(3/2)·s/σ_vm (deviatoric, tensor shears)
                    for (int k = 0; k < 3; k++) CreepStrain[o + k] += 1.5 * d * (_pointStress[o + k] - mean) / vm;
                    for (int k = 3; k < 6; k++) CreepStrain[o + k] += 1.5 * d * _pointStress[o + k] / vm;
                    Equivalent[p] = next[p];
                }

                Time += dt;   // [sunme] the load of the moment reached, then solved
                SolveNow();
                left -= dt;
                Steps++;
            }
        }
    }
}
