using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [em-induksiyon] A winding: its copper's resistance (heated, with its temperature coefficient, as a
    /// <see cref="Resistor"/>), its own inductance and the voltage the world's changing field induces in it, in series:
    /// v_AB = R·i + L·di/dt + Σ M·di_other/dt − e. The world sets <see cref="Inductance"/> (a coil in air, or its iron
    /// circuit's at the current it carries and the gap it has), <see cref="Emf"/> (−dλ/dt of what links it from outside:
    /// magnets, cables, eddy rings; and of its own flux as its plunger moves) and <see cref="Couplings"/> (the mutual
    /// inductances to the coils whose field passes through it: a transformer), all solved together with the circuit,
    /// trapezoidal like an inductor.
    /// </summary>
    public class Coil : Resistor
    {
        private double _iPrev, _vPrev, _req, _veq;
        private readonly List<(Coil Other, double M)> _couplings = new List<(Coil, double)>();

        public Coil(string id, int a, int b, double resistance, double inductance) : base(id, a, b, resistance)
        {
            Inductance = inductance;
        }

        /// <summary>Its inductance now (H).</summary>
        public double Inductance { get; set; }

        /// <summary>The voltage induced in it from outside now (V), driving current from A to B through it.</summary>
        public double Emf { get; set; }

        /// <summary>The mutual inductances (H) to the coils it is coupled with, each held on both sides.</summary>
        public IReadOnlyList<(Coil Other, double M)> Couplings => _couplings;

        /// <summary>Sets the mutual inductance between two coils (both sides; 0 removes it).</summary>
        public static void Couple(Coil a, Coil b, double m)
        {
            if (ReferenceEquals(a, b)) return;
            a.SetCoupling(b, m);
            b.SetCoupling(a, m);
        }

        private void SetCoupling(Coil other, double m)
        {
            int at = _couplings.FindIndex(c => ReferenceEquals(c.Other, other));
            double was = at >= 0 ? _couplings[at].M : 0;
            if (Math.Abs(was - m) <= 1e-12 * Math.Max(1e-9, Math.Abs(m))) return;
            if (at >= 0)
            {
                if (m == 0) _couplings.RemoveAt(at);
                else _couplings[at] = (other, m);
            }
            else if (m != 0) _couplings.Add((other, m));

            // a new coupling reaches into the other winding's branch: the circuit's parts are joined again if need be
            if ((was == 0) != (m == 0)) PendingDiscontinuity = true;
        }

        /// <summary>The magnetic energy in its own inductance (J).</summary>
        public double Energy => 0.5 * Inductance * _iPrev * _iPrev;

        public override int BranchCount => 1;

        private double _factor;   // 2/dt (trapezoidal), 1/dt (backward Euler), 0 (DC)

        public override void BeginStep(StepInfo step)
        {
            base.BeginStep(step);
            if (step.IsDc)
            {
                _factor = 0;
                _req = 0;
                _veq = 0;
                return;
            }

            _factor = step.Trapezoidal ? 2.0 / step.Dt : 1.0 / step.Dt;
            _req = _factor * Inductance;
            _veq = -_req * _iPrev - (step.Trapezoidal ? _vPrev : 0);
            foreach (var (other, m) in _couplings) _veq -= _factor * m * other._iPrev;
        }

        public override void Stamp(StampContext ctx)
        {
            int k = BranchBase;
            ctx.AddBranchCurrent(A, B, k);
            // V(A) − V(B) − (R + Req)·i − Σ Mreq·i_other = Veq − e
            ctx.AddRowNode(k, A, 1.0);
            ctx.AddRowNode(k, B, -1.0);
            ctx.AddMatrix(k, k, -(EffectiveResistance + _req));
            foreach (var (other, m) in _couplings)
                if (other.BranchBase >= 0) ctx.AddMatrix(k, other.BranchBase, -_factor * m);
            ctx.AddRhs(k, _veq - (ctx.IsDc ? 0 : Emf));
        }

        public override void Accept(AcceptContext ctx)
        {
            double i = ctx.Unknown(BranchBase);
            double terminal = ctx.V(A, B);
            _iPrev = i;
            _vPrev = ctx.IsDc ? 0.0 : terminal - EffectiveResistance * i + Emf;   // the inductive part (own and mutual)
            AcceptCopper(terminal, i, ctx);
        }

        public override void Reset()
        {
            base.Reset();
            _iPrev = 0;
            _vPrev = 0;
        }

        public override void Report(ISignalSink sink)
        {
            base.Report(sink);
            sink.Write(Id, "L", Inductance);
            sink.Write(Id, "EMF", Emf);
        }
    }
}
