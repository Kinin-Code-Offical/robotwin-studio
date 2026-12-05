using System;
using System.Globalization;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [rapor-linux] The Turkish culture the reports write numbers in, on every host: the headless package runs in .NET's
    /// globalization-invariant mode (no ICU on a bare Linux), where "tr-TR" cannot be made and every Turkish summary, report
    /// and video caption failed (an outside tester's 0.12 report). There the invariant culture with Turkish numbers stands in:
    /// a decimal comma, a dot between thousands.
    /// </summary>
    public static class TextCulture
    {
        private static CultureInfo? _turkish;

        public static CultureInfo Turkish => _turkish ??= TurkishFrom(() => CultureInfo.GetCultureInfo("tr-TR"));

        /// <summary>The culture <paramref name="get"/> gives, or Turkish numbers on the invariant culture when it cannot.</summary>
        public static CultureInfo TurkishFrom(Func<CultureInfo> get)
        {
            try
            {
                return get();
            }
            catch (CultureNotFoundException)
            {
                var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                c.NumberFormat.NumberDecimalSeparator = ",";
                c.NumberFormat.NumberGroupSeparator = ".";
                c.NumberFormat.PercentDecimalSeparator = ",";
                c.NumberFormat.PercentGroupSeparator = ".";
                c.NumberFormat.CurrencyDecimalSeparator = ",";
                c.NumberFormat.CurrencyGroupSeparator = ".";
                return CultureInfo.ReadOnly(c);
            }
        }
    }
}
