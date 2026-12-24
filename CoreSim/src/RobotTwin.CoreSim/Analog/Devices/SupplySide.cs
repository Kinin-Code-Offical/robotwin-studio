namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [devre-isi] Whether a module's supply is turned round. A chip fed backwards drives no output: its output lets go. What
    /// the output passes on may itself be what turns the supply round (a ground wire left off), so it comes and goes no faster
    /// than ten times a millisecond, as the capacitor on the board lets it, instead of at every step.
    /// </summary>
    internal struct SupplySide
    {
        private double _since;
        private bool _moved;

        /// <summary>Its output is let go.</summary>
        public bool Off { get; private set; }

        /// <summary>What an output let go still has to its ground (Ω).</summary>
        public const double LetGo = 1e6;

        /// <summary>Looks at the supply (V) as solved; true when the output comes or goes.</summary>
        public bool Update(double supply, AcceptContext ctx)
        {
            bool off = supply < -1e-3 || supply <= 1e-3 && Off;
            if (off == Off || _moved && !ctx.IsDc && ctx.Time - _since < 1e-4) return false;
            (Off, _since, _moved) = (off, ctx.Time, true);
            return true;
        }
    }
}
