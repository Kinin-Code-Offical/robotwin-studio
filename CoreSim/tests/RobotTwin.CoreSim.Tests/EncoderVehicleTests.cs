using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kodlayicili-motor] A gear motor with an encoder is a motor wherever a plain one is: it lay on a vehicle's deck as a module and
    /// its wheels had none, a world's rover of two of them turned on the spot, and the circuit's checks passed it over.
    /// </summary>
    public class EncoderVehicleTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public EncoderVehicleTests(ITestOutputHelper output) => _out = output;

        /// <summary>Two motors on a driver chip each, a battery and a 5 V rail; the drivers' inputs at <paramref name="input"/>.</summary>
        private static Schematic Car(string motor, string input = "", string input2 = "")
        {
            var sch = new Schematic { Title = "encoder car" };
            void Tie(SchematicPart p, params (string Pin, string Net)[] pins)
            {
                foreach (var (pin, net) in pins) VehicleTemplates.Tie(sch, Lib, p, pin, net);
            }

            Tie(sch.AddPart(Lib, "bat-2s-lipo", new GridPoint(-30, 0)), ("+", "VBAT"), ("-", "GND"));
            Tie(sch.AddPart(Lib, "psu-5v", new GridPoint(-60, 0)), ("+", "5V"), ("-", "GND"));
            for (int i = 0; i < 2; i++)
            {
                string side = i == 0 ? "L" : "R";
                string pwm = (i == 0 ? input : input2) is { Length: > 0 } net ? net : "PWM" + side;
                Tie(sch.AddPart(Lib, "tb6612-ch", new GridPoint(28, 2 + 20 * i)), ("VM", "VBAT"), ("GND", "GND"), ("PWM", pwm), ("OUT", "OUT" + side));
                var turns = sch.AddPart(Lib, motor, new GridPoint(60, 2 + 20 * i));
                if (Lib.Find(turns.PartId)!.MotorLeads!.Value.A == "A")
                {
                    Tie(turns, ("A", "OUT" + side), ("B", "GND"));
                    continue;
                }

                Tie(turns, ("M1", "OUT" + side), ("M2", "GND"), ("GND", "GND"), ("VCC", "5V"), ("C1", "CA" + side), ("C2", "CB" + side));
                foreach (string output in new[] { "CA", "CB" }) Tie(sch.AddPart(Lib, "resistor", new GridPoint(output == "CA" ? 90 : 100, 2 + 20 * i)), ("A", output + side), ("B", "GND"));
            }

            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
            return sch;
        }

        [Theory]
        [InlineData("motor-n20-encoder", 0.2)]
        [InlineData("motor-jga25-encoder", 0.1)]
        public void ItTurnsTheVehiclesWheelsAndCountsTheWay(string motor, double speed)
        {
            var sch = Car(motor);
            var names = sch.Parts.Where(p => p.PartId == SensingParts.EncoderMotorId).Select(p => p.RefDes).ToList();
            Assert.Equal(new[] { "L", "R" }, sch.Assembly!.Motors.Select(m => m.Role));
            Assert.Equal(names, sch.Assembly.Motors.Select(m => m.RefDes));
            Assert.DoesNotContain(sch.Assembly.Modules, m => names.Contains(m.RefDes));

            using var r = new VehicleRunner(sch, null, new RunnerOptions());
            r.Step(0.3);
            var from = r.Mechanics!.Body.Position;
            long[] Ticks() => names.Select(n => (long)r.Sensors.Read(n + ".encoder")["ticks"]!).ToArray();
            var before = Ticks();
            r.DriveDifferential(speed, 0, new JsonObject());
            r.Step(3);
            double gone = (r.Mechanics.Body.Position - from).Length, radius = r.Mechanics.Wheels[0].Wheel.Radius;
            var after = Ticks();
            for (int i = 0; i < 2; i++)
            {
                double cpr = (double)r.Sensors.All.Single(s => s.Name == names[i] + ".encoder").Describe()["cpr"]!;
                double rolled = (after[i] - before[i]) / cpr * 2 * Math.PI * radius;
                _out.WriteLine($"{names[i]}: {after[i] - before[i]} counts of {cpr} a turn, {rolled:0.0000} m rolled, {gone:0.0000} m gone");
                Assert.InRange(rolled, gone, gone * 1.02);   // the tyres slip a little
            }

            Assert.InRange(gone, speed * 3 * 0.9, speed * 3);
        }

        [Fact]
        public void AVehicleSavedWithItOnTheDeckGetsItOnItsWheel()
        {
            var sch = Car("motor-n20-encoder");
            var names = sch.Assembly!.Motors.Select(m => m.RefDes).ToList();
            sch.Assembly.Motors.Clear();
            foreach (string n in names) sch.Assembly.Modules.Add(new ModuleMount { RefDes = n, X = 0.01, Y = 0.02 });
            var placed = sch.Assembly.Placed(sch, Lib);
            Assert.Equal(names, placed.Motors.Select(m => m.RefDes));
            Assert.DoesNotContain(placed.Modules, m => names.Contains(m.RefDes));
            Assert.Empty(sch.Assembly.Motors);   // the project's own stays as it is
        }

        /// <summary>
        /// Any motor whose shaft lies level carries a rover of a world: the two clear of each other, the wheels of the plate. The right one
        /// stands mirrored on the axle: its leads change places and so do the encoder's outputs, or the rover turns on the spot.
        /// </summary>
        [Theory]
        [InlineData("motor-tt", 300)]
        [InlineData("motor-n20", 300)]
        [InlineData("motor-25ga370", 300)]
        [InlineData("motor-jga25-12v", 100)]
        [InlineData("motor-n20-encoder", 300)]
        [InlineData("motor-jga25-encoder", 100)]
        [InlineData("motor-130", 300)]
        public void ARoverOfAWorldDrivesAheadOnThem(string motor, int atLeast)
        {
            var sch = Car(motor, "VBAT", "VBAT");
            var w = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
            w.Environment.Walls = false;
            var motors = w.Objects.Where(o => Lib.Find(o.PartId ?? "")?.MotorLeads != null).OrderByDescending(o => o.Pose.Y).ToList();
            Assert.Equal(new[] { false, true }, motors.Select(m => m.MirroredLeads));
            var plate = w.Objects.Single(o => o.Shape == "plate");
            var wheels = w.Objects.Where(o => o.Shape == "wheel").ToList();
            var g = new ApproximateGeometry(w, Lib);
            (double Low, double High) Across(WorldObject o)
            {
                var b = g.GeometryOf(o);
                var y = new[] { b.Min.X, b.Max.X }.SelectMany(x => new[] { b.Min.Y, b.Max.Y }.Select(q => o.Pose.Y + o.Pose.Orientation.Rotate(new Vec3(x, q, 0)).Y)).ToList();
                return (y.Min(), y.Max());
            }

            Assert.True(Across(motors[0]).Low > Across(motors[1]).High, "one motor stands in the other");
            Assert.All(wheels, x => Assert.True(Math.Abs(x.Pose.Y) - x.SizeY / 2 > plate.SizeY / 2, "a wheel stands in the plate"));

            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            Assert.True(r.TryGetBody(plate.Id, out var start));   // standing: at full power the strong ones lift their nose for half a second
            r.Step(1.3);   // (in two the fast ones are over the floor's edge)
            Assert.True(r.TryGetBody(plate.Id, out var end));
            var way = end.Position - start.Position;
            double ahead = way.X, yaw = end.Orientation.ToEuler().Yaw - start.Orientation.ToEuler().Yaw;
            _out.WriteLine($"{motor}: motors {motors[0].Pose.Y * 1000:0} mm out, wheels {wheels[0].Pose.Y * 1000:0}; {ahead * 1000:0} mm ahead, {way.Length * 1000:0} mm in all, turned {yaw:0.000} rad");
            // ([teker-kivrim] with nothing to steer by it veers with what its one wheel carries more than the other: up to 13° in a metre)
            Assert.True(ahead > atLeast / 1000.0 && ahead > 0.97 * way.Length, "it drives ahead");
            Assert.InRange(yaw, -0.35, 0.35);
            Assert.InRange(end.Position.Z, start.Position.Z - 0.005, start.Position.Z + 0.005);
            if (!motor.EndsWith("-encoder", StringComparison.Ordinal)) return;
            string Net(WorldObject m, string pin) => w.Cables.First(c => c.A.ObjectId == m.Id && c.A.Pin == pin || c.B.ObjectId == m.Id && c.B.Pin == pin).ProjectNet!;
            Assert.EndsWith("/CAL", Net(motors[0], "C1"));
            Assert.EndsWith("/CBR", Net(motors[1], "C1"));
        }

        [Fact]
        public void TheCircuitsChecksAndTheBoardTakeItForAMotor()
        {
            var sch = Car("motor-jga25-encoder");
            var motor = sch.Parts.First(p => p.PartId == SensingParts.EncoderMotorId);
            Assert.Contains(CircuitDiagnostics.Analyze(sch, Lib), d => d.Code == "DRIVER_STALL" && d.Parts[0] == motor.RefDes);   // it stalls at 1.6 A, the chip gives 1.2
            var board = BoardDocument.Synchronize(sch, Lib);
            Assert.Contains("OUTL", board.PowerNets);
            Assert.DoesNotContain("CAL", board.PowerNets);   // what its encoder says is a signal
            Assert.Equal(new[] { "rpm", "istall", "i0" }, ToleranceModel.Preview(sch, Lib, motor, new ToleranceSettings { Mode = ToleranceMode.Realistic }).Select(d => d.Key));
        }
    }
}
