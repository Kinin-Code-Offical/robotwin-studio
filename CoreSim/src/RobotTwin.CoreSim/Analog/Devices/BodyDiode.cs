namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [usb-yolu] The diode a pass transistor's body makes across it, as a straight line above its drop. Which side of the bend it is on is settled within the solve: a step late, a supply switched on would push tens of
    /// amperes through it the wrong way.
    /// </summary>
    internal sealed class BodyDiode
    {
        /// <summary>Its drop (V) and resistance (Ω): a silicon junction's at some tenths of an ampere (an FDN340P's sheet: 0.7 V at 0.42 A; no regulator's gives them).</summary>
        internal const double Drop = 0.7, Resistance = 0.1;

        private readonly double _ohms;
        private bool _on;
        private int _turns;

        public BodyDiode(double ohms = Resistance) => _ohms = ohms;

        public void Reset() => _on = false;

        public void BeginStep() => _turns = 0;

        /// <summary>Whether what was stamped last still holds with this voltage across it.</summary>
        public bool Holds(double volts) => volts > Drop == _on;

        public double Current(double volts) => _on ? (volts - Drop) / _ohms : 0;

        public void Stamp(StampContext ctx, int anode, int cathode)
        {
            // Over time the next step puts it right; an operating point has none. [diyot-kapali] It may always turn off: left on where its current
            // came out backwards, a regulator's diode fed 0.36 A into a board that nothing else fed, step after step, 0.24 W out of nothing.
            if (!Holds(ctx.V(anode) - ctx.V(cathode)) && (ctx.IsDc || _on || _turns < 8))
            {
                _on = !_on;
                _turns++;
                ctx.LimitingApplied = true;
            }

            if (!_on) return;
            ctx.AddConductance(anode, cathode, 1 / _ohms);
            ctx.AddCurrent(anode, cathode, -Drop / _ohms);
        }
    }
}
