using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [cip-besleme] A microcontroller as a load on its supply. Above its datasheet's highest supply it is told of; where that is
    /// passed by a wide margin its transistors break through, and what is left of it lies across the supply: its program is over.
    /// </summary>
    public class ChipLoad : AnalogDevice
    {
        /// <summary>How far over its highest supply it gives in: a sheet's absolute maximum is what it is sure to bear.</summary>
        internal const double GivesIn = 1.15;

        /// <summary>How long it has to be over (s): a shorter spike's energy goes into the chip's own clamps and the board's capacitors.</summary>
        internal const double Bears = 1e-3;

        /// <summary>What a broken-through chip is between its supply pins (Ω): it draws half an ampere from 5 V and gets hot. No sheet gives it.</summary>
        internal const double Remains = 10;

        private double _current, _over;

        public ChipLoad(string id, int vdd, int ground, double nominalVoltage, double current) : base(id)
        {
            Vdd = vdd;
            Ground = ground;
            NominalVoltage = nominalVoltage;
            _current = Math.Max(0.0, current);
        }

        public int Vdd { get; }
        public int Ground { get; }

        /// <summary>The chip's name, as its board's sheet has it.</summary>
        public string Chip { get; set; } = string.Empty;

        /// <summary>The highest supply its datasheet lets it have (V, the absolute maximum); 0: not known, not judged.</summary>
        public double MaxSupply { get; set; }

        /// <summary>Supply voltage at which <see cref="Current"/> is drawn (the load is resistive around it).</summary>
        public double NominalVoltage { get; set; }

        /// <summary>Current drawn at <see cref="NominalVoltage"/>, in amperes.</summary>
        public double Current
        {
            get => _current;
            set
            {
                double v = Math.Max(0.0, value);
                if (Math.Abs(v - _current) < 1e-12) return;
                _current = v;
                PendingDiscontinuity = true;
            }
        }

        public double SupplyVoltage { get; private set; } = double.NaN;
        public double SupplyCurrent { get; private set; }

        public override void Reset() => _over = 0;

        /// <summary>A new chip.</summary>
        public override void Repair()
        {
            base.Repair();
            _over = 0;
        }

        public override void Stamp(StampContext ctx) => ctx.AddConductance(Vdd, Ground, IsFailed ? 1 / Remains : _current / NominalVoltage);

        public override void Accept(AcceptContext ctx)
        {
            SupplyVoltage = ctx.V(Vdd, Ground);
            SupplyCurrent = IsFailed ? SupplyVoltage / Remains : SupplyVoltage * _current / NominalVoltage;
            if (ctx.IsDc || IsFailed || !(MaxSupply > 0)) return;
            _over = SupplyVoltage > GivesIn * MaxSupply ? _over + ctx.Dt : 0;
            if (!ctx.EnableDamage || _over < Bears) return;
            Fail(FailureMode.Short, EventCodes.ChipOvervoltage, $"{Chip} beslemesinde {SupplyVoltage:F1} V (en çok {MaxSupply:G3} V): çip yandı, programı durdu",
                Invariant($"{SupplyVoltage:F1} V on the {Chip}'s supply (at most {MaxSupply:G3} V): the chip burnt out and its program stopped"), ctx);
        }

        protected internal override double HeatNow => double.IsFinite(SupplyVoltage) ? SupplyVoltage * SupplyCurrent : 0;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "VDD", SupplyVoltage);
            sink.Write(Id, "I", SupplyCurrent);
            // [cf-enerji-defteri] what it draws it turns into heat (a radio's few milliwatts aside): 0.26 W idle on 3.3 V
            if (double.IsFinite(SupplyVoltage)) sink.Write(Id, "P", SupplyVoltage * SupplyCurrent);
        }
    }
}
