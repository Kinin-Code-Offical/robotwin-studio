using System;
using System.Diagnostics;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [shared] A fan cools a circuit (YOL_HARITASI d20-5): an 8520 coreless motor on a 1S LiPo turns a 55 mm propeller, and its
    /// slipstream (actuator disc: v_i at the disc, 2·v_i in the wake) blows over a 10 Ω 2 W resistor on 4×AA beside it.
    /// The same circuit cools the resistor: after a minute it is 81 K over the room where still air leaves it at 97 K, as
    /// cool as a 9.2 m/s draught (the slipstream's speed there) makes it: the fan's air goes through the same convection as
    /// the wind.
    /// </summary>
    public class FanCoolingTests
    {
        private readonly ITestOutputHelper _out;

        public FanCoolingTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private (double Rise, double Air, double Rpm, double Thrust) Run(bool fan, double wind, double seconds)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            w.Environment.WindX = wind;
            // the resistor held in the air beside the motor, under the propeller (in its wake), 20 mm off its axis
            var res = w.AddComponent(Lib, "res-10R-2W", new WorldPose { X = 0.0, Y = 0.02, Z = 0.045 });
            res.MassKg = 0.002;
            res.IsStatic = true;
            var cells = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = 0.3 });
            w.Connect(new CableEnd { ObjectId = cells.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = cells.Id, Pin = "-" }, new CableEnd { ObjectId = res.Id, Pin = "B" }, 22);
            WorldObject? prop = null;
            if (fan)
            {
                var stand = w.AddBody("box", 0.012, 0.012, 0.05, new WorldPose(), "AHŞAP");
                stand.IsStatic = true;
                var motor = w.AddComponent(Lib, "motor-8520", new WorldPose { Z = 0.05 });   // on the stand, under its prop
                w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = stand.Id });
                var geo0 = new ApproximateGeometry(w, Lib);
                var g = geo0.GeometryOf(motor);
                prop = ReadyParts.Add(w, "prop-55-ccw", new WorldPose());
                ReadyParts.AttachToPort(w, prop, motor, "shaft", g.PortPivot, g.PortAxis);
                var pack = w.AddComponent(Lib, "bat-1s-lipo-300", new WorldPose { X = -0.3 });
                w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 22);
                w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 22);
            }

            var geo = new ApproximateGeometry(w, Lib);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            var device = wc.Compiled.DevicesOf(wc.ComponentRef(res.Id)!).OfType<Resistor>().Single();
            for (int i = 0; i < (int)(seconds * 1000); i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var pr = prop != null ? p.PropReadout(prop.Id) : null;
            return (device.Thermal!.TemperatureC - 25, p.AirSpeedOver(res.Id), pr?.Rpm ?? 0, pr?.Thrust ?? 0);
        }

        [Fact]
        public void APropellerFanCoolsTheResistorItBlowsOnAsADraughtOfItsSpeedWould()
        {
            const double seconds = 60;
            var watch = Stopwatch.StartNew();
            var blown = Run(true, 0, seconds);
            var still = Run(false, 0, seconds);
            var draught = Run(false, blown.Air, seconds);
            _out.WriteLine($"fan: {blown.Rpm:F0} rpm, thrust {blown.Thrust * 1000 / 9.81:F0} gf, air over the resistor {blown.Air:F2} m/s ({watch.Elapsed.TotalSeconds:F0} s for the three runs)");
            _out.WriteLine($"after {seconds} s the resistor is {blown.Rise:F2} K over the room in the fan's air, {still.Rise:F2} K in still air, {draught.Rise:F2} K in a {blown.Air:F2} m/s draught");
            // actuator disc: v_i = √(T / (2ρA)) at the disc, 2·v_i far down the wake; the resistor sits a little below it
            double vi = Math.Sqrt(Math.Abs(blown.Thrust) / (2 * 1.184 * Math.PI * 0.0275 * 0.0275));
            _out.WriteLine($"induced velocity at the disc {vi:F2} m/s: the air over the resistor is {blown.Air / vi:F2} × that");
            Assert.True(blown.Rpm > 10000 && Math.Abs(blown.Thrust) > 0.1, "the fan turns and blows");
            Assert.InRange(blown.Air, vi, 2 * vi);
            Assert.True(blown.Rise < 0.9 * still.Rise, "the fan cools the resistor");
            ValidationRecord.Cells("heat.resistor-prop",   // [d21-1b]
                ValidationRecord.Text("v_i {0}…{1} m/s; 1", "v_i {0}…{1} m/s; 1", ValidationRecord.Num(vi, "0.00"), ValidationRecord.Num(2 * vi, "0.0")),
                ValidationRecord.Text("{0} m/s; {1} / {2} K", "{0} m/s; {1} / {2} K", ValidationRecord.Num(blown.Air, "0.00"), ValidationRecord.Num(blown.Rise, "0.00"), ValidationRecord.Num(draught.Rise, "0.00")),
                ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell((blown.Rise / draught.Rise - 1) * 100, "+0.0", "", true),
                ValidationRecord.Text("v_i…2·v_i; ±3 % (durgun hava {0} K)", "v_i…2·v_i; ±3 % (still air {0} K)", ValidationRecord.Num(still.Rise, "0.00")));
            Assert.InRange(blown.Rise, 0.97 * draught.Rise, 1.03 * draught.Rise);   // the same convection as the wind's
        }
    }
}
