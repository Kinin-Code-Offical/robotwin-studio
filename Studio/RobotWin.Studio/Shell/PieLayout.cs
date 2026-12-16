using System;

namespace RobotWin.Studio.Shell
{
    /// <summary>[men-pasta] Where a pie menu's items lie: the first at the top, the rest round clockwise.</summary>
    internal static class PieLayout
    {
        /// <summary>The middle, where no direction is meant yet (px).</summary>
        public const double DeadZone = 22;

        private static readonly int[] Keypad = { 8, 9, 6, 3, 2, 1, 4, 7 };

        /// <summary>The item in a direction from the centre (screen y down), or -1 in the middle.</summary>
        public static int ItemAt(double x, double y, int count)
        {
            if (count == 0 || x * x + y * y < DeadZone * DeadZone) return -1;
            double turn = Math.Atan2(y, x) / (2 * Math.PI) + 0.25;   // 0 at the top, clockwise
            return (int)Math.Round((turn - Math.Floor(turn)) * count) % count;
        }

        /// <summary>[parca-pasta] The item where a keypad's number lies from its 5, or -1 when none stands just there.</summary>
        public static int ItemOn(int digit, int count)
        {
            int way = Array.IndexOf(Keypad, digit);
            return way < 0 || count == 0 || way * count % 8 != 0 ? -1 : way * count / 8;
        }
    }
}
