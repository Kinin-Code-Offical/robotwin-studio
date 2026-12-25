using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [yanan-acilir] The copper of a module's board between two of its ground pins: a pour 10 mm wide and 35 µm thick, as long as its
    /// resistance says (20 mm to a milliohm). It warms as IPC-2221 gives for such a track in free air (20 K at 17 A), and past copper's
    /// melting point it parts: one ground pin on a supply's plus and the other on its minus burns the board's track, as it does on the
    /// bench. As a plain resistor it carried 4000 A for ever, and its board stood at 11 000 °C.
    /// </summary>
    public sealed class GroundCopper : Resistor
    {
        private const double Width = 10e-3, Thickness = 35e-6, Resistivity = 1.72e-8, HeatPerVolume = 8960.0 * 385.0;

        public GroundCopper(string id, int a, int b, double resistance) : base(id, a, b, resistance)
        {
            double section = Width * Thickness, length = resistance * section / Resistivity;
            const double rise = 20.0, mil = 2.54e-5;
            double amperes = 0.048 * Math.Pow(rise, 0.44) * Math.Pow(section / (mil * mil), 0.725);
            TempCoefficient = 3.93e-3;
            MaxTempC = 1085.0;
            HeatCapacity = HeatPerVolume * section * length;
            PowerRating = 85.0 / rise * amperes * amperes * resistance;   // (a resistor's rating is what warms it by 85 K)
        }

        protected override void Burn(AcceptContext ctx)
        {
            if (!Thermal!.Driven) Thermal.Set(MaxTempC);   // it got no hotter: the rest of the step's heat melted it
            Fail(FailureMode.Open, EventCodes.GroundCopperMelted, $"kartın toprak bakırı {Math.Abs(Current):F0} A'de eridi",
                Invariant($"the board's ground copper melted at {Math.Abs(Current):F0} A"), ctx);
        }
    }
}
