using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [sigorta-kutusu] A miniature circuit breaker's release (IEC 60898-1), beside its contact (a <see cref="Switch"/>,
    /// its handle: the user opens and closes it as any switch). Two releases open the contact:
    /// <list type="bullet">
    /// <item>thermal, a bimetal warmed by the current: its heat x follows (I/In)² with a time constant of a minute and it
    /// trips at x = 1.3², so it never trips at 1.13 In, trips within the hour at 1.45 In and in 1–60 s at 2.55 In from cold
    /// (the standard's conventional currents) and stays warm a while after a trip;</item>
    /// <item>magnetic, the coil's pull on the current's root-mean-square over the last ten milliseconds: at 4, 7.5 or 15
    /// times its rating for curves B, C and D (the middle of the standard's 3–5, 5–10 and 10–20), so it holds the band's
    /// lower end and opens at its upper end well within 0.1 s.</item>
    /// </list>
    /// The arc chute quenches the arc as it opens: the contact opens clean.
    /// </summary>
    public sealed class BreakerRelease : AnalogDevice
    {
        /// <summary>The bimetal's time constant (s) and where it trips, (I/In)².</summary>
        public const double ThermalTau = 60, ThermalTrip = 1.3 * 1.3;

        /// <summary>The magnetic release's window for the current's root-mean-square (s).</summary>
        public const double MagneticTau = 0.01;

        private double _heat;     // the bimetal's (I/In)², filtered
        private double _square;   // the current's square over the magnetic window (A²)

        public BreakerRelease(string id, Switch contact, double rating, char curve) : base(id)
        {
            Contact = contact;
            Rating = Math.Max(1e-3, rating);
            Curve = char.ToUpperInvariant(curve) is 'B' or 'C' or 'D' ? char.ToUpperInvariant(curve) : 'C';
        }

        public Switch Contact { get; }

        /// <summary>Its rated current In (A).</summary>
        public double Rating { get; }

        /// <summary>'B', 'C' or 'D'.</summary>
        public char Curve { get; }

        /// <summary>The magnetic release's threshold as a multiple of the rating.</summary>
        public double MagneticMultiple => Curve switch { 'B' => 4, 'D' => 15, _ => 7.5 };

        /// <summary>The bimetal's heat as a share of where it trips (0 … 1).</summary>
        public double ThermalShare => Math.Min(1, _heat / ThermalTrip);

        /// <summary>What opened it last: "thermal", "magnetic" or empty.</summary>
        public string TrippedBy { get; private set; } = string.Empty;

        public override void Stamp(StampContext ctx) { }

        /// <summary>[render-yeni-fizik] The bimetal's heat as a share of where it trips, for the run's record.</summary>
        public override void Report(ISignalSink sink) => sink.Write(Id, "HEAT", ThermalShare);

        public override void Reset()
        {
            _heat = _square = 0;
            if (TrippedBy.Length > 0) Contact.Closed = true;   // [yeniden-basla] it opened in the run before; one opened by hand stays so
            TrippedBy = string.Empty;
        }

        public override void Accept(AcceptContext ctx)
        {
            if (ctx.IsDc || ctx.Dt <= 0) return;
            double i = Contact.Closed ? Math.Abs(ctx.V(Contact.A, Contact.B)) / Math.Max(1e-9, Contact.OnResistance) : 0;
            double m = i / Rating;
            _heat += (m * m - _heat) * (1 - Math.Exp(-ctx.Dt / ThermalTau));
            _square += (i * i - _square) * (1 - Math.Exp(-ctx.Dt / MagneticTau));
            if (!Contact.Closed) return;

            string by = Math.Sqrt(_square) >= MagneticMultiple * Rating ? "magnetic" : _heat >= ThermalTrip ? "thermal" : string.Empty;
            if (by.Length == 0) return;
            TrippedBy = by;
            Contact.Closed = false;
            ctx.RequestDiscontinuity();
            bool magnetic = by == "magnetic";
            ctx.Events.Add(new AnalogEvent(ctx.Time, Contact.Id, AnalogEventKind.StateChange, EventCodes.BreakerTripped,
                magnetic ? Invariant($"kısa devrede {i:F1} A ile attı (manyetik, {Curve}{Rating:G3})") : Invariant($"aşırı yükte {i:F2} A ile attı (ısıl, {Curve}{Rating:G3})"),
                magnetic ? Invariant($"tripped on a short circuit at {i:F1} A (magnetic, {Curve}{Rating:G3})") : Invariant($"tripped on an overload at {i:F2} A (thermal, {Curve}{Rating:G3})")));
        }
    }

    /// <summary>
    /// [sigorta-kutusu] A residual-current device's release (IEC 61008-1, type AC), beside its two poles (two
    /// <see cref="Switch"/>es: the line's, which is the handle, and the neutral's, which follows it). It compares the
    /// current going out on the line with the one coming back on the neutral: what does not come back leaks to earth. On
    /// that difference's root-mean-square over ten milliseconds above three quarters of its rated residual current for
    /// twenty milliseconds it opens both poles: it never trips at half its rating, trips at its rating within 300 ms and at
    /// five times it within 40 ms (the standard's limits).
    /// </summary>
    public sealed class ResidualRelease : AnalogDevice
    {
        /// <summary>Its window for the residual's root-mean-square (s), its threshold as a share of the rating, and how long it must stay above (s).</summary>
        public const double Window = 0.01, Threshold = 0.75, Hold = 0.02;

        private double _square;   // the residual's square over the window (A²)
        private double _above;    // how long it has been above the threshold (s)

        public ResidualRelease(string id, Switch line, Switch neutral, double ratedResidual) : base(id)
        {
            Line = line;
            Neutral = neutral;
            RatedResidual = Math.Max(1e-4, ratedResidual);
        }

        public Switch Line { get; }
        public Switch Neutral { get; }

        /// <summary>Its rated residual current IΔn (A): 30 mA protects people.</summary>
        public double RatedResidual { get; }

        /// <summary>The residual current now (A, root-mean-square over its window).</summary>
        public double Residual => Math.Sqrt(_square);

        public override void BeginStep(StepInfo step)
        {
            // one handle: the neutral pole follows the line's
            if (Neutral.Closed != Line.Closed) Neutral.Closed = Line.Closed;
        }

        public override void Stamp(StampContext ctx) { }

        /// <summary>[render-yeni-fizik] The residual current now (A), for the run's record.</summary>
        public override void Report(ISignalSink sink) => sink.Write(Id, "IRES", Residual);

        public override void Reset()
        {
            _square = _above = 0;
            if (_tripped) Line.Closed = Neutral.Closed = true;   // [yeniden-basla]
            _tripped = false;
        }

        private bool _tripped;

        public override void Accept(AcceptContext ctx)
        {
            if (ctx.IsDc || ctx.Dt <= 0) return;
            // what goes out on the line (A → B) less what comes back on the neutral (its B → A)
            double out1 = Line.Closed ? ctx.V(Line.A, Line.B) / Math.Max(1e-9, Line.OnResistance) : 0;
            double back = Neutral.Closed ? ctx.V(Neutral.B, Neutral.A) / Math.Max(1e-9, Neutral.OnResistance) : 0;
            double r = out1 - back;
            _square += (r * r - _square) * (1 - Math.Exp(-ctx.Dt / Window));
            if (!Line.Closed) return;
            _above = Residual >= Threshold * RatedResidual ? _above + ctx.Dt : 0;
            if (_above < Hold) return;
            _above = 0;
            _tripped = true;
            Line.Closed = false;
            Neutral.Closed = false;
            ctx.RequestDiscontinuity();
            ctx.Events.Add(new AnalogEvent(ctx.Time, Line.Id, AnalogEventKind.StateChange, EventCodes.ResidualTripped,
                Invariant($"{Residual * 1000:F0} mA kaçak akımla attı (IΔn {RatedResidual * 1000:G3} mA)"),
                Invariant($"tripped on a {Residual * 1000:F0} mA residual current (IΔn {RatedResidual * 1000:G3} mA)")));
        }
    }
}
