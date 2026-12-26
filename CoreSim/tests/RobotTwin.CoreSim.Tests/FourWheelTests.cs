using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dort-teker] A rover with a second axle: four motors, or two and two wheels that roll freely. A circuit's third and fourth motor
    /// weighed on the vehicle and turned nothing (docs/gelistirici/tasarim/arac-dort-teker.md).
    /// </summary>
    public class FourWheelTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public FourWheelTests(ITestOutputHelper output) => _out = output;

        /// <summary>TT motors on two driver channels, one for each side: the odd ones left, or the first half left.</summary>
        private static Schematic Car(int motors, string pwm = "", bool halves = false, string part = "motor-tt")
        {
            var sch = new Schematic { Title = "four wheels" };
            void Tie(SchematicPart p, params (string Pin, string Net)[] pins)
            {
                foreach (var (pin, net) in pins) VehicleTemplates.Tie(sch, Lib, p, pin, net);
            }

            Tie(sch.AddPart(Lib, "bat-2s-lipo", new GridPoint(-30, 0)), ("+", "VBAT"), ("-", "GND"));
            foreach (string side in new[] { "L", "R" })
                Tie(sch.AddPart(Lib, "tb6612-ch", new GridPoint(28, side == "L" ? 2 : 22)), ("VM", "VBAT"), ("GND", "GND"), ("PWM", pwm.Length > 0 ? pwm : "PWM" + side), ("OUT", "OUT" + side));
            var (lead, other) = Lib.Find(Lib.FindPreset(part)?.PartId ?? part)!.MotorLeads!.Value;
            for (int i = 0; i < motors; i++)
                Tie(sch.AddPart(Lib, part, new GridPoint(60 + 20 * i, 2)), (lead, (halves ? i < motors / 2 : i % 2 == 0) ? "OUTL" : "OUTR"), (other, "GND"));
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
            return sch;
        }

        private static string Motor(Schematic sch, int n) => sch.Parts.Where(p => Lib.Find(p.PartId)!.MotorLeads != null).ElementAt(n).RefDes;

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FourMotorsTurnTheWheelsOfTwoAxles(bool halves)
        {
            var a = Car(4, halves: halves).Assembly!;
            Assert.Equal(new[] { "L", "R", "L2", "R2" }, a.Motors.Select(m => m.Role));
            var sch = Car(4, halves: halves);
            Assert.Equal(halves ? new[] { 0, 2, 1, 3 } : new[] { 0, 1, 2, 3 }, a.Motors.Select(m => Enumerable.Range(0, 4).Single(i => Motor(sch, i) == m.RefDes)));   // a side's two hang on one driver
            Assert.Equal(-a.AxleX, a.SecondAxle!.Value, 9);
            Assert.Equal(new[] { "L", "R" }, Car(3).Assembly!.Motors.Select(m => m.Role));   // a third alone turns something else
            Assert.Null(Car(2).Assembly!.SecondAxle);
        }

        /// <summary>[motor-fisi] Whatever motor a rover stands on, its plug is under the plate, not in it: an encoder's came out on top.</summary>
        [Fact]
        public void NoMotorsPlugStandsInThePlate()
        {
            var motors = Lib.Presets.Where(p => Lib.Find(p.PartId)?.MotorLeads != null).Select(p => p.Id).ToList();
            var bad = new List<string>();
            int built = 0;
            foreach (string id in motors)
                foreach (int n in new[] { 2, 4 })
                {
                    var w = ProjectAssembly.Build(new ProjectPackage { Schematic = Car(n, part: id) }, Lib);
                    if (w.Objects.FirstOrDefault(o => o.Kind == WorldObjectKind.Body && o.Shape == "plate") is not { } plate) continue;
                    built++;
                    foreach (var m in w.Objects.Where(o => o.PresetId == id))
                        foreach (var (pin, at) in ModelBody.Of(m, Lib)!.Pins)
                        {
                            var p = m.Pose.Position + m.Pose.Orientation.Rotate(at);
                            if (Math.Abs(p.X) < plate.SizeX / 2 && Math.Abs(p.Y) < plate.SizeY / 2 && p.Z > plate.Pose.Z - 0.0002) bad.Add(FormattableString.Invariant($"{id} ×{n} {m.Name} {pin}: {(p.Z - plate.Pose.Z) * 1000:0.0} mm"));
                        }
                }

            _out.WriteLine($"{motors.Count} motors, {built} rovers; {string.Join("; ", bad.Take(30))}");
            Assert.Empty(bad);
            Assert.True(built > 8);
        }

        [Fact]
        public void TheWeightLiesOnTheFourWheelsAsItsCentreSays()
        {
            using var r = new VehicleRunner(Car(4), null, new RunnerOptions());
            r.Step(1);
            var m = r.Mechanics!;
            Assert.Empty(m.Body.CasterPoints);
            double Load(int i) => m.Wheels[i].Wheel.NormalForce;
            double rear = Load(0) + Load(1), front = Load(2) + Load(3), all = m.Body.Mass * m.World.Gravity.Length;
            double xr = m.Wheels[0].Wheel.ContactPoint.X - m.Body.Position.X, xf = m.Wheels[2].Wheel.ContactPoint.X - m.Body.Position.X;   // from the centre of mass, the nose down a little
            _out.WriteLine($"rear {rear:0.000} N, front {front:0.000} N of {all:0.000}; axles {xr * 1000:0.0} and {xf * 1000:0.0} mm from the centre");
            Assert.Equal(all, rear + front, all * 0.01);
            Assert.Equal(all * xf / (xf - xr), rear, all * 0.01);
        }

        private static (double Way, double Turned, double Amps) Drive(Schematic car, double v, double w)
        {
            using var r = new VehicleRunner(car, null, new RunnerOptions());
            var body = r.Mechanics!.Body;
            r.Step(0.3);
            r.DriveDifferential(v, w, new JsonObject());
            r.Step(1.5);
            double way = 0, turned = 0, amps = 0, yaw = body.Orientation.ToEuler().Yaw;
            var at = body.Position;
            for (int i = 0; i < 100; i++)
            {
                r.Step(0.01);
                double now = body.Orientation.ToEuler().Yaw;
                turned += Math.IEEERemainder(now - yaw, 2 * Math.PI);
                way += (body.Position - at).Length;
                (yaw, at) = (now, body.Position);
                amps += r.Mechanics.Wheels.Where(x => x.Motor != null).Average(x => Math.Abs(x.Motor!.Current)) / 100;
            }

            return (way, turned, amps);
        }

        /// <summary>Four driven wheels hold the speed as two do; in a bend they scrub sideways, the more the further apart the axles are.</summary>
        [Fact]
        public void ItKeepsTheSpeedAskedForAndTurnsAsFourWheelsDo()
        {
            var four = Drive(Car(4), 0.3, 0);
            _out.WriteLine($"straight: {four.Way:0.0000} m in a second, {four.Turned:0.000} rad, {four.Amps:0.000} A a motor");
            Assert.Equal(0.3, four.Way, 0.006);
            Assert.InRange(four.Turned, -0.01, 0.01);

            var two = Drive(Car(2), 0.2, 1);
            double last = two.Turned, amps = 0;
            _out.WriteLine($"in a bend: {two.Turned:0.000} rad/s on two wheels, {two.Amps:0.000} A a motor");
            Assert.Equal(1, two.Turned, 0.03);
            foreach (double apart in new[] { 0.07, 0.1, 0.13 })
            {
                var car = Car(4);
                (car.Assembly!.AxleX, car.Assembly.Axle2X) = (-apart / 2, apart / 2);
                var bend = Drive(car, 0.2, 1);
                _out.WriteLine($"axles {apart * 1000:0} mm apart: {bend.Turned:0.000} rad/s, {bend.Amps:0.000} A a motor");
                Assert.InRange(bend.Turned, 0.3, last);
                Assert.True(bend.Amps > amps, "the scrubbing costs current");
                (last, amps) = (bend.Turned, bend.Amps);
            }
        }

        /// <summary>Two motors and two wheels that roll freely go the way two motors and a caster do; their own wheels turn along.</summary>
        [Fact]
        public void WheelsWithoutAMotorRollFreely()
        {
            var car = Car(2);
            car.Assembly!.Axle2X = 0.06;
            using var r = new VehicleRunner(car, null, new RunnerOptions());
            var m = r.Mechanics!;
            Assert.Equal(4, m.Wheels.Count);
            r.Step(0.3);
            r.DriveDifferential(0.3, 0, new JsonObject());
            r.Step(1);
            double from = m.Body.Position.X, turned = m.Wheels[2].Wheel.Angle;
            r.Step(1);
            double way = m.Body.Position.X - from, rolled = (m.Wheels[2].Wheel.Angle - turned) * m.Wheels[2].Wheel.Radius;
            _out.WriteLine($"{way:0.0000} m gone, {rolled:0.0000} m rolled by a free wheel; it carries {m.Wheels[2].Wheel.NormalForce:0.000} N");
            Assert.Equal(0.3, way, 0.006);
            Assert.Equal(way, rolled, 0.003);
            Assert.True(m.Wheels[2].Wheel.NormalForce > 0.1);
        }

        /// <summary>The rover of a world on four wheels: the motors clear of each other, all wheels on the floor, straight ahead.</summary>
        [Theory]
        [InlineData("motor-tt", 4, 0.07)]
        [InlineData("motor-tt", 4, 0.14)]
        [InlineData("motor-tt", 2, 0.12)]
        [InlineData("motor-n20", 4, 0.07)]
        public void ARoverOfAWorldStandsOnFourWheels(string part, int motors, double apart)
        {
            var sch = Car(motors, "VBAT", part: part);
            (sch.Assembly!.AxleX, sch.Assembly.Axle2X) = (-apart / 2, apart / 2);
            var w = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
            w.Environment.Walls = false;
            var turning = w.Objects.Where(o => Lib.Find(o.PartId ?? "")?.MotorLeads != null).ToList();
            var wheels = w.Objects.Where(o => o.Shape == "wheel").ToList();
            var plate = w.Objects.Single(o => o.Shape == "plate");
            Assert.Equal((motors, 4), (turning.Count, wheels.Count));
            Assert.DoesNotContain(w.Objects, o => o.Shape == "sphere");
            Assert.Equal(new[] { -apart / 2, apart / 2 }, wheels.Select(o => Math.Round(o.Pose.X, 9)).Distinct().OrderBy(x => x));
            var g = new ApproximateGeometry(w, Lib);
            (Vec3 Low, Vec3 High) Box(WorldObject o)
            {
                var b = g.GeometryOf(o);
                var c = Enumerable.Range(0, 8).Select(k => o.Pose.Orientation.Rotate(new Vec3((k & 1) == 0 ? b.Min.X : b.Max.X, (k & 2) == 0 ? b.Min.Y : b.Max.Y, (k & 4) == 0 ? b.Min.Z : b.Max.Z)) + new Vec3(o.Pose.X, o.Pose.Y, o.Pose.Z)).ToList();
                return (new Vec3(c.Min(p => p.X), c.Min(p => p.Y), c.Min(p => p.Z)), new Vec3(c.Max(p => p.X), c.Max(p => p.Y), c.Max(p => p.Z)));
            }

            var boxes = turning.Select(Box).ToList();
            for (int i = 0; i < boxes.Count; i++)
            {
                Assert.True(boxes[i].Low.X >= -plate.SizeX / 2 - 1e-9 && boxes[i].High.X <= plate.SizeX / 2 + 1e-9, "a motor hangs over the plate's end");
                for (int j = 0; j < i; j++)
                    Assert.True(boxes[i].Low.X > boxes[j].High.X - 1e-6 || boxes[j].Low.X > boxes[i].High.X - 1e-6 || boxes[i].Low.Y > boxes[j].High.Y - 1e-6 || boxes[j].Low.Y > boxes[i].High.Y - 1e-6,
                        "one motor stands in another");
            }

            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            Assert.True(r.TryGetBody(plate.Id, out var start));
            r.Step(1.3);
            Assert.True(r.TryGetBody(plate.Id, out var end));
            var way = end.Position - start.Position;
            double yaw = end.Orientation.ToEuler().Yaw - start.Orientation.ToEuler().Yaw;
            _out.WriteLine($"{motors} {part}, axles {apart * 1000:0} mm apart, plate {plate.SizeX * 1000:0} mm: {way.X * 1000:0} mm ahead, {way.Length * 1000:0} in all, turned {yaw:0.000} rad, {(end.Position.Z - start.Position.Z) * 1000:0.0} mm up");
            Assert.True(way.X > 0.3 && way.X > 0.99 * way.Length, "it drives ahead");
            Assert.InRange(yaw, -0.2, 0.2);
            Assert.InRange(end.Position.Z, start.Position.Z - 0.005, start.Position.Z + 0.005);
        }

        /// <summary>Two motors more in the circuit: the world's rover gets a second axle, and its caster makes way.</summary>
        [Fact]
        public void ARoverGetsItsSecondAxleWithTwoMotorsMore()
        {
            var sch = Car(2, "VBAT");
            var package = new ProjectPackage { Schematic = sch };
            var w = ProjectAssembly.Build(package, Lib);
            w.Environment.Walls = false;
            Assert.Single(w.Objects, o => o.Shape == "sphere");
            for (int i = 0; i < 2; i++)
            {
                var m = sch.AddPart(Lib, "motor-tt", new GridPoint(100 + 20 * i, 2));
                VehicleTemplates.Tie(sch, Lib, m, "A", i == 0 ? "OUTL" : "OUTR");
                VehicleTemplates.Tie(sch, Lib, m, "B", "GND");
            }

            var report = ProjectAssembly.Sync(w, package, Lib);
            _out.WriteLine(string.Join("; ", report.Notes));
            Assert.Equal(2, report.Added);
            Assert.DoesNotContain(w.Objects, o => o.Shape == "sphere");
            var whole = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
            List<string> Wheels(WorldDocument x) => x.Objects.Where(o => o.Shape == "wheel").Select(o => FormattableString.Invariant($"{o.ProjectRef} {o.Pose.X:0.0000} {o.Pose.Y:0.0000} {o.Pose.Z:0.0000}")).OrderBy(n => n, StringComparer.Ordinal).ToList();
            Assert.Equal(Wheels(whole), Wheels(w));
            Assert.Equal(4, w.Joints.Count(j => j.PortB == "shaft"));
            Assert.False(ProjectAssembly.Sync(w, package, Lib).Changed);

            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var plate = w.Objects.Single(o => o.Shape == "plate");
            Assert.True(r.TryGetBody(plate.Id, out var start));
            r.Step(1);
            Assert.True(r.TryGetBody(plate.Id, out var end));
            var way = end.Position - start.Position;
            _out.WriteLine($"{way.X * 1000:0} mm ahead of {way.Length * 1000:0}");
            Assert.True(way.X > 0.3 && way.X > 0.99 * way.Length);
        }

        /// <summary>A world's rover takes a speed and a turn on its four wheels, forwards and back.</summary>
        [Fact]
        public void AWorldsRoverIsDrivenOnFourWheels()
        {
            var w = ProjectAssembly.Build(new ProjectPackage { Schematic = Car(4) }, Lib);
            w.Environment.Walls = false;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var plate = w.Objects.Single(o => o.Shape == "plate");
            r.Step(0.2);
            var told = r.DriveDifferential(-0.2, 0, new JsonObject());
            Assert.Equal(4, told["wheels"]!.AsArray().Count);
            Assert.True(r.TryGetBody(plate.Id, out var a));
            r.Step(1);
            Assert.True(r.TryGetBody(plate.Id, out var b));
            _out.WriteLine($"asked for 0.2 m/s back: {(b.Position.X - a.Position.X) * 1000:0} mm in a second");
            Assert.InRange(b.Position.X - a.Position.X, -0.21, -0.17);
            r.DriveDifferential(0, 1, new JsonObject());
            r.Step(1);
            Assert.True(r.TryGetBody(plate.Id, out var c));
            double turned = c.Orientation.ToEuler().Yaw - b.Orientation.ToEuler().Yaw;
            _out.WriteLine($"asked for 1 rad/s on the spot: {turned:0.000} rad in a second, {(c.Position - b.Position).Length * 1000:0} mm away");
            Assert.InRange(turned, 0.3, 1);
        }

        /// <summary>A wheel is a tyre on a spring in the vehicle's own mechanics and a rubber body on the floor in a world: both turn the same car alike.</summary>
        [Theory]
        [InlineData(0.07)]
        [InlineData(0.13)]
        public void BothModelsTurnItAlike(double apart)
        {
            var sch = Car(4);
            (sch.Assembly!.AxleX, sch.Assembly.Axle2X) = (-apart / 2, apart / 2);
            var w = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
            w.Environment.Walls = false;
            var wheels = w.Objects.Where(o => o.Shape == "wheel").ToList();
            sch.Assembly.Width = wheels.Max(o => o.Pose.Y) - wheels.Min(o => o.Pose.Y) - sch.Assembly.WheelWidth - 0.006;   // the same track
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            string plate = w.Objects.Single(o => o.Shape == "plate").Id;
            r.Step(0.2);
            r.DriveDifferential(0.2, 1, new JsonObject());
            r.Step(1);
            Assert.True(r.TryGetBody(plate, out var from));
            r.Step(1);
            Assert.True(r.TryGetBody(plate, out var to));
            double world = Math.IEEERemainder(to.Orientation.ToEuler().Yaw - from.Orientation.ToEuler().Yaw, 2 * Math.PI), vehicle = Drive(sch, 0.2, 1).Turned;
            _out.WriteLine($"axles {apart * 1000:0} mm apart, asked for 1 rad/s: {world:0.000} in a world, {vehicle:0.000} on the Assembly page");
            Assert.InRange(world / vehicle, 0.88, 1.12);
        }

        [Fact]
        public void TheApiGivesARoverItsSecondAxle()
        {
            using var s = new ApiSession();
            JsonNode Call(string method, string p) => s.Call(method, (JsonObject)JsonNode.Parse(p)!)!;
            JsonNode Edit(string op) => Call("circuit.edit", "{\"ops\": [" + op + "]}")["results"]![0]!;
            string path = Path.Combine(Path.GetTempPath(), "robotwin-dort-" + Guid.NewGuid().ToString("N") + ".rwproj");
            new ProjectPackage { Schematic = Car(2) }.Save(path);
            Call("circuit.open", "{\"path\": " + JsonValue.Create(path)!.ToJsonString() + "}");
            File.Delete(path);
            var v = Call("circuit.vehicle", "{}");
            Assert.True(v.AsObject().ContainsKey("axle2_x"));
            Assert.Null(v["axle2_x"]);
            Assert.Equal(0.06, (double)Edit("{\"op\": \"vehicle\", \"axle2_x\": 0.06}")["axle2_x"]!, 9);
            Assert.Empty(Call("circuit.vehicle", "{}")["missing"]!.AsArray());   // the second axle rolls freely
            foreach (string at in new[] { "0", "0.2" }) Assert.Throws<ApiException>(() => Edit("{\"op\": \"vehicle\", \"axle2_x\": " + at + "}"));   // in the first's wheels; off the plate
            Assert.Null(Edit("{\"op\": \"vehicle\", \"axle2_x\": null}")["axle2_x"]);

            Edit("{\"op\": \"add_part\", \"part\": \"motor-tt\", \"ref\": \"M8\"}");
            Assert.Equal("L2", (string)Edit("{\"op\": \"mount\", \"ref\": \"M8\", \"role\": \"l2\"}")["role"]!);
            v = Call("circuit.vehicle", "{}");
            Assert.Equal(new[] { "R2" }, v["missing"]!.AsArray().Select(x => (string)x!));
            Assert.Equal(-(double)v["axle_x"]!, (double)v["axle2_x"]!, 9);
        }
    }
}
