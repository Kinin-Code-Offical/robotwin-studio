using System;
using System.Windows.Controls;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [k10-k14] A part's quantities (a parameter with a unit and a number for its default: resistance, capacitance,
    /// voltage, a time …) are typed through <see cref="NumberInput"/>: "abc" in a resistance is refused with the reason
    /// under the box instead of being stored and later read as the simulation's default.
    /// </summary>
    public partial class SchematicPage
    {
        /// <summary>A parameter that holds a quantity: it has a unit and its default reads as a number.</summary>
        internal static bool IsQuantity(ParameterDefinition p) =>
            p.Choices == null && p.Unit.Trim().Length > 0 && NumberInput.Read(p.DefaultValue, p.Unit).Ok;

        /// <summary>Resistance, capacitance and inductance are never negative.</summary>
        internal static double QuantityMin(string unit) => unit.Trim() is "Ω" or "F" or "H" ? 0 : double.NegativeInfinity;

        internal static NumberCheck QuantityCheck(TextBox box, ParameterDefinition p) =>
            NumberCheck.Attach(box, p.Unit, t => NumberInput.Read(t, p.Unit, QuantityMin(p.Unit)));

        /// <summary>
        /// The text kept for a typed quantity: as typed when the circuit's reader takes it the same way ("4k7", "10 kΩ"),
        /// else the number it came to ("1000/3" → "333.333333").
        /// </summary>
        internal static string StoredQuantity(string typed, double value) =>
            SiValue.TryParse(typed, out double v) && Math.Abs(v - value) <= 1e-9 * Math.Max(1, Math.Abs(value))
                ? NumberCheck.Stored(typed)
                : NumberInput.Show(value);
    }
}
