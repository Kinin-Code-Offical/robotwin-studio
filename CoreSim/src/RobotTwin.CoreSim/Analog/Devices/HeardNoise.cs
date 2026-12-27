using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>[darbe-ses] What a motor's, a fan's or a buzzer's noise goes by: a mean of the last milliseconds, so that the edges of a pulsed supply do not turn it on and off.</summary>
    internal static class HeardNoise
    {
        /// <summary>The mean's time (s): longer than a pulse's period from 500 Hz up, shorter than an ear parts two sounds.</summary>
        public const double Seconds = 5e-3;

        /// <summary>The mean once <paramref name="now"/> has lasted for <paramref name="dt"/> (s).</summary>
        public static double Over(double mean, double now, double dt) => mean == now ? now : now + (mean - now) * Math.Exp(-dt / Seconds);
    }
}
