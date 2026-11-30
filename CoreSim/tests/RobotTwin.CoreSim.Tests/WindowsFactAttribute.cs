using System;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ci-linux] A test of something only Windows has (the Open CASCADE bridge's native DLL): skipped on other systems, not
    /// failed (H14 of the 0.8.0 review: the Linux run counted them as failures).
    /// </summary>
    public sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Windows'a özgü (Open CASCADE köprüsü Windows için derleniyor).";
        }
    }
}
