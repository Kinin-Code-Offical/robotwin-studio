using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [isik] Scene lights (a light component, not a circuit part) light the world's sensors as the view draws them: a point
    /// light by the inverse square of its distance, a spot by its flux over its cone's solid angle, a directional light by its
    /// lux and its shadow; a light fades out at its reach, and one switched off sends nothing.
    /// </summary>
    public class SceneLightTests
    {
        private readonly ITestOutputHelper _out;

        public SceneLightTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private static WorldObject Light(WorldDocument w, string kind, double z, double roll = 0, params (string Key, string Value)[] settings)
        {
            var o = new WorldObject
            {
                Id = w.NextId("O"), Name = "Işık", Kind = WorldObjectKind.Empty, Shape = "empty", SizeX = 0.02, SizeY = 0.02, SizeZ = 0.02,
                Pose = new WorldPose { Z = z, Roll = roll }
            };
            o.Parameters[WorldLights.LightKey] = kind;
            foreach (var (k, v) in settings) o.Parameters[k] = v;
            w.Objects.Add(o);
            return o;
        }

        /// <summary>The lux on the LDR's face after a short run of the world as a run builds it (empties out, lights kept).</summary>
        private double LuxOnLdr(WorldDocument w, WorldObject ldr)
        {
            var run = w.ForRun();
            var wc = WorldCompiler.Compile(run, Lib, c => 0.2);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var physics = WorldPhysics.Build(run, new ApproximateGeometry(run, Lib).GeometryOf, wc);
            var sensing = WorldSensing.Build(run, wc, physics);
            for (int i = 0; i < 200; i++)
            {
                sim.Step(1e-3);
                physics.Advance(1e-3, sim);
                sensing.Advance(sim.Time, 1e-3, sim);
            }

            return wc.Compiled.DevicesOf(wc.ComponentRef(ldr.Id)!).OfType<Photoresistor>().First().Lux;
        }

        [Fact]
        public void APointLightLightsBelowItByTheInverseSquare()
        {
            var w = new WorldDocument { RoomLight = 0 };
            var ldr = w.AddComponent(Lib, "ldr", new WorldPose());
            Light(w, "point", 1.0, 0, (WorldLights.LumenKey, "800"));
            double lux = LuxOnLdr(w, ldr);
            double expected = 800 / (4 * Math.PI) / (1.0 * 1.0) * Math.Pow(1 - Math.Pow(1.0 / 10, 4), 2);   // 63.7 lx at 1 m, its 10 m reach
            _out.WriteLine($"800 lm point light 1 m above: {lux:F1} lx (I/d² {expected:F1} lx; the floor's bounce on top)");
            Assert.InRange(lux, 0.95 * expected, 1.35 * expected);
        }

        [Fact]
        public void ASpotSendsItsFluxIntoItsConeAndNothingBehindIt()
        {
            var w = new WorldDocument { RoomLight = 0 };
            var ldr = w.AddComponent(Lib, "ldr", new WorldPose());
            Light(w, "spot", 1.0, 0, (WorldLights.LumenKey, "800"), (WorldLights.AngleKey, "40"), (WorldLights.InnerKey, "70"));
            double down = LuxOnLdr(w, ldr);
            double omega = 2 * Math.PI * (1 - Math.Cos(20 * Math.PI / 180));
            double expected = 800 / omega * Math.Pow(1 - Math.Pow(1.0 / 15, 4), 2);   // ≈ 2110 lx on its axis at 1 m
            _out.WriteLine($"800 lm 40° spot 1 m above, pointing down: {down:F0} lx ({expected:F0} lx on its axis)");
            Assert.InRange(down, 0.95 * expected, 1.3 * expected);

            var up = new WorldDocument { RoomLight = 0 };
            var ldr2 = up.AddComponent(Lib, "ldr", new WorldPose());
            Light(up, "spot", 1.0, 180, (WorldLights.LumenKey, "800"), (WorldLights.AngleKey, "40"));   // turned over: it lights the sky
            Assert.True(LuxOnLdr(up, ldr2) < 0.01 * expected);
        }

        [Fact]
        public void ALightPastItsReachOrSwitchedOffSendsNothing()
        {
            var w = new WorldDocument { RoomLight = 0 };
            var ldr = w.AddComponent(Lib, "ldr", new WorldPose());
            Light(w, "point", 1.0, 0, (WorldLights.LumenKey, "800"), (WorldLights.RangeKey, "0.5"));
            Assert.True(LuxOnLdr(w, ldr) < 0.05);

            var off = new WorldDocument { RoomLight = 0 };
            var ldr2 = off.AddComponent(Lib, "ldr", new WorldPose());
            var lamp = Light(off, "point", 1.0, 0, (WorldLights.LumenKey, "800"));
            WorldComponents.SetOn(lamp, WorldLights.LightKey, false);
            Assert.False(WorldLights.IsSceneLight(lamp));
            Assert.True(LuxOnLdr(off, ldr2) < 0.05);
        }

        [Fact]
        public void ADirectionalLightGivesItsLuxAndABoxShadesIt()
        {
            var w = new WorldDocument { RoomLight = 0 };
            var ldr = w.AddComponent(Lib, "ldr", new WorldPose());
            Light(w, "directional", 2.0, 0, (WorldLights.LuxKey, "20000"));
            double sun = LuxOnLdr(w, ldr);
            _out.WriteLine($"20 000 lx straight down: {sun:F0} lx");
            Assert.InRange(sun, 0.97 * 20000, 1.3 * 20000);

            var shade = new WorldDocument { RoomLight = 0 };
            var ldr2 = shade.AddComponent(Lib, "ldr", new WorldPose());
            Light(shade, "directional", 2.0, 0, (WorldLights.LuxKey, "20000"));
            var roof = shade.AddBody("box", 0.3, 0.3, 0.01, new WorldPose { Z = 0.3 });
            roof.IsStatic = true;
            double shaded = LuxOnLdr(shade, ldr2);
            _out.WriteLine($"under a 30 cm board: {shaded:F0} lx");
            Assert.True(shaded < 0.25 * sun, "the board's shadow");
        }

        [Fact]
        public void TheApiPutsALightInAndRefusesAKindItDoesNotKnow()
        {
            using var s = new ApiSession();
            System.Text.Json.Nodes.JsonObject Call(string method, string json)
            {
                var r = System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!.AsObject();
                return r;
            }

            Assert.Null(Call("world.load", "{\"example\":\"empty\"}")["error"]);
            var made = Call("world.edit", "{\"ops\":[{\"op\":\"add_light\",\"kind\":\"spot\",\"position\":[0,0,1.5],\"lumens\":1200,\"kelvin\":5000,\"angle_deg\":30}]}");
            Assert.Null(made["error"]);
            var objects = (System.Text.Json.Nodes.JsonArray)made["result"]!["world"]!["objects"]!;   // world.describe lists it as a light
            var light = Assert.Single(objects, x => x!["light"] != null)!["light"]!;
            Assert.Equal("spot", (string)light["kind"]!);
            Assert.Equal(1200, (double)light["lumens"]!, 6);
            Assert.Equal(30, (double)light["angle_deg"]!, 6);
            Assert.True((bool)light["on"]!);
            var bad = Call("world.edit", "{\"ops\":[{\"op\":\"add_light\",\"kind\":\"laser\"}]}");
            Assert.Equal("invalid_param", (string)bad["error"]!["data"]!["reason"]!);
            var list = (System.Text.Json.Nodes.JsonArray)Call("object.list", "{}")["result"]!;
            Assert.Contains(list, x => ((string?)x!["name"] ?? string.Empty).StartsWith("Spot", StringComparison.Ordinal));
        }

        [Fact]
        public void TheSunLightsAnUpturnedSensorByItsCosineAndABoardShadesIt()
        {
            // [isik] the environment's sun: 50 000 lx from 60° up; the room dark so only the sun is read
            WorldDocument Sunny(bool roof)
            {
                var w = new WorldDocument { RoomLight = 0 };
                w.Environment.Sensing = new SensingEnvironment { SunLux = 50000, LightElevationDeg = 60, LightAzimuthDeg = 30 };
                if (roof)
                {
                    var r = w.AddBody("box", 0.4, 0.4, 0.01, new WorldPose { Z = 0.2 });
                    r.IsStatic = true;
                }

                return w;
            }

            var open = Sunny(false);
            double lux = LuxOnLdr(open, open.AddComponent(Lib, "ldr", new WorldPose()));
            double direct = 50000 * Math.Sin(60 * Math.PI / 180);
            _out.WriteLine($"sun 50 000 lx at 60°: {lux:F0} lx (its cosine {direct:F0} lx)");
            Assert.InRange(lux, 0.97 * direct, 1.15 * direct);

            var shaded = Sunny(true);
            double under = LuxOnLdr(shaded, shaded.AddComponent(Lib, "ldr", new WorldPose()));
            _out.WriteLine($"under a 40 cm board: {under:F0} lx");
            Assert.True(under < 0.25 * lux, "the board's shadow");

            var none = new WorldDocument { RoomLight = 0 };
            none.Environment.Sensing = new SensingEnvironment();   // no sun by default: the room alone, as before
            Assert.True(LuxOnLdr(none, none.AddComponent(Lib, "ldr", new WorldPose())) < 1);
        }

        [Fact]
        public void TheApiDescribesTheSunAndTheExposure()
        {
            using var s = new ApiSession();
            System.Text.Json.Nodes.JsonObject Call(string method, string json) =>
                System.Text.Json.Nodes.JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!.AsObject();
            Assert.Null(Call("world.load", "{\"example\":\"empty\"}")["error"]);
            var light = Call("world.describe", "{}")["result"]!["environment"]!["light"]!;
            Assert.Equal(SensingEnvironment.DefaultElevationDeg, (double)light["sun_elevation_deg"]!, 6);
            Assert.Equal(SensingEnvironment.DefaultAzimuthDeg, (double)light["sun_azimuth_deg"]!, 6);
            Assert.Equal(0, (double)light["sun_lux"]!, 6);
            Assert.Null(light["exposure_ev100"]);
        }

        [Fact]
        public void AWarmBulbIsRedderThanDaylight()
        {
            var bulb = WorldLights.Kelvin(2700);
            var day = WorldLights.Kelvin(6500);
            Assert.Equal(1, bulb.R, 3);
            Assert.True(bulb.B < 0.3, "2700 K: little blue");
            Assert.True(day.B > 0.85 && day.R > 0.85, "6500 K: near white");
        }
    }
}
