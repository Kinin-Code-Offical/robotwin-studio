using System;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[cf-akiskan-guc] A machine's motor fed from the circuit through its L and N pins.</summary>
    public sealed class MotorSupply
    {
        internal MotorLoad Load = null!;
        internal double StartedAt = double.NaN, RetryAt;
        internal bool Said;

        /// <summary>The power the motor draws from its supply now (W) and the supply's RMS voltage at it (V).</summary>
        public double Watts => Load.Power;

        public double SupplyRms => Load.SupplyRms;
    }

    /// <summary>
    /// [cf-akiskan-guc] A compressor's or a hydraulic unit's motor on a real supply: with L and N wired it draws its power
    /// from the circuit (five times its running power for the first 0.3 s, as a motor's locked-rotor current does), so a
    /// fuse, a breaker or a supply's limit sees it and the pressure the pump works against shows as current; a supply under
    /// 80 % of the motor's rating will not start it, and one that sags under it while running stalls it. With L and N left
    /// open the machine runs as before, off an ideal supply of its own.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public const double InrushFactor = 5, InrushSeconds = 0.3, StallShare = 0.8;

        /// <summary>After a stall the motor waits this long before it tries again (its starter's or thermal protector's reset).</summary>
        public const double RetrySeconds = 1.0;

        // the RMS reading needs a few cycles of the supply before it can be judged
        private const double SettleSeconds = 0.06;

        private MotorSupply? SupplyOf(WorldDocument world, WorldObject o)
        {
            if (_circuit?.ComponentRef(o.Id) is not { } r) return null;
            var wired = WiredPins(world, o);
            if (!wired.Contains(CellParts.SupplyLine) || !wired.Contains(CellParts.SupplyNeutral)) return null;
            var load = _circuit.Compiled.DevicesOf(r).OfType<MotorLoad>().FirstOrDefault();
            return load == null ? null : new MotorSupply { Load = load };
        }

        private bool SupplyHolds(MotorSupply s) => Scene.Time < SettleSeconds || s.Load.SupplyRms >= StallShare * s.Load.RatedVolts;

        private void SayLow(MotorSupply s, string objectId, bool starting)
        {
            if (s.Said) return;
            s.Said = true;
            double v = s.Load.SupplyRms, need = StallShare * s.Load.RatedVolts;
            MachineSay(objectId,
                FormattableString.Invariant($"Motor {(starting ? "kalkamıyor" : "durdu")}: beslemesi {v:0.#} V, en az {need:0} V gerekir (%80 × {s.Load.RatedVolts:0} V)"),
                true, EventCodes.MotorSupplyLow,
                FormattableString.Invariant($"The motor {(starting ? "cannot start" : "stalled")}: its supply is {v:0.#} V, it needs at least {need:0} V (80 % of {s.Load.RatedVolts:0} V)"));
        }

        /// <summary>Whether a stopped motor may start now (always, off an ideal supply).</summary>
        private bool CanStart(MotorSupply? s, string objectId)
        {
            if (s == null) return true;
            if (Scene.Time < s.RetryAt) return false;
            if (Scene.Time < SettleSeconds || s.Load.SupplyRms <= 0) return false;   // the starter waits for its first reading of the supply
            if (!SupplyHolds(s))
            {
                SayLow(s, objectId, true);
                s.RetryAt = Scene.Time + RetrySeconds;
                return false;
            }

            s.StartedAt = Scene.Time;
            return true;
        }

        /// <summary>Whether a running motor keeps turning (always, off an ideal supply).</summary>
        private bool KeepsRunning(MotorSupply? s, string objectId)
        {
            if (s == null) return true;
            if (double.IsNaN(s.StartedAt)) s.StartedAt = Scene.Time;
            if (SupplyHolds(s)) return true;
            SayLow(s, objectId, false);
            s.StartedAt = double.NaN;
            s.RetryAt = Scene.Time + RetrySeconds;
            return false;
        }

        /// <summary>The motor's draw this step: its running power, five times that while it starts, nothing when it stands.</summary>
        private void Feed(MotorSupply? s, double watts)
        {
            if (s == null) return;
            if (watts <= 0)
            {
                s.StartedAt = double.NaN;
                s.Load.Watts = 0;
                return;
            }

            bool inrush = !double.IsNaN(s.StartedAt) && Scene.Time - s.StartedAt < InrushSeconds;
            s.Load.Watts = watts * (inrush ? InrushFactor : 1);
        }
    }
}
