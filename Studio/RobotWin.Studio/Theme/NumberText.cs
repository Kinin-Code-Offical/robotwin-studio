using System.Globalization;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Design;

namespace RobotWin.Studio.Theme
{
    /// <summary>A number box's text: what it shows of a value kept as text, and what is kept of what was typed.</summary>
    public static class NumberText
    {
        /// <summary>A number written with a point, with the language's decimal separator.</summary>
        public static string Local(string number) => number.Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator);

        /// <summary>A value kept as text, as a box shows it: a plain number ("0.65") with the language's separator, any other text ("4.7k", "SG90") as it is.</summary>
        public static string Shown(string stored) => Plain.IsMatch(stored) ? Local(stored) : stored;

        /// <summary>What a box's text is kept as: a plain number with a point, whichever separator was typed.</summary>
        public static string Stored(string typed)
        {
            string t = typed.Trim();
            return Plain.IsMatch(t) ? t.Replace(',', '.') : t;
        }

        /// <summary>
        /// The text kept for a typed quantity: as typed when the circuit's reader takes it the same way ("4k7", "10 kΩ"),
        /// else the number it came to ("1000/3" → "333.333333"). A tolerance with two sides is no sum: "-10/+50" stays as it is.
        /// </summary>
        public static string Quantity(string typed, double value) => PartValues.IsBand(typed) ? Stored(typed) :
            SiValue.TryParse(typed, out double v) && System.Math.Abs(v - value) <= 1e-9 * System.Math.Max(1, System.Math.Abs(value)) ? Stored(typed) : NumberInput.Show(value);

        private static readonly Regex Plain = new Regex(@"^[-+]?\d+[.,]\d+$", RegexOptions.CultureInvariant);
    }
}
