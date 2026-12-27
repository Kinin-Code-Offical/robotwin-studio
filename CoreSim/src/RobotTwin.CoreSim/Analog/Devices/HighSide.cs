using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [pnp-cikis] What a PLC's and an industrial sensor's 24 V output is ("PNP"): a switch from the supply that only gives. Off, it leaves its
    /// pin free, so outputs may be joined; on, it holds the current at its limit, turns off when it is too hot and tries again as it cools.
    /// A coil it lets go of pulls the pin down until the switch holds it, <see cref="ClampVolts"/> under the supply. After ST's VNI8200XP
    /// (DS11044), an eight-channel switch made for such outputs.
    /// </summary>
    public sealed class HighSide
    {
        /// <summary>What leads a switched off output's pin to ground (S): 2 µA and at most 1 V in the sheet.</summary>
        internal const double Leak = 2e-6;

        /// <summary>How long it has to go on without a cut before it counts as free of the overload (s).</summary>
        internal const double Quiet = 0.5;

        /// <summary>From its chip to its board's copper, fig. 18 on its smallest pads (K/W, s), and what the rest holds (J/K).</summary>
        internal static readonly PackageHeat Package = new PackageHeat(1.84, (5.2, 4.3e-3), (7.3, 0.076), (15.2, 5.5));
        internal const double PackageResistance = 58.4;

        private const double ClampOhms = 1.0, SoonestLook = 1e-6;

        private enum Way { Open, Through, Limits, Clamps, Back }

        private Way _way;
        private bool _hot;
        private int _turns;
        private double _was = double.NaN, _look = double.NaN, _freeAt = double.NaN;

        /// <summary>The current it goes no higher than (A).</summary>
        public double CurrentLimit { get; set; } = 1.1;

        /// <summary>How far under the supply it lets a coil pull its pin (V).</summary>
        public double ClampVolts { get; set; } = 50.0;

        /// <summary>The temperatures it turns off at and tries again at, and the one that burns it (°C).</summary>
        public double OffC { get; set; } = 180.0;
        public double OnC { get; set; } = 160.0;
        public double BurntC { get; set; } = 250.0;

        public ThermalState Thermal { get; } = new ThermalState(PackageResistance, Package.BodyCapacity) { Package = Package };

        /// <summary>It has turned itself off now, too hot.</summary>
        public bool IsOff => _hot;

        /// <summary>It is off, or was within the last half a second: its load still asks for more than it can give.</summary>
        public bool Cuts { get; private set; }

        internal void Reset()
        {
            _way = Way.Open;
            _hot = Cuts = false;
            _was = _look = _freeAt = double.NaN;
            Thermal.Reset(25.0);
        }

        internal void BeginStep() => _turns = 0;

        internal double NextBreakpoint(double time) => _look > time + 1e-9 ? _look : double.PositiveInfinity;

        /// <summary>Where on its curve it is with <paramref name="volts"/> across it, from the supply to the pin.</summary>
        private Way Of(double volts, bool on, double ohms) =>
            on && !_hot ? volts > CurrentLimit * ohms ? Way.Limits : Way.Through
            : volts > ClampVolts ? Way.Clamps : volts < -BodyDiode.Drop ? Way.Back : Way.Open;

        internal bool Holds(double volts, bool on, double ohms) => Of(volts, on, ohms) == _way;

        internal double Current(double volts, double ohms) => _way switch
        {
            Way.Through => volts / ohms,
            Way.Limits => CurrentLimit,
            Way.Clamps => (volts - ClampVolts) / ClampOhms,
            Way.Back => (volts + BodyDiode.Drop) / BodyDiode.Resistance,
            _ => 0.0
        };

        internal void Stamp(StampContext ctx, int supply, int pin, int ground, bool on, double ohms)
        {
            ctx.AddConductance(pin, ground, Leak);
            var next = Of(ctx.V(supply) - ctx.V(pin), on, ohms);
            // told to turn, or back to where it cannot give energy ([diyot-kapali]): at any time; further out only so often in a step
            bool told = (on && !_hot) != (_way == Way.Through || _way == Way.Limits);
            if (next != _way && (ctx.IsDc || told || next == Way.Open || next == Way.Through || _turns < 8))
            {
                _way = next;
                _turns++;
                ctx.LimitingApplied = true;
            }

            switch (_way)
            {
                case Way.Through:
                    ctx.AddConductance(supply, pin, 1.0 / ohms);
                    break;
                case Way.Limits:
                    ctx.AddConductance(supply, pin, ctx.Gmin);
                    ctx.AddCurrent(supply, pin, CurrentLimit);
                    break;
                case Way.Clamps:
                    ctx.AddConductance(supply, pin, 1.0 / ClampOhms);
                    ctx.AddCurrent(supply, pin, -ClampVolts / ClampOhms);
                    break;
                case Way.Back:
                    ctx.AddConductance(supply, pin, 1.0 / BodyDiode.Resistance);
                    ctx.AddCurrent(supply, pin, BodyDiode.Drop / BodyDiode.Resistance);
                    break;
            }
        }

        /// <summary>Warms it by what it lost in the step and turns it off or on. True when it burnt out.</summary>
        internal bool Accept(AcceptContext ctx, string id, double power, bool on)
        {
            Thermal.Advance(power, ctx.Dt, ctx.AmbientTempC);
            double t = Thermal.TemperatureC, rate = ctx.Dt > 0 && !double.IsNaN(_was) ? (t - _was) / ctx.Dt : 0.0, soon = t + rate * SoonestLook;
            _was = t;
            if (!_hot && soon >= OffC)
            {
                _hot = true;
                _freeAt = double.NaN;
                ctx.RequestDiscontinuity();
                if (!Cuts)
                {
                    Cuts = true;
                    ctx.Events.Add(new AnalogEvent(ctx.Time, id, AnalogEventKind.Warning, EventCodes.OutputOff,
                        Invariant($"çıkış kendini kapattı: {CurrentLimit:G3} A sınırında {t:F0} °C'ye ısındı, soğudukça yeniden dener"),
                        Invariant($"the output turned itself off: held at its limit of {CurrentLimit:G3} A it got {t:F0} °C hot; it tries again as it cools")));
                }
            }
            else if (_hot && soon <= OnC)
            {
                _hot = false;
                _freeAt = ctx.Time + Quiet;
                ctx.RequestDiscontinuity();
            }
            else if (Cuts && ctx.Time >= _freeAt)
            {
                Cuts = false;
                _freeAt = double.NaN;
                if (on) ctx.Events.Add(new AnalogEvent(ctx.Time, id, AnalogEventKind.StateChange, EventCodes.OutputOn, "çıkış yeniden veriyor", "the output feeds its load again"));
            }

            // it slows on its way there, so a straight line comes too early and is drawn again, until it is there to the microsecond
            double left = (_hot ? OnC : OffC) - t;
            _look = left * rate > 0 ? ctx.Time + Math.Max(SoonestLook, left / rate) : double.NaN;
            return ctx.EnableDamage && t >= BurntC;
        }
    }
}
