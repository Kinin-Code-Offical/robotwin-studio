using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [arac-geri] A vehicle whose motors hang between the two outputs of an H-bridge (a DRV8833, as on most small robot cars): asked for a
    /// speed it stood still, one output of the bridge switched and the other left open, and was said to have one-way drivers.
    /// </summary>
    public class BridgeVehicleTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public BridgeVehicleTests(ITestOutputHelper output) => _out = output;

        /// <summary>Its motors, left and right in turn, on a DRV8833's two bridges; <paramref name="swapped"/> tells which hang on them the other way round, mounted so too.</summary>
        private static Schematic Car(int motors = 2, Func<int, bool>? swapped = null, bool mounted = false)
        {
            var sch = new Schematic { Title = "bridge car" };
            void Tie(SchematicPart p, params (string Pin, string Net)[] pins)
            {
                foreach (var (pin, net) in pins) VehicleTemplates.Tie(sch, Lib, p, pin, net);
            }

            Tie(sch.AddPart(Lib, "bat-2s-lipo", new GridPoint(-30, 0)), ("+", "VBAT"), ("-", "GND"));
            Tie(sch.AddPart(Lib, "drv8833", new GridPoint(28, 2)), ("VM", "VBAT"), ("GND", "GND"), ("AIN1", "A1"), ("AIN2", "A2"), ("BIN1", "B1"), ("BIN2", "B2"), ("AOUT1", "OA1"), ("AOUT2", "OA2"), ("BOUT1", "OB1"), ("BOUT2", "OB2"));
            for (int i = 0; i < motors; i++)
            {
                string h = i % 2 == 0 ? "OA" : "OB";
                bool other = swapped?.Invoke(i) == true;
                Tie(sch.AddPart(Lib, "motor-tt", new GridPoint(60 + 20 * i, 2)), ("A", h + (other ? 2 : 1)), ("B", h + (other ? 1 : 2)));
            }

            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
            if (mounted)
                foreach (var m in sch.Assembly.Motors) m.Reverse = swapped!(m.Role.StartsWith("L", StringComparison.Ordinal) ? (m.Role.Length > 1 ? 2 : 0) : m.Role.Length > 1 ? 3 : 1);
            return sch;
        }

        private static (double Ahead, double Turned) Go(VehicleRunner r, double seconds = 1)
        {
            var body = r.Mechanics!.Body;
            var from = body.Position;
            double yaw = body.Orientation.ToEuler().Yaw;
            r.Step(seconds);
            return ((body.Position - from).Dot(new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0)), Math.IEEERemainder(body.Orientation.ToEuler().Yaw - yaw, 2 * Math.PI));
        }

        [Theory]
        [InlineData(2, false)]
        [InlineData(2, true)]
        [InlineData(4, false)]
        public void ItGoesBothWaysAndTurnsOnTheSpot(int motors, bool swapped)
        {
            foreach (var (v, w) in new[] { (0.2, 0.0), (-0.2, 0.0), (0.0, 1.0), (-0.15, -0.8) })
            {
                using var r = new VehicleRunner(Car(motors, _ => swapped), null, new RunnerOptions());
                r.Step(0.3);
                var told = r.DriveDifferential(v, w, new JsonObject());
                Assert.Null(told["note"]);
                Assert.All(told["wheels"]!.AsArray(), x => Assert.False((bool)x!["clipped"]!));
                r.Step(1);
                var (ahead, turned) = Go(r);
                _out.WriteLine($"{motors} motors{(swapped ? ", leads swapped" : "")}, asked for {v} m/s and {w} rad/s: {ahead:0.000} m, {turned:0.000} rad");
                if (w == 0) Assert.InRange(ahead, v - 0.005, v + 0.005);
                if (motors == 2) Assert.InRange(turned, w - 0.03, w + 0.03);
                else Assert.InRange(turned, Math.Min(0.6 * w, w) - 0.01, Math.Max(0.6 * w, w) + 0.01);   // four wheels scrub
            }
        }

        /// <summary>Of the two on one bridge the second is mounted mirrored and its leads are swapped: they pull the same way.</summary>
        [Fact]
        public void AMirroredMotorOnTheSameBridgePullsAlong()
        {
            using var r = new VehicleRunner(Car(4, i => i >= 2, mounted: true), null, new RunnerOptions());
            r.Step(0.3);
            foreach (double v in new[] { 0.2, -0.2 })
            {
                r.DriveDifferential(v, 0, new JsonObject());
                r.Step(1);
                Assert.InRange(Go(r).Ahead, v - 0.005, v + 0.005);
                var rpm = r.Mechanics!.Wheels.Select(x => (x.Mount.Reverse ? -1 : 1) * x.Motor!.OutputRpm).ToList();
                _out.WriteLine($"{v} m/s: {string.Join(", ", rpm.Select(x => x.ToString("0.0")))} rpm");
                Assert.All(rpm, x => Assert.Equal(rpm[0], x, 1.5));
            }
        }

        /// <summary>A bridge brakes as well: asked to go slower, it is there in under half a second. A share of the supply has its sign, and let go it coasts.</summary>
        [Fact]
        public void ItBrakesTakesASignedShareAndLetsGo()
        {
            using var r = new VehicleRunner(Car(), null, new RunnerOptions());
            r.Step(0.3);
            r.DriveDifferential(0.3, 0, new JsonObject());
            r.Step(1);
            r.DriveDifferential(0.1, 0, new JsonObject());
            r.Step(0.4);
            double slowed = Go(r, 0.2).Ahead / 0.2;
            _out.WriteLine($"from 0.3 to 0.1 m/s: {slowed:0.000} after 0.4 s");
            Assert.InRange(slowed, 0.095, 0.105);

            string motor = r.Mechanics!.Wheels[0].Mount.RefDes;
            JsonNode Item() => r.ListActuators().Single(x => (string)x!["name"]! == motor)!;
            Assert.True((bool)Item()["two_way"]!);
            Assert.Equal(-0.5, (double)r.SetActuator(motor, new JsonObject { ["mode"] = "duty", ["value"] = -0.5 })["duty"]!, 9);
            r.Step(0.5);
            Assert.Equal(-0.5, (double)Item()["duty"]!, 9);
            Assert.True((double)Item()["speed_rpm"]! < -50 && (double)Item()["voltage_v"]! < -2);
            var shared = r.DriveDifferential(-0.3, 0, new JsonObject { ["max_speed"] = 0.6 })["wheels"]!.AsArray();
            Assert.All(shared, x => Assert.True((double)x!["duty"]! == -0.5 && !(bool)x["clipped"]!));

            r.ReleaseAll();
            r.Step(0.02);
            Assert.False((bool)Item()["commanded"]!);
            Assert.Equal(0, (double)Item()["duty"]!, 9);
            Assert.Equal(0, r.Mechanics.Wheels[0].Motor!.Current, 0.001);   // both inputs low: the bridge is open
        }
    }
}
