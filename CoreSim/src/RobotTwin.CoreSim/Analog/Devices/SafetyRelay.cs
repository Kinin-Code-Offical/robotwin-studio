using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>The state a safety relay is in.</summary>
    public enum SafetyRelayState
    {
        /// <summary>No supply (or below its undervoltage limit).</summary>
        Off,

        /// <summary>Powered, its safety contacts open: waiting for both channels closed and a reset.</summary>
        Ready,

        /// <summary>Both channels closed and reset: its safety contacts closed.</summary>
        On,

        /// <summary>The channels disagreed for longer than their simultaneity time (a welded or broken contact, a cross fault):
        /// locked out until both channels open.</summary>
        Fault
    }

    /// <summary>
    /// [d9-6] A dual-channel emergency stop / guard door safety relay (category 4, PL e; the PNOZ X2.8P's terminals). A1/A2 its
    /// 24 V supply (about 2 W); S11 and S21 feed its two input channels through the emergency stop's or the door switch's NC
    /// contacts back to S12 and S22; S33–S34 its monitored reset: the outputs close on the reset button's release (its falling
    /// edge), after both channels have closed, so a button jammed down or bridged never restarts the machine. Either channel
    /// opening drops the safety contacts 13–14 and 23–24 within its release time; 31–32 is the NC auxiliary contact a PLC reads.
    /// Channels that disagree for longer than the simultaneity time lock it out until both open again (a contact that welded
    /// shut is found on the next demand). Its contacts are <see cref="Switch"/> devices of the same part, set here.
    /// </summary>
    public sealed class SafetyRelay : AnalogDevice
    {
        public SafetyRelay(string id, int a1, int a2, int s11, int s12, int s21, int s22, int s33, int s34, Switch k13, Switch k23, Switch k31) : base(id)
        {
            A1 = a1;
            A2 = a2;
            S11 = s11;
            S12 = s12;
            S21 = s21;
            S22 = s22;
            S33 = s33;
            S34 = s34;
            Contact13 = k13;
            Contact23 = k23;
            Contact31 = k31;
        }

        public int A1 { get; }
        public int A2 { get; }
        public int S11 { get; }
        public int S12 { get; }
        public int S21 { get; }
        public int S22 { get; }
        public int S33 { get; }
        public int S34 { get; }
        public Switch Contact13 { get; }
        public Switch Contact23 { get; }
        public Switch Contact31 { get; }

        /// <summary>Rated supply (V) and its draw at it (W).</summary>
        public double RatedVoltage { get; set; } = 24;

        public double Power { get; set; } = 2.0;

        /// <summary>Below this share of the rated supply it is off (its relays drop out).</summary>
        public double Undervoltage { get; set; } = 0.75;

        /// <summary>The inputs' resistance to A2 (Ω) and the feeds' series resistance from A1 (Ω).</summary>
        public double InputResistance { get; set; } = 4700;

        public double FeedResistance { get; set; } = 100;

        /// <summary>How long the safety contacts take to open after a channel opens, and to close after the reset (s).</summary>
        public double ReleaseTime { get; set; } = 0.020;

        public double OperateTime { get; set; } = 0.030;

        /// <summary>How long the two channels may disagree before it locks out (s).</summary>
        public double SimultaneityTime { get; set; } = 0.5;

        public SafetyRelayState State { get; private set; } = SafetyRelayState.Off;

        /// <summary>What it turns into heat (W): its supply's draw and its input circuit's resistors.</summary>
        public double Dissipation { get; private set; }

        public bool Channel1 { get; private set; }
        public bool Channel2 { get; private set; }
        public bool ResetPressed { get; private set; }

        private bool _armed;           // both channels closed with the reset not held: a release of it may start it
        private bool _resetSeenOpen;   // the reset was open after the channels closed (a jammed button never arms it)
        private double _pullAt = double.NaN, _dropAt = double.NaN, _apartSince = double.NaN;

        public override void Reset()
        {
            State = SafetyRelayState.Off;
            Channel1 = Channel2 = ResetPressed = _armed = _resetSeenOpen = false;
            Dissipation = 0;
            _pullAt = _dropAt = _apartSince = double.NaN;
            SetContacts(false);
        }

        public override void Stamp(StampContext ctx)
        {
            double r = RatedVoltage * RatedVoltage / Math.Max(0.01, Power);
            ctx.AddConductance(A1, A2, 1.0 / r);
            // the input circuit: each feed from A1 behind its resistor, each input to A2 through its own
            foreach (int feed in new[] { S11, S21, S33 })
                if (feed >= 0) ctx.AddConductance(A1, feed, 1.0 / FeedResistance);
            foreach (int input in new[] { S12, S22, S34 })
                if (input >= 0) ctx.AddConductance(input, A2, 1.0 / InputResistance);
        }

        public override void Accept(AcceptContext ctx)
        {
            double supply = ctx.V(A1, A2);
            // [cf-enerji-defteri] its electronics' draw and the input circuit's resistors become heat in its housing
            double heat = supply * supply * Math.Max(0.01, Power) / (RatedVoltage * RatedVoltage);
            foreach (int feed in new[] { S11, S21, S33 })
                if (feed >= 0) heat += ctx.V(A1, feed) * ctx.V(A1, feed) / FeedResistance;
            foreach (int input in new[] { S12, S22, S34 })
                if (input >= 0) heat += ctx.V(input, A2) * ctx.V(input, A2) / InputResistance;
            Dissipation = heat;
            bool High(int pin) => pin >= 0 && ctx.V(pin, A2) > 0.6 * Math.Max(1, supply);
            Channel1 = High(S12);
            Channel2 = High(S22);
            bool reset = High(S34);
            bool resetReleased = ResetPressed && !reset;
            ResetPressed = reset;
            if (ctx.IsDc) return;
            double t = ctx.Time;

            var before = State;
            if (supply < Undervoltage * RatedVoltage)
            {
                State = SafetyRelayState.Off;
                _armed = _resetSeenOpen = false;
                _pullAt = _dropAt = double.NaN;
                SetContacts(false);
                Changed(before, ctx);
                return;
            }

            if (State == SafetyRelayState.Off) State = SafetyRelayState.Ready;

            // the channels must move together: apart for longer than the simultaneity time is a fault until both open
            if (Channel1 != Channel2)
            {
                if (double.IsNaN(_apartSince)) _apartSince = t;
                if (t - _apartSince > SimultaneityTime) State = SafetyRelayState.Fault;
            }
            else
            {
                _apartSince = double.NaN;
            }

            if (State == SafetyRelayState.Fault)
            {
                _pullAt = double.NaN;
                if (!Channel1 && !Channel2)
                {
                    State = SafetyRelayState.Ready;
                    _armed = _resetSeenOpen = false;
                }
            }

            bool both = Channel1 && Channel2;
            if (State == SafetyRelayState.On && !both)
            {
                // a channel opened: the contacts drop after the release time
                if (double.IsNaN(_dropAt)) _dropAt = t + ReleaseTime;
            }

            if (!double.IsNaN(_dropAt) && t >= _dropAt - 1e-12)
            {
                _dropAt = double.NaN;
                if (State == SafetyRelayState.On) State = SafetyRelayState.Ready;
                _armed = _resetSeenOpen = false;
            }

            if (State == SafetyRelayState.Ready)
            {
                if (!both)
                {
                    _armed = _resetSeenOpen = false;
                    _pullAt = double.NaN;
                }
                else
                {
                    if (!reset) _resetSeenOpen = true;
                    if (reset && _resetSeenOpen) _armed = true;   // pressed after the channels closed and it was seen open
                    if (resetReleased && _armed && double.IsNaN(_pullAt)) _pullAt = t + OperateTime;
                }

                if (!double.IsNaN(_pullAt) && t >= _pullAt - 1e-12)
                {
                    _pullAt = double.NaN;
                    State = SafetyRelayState.On;
                }
            }

            SetContacts(State == SafetyRelayState.On);
            Changed(before, ctx);
        }

        public override double NextBreakpoint(double time)
        {
            double next = double.PositiveInfinity;
            if (!double.IsNaN(_pullAt) && _pullAt > time) next = Math.Min(next, _pullAt);
            if (!double.IsNaN(_dropAt) && _dropAt > time) next = Math.Min(next, _dropAt);
            if (!double.IsNaN(_apartSince) && _apartSince + SimultaneityTime > time) next = Math.Min(next, _apartSince + SimultaneityTime + 1e-6);
            return next;
        }

        private void SetContacts(bool on)
        {
            if (Contact13.Closed != on) Contact13.Closed = on;
            if (Contact23.Closed != on) Contact23.Closed = on;
            if (Contact31.Closed == on) Contact31.Closed = !on;
        }

        private void Changed(SafetyRelayState before, AcceptContext ctx)
        {
            if (State == before) return;
            ctx.RequestDiscontinuity();
            if (State == SafetyRelayState.On)
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.SafetyRelayOn,
                    "emniyet rölesi kapandı: makine çalışabilir", "safety relay on: the machine may run"));
            else if (State == SafetyRelayState.Fault)
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.SafetyRelayFault,
                    Invariant($"emniyet rölesi kilitlendi: iki kanal {SimultaneityTime:0.##} s'den uzun ayrı (kaynamış ya da kopmuş kontak); iki kanal da açılınca sıfırlanır"),
                    Invariant($"safety relay locked out: its channels disagreed for over {SimultaneityTime:0.##} s (a welded or broken contact); both must open to clear it")));
            else if (before == SafetyRelayState.On)
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.SafetyRelayOpened,
                    "emniyet rölesi açıldı: güvenlik zinciri kesildi", "safety relay opened: the safety chain broke"));
        }

        protected internal override double HeatNow => Dissipation;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "STATE", (double)State);
            sink.Write(Id, "CH1", Channel1 ? 1 : 0);
            sink.Write(Id, "CH2", Channel2 ? 1 : 0);
            sink.Write(Id, "RESET", ResetPressed ? 1 : 0);
            sink.Write(Id, "PLOSS", Dissipation);
        }
    }
}
