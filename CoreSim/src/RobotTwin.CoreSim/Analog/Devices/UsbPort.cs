using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [usb-portu] A computer's USB port: 5 V behind a power switch. The switch holds the current at its limit (TI's TPS2041B, made for a
    /// 0.5 A port: 1 A into a short, 0.75–1.25 A) and reports it 8 ms later (4–15 ms); the port is then off until the computer turns it
    /// on again (Linux waits 100 ms). Current that comes back into it is not held up. What the switch loses is lost in the computer.
    /// </summary>
    public sealed class UsbPort : VoltageSource
    {
        internal const double Reports = 8e-3, CoolsDown = 0.1;

        /// <summary>How long it has to go on without a cut before it counts as free of the overload (s).</summary>
        internal const double Quiet = 0.5;

        private enum Way { Holds, Limits, Off }

        private Way _way;
        private int _turns;
        private double _since = double.NaN, _on = double.NaN, _freeAt = double.NaN;

        public UsbPort(string id, int plus, int minus, double voltage = 5.0) : base(id, plus, minus, new DcWaveform(voltage)) { }

        /// <summary>The current its switch goes no higher than (A).</summary>
        public double CurrentLimit { get; set; } = 1.0;

        /// <summary>The lasting current the port is made for (A): told of above it. 0: not told of.</summary>
        public double RatedCurrent { get; set; } = 0.5;

        /// <summary>It is off, or was within the last half a second: something still asks for more than its limit.</summary>
        public bool Cuts { get; private set; }

        public bool IsOff => _way == Way.Off;

        public override bool IsNonlinear => true;

        public override void BeginStep(StepInfo step) => _turns = 0;

        public override double NextBreakpoint(double time)
        {
            double next = base.NextBreakpoint(time);
            foreach (double at in new[] { _since + Reports, _on, _freeAt })
                if (at > time && at < next) next = at;
            return next;
        }

        public override void Reset()
        {
            base.Reset();
            _way = Way.Holds;
            _since = _on = _freeAt = double.NaN;
            Cuts = false;
        }

        public override void Repair()
        {
            base.Repair();
            Reset();
        }

        private Way Next(double current, double volts, double open) =>
            _way == Way.Limits ? volts > open - SeriesResistance * CurrentLimit ? Way.Holds : Way.Limits
            : current > CurrentLimit ? Way.Limits : Way.Holds;

        public override void Stamp(StampContext ctx)
        {
            int k = BranchBase;
            if (_way != Way.Off)
            {
                var next = Next(-ctx.Unknown(k), ctx.V(Plus) - ctx.V(Minus), SourceVoltage(ctx.Time) * ctx.SourceScale);
                if (next != _way && (ctx.IsDc || _turns++ < 8))
                {
                    _way = next;
                    ctx.LimitingApplied = true;
                }
            }

            if (_way == Way.Holds)
            {
                base.Stamp(ctx);
                return;
            }

            ctx.AddConductance(Plus, Minus, ctx.Gmin);
            ctx.AddBranchCurrent(Plus, Minus, k);
            ctx.AddMatrix(k, k, 1.0);
            if (_way == Way.Limits) ctx.AddRhs(k, -CurrentLimit);
        }

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes) =>
            _way == Way.Off || Next(-ctx.Unknown(BranchBase), ctx.V(Plus) - ctx.V(Minus), SourceVoltage(ctx.Time)) == _way;

        public override void Accept(AcceptContext ctx)
        {
            base.Accept(ctx);
            if (ctx.IsDc) return;
            const double sameTime = 1e-12;
            if (_way == Way.Off)
            {
                if (ctx.Time < _on - sameTime) return;
                _way = Way.Holds;
                _since = _on = double.NaN;
                _freeAt = ctx.Time + Quiet;
                ctx.RequestDiscontinuity();
                return;
            }

            if (_way == Way.Limits)
            {
                if (double.IsNaN(_since)) _since = ctx.Time - ctx.Dt;
                if (ctx.Time < _since + Reports - sameTime) return;
                _way = Way.Off;
                _on = ctx.Time + CoolsDown;
                _since = _freeAt = double.NaN;
                ctx.RequestDiscontinuity();
                if (Cuts) return;   // told already, and still so
                Cuts = true;
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.UsbPortOff,
                    Invariant($"USB portu kapandı: yük {CurrentLimit:G3} A sınırından fazlasını istedi, {CoolsDown:G2} s sonra yeniden denenecek"),
                    Invariant($"the USB port turned off: its load asked for more than the limit of {CurrentLimit:G3} A; it is tried again after {CoolsDown:G2} s")));
                return;
            }

            _since = double.NaN;
            if (!Cuts || ctx.Time < _freeAt - sameTime) return;
            Cuts = false;
            _freeAt = double.NaN;
            ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.UsbPortOn, "USB portu yeniden besliyor", "the USB port feeds its load again"));
        }
    }
}
