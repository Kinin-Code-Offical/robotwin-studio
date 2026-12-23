using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [stepper] A whole Z axis in a world (the "z-axis" template): 12 V and 5 V supplies, a square wave or an Uno on STEP,
    /// an A4988, a NEMA 17, a coupler to a T8×8 screw in a 608, a brass nut on a carriage riding two rods on LM8UUs. Nothing
    /// is joined by hand except the carriage's screws: the motor's steps lift it 8 mm a turn.
    /// </summary>
    public class StepperWorldTests
    {
        private readonly ITestOutputHelper _out;

        public StepperWorldTests(ITestOutputHelper output) => _out = output;

        internal static WorldDocument ZAxis(double stepRate = 200, bool arduino = false) =>
            WorldExamples.ZAxis(RobotTwin.CoreSim.Design.PartLibrary.Default, arduino ? 0 : stepRate);

        [Fact]
        public void StepsFromAGeneratorTurnTheMotorAndTheScrewLiftsTheCarriage()
        {
            var w = ZAxis();
            var report = DriveAssembly.Assemble(w);
            foreach (var line in report.Links.Concat(report.Problems)) _out.WriteLine(line);
            Assert.Empty(report.Problems);
            Assert.Contains(report.Links, l => l.Contains("motor miline"));
            Assert.Equal(1, report.Couplings);   // the screw drives the nut
            using var runner = new WorldRunner(WorldDocument.FromJson(w.ToJson()), new RunnerOptions { Firmware = false });
            var plate = w.Objects.Single(o => o.Name == "Taşıyıcı");
            double z0 = runner.Physics!.Scene.Bodies.Single(b => b.Id == plate.Id).Position.Z;
            while (runner.Time < 1.0 - 1e-6) runner.Step(0.01);
            double rise = runner.Physics.Scene.Bodies.Single(b => b.Id == plate.Id).Position.Z - z0;
            var stepper = runner.Circuit!.Compiled.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperMotor>().Single();
            var rotor = runner.Physics.Scene.Joints.Single(j => j.Id.EndsWith(":shaft", StringComparison.Ordinal));
            _out.WriteLine($"1 s: motor {stepper.FullSteps:0.0} tam adım ({stepper.Angle / (2 * Math.PI):0.000} tur), rotor {rotor.Angle / (2 * Math.PI):0.000} tur, taşıyıcı {rise * 1000:0.00} mm, motor torku {stepper.Torque * 1000:0.0} mN·m");
            Assert.InRange(Math.Abs(stepper.FullSteps), 190, 202);
            Assert.InRange(Math.Abs(rotor.Angle - stepper.Angle), 0, 0.05);   // the shaft is where the electrical rotor is
            Assert.InRange(Math.Abs(rise), 0.0075, 0.0082);   // 8 mm a turn
        }

        /// <summary>
        /// [adim-durma] A bare rotor let go at 200 rad/s with no current stops as J·dω/dt = −(T_c + b·ω) says, t = J/b·ln(1 + b·ω/T_c): on the
        /// bench and in a world alike. The world left out the drag that grows with speed, and its rotor ran 36 % longer.
        /// </summary>
        [Fact]
        public void LetGoItRunsDownAlikeOnTheBenchAndInAWorld()
        {
            const double from = 200, h = 1e-4;
            var w = new WorldDocument { Title = "step" };
            var lib = RobotTwin.CoreSim.Design.PartLibrary.Default;
            var motor = w.AddComponent(lib, "nema17-17hs4401", new WorldPose { Z = 0.1 });
            motor.IsStatic = true;
            motor.Parameters["detent"] = "0";
            var open = w.AddComponent(lib, "resistor", new WorldPose { X = 0.15, Z = 0.1 });
            open.IsStatic = true;
            open.Parameters["resistance"] = "1e9";
            w.Connect(new CableEnd { ObjectId = open.Id, Pin = "1" }, new CableEnd { ObjectId = motor.Id, Pin = "A+" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = open.Id, Pin = "2" }, new CableEnd { ObjectId = motor.Id, Pin = "A-" }, 22, "#2B2B2B");
            using var runner = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var st = runner.Circuit!.Compiled.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperMotor>().Single();
            var shaft = runner.Physics!.Scene.Joints.Single(j => j.Id.EndsWith(":shaft", StringComparison.Ordinal));
            shaft.B!.AngularVelocity = shaft.WorldAxis * from;
            double world = 0;
            do
            {
                runner.Step(1e-3);
                world += 1e-3;
            }
            while (world < 0.4 && Math.Abs(shaft.Speed) > 1e-3);

            var c = new RobotTwin.CoreSim.Analog.AnalogCircuit();
            int[] n = new[] { "a1", "a2", "b1", "b2" }.Select(c.Node).ToArray();
            foreach (int node in n) c.Add(new RobotTwin.CoreSim.Analog.Devices.Resistor("R" + node, node, 0, 1e9));
            var bare = c.Add(new RobotTwin.CoreSim.Analog.Devices.StepperMotor("M1", n[0], n[1], n[2], n[3]) { DetentTorque = 0, Inertia = st.Inertia });
            var sim = new RobotTwin.CoreSim.Analog.AnalogSimulator(c, new RobotTwin.CoreSim.Analog.AnalogOptions { MaxStep = h });
            sim.Initialize();
            bare.Drive(0, from);
            double bench = 0, heat = 0;
            while (bench < 0.4 && bare.AngularVelocity != 0)
            {
                sim.Step(h);
                bench += h;
                heat += bare.FrictionLoss * h;
            }

            double theory = st.Inertia / st.ViscousFriction * Math.Log(1 + st.ViscousFriction * from / st.CoulombFriction), had = 0.5 * st.Inertia * from * from;
            _out.WriteLine($"stops after {theory * 1e3:F1} ms by theory, {bench * 1e3:F1} ms on the bench, {world * 1e3:F0} ms in a world; its {had * 1e3:F2} mJ turned to {heat * 1e3:F2} mJ of heat");
            Assert.InRange(bench, theory - 3 * h, theory + 3 * h);
            Assert.InRange(world, theory - 2e-3, theory + 2e-3);
            Assert.InRange(heat / had, 0.99, 1.01);
        }

        [Fact]
        public void AnArduinoSketchRampsTheAxisUpFortyMillimetres()
        {
            string? dir = FirmwareDir();
            if (dir == null) return;   // repository layout not available
            var w = ZAxis(arduino: true);
            DriveAssembly.Assemble(w);
            var options = new RunnerOptions();
            options.FirmwareSearchPath.Add(dir);
            using var runner = new WorldRunner(WorldDocument.FromJson(w.ToJson()), options);
            Assert.Single(runner.Boards);
            var plate = w.Objects.Single(o => o.Name == "Taşıyıcı");
            double z0 = runner.Physics!.Scene.Bodies.Single(b => b.Id == plate.Id).Position.Z, top = 0;
            var stepper = runner.Circuit!.Compiled.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperMotor>().Single();
            var driver = runner.Circuit!.Compiled.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperDriver>().Single();
            while (runner.Time < 2.0 - 1e-6)
            {
                runner.Step(0.01);
                top = Math.Max(top, runner.Physics.Scene.Bodies.Single(b => b.Id == plate.Id).Position.Z - z0);
            }

            string serial = string.Concat(runner.ReadSerial(null, true).Values);
            _out.WriteLine($"seri: {serial.Replace("\r", "").Replace("\n", " | ")}");
            _out.WriteLine($"2 s: sürücü {driver.Steps} adım, motor {stepper.FullSteps:0.0} tam adım, taşıyıcı en çok {top * 1000:0.00} mm yükseldi");
            Assert.Contains("Yukari 40 mm", serial);
            Assert.InRange(Math.Abs(driver.Steps), 990, 1000);   // the sketch's 1000 steps up
            Assert.InRange(Math.Abs(Math.Abs(stepper.FullSteps) - Math.Abs(driver.Steps)), 0, 2);   // ramped, it lost none
            Assert.InRange(top, 0.0385, 0.0405);   // 40 mm up
        }

        private static string? FirmwareDir()
        {
            for (var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string candidate = System.IO.Path.Combine(d.FullName, "Studio", "RobotWin.Studio", "Firmware");
                if (System.IO.Directory.Exists(candidate)) return candidate;
            }

            return null;
        }
    }
}