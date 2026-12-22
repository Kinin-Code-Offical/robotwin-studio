using System.Diagnostics;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.Tests
{
    /// <summary>[on-oncelik] The app goes before other work only while it runs a simulation and is the one in use.</summary>
    public class RunPriorityTests
    {
        private static ProcessPriorityClass Now()
        {
            using var me = Process.GetCurrentProcess();
            return me.PriorityClass;
        }

        [Fact]
        public void OnlyARunInTheAppInUseIsRaised()
        {
            if (!OperatingSystem.IsWindows() || Now() != ProcessPriorityClass.Normal) return;
            try
            {
                RunPriority.InFront = true;
                Assert.Equal(ProcessPriorityClass.Normal, Now());
                RunPriority.Running = true;
                Assert.Equal(ProcessPriorityClass.AboveNormal, Now());
                RunPriority.InFront = false;
                Assert.Equal(ProcessPriorityClass.Normal, Now());
                RunPriority.InFront = true;
                Assert.Equal(ProcessPriorityClass.AboveNormal, Now());
                RunPriority.Running = false;
                Assert.Equal(ProcessPriorityClass.Normal, Now());

                using (var me = Process.GetCurrentProcess()) me.PriorityClass = ProcessPriorityClass.BelowNormal;   // the user's own choice stands
                RunPriority.Running = true;
                Assert.Equal(ProcessPriorityClass.BelowNormal, Now());
                RunPriority.Running = false;
                Assert.Equal(ProcessPriorityClass.BelowNormal, Now());
            }
            finally
            {
                RunPriority.Running = false;
                RunPriority.InFront = false;
                using var me = Process.GetCurrentProcess();
                me.PriorityClass = ProcessPriorityClass.Normal;
            }
        }
    }
}
