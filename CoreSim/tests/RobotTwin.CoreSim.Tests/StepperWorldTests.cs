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

        /// <summary>
        /// [adim-enerji] A held rotor swings near 170 Hz, and circuit and bodies speak to each other once in a millisecond. The heat of its
        /// bearings in a second is what steps of 63 µs give (0.076 J at 200 steps a second; a rotor carried on at its last speed
        /// between two words gave 0.032), the windings give what the shaft takes, and no step is lost.
        /// </summary>
        [Theory]
        [InlineData(200, false, 0.076)]
        [InlineData(200, true, 0.076)]
        [InlineData(500, false, 0.084)]
        [InlineData(500, true, 0.084)]
        [InlineData(800, false, 0.138)]
        [InlineData(800, true, 0.138)]
        public void AShaftIsGivenWhatItsWindingsGive(double rate, bool beside, double heat)
        {
            using var r = new WorldRunner(WorldExamples.ZAxis(RobotTwin.CoreSim.Design.PartLibrary.Default, rate), new RunnerOptions { Firmware = false, SideBySide = beside });
            var st = r.Compiled!.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperMotor>().Single();
            var shaft = r.Physics!.Shafts().Single(x => x.Device == st).Shaft;
            for (int i = 0; i < 5; i++) r.Step(0.01);
            r.RestartEnergy();
            double from = shaft.Angle, warm = shaft.FrictionHeat, open = Open();
            for (int i = 0; i < 100; i++) r.Step(0.01);
            double Open() => r.Physics.EnergyBalance().Single(x => x.Account == EnergyAccount.Electrical).Unaccounted;
            double turned = (shaft.Angle - from) / (Math.PI / 100), rubbed = shaft.FrictionHeat - warm, left = Open() - open;
            _out.WriteLine($"{rate} steps/s {(beside ? "beside" : "in a row")}: {turned:F1} steps, {rubbed:F4} J in the bearings, {left:F4} J not accounted for");
            Assert.InRange(turned, rate - 1, rate + 1);
            Assert.InRange(rubbed, 0.85 * heat, 1.1 * heat);
            Assert.InRange(left, -0.03, 0.03);
        }

        /// <summary>[adim-enerji] Started at 1500 full steps a second a motor of this size falls out of step at once; 800 it follows from the first.</summary>
        [Fact]
        public void AMotorStartedTooFastStalls()
        {
            foreach (var (rate, least, most) in new[] { (800.0, 0.98, 1.02), (1500.0, -0.5, 0.5) })
            {
                using var r = new WorldRunner(WorldExamples.ZAxis(RobotTwin.CoreSim.Design.PartLibrary.Default, rate), new RunnerOptions { Firmware = false, SideBySide = false });
                var st = r.Compiled!.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperMotor>().Single();
                for (int i = 0; i < 30; i++) r.Step(0.01);
                double turned = r.Physics!.Shafts().Single(x => x.Device == st).Shaft.Angle / (Math.PI / 100), follows = turned / (rate * r.Time);
                _out.WriteLine($"{rate} steps/s: {follows:P0} of them, {rate * r.Time - turned:F1} lost, {st.LostSteps} told");
                Assert.InRange(follows, least, most);
                // [adim-kaybi] and the motor says so, once, and fault finding with it
                Assert.InRange(st.LostSteps, rate * r.Time - turned - 4, rate * r.Time - turned + 4);
                Assert.Equal(follows > 0.9 ? 0 : 1, r.DrainEvents().Count(e => e.Code == EventCodes.StepsLost));
                Assert.Equal(follows > 0.9 ? 0 : 1, r.Diagnose().Count(d => d.Code == "STEPS_LOST" && d.Severity == RobotTwin.CoreSim.Design.DiagnosisSeverity.Error));
            }
        }

        /// <summary>
        /// [adim-enerji] Full steps in time with the rotor's own swing build it up until it falls out of step; half steps, half as long and
        /// twice as often, carry the same shaft through the same speed.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FullStepsInTimeWithTheRotorsSwingThrowItOffHalfStepsDoNot(bool beside)
        {
            foreach (int parts in new[] { 1, 2 })
            {
                var w = WorldExamples.ZAxis(RobotTwin.CoreSim.Design.PartLibrary.Default, 150 * parts);
                if (parts == 2)
                    w.Connect(new CableEnd { ObjectId = w.Objects.Single(o => o.Name == "5 V").Id, Pin = "+" }, new CableEnd { ObjectId = w.Objects.Single(o => o.PresetId == "a4988").Id, Pin = "MS1" }, 22, "#E5484D");
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = beside });
                var st = r.Compiled!.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperMotor>().Single();
                for (int i = 0; i < 100; i++) r.Step(0.01);
                double lost = 150 - r.Physics!.Shafts().Single(x => x.Device == st).Shaft.Angle / (Math.PI / 100);
                _out.WriteLine($"1/{parts} steps, 150 full steps/s: {lost:F1} of 150 lost, {st.LostSteps} told, {st.SlippedSteps} slipped");
                Assert.InRange(st.LostSteps, lost - 3, lost + 3);
                if (parts == 1) Assert.True(st.SlippedSteps > 3);   // (four full steps at a time, either way: how often is chance, and so is what they come to)
                else Assert.InRange(lost, -2, 2);
            }
        }

        /// <summary>
        /// [adim-enerji] How hard the running axis can be pushed against before its motor lets go: the same whether the bodies step 1 ms at a
        /// time or a sixteenth of it (a pull a millisecond late let go at 48 N in place of 78 at 400 steps a second).
        /// </summary>
        /// <summary>
        /// [adim-yan] A rotor thrown off its steps slips as much with the circuit beside the bodies as with the two in a row (100–220 steps
        /// in this second), and the steps told as lost are the ones the shaft is behind. The correction for the stretch the circuit had
        /// run ahead was carried on one spring: the motor's own rotor slipped 200 to 20 000 steps, and up to 196 were told that were not.
        /// </summary>
        [Fact]
        public void ARotorOutOfStepSlipsAsMuchBesideTheBodies()
        {
            for (int k = 0; k < 6; k++)
            {
                using var r = new WorldRunner(WorldExamples.ZAxis(RobotTwin.CoreSim.Design.PartLibrary.Default, 150), new RunnerOptions { Firmware = false, SideBySide = true });
                var motor = r.Compiled!.Circuit.Devices.OfType<Analog.Devices.StepperMotor>().Single();
                r.Step(1e-6 * k + 1e-9);   // each run cuts its slices elsewhere
                for (int i = 0; i < 100; i++) r.Step(0.01);
                double behind = 150 * r.Time - r.Physics!.Shafts().Single(x => x.Device == motor).Shaft.Angle / (Math.PI / 100);
                _out.WriteLine($"{k}: {behind:F1} behind, {motor.LostSteps} told, {motor.SlippedSteps} slipped");
                Assert.InRange((double)motor.SlippedSteps, 40, 400);
                Assert.InRange(motor.LostSteps - behind, -5, 5);
            }
        }

        [Theory]
        [InlineData(250)]
        [InlineData(400)]
        [InlineData(800)]
        public void ARunningAxisLetsGoAtTheSamePushAtEveryStep(double rate)
        {
            double Push(double step)
            {
                var w = WorldExamples.ZAxis(RobotTwin.CoreSim.Design.PartLibrary.Default, rate);
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, SideBySide = false, MaxStep = Math.Min(step, 2e-4) });
                r.Physics!.Step = step;
                var st = r.Compiled!.Circuit.Devices.OfType<RobotTwin.CoreSim.Analog.Devices.StepperMotor>().Single();
                var shaft = r.Physics.Shafts().Single(x => x.Device == st).Shaft;
                string id = w.Objects.Single(o => o.Name == "Taşıyıcı").Id;
                var plate = r.Physics.Scene.Bodies.Single(b => b.Id == id);
                while (r.Time < 1.4)
                {
                    double up = Math.Max(0, r.Time - 0.2) * 100;
                    plate.AddForce(new RobotTwin.CoreSim.Mechanics.Vec3(0, 0, up));
                    r.Step(step);
                    if (Math.Abs(shaft.Angle / (Math.PI / 100) - rate * r.Time) > 6) return up;
                }

                return double.PositiveInfinity;
            }

            double fine = Push(6.25e-5), usual = Push(1e-3);
            _out.WriteLine($"{rate} steps/s: lets go at {usual:F0} N, in steps of 63 µs at {fine:F0} N");
            Assert.InRange(usual, 0.93 * fine, 1.07 * fine);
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
            Assert.Equal(0, stepper.SlippedSteps);   // [adim-kaybi]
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