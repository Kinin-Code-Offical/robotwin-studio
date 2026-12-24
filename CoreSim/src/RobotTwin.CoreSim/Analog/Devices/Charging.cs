using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [usbc] Lithium protection board (DW01 + dual FET, or a multi-cell BMS): watches the cell stack and
    /// opens the pack's negative FET on over-discharge, over-charge or over-current, the way the chip on
    /// every protected 18650 / USB-C pack does. The FET's body diode (a separate <see cref="Diode"/>) still
    /// lets a charger push current in after an over-discharge cut, so plugging USB-C revives a flat pack.
    /// It stamps nothing itself: it drives the FET <see cref="Switch"/> between the cells and the pack's −.
    /// </summary>
    public sealed class LithiumProtection : AnalogDevice
    {
        private double _overTime;
        private double _retryAt = double.NaN;

        public LithiumProtection(string id, int cellPlus, int cellMinus, Switch fet, int cells) : base(id)
        {
            CellPlus = cellPlus;
            CellMinus = cellMinus;
            Fet = fet;
            Cells = Math.Max(1, cells);
        }

        public int CellPlus { get; }
        public int CellMinus { get; }
        public Switch Fet { get; }
        public int Cells { get; }

        /// <summary>Per-cell thresholds (DW01A typical).</summary>
        public double OverDischargeV { get; set; } = 2.4;

        public double OverChargeV { get; set; } = 4.28;

        /// <summary>Discharge current that trips the FET after <see cref="OverCurrentDelay"/>.</summary>
        public double OverCurrentA { get; set; } = 3.0;

        public double OverCurrentDelay { get; set; } = 0.01;

        /// <summary>
        /// [bms-gecikme] How long the cell must stay past a voltage threshold before the chip cuts (s; DW01A typical: 80 ms
        /// over-charged, 40 ms over-discharged): a spike of microseconds at a switching edge is not a full or an empty cell.
        /// </summary>
        public double OverChargeDelay { get; set; } = 0.08;

        public double OverDischargeDelay { get; set; } = 0.04;

        /// <summary>
        /// [bms-iki-fet] The charge transistor, in series with <see cref="Fet"/> (the discharge one), each with its body diode
        /// the other way: an over-charged cell is cut from the charger only and still feeds a load through this one's
        /// diode, which is how it comes back. Null: one transistor cuts both ways.
        /// </summary>
        public Switch? ChargeFet { get; set; }

        /// <summary>
        /// [bms-birakma] How long a load must draw through the charge transistor's diode, the cell under its over-charge
        /// voltage, before an over-charged cell is connected again (s; the chip's short delay). A charger with a winding
        /// (a generator) keeps its current for a moment when it is cut and rings across the transistor: read at once as a
        /// load, the cell was connected again 50 µs after the cut and went on being charged.
        /// </summary>
        public double LoadReleaseDelay { get; set; } = 0.01;

        /// <summary>Why the pack is cut off ("" while it conducts).</summary>
        public string Tripped { get; private set; } = string.Empty;

        public double CellVoltage { get; private set; }

        public override void Stamp(StampContext ctx)
        {
        }

        /// <summary>[quiet] When the last step was taken: the over-current delay ends that long after it.</summary>
        private double _acceptedAt = double.NaN;
        private double _lowTime, _highTime;   // [bms-gecikme] how long the cell has been past each voltage threshold
        private double _loadTime;             // [bms-birakma] how long a load has drawn from the over-charged cell

        /// <summary>
        /// [quiet] The over-current delay's end and the retry after a cut: steps end there, so the chip cuts and reconnects
        /// when it would and not at the end of a long step taken while the circuit was at rest.
        /// </summary>
        public override double NextBreakpoint(double time)
        {
            double t = double.PositiveInfinity;
            if (Tripped.Length == 0)
            {
                if (!double.IsNaN(_acceptedAt))
                {
                    if (_overTime > 0) t = Math.Min(t, _acceptedAt + OverCurrentDelay - _overTime);
                    if (_lowTime > 0) t = Math.Min(t, _acceptedAt + OverDischargeDelay - _lowTime);
                    if (_highTime > 0) t = Math.Min(t, _acceptedAt + OverChargeDelay - _highTime);
                }
            }
            else if (!double.IsNaN(_retryAt)) t = _retryAt;
            else if (_loadTime > 0 && !double.IsNaN(_acceptedAt)) t = _acceptedAt + LoadReleaseDelay - _loadTime;
            return t > time ? t : double.PositiveInfinity;
        }

        public override void Reset()
        {
            _overTime = 0;
            _lowTime = 0;
            _highTime = 0;
            _loadTime = 0;
            _acceptedAt = double.NaN;
            _retryAt = double.NaN;
            Tripped = string.Empty;
            Fet.Closed = true;
            if (ChargeFet != null) ChargeFet.Closed = true;
        }

        public override void Accept(AcceptContext ctx)
        {
            CellVoltage = ctx.V(CellPlus, CellMinus) / Cells;
            if (ctx.IsDc) return;
            // Discharge current flows pack − → cell − through the FET (negative Switch current, A = cell −).
            double discharge = -Fet.Current;
            _acceptedAt = ctx.Time;
            if (Tripped.Length == 0)
            {
                string reason = string.Empty, code = string.Empty, english = string.Empty;
                bool full = false;
                _lowTime = CellVoltage < OverDischargeV ? _lowTime + ctx.Dt : 0;     // [bms-gecikme]
                _highTime = CellVoltage > OverChargeV ? _highTime + ctx.Dt : 0;
                if (_lowTime >= OverDischargeDelay - 1e-12)
                {
                    reason = $"aşırı deşarj koruması: hücre {CellVoltage:F2} V";
                    code = EventCodes.BmsOverDischarge;
                    english = Invariant($"over-discharge protection: cell {CellVoltage:F2} V");
                }
                else if (_highTime >= OverChargeDelay - 1e-12)
                {
                    full = true;
                    reason = $"aşırı şarj koruması: hücre {CellVoltage:F2} V";
                    code = EventCodes.BmsOverCharge;
                    english = Invariant($"over-charge protection: cell {CellVoltage:F2} V");
                }
                else
                {
                    _overTime = discharge > OverCurrentA ? _overTime + ctx.Dt : 0;
                    if (_overTime >= OverCurrentDelay - 1e-12)
                    {
                        reason = $"aşırı akım koruması: {discharge:F1} A";
                        code = EventCodes.BmsOverCurrent;
                        english = Invariant($"over-current protection: {discharge:F1} A");
                        _retryAt = ctx.Time + 1.0;
                    }
                }

                if (reason.Length > 0)
                {
                    Tripped = reason;
                    _lowTime = 0;
                    _highTime = 0;
                    (full && ChargeFet != null ? ChargeFet : Fet).Closed = false;   // [bms-iki-fet] a full cell is cut from the charger only
                    ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, code, "koruma devresi kesti: " + reason,
                        "the protection cut the cell off: " + english));
                    ctx.RequestDiscontinuity();
                }

                return;
            }

            // Release: after an over-discharge the chip sleeps until a charger is connected (its current then
            // flows through the FET's body diode, pulling the cell − above the pack −); an overcharge clears
            // once the cell settles; an over-current cut retries after a second.
            bool charger = ctx.V(Fet.A, Fet.B) > 0.3;
            // [bms-iki-fet] a load drawing through the charge transistor's diode, the cell back under the threshold: connected again
            bool load = ChargeFet != null && ctx.V(ChargeFet.B, ChargeFet.A) > 0.3;
            bool overCharged = Tripped.StartsWith("aşırı şarj", StringComparison.Ordinal);
            // [bms-birakma] the cell settled under its release voltage, or a load drawing with the cell under the threshold:
            // steadily for the chip's short delay, not for a half-wave of the ring a winding's cut current makes
            bool calm = CellVoltage < 4.1 || (load && CellVoltage < OverChargeV);
            _loadTime = overCharged && calm ? _loadTime + ctx.Dt : 0;
            bool release = Tripped.StartsWith("aşırı deşarj", StringComparison.Ordinal) ? charger
                : overCharged ? _loadTime >= LoadReleaseDelay - 1e-12
                : !double.IsNaN(_retryAt) && ctx.Time >= _retryAt - 1e-12;
            if (!release) return;
            Tripped = string.Empty;
            _loadTime = 0;
            _overTime = 0;
            _retryAt = double.NaN;
            Fet.Closed = true;
            if (ChargeFet != null) ChargeFet.Closed = true;
            ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.BmsReconnected, "koruma devresi yeniden bağladı",
                "the protection reconnected the cell"));
            ctx.RequestDiscontinuity();
        }

        protected internal override bool ReportsHeat => false;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "VCELL", CellVoltage);
            sink.Write(Id, "ON", Tripped.Length == 0 ? 1.0 : 0.0);
        }
    }
}
