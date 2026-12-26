using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [ptc-sigorta] A resettable fuse (a polymer PTC). Its core, a polymer full of carbon, conducts through chains the carbon
    /// makes; its own current warms it, and near 125 °C the polymer's crystals melt, it swells and the chains part: its
    /// resistance climbs by tens of thousands. What little then flows keeps it hot, so it stays tripped until its supply or its
    /// load is taken away, cools and conducts again. Nothing of it wears out here.
    /// <para>
    /// Two bodies carry its heat: the core, which a short circuit heats alone, and the rest of it (its foils, pads and coat),
    /// which a small overload has to warm along. Both come from its maker's typical time-to-trip curve (Bourns, MF-R radial
    /// and MF-MSMF surface-mount), its loss to the air from the power it takes while tripped, its resistance from the sheet's
    /// least and greatest. Its holding current at any temperature follows from these and is not put in.
    /// </para>
    /// </summary>
    public sealed class ResettableFuse : Resistor
    {
        /// <summary>The core's resistance against its value at 23 °C: a slow rise (per kelvin), then <see cref="Decades"/> tens around <see cref="Melts"/> °C.</summary>
        internal const double Rise = 0.012, Decades = 5, Melts = 125, Reference = 23;

        /// <summary>The core's temperature (°C) it counts as tripped at, and the one it counts as conducting again at.</summary>
        internal const double TripsAt = 110, ResetsAt = 80;

        /// <summary>How far over its highest voltage a tripped one breaks through: a sheet gives what it is sure to bear.</summary>
        internal const double GivesIn = 1.15;

        /// <summary>
        /// The MF-R series: hold current (A), resistance at 23 °C (Ω, the geometric mean of the sheet's least and greatest), power
        /// while tripped (W), then the core's and the rest's heat capacity (J/K) and the link between them (W/K), fitted to the
        /// sheet's typical curve from 3 ms to 15 s, behind its highest voltage and until the current is down to a half.
        /// </summary>
        private static readonly double[][] Radials =
        {
            new[] { 0.10, 3.354, 0.38, 0.0037, 0.033, 0.237 },
            new[] { 0.20, 2.064, 0.40, 0.0097, 0.100, 0.504 },
            new[] { 0.30, 1.017, 0.50, 0.0119, 0.101, 0.646 },
            new[] { 0.50, 0.562, 0.75, 0.0234, 0.155, 1.095 },
            new[] { 0.75, 0.268, 0.90, 0.0498, 0.200, 0.653 },
            new[] { 1.10, 0.134, 0.70, 0.0417, 0.386, 0.529 },
            new[] { 1.60, 0.0760, 0.90, 0.102, 0.756, 0.358 },
            new[] { 2.50, 0.0346, 1.20, 0.159, 0.944, 0.381 },
            new[] { 4.00, 0.0173, 2.50, 0.265, 0.863, 0.290 },
            new[] { 7.00, 0.0100, 3.80, 0.702, 2.74, 0.141 },
            new[] { 9.00, 0.00707, 4.20, 0.875, 4.48, 0.210 }
        };

        private readonly double _core, _link, _spread;   // the core's heat capacity (J/K), its link to the rest (W/K), how sharply it melts (K)
        private double _temp = double.NaN;      // the core (°C)
        private double _rate;                   // how fast it warms (K/s)
        private double _acceptedAt = double.NaN;

        private ResettableFuse(string id, int a, int b, double hold, double maxVoltage, double r23, double tripped, double core, double rest, double link, double spread)
            : base(id, a, b, r23)
        {
            Hold = hold;
            MaxVoltage = maxVoltage;
            _core = core;
            _link = link;
            _spread = spread;
            // from the core to the room in the long run: the power it takes while tripped over the rise it keeps
            Thermal = new ThermalState((Melts - Reference) / tripped - 1 / link, rest);
        }

        /// <summary>The surface-mount 0.5 A one on the Uno's and the Nano's USB supply (MF-MSMF050: 15 V, 0.15–1.0 Ω, 0.8 W tripped).</summary>
        public static ResettableFuse Msmf050(string id, int a, int b) =>
            new ResettableFuse(id, a, b, 0.5, 15, 0.387, 0.8, 0.0047, 0.156, 0.0952, 5);

        /// <summary>A radial one of the MF-R series by its hold current; between two of the series' its values lie between theirs.</summary>
        public static ResettableFuse Radial(string id, int a, int b, double hold)
        {
            hold = Math.Max(1e-3, hold);
            int k = 0;
            while (k < Radials.Length - 2 && hold > Radials[k + 1][0]) k++;
            double[] low = Radials[k], high = Radials[k + 1];
            double t = Math.Log(hold / low[0]) / Math.Log(high[0] / low[0]);
            double At(int i) => low[i] * Math.Pow(high[i] / low[i], t);
            return new ResettableFuse(id, a, b, hold, hold <= 0.9 ? 60 : hold <= 9 ? 30 : 16, At(1), At(2), At(3), At(4), At(5), 8);
        }

        /// <summary>The current it is sure to carry for good at 23 °C (A).</summary>
        public double Hold { get; }

        /// <summary>The highest voltage it bears while tripped (V).</summary>
        public double MaxVoltage { get; }

        /// <summary>Its core's temperature (°C); <see cref="Resistor.Thermal"/> is the rest of it.</summary>
        public double CoreC => double.IsNaN(_temp) ? Reference : _temp;

        /// <summary>It is hot and its resistance high: it lets next to nothing through.</summary>
        public bool Tripped { get; private set; }

        /// <summary>What it conducts with at a core temperature, against its resistance at 23 °C.</summary>
        internal double Against(double coreC) =>
            Math.Exp(Rise * (Math.Min(coreC, 150) - Reference)) * Math.Pow(10, Decades * (Molten(coreC) - Molten(Reference)));

        private double Molten(double t) => 1 / (1 + Math.Exp(-(t - Melts) / _spread));

        protected override double NominalResistance() => Resistance * Against(CoreC);

        public override void Setup(AnalogCircuit circuit)
        {
        }

        public override void Reset()
        {
            base.Reset();
            _temp = double.NaN;
            _acceptedAt = double.NaN;
            _rate = 0;
            Tripped = false;
        }

        public override void Repair()
        {
            base.Repair();
            Reset();
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(A, B);
            Current = Voltage / EffectiveResistance;
            Power = Voltage * Current;
            var rest = Thermal!;
            if (ctx.IsDc || ctx.Dt <= 0 || IsFailed) return;
            if (!rest.Initialized || double.IsNaN(_temp))
            {
                double room = double.IsNaN(rest.AmbientOverride) ? ctx.AmbientTempC : rest.AmbientOverride;
                rest.Reset(room);
                _temp = room;
            }

            _acceptedAt = ctx.Time;
            double was = _temp;
            // the core over the step at the power the circuit gave it, the rest standing at what it was
            double hot = rest.TemperatureC + Power / _link;
            _temp = hot + (_temp - hot) * Math.Exp(-ctx.Dt * _link / _core);
            // what left the core for the rest: all it was given but for what warmed it
            rest.Advance(Power - (_temp - was) * _core / ctx.Dt, ctx.Dt, ctx.AmbientTempC);
            _rate = (Power - _link * (_temp - rest.TemperatureC)) / _core;

            if (!Tripped && _temp >= TripsAt)
            {
                Tripped = true;
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.FuseTripped,
                    Invariant($"ısındı ve akımı kesti (anma {Hold:G3} A); soğuyunca yeniden iletir"),
                    Invariant($"warmed up and cut the current off (rated {Hold:G3} A); it conducts again once it is cold")));
            }
            else if (Tripped && _temp <= ResetsAt)
            {
                Tripped = false;
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.FuseReset,
                    "soğudu, yeniden iletiyor", "cooled down and conducts again"));
            }

            if (ctx.EnableDamage && Tripped && Math.Abs(Voltage) > GivesIn * MaxVoltage)
            {
                Fail(FailureMode.Open, EventCodes.FuseBlown, Invariant($"atmışken üstünde {Math.Abs(Voltage):F1} V kaldı ve yandı (en çok {MaxVoltage:G3} V)"),
                    Invariant($"burnt with {Math.Abs(Voltage):F1} V left across it while tripped (at most {MaxVoltage:G3} V)"), ctx);
            }
        }

        /// <summary>
        /// Its resistance goes with its temperature, and the circuit sees it once a step: a step is no longer than the core takes to
        /// warm by five kelvin while cold, and by one near its trip, where a kelvin changes the resistance by up to three quarters.
        /// </summary>
        public override double NextBreakpoint(double time)
        {
            if (IsFailed || double.IsNaN(_acceptedAt)) return double.PositiveInfinity;
            double most = _temp > 70 ? 1 : 5, step = double.PositiveInfinity;
            if (Math.Abs(_rate) > 0) step = most / Math.Abs(_rate);
            if (_temp > 90)
            {
                double s = Molten(_temp), steep = Math.Log(10) * Decades * s * (1 - s) / _spread;   // of the resistance's logarithm, per kelvin
                step = Math.Min(step, 0.5 * _core / (_link + steep * Math.Abs(Power)));
            }

            return Math.Max(_acceptedAt + step, time + 1e-6);
        }
    }
}
