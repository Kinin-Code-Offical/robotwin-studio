using System;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ci-linux] A test of something only the Windows run has (CI's Windows job installs gmsh, the independent STEP reader):
    /// skipped on other systems, not failed (H14 of the 0.8.0 review: the Linux run counted them as failures).
    /// </summary>
    public sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Windows'a özgü (bağımsız STEP okuyucu gmsh yalnız Windows işinde kurulu).";
        }
    }
}
