using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [dr-bobin-induksiyon] A winding the world's changing flux links: an air coil's (<see cref="Coil"/>), an inductor's
    /// (<see cref="Inductor"/>). Each holds its mutual inductances to the others it is coupled with and stamps them with its
    /// own, v_AB = R·i + L·di/dt + Σ M·di_other/dt − e, so two windings side by side are a transformer whatever part they
    /// came as.
    /// </summary>
    public interface IWinding
    {
        string Id { get; }

        int BranchBase { get; }

        /// <summary>Its current now (A), from A to B.</summary>
        double Current { get; }

        /// <summary>Its current at the last accepted step (A): what the others' mutual terms use.</summary>
        double PreviousCurrent { get; }

        /// <summary>
        /// [enerji-induksiyon] Its current averaged over the steps solved since this was last asked (A): what the magnets near it were
        /// pushed by while the circuit took its induced voltage.
        /// </summary>
        double TakeMeanCurrent();

        double Inductance { get; set; }

        /// <summary>The voltage the world induces in it from outside (V), driving current from A to B.</summary>
        double Emf { get; set; }

        /// <summary>The mutual inductances (H) to the windings it is coupled with.</summary>
        IReadOnlyList<(IWinding Other, double M)> Couplings { get; }

        /// <summary>Sets its side of a mutual inductance (0 removes it); <see cref="Winding.Couple"/> sets both.</summary>
        void SetMutual(IWinding other, double m);
    }

    /// <summary>[enerji-induksiyon] The charge that went through a winding, as its circuit's steps count it.</summary>
    internal struct WindingCharge
    {
        private double _charge, _time, _dt;
        private bool _trapezoidal;

        public void Begin(StepInfo step) => (_dt, _trapezoidal) = (step.IsDc ? 0 : step.Dt, step.Trapezoidal);

        public void Accept(double before, double now)
        {
            _charge += (_trapezoidal ? 0.5 * (before + now) : now) * _dt;
            _time += _dt;
        }

        public double TakeMean(double now)
        {
            double mean = _time > 0 ? _charge / _time : now;
            _charge = _time = 0;
            return mean;
        }
    }

    public static class Winding
    {
        /// <summary>Sets the mutual inductance between two windings, on both sides (0 removes it).</summary>
        public static void Couple(IWinding a, IWinding b, double m)
        {
            if (ReferenceEquals(a, b)) return;
            a.SetMutual(b, m);
            b.SetMutual(a, m);
        }

        /// <summary>
        /// [ortak-enerji] A winding's half of the energy in the field it shares with the others, ½·i·Σ M·i_other (J): two windings hold
        /// ½·L1·i1² + ½·L2·i2² + M·i1·i2. Below zero where their fields oppose each other, never more than their own two hold.
        /// </summary>
        internal static double Shared(List<(IWinding Other, double M)> couplings, double current)
        {
            double linked = 0;
            foreach (var (other, m) in couplings) linked += m * other.PreviousCurrent;
            return 0.5 * current * linked;
        }

        /// <summary>
        /// A winding's list of couplings set to <paramref name="m"/> for <paramref name="other"/>; true when one appeared or went
        /// (the circuit's parts are joined anew).
        /// </summary>
        internal static bool Set(List<(IWinding Other, double M)> couplings, IWinding other, double m)
        {
            int at = couplings.FindIndex(c => ReferenceEquals(c.Other, other));
            double was = at >= 0 ? couplings[at].M : 0;
            if (Math.Abs(was - m) <= 1e-12 * Math.Max(1e-9, Math.Abs(m))) return false;
            if (at >= 0)
            {
                if (m == 0) couplings.RemoveAt(at);
                else couplings[at] = (other, m);
            }
            else if (m != 0) couplings.Add((other, m));

            return (was == 0) != (m == 0);
        }
    }
}
