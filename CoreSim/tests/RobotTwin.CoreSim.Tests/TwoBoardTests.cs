using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [firmware] Two microcontrollers driving one mechanism (YOL_HARITASI d20-14): two Unos on their real firmware (the
    /// Arduino compatibility sketch, avr-gcc), each on one input of the same DRV8833 channel, which turns one TT motor.
    /// Board A's analogWrite(9, 128) on AIN1 with AIN2 low runs the motor forward (fast decay); once board B puts the same
    /// PWM on AIN2 the bridge alternates brake and coast between them and the motor stops: what the motor does is the
    /// two programs together, through the circuit, as on a bench.
    /// </summary>
    public class TwoBoardTests
    {
        private readonly ITestOutputHelper _out;

        public TwoBoardTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TwoUnosOnOneBridgeRunAndThenStopTheMotorTogether()
        {
            var lib = PartLibrary.Default;
            var world = new WorldDocument();
            var a = world.AddComponent(lib, "arduino-uno", new WorldPose { X = -0.2 });
            var b = world.AddComponent(lib, "arduino-uno", new WorldPose { X = -0.2, Y = 0.15 });
            var drv = world.AddComponent(lib, "drv8833", new WorldPose { X = 0.0 });
            drv.Parameters["logic"] = "5";   // the Unos' 5 V logic
            var cells = world.AddComponent(lib, "bat-4aa", new WorldPose { X = 0.0, Y = -0.15 });
            var motor = world.AddComponent(lib, "motor-tt", new WorldPose { X = 0.2 });
            void Cable(WorldObject x, string px, WorldObject y, string py) => world.Connect(new CableEnd { ObjectId = x.Id, Pin = px }, new CableEnd { ObjectId = y.Id, Pin = py });
            Cable(a, "D9", drv, "AIN1");
            Cable(b, "D9", drv, "AIN2");
            Cable(a, "GND1", drv, "GND");
            Cable(b, "GND1", drv, "GND");
            Cable(cells, "+", drv, "VM");
            Cable(cells, "-", drv, "GND");
            Cable(drv, "AOUT1", motor, "A");
            Cable(drv, "AOUT2", motor, "B");
            Cable(drv, "BIN1", drv, "GND");
            Cable(drv, "BIN2", drv, "GND");

            using var runner = new WorldRunner(world, new RunnerOptions());
            string hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "arduino-compat.hex"));
            runner.FirmwareOverrides[a.Id] = hex;
            runner.FirmwareOverrides[b.Id] = hex;
            runner.Reset();
            var m = runner.Compiled!.Circuit.Devices.OfType<DcMotor>().Single();
            var boards = runner.Boards.Where(x => x.Avr != null).ToList();
            Assert.Equal(2, boards.Count);
            while (runner.Time < 0.1) runner.Step(0.01);
            var ready = runner.ReadSerial(null, true);
            _out.WriteLine("boards: " + string.Join(", ", ready.Select(kv => $"{kv.Key} \"{kv.Value.Trim()}\"")));
            Assert.Equal(2, ready.Values.Count(v => v.Contains("READY")));

            runner.WriteSerial("A", boards[0].RefDes);   // board A: PWM 128/255 on D9 → AIN1
            while (runner.Time < 1.1) runner.Step(0.01);
            double forward = m.AngularVelocity;
            runner.WriteSerial("A", boards[1].RefDes);   // board B: the same PWM on AIN2
            while (runner.Time < 2.1) runner.Step(0.01);
            double both = m.AngularVelocity;
            var said = runner.ReadSerial(null, true);
            _out.WriteLine($"A alone on AIN1: the motor at {forward:F1} rad/s; with B on AIN2 too: {both:F2} rad/s; boards said: " + string.Join(", ", said.Select(kv => $"{kv.Key} \"{kv.Value.Trim()}\"")));
            Assert.All(said.Values, v => Assert.Contains("A set", v));
            ValidationRecord.Cells("el.two-boards", ValidationRecord.Cell.Of("ileri döner / durur", "runs forward / stops"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} rad/s", "{0} / {1} rad/s", ValidationRecord.Num(forward, "0.0"), ValidationRecord.Num(Math.Abs(both), "0.0")), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.True(forward > 300, "board A alone runs the motor forward");
            Assert.True(Math.Abs(both) < 0.05 * forward, "with board B's PWM against it the motor stops");
        }
    }
}
