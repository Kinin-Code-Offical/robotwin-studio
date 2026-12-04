using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [f-acik-su] [d20-16] A propeller in open water (a lake, no particles) works on the water's density as it does in a
    /// particle tank (WorldPhysics.MediumAt answers for both): its disc is in the liquid at water's density over the air's,
    /// and the water's torque loads its motor far below its speed in air.
    /// </summary>
    public class OpenWaterPropellerTests
    {
        private readonly ITestOutputHelper _out;

        public OpenWaterPropellerTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private (double Rpm, double Thrust, double Ratio, bool InLiquid) Run(bool lake)
        {
            var w = new WorldDocument();
            if (lake)
            {
                var water = w.AddBody("box", 1, 1, 0.08, new WorldPose(), "PLA");
                water.Parameters[WorldPhysics.WaterKey] = "water";
            }

            // the motor on a post, its propeller on top pushing the water down, its disc ~45 mm under the surface
            var stand = w.AddBody("box", 0.012, 0.012, 0.012, new WorldPose { Z = 0.005 }, "AHŞAP");
            stand.IsStatic = true;
            var motor = w.AddComponent(Lib, "motor-8520", new WorldPose { Z = 0.017 });
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = stand.Id });
            var g = new ApproximateGeometry(w, Lib).GeometryOf(motor);
            var prop = ReadyParts.Add(w, "prop-55-ccw", new WorldPose());
            ReadyParts.AttachToPort(w, prop, motor, "shaft", g.PortPivot, g.PortAxis);
            var pack = w.AddComponent(Lib, "bat-1s-lipo-300", new WorldPose { X = 0.6 });
            w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 22);

            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
            for (int i = 0; i < 400; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var pr = p.PropReadout(prop.Id)!.Value;
            var disc = p.Scene.Propellers.Single();
            return (pr.Rpm, pr.Thrust, disc.DensityRatio, disc.InLiquid);
        }

        [Fact]
        public void APropellerInALakeWorksOnTheWatersDensity()
        {
            var air = Run(false);
            var lake = Run(true);
            double ratio = 998.2 / 1.225;
            _out.WriteLine($"in air: {air.Rpm:F0} rpm, {air.Thrust * 1000:F0} mN; in a lake: {lake.Rpm:F0} rpm, {lake.Thrust * 1000:F0} mN, in the liquid {lake.InLiquid}, density ×{lake.Ratio:F0} (water over air ×{ratio:F0})");
            Assert.True(lake.InLiquid);
            Assert.InRange(lake.Ratio, 0.99 * ratio, 1.01 * ratio);
            Assert.True(lake.Rpm < 0.3 * air.Rpm, "the water loads the motor down");
        }
    }
}
