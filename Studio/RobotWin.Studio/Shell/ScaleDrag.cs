using System;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [ortadan-olcek] What a drag makes of a size, the same in the part editor and in a world. A handle away from the middle is a lever: half
    /// way in is half the size. The one in the middle has no way in at all, so there the drag's own direction counts.
    /// </summary>
    public static class ScaleDrag
    {
        /// <summary>A press nearer to the middle than this (px) is no lever: a pixel would be too much of it.</summary>
        public const double LeastLever = 60;

        /// <summary>The smallest a drag makes of anything.</summary>
        public const double Least = 0.01;

        private const double Doubles = 100;

        /// <summary>From the middle: right and up grow, left and down shrink, a hundred pixels double or halve.</summary>
        public static double FromMiddle(double right, double down) => Math.Max(Least, Math.Pow(2, (right - down) / Doubles));

        /// <summary>The drag that gives <paramref name="factor"/> from the middle (px to the right).</summary>
        public static double ToMiddle(double factor) => Doubles * Math.Log2(Math.Max(Least, factor));

        /// <summary>By a lever <paramref name="from"/> pixels long, now <paramref name="to"/> pixels out.</summary>
        public static double ByLever(double from, double to) => Math.Max(Least, to / from);

        /// <summary>To a tenth, but never to nothing.</summary>
        public static double ToTenth(double factor) => Math.Max(0.1, Math.Round(factor * 10) / 10);
    }
}
