using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d1-4] The vehicle's MPU-6050 reads the mechanics' acceleration in every lockstep slice: the mechanics move in 1 ms
    /// steps, the slices are 50 µs with firmware, and the acceleration is not 0 in most slices and 20 times itself in one.
    /// </summary>
    public class StepAccelerationTests
    {
        [Fact]
        public void AnAccelerometerReadsTheMechanicsStepsNotTheSlices()
        {
            const double a = 2.0, step = 1e-3, slice = 50e-6;
            var acc = new StepAcceleration();
            double time = 0, pending = 0;
            var v = Vec3.Zero;
            var readings = new List<double>();
            for (int i = 0; i < 400; i++)
            {
                pending += slice;
                while (pending >= step * 0.999)
                {
                    pending -= step;
                    time += step;
                    v = new Vec3(a * time, 0, 0);   // a constant 2 m/s², seen only at the steps
                }

                readings.Add(acc.Update(v, time).X);
            }

            Assert.All(readings.Skip(20), r => Assert.Equal(a, r, 9));
            acc.Reset();
            Assert.Equal(0.0, acc.Update(Vec3.Zero, 0).X);
        }
    }
}
