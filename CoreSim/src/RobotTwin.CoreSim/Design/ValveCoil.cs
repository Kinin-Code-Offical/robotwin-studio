using System;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [valf-bobini] The coil of a solenoid valve: copper that warms, an inductance, and a plunger that comes and goes with its current
    /// (docs/gelistirici/tasarim/valf-bobini.md). A plain resistance, it let a transistor switch it without a diode and nothing came of it.
    /// </summary>
    internal static class ValveCoil
    {
        /// <summary>
        /// Its time constant for a watt it takes (s): IEC 60947-5-1 has a direct-current magnet at 95 % of its current, three time constants, after
        /// 6 ms a watt, up to 50 W.
        /// </summary>
        public const double SecondsPerWatt = 2e-3, MostWatts = 50;

        /// <summary>The shares of its rated current it pulls in at and lets go at. Makers have a valve open on 90 % of its voltage, warm, in a 50 °C room: 67 % of it.</summary>
        public const double PullIn = 0.65, DropOut = 0.3;

        public static double Inductance(double volts, double watts) => SecondsPerWatt * Math.Min(watts, MostWatts) * volts * volts / watts;

        /// <summary>A winding for so many volts and watts, of its own inductance where one is given.</summary>
        public static Coil Of(string id, int a, int b, double volts, double watts, double henry = 0) =>
            new Coil(id, a, b, volts * volts / watts, henry > 0 ? henry : Inductance(volts, watts)) { PowerRating = 1.5 * watts, RatedVoltage = volts, TempCoefficient = 3930e-6, MaxTempC = 180 };

        /// <summary>Whether it holds its plunger in now, having held it or not until now.</summary>
        public static bool Holds(Coil? coil, double ratedAmps, bool held) => coil is { IsFailed: false } && Math.Abs(coil.Current) >= (held ? DropOut : PullIn) * ratedAmps;
    }
}
