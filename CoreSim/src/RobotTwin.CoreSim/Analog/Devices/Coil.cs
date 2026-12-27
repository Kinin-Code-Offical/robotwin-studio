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
    public class Coil : Resistor, IWinding
    {
        private double _iPrev, _vPrev, _req, _veq;
        private WindingCharge _through;
        private readonly List<(IWinding Other, double M)> _couplings = new List<(IWinding, double)>();

        public Coil(string id, int a, int b, double resistance, double inductance) : base(id, a, b, resistance)
        {
            Inductance = inductance;
        }

        /// <summary>Its inductance now (H).</summary>
        public double Inductance { get; set; }

        /// <summary>[bobin-sozu] The voltage it is wound for (V), held within a tenth; 0 when it is wound for a current.</summary>
        public double RatedVoltage { get; set; }

        /// <summary>[bobin-sozu] Its enamel gave way: told as the winding it is.</summary>
        protected override void Burn(AcceptContext ctx) =>
            Fail(FailureMode.Open, EventCodes.InductorBurnt, $"bobini {Thermal!.TemperatureC:F0} °C'de yandı ({Math.Abs(Voltage):F1} V{(RatedVoltage > 0 ? $", anma {RatedVoltage:G3} V" : string.Empty)})",
                FormattableString.Invariant($"its coil burnt out at {Thermal.TemperatureC:F0} °C ({Math.Abs(Voltage):F1} V") + (RatedVoltage > 0 ? FormattableString.Invariant($", rated {RatedVoltage:G3} V)") : ")"), ctx);

        /// <summary>The voltage induced in it from outside now (V), driving current from A to B through it.</summary>
        public double Emf { get; set; }

        /// <summary>The mutual inductances (H) to the windings it is coupled with, each held on both sides.</summary>
        public IReadOnlyList<(IWinding Other, double M)> Couplings => _couplings;

        /// <summary>Its current at the last accepted step (A).</summary>
        public double PreviousCurrent => _iPrev;

        public double TakeMeanCurrent() => _through.TakeMean(_iPrev);

        /// <summary>Sets the mutual inductance between two windings (both sides; 0 removes it).</summary>
        public static void Couple(IWinding a, IWinding b, double m) => Winding.Couple(a, b, m);

        public void SetMutual(IWinding other, double m)
        {
            // a new coupling reaches into the other winding's branch: the circuit's parts are joined again if need be
            if (Winding.Set(_couplings, other, m)) PendingDiscontinuity = true;
        }

        /// <summary>The magnetic energy in its own inductance (J).</summary>
        public double Energy => 0.5 * Inductance * _iPrev * _iPrev;

        internal override double Stored => Energy + Winding.Shared(_couplings, _iPrev);

        public override int BranchCount => 1;
        public override bool IntegratesInBranches => true;   // [durum-hata] its current

        private double _factor;   // 2/dt (trapezoidal), 1/dt (backward Euler), 0 (DC)

        public override void BeginStep(StepInfo step)
        {
            base.BeginStep(step);
            _through.Begin(step);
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
            foreach (var (other, m) in _couplings) _veq -= _factor * m * other.PreviousCurrent;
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
            double inductive = terminal - EffectiveResistance * i + Emf;   // its own and the mutual part
            _through.Accept(_iPrev, i);
            if (!ctx.IsDc && !ctx.Trapezoidal) ctx.Damped += 0.5 * (i - _iPrev) * inductive * ctx.Dt;
            _iPrev = i;
            _vPrev = ctx.IsDc ? 0.0 : inductive;
            AcceptCopper(terminal, i, ctx);
        }

        public override void Reset()
        {
            base.Reset();
            _through = default;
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
