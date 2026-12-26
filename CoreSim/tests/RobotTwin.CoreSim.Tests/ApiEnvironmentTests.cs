using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-ortam] world.load's environment and arena, checked before the world takes them: a room at −500 °C, a friction below nothing,
    /// a floor −3 m wide, a track called "ovall" and an arena called "ovl" were taken, and the run went on with them.
    /// </summary>
    public class ApiEnvironmentTests
    {
        private static JsonObject Send(ApiSession s, string method, string args = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Empty(string environment) => "{\"example\":\"empty\",\"world\":true,\"environment\":" + environment + "}";

        [Theory]
        [InlineData("{\"track\":\"ovall\"}", "did you mean 'oval'?")]
        [InlineData("{\"step_mode\":\"adaptve\"}", "did you mean 'adaptive'?")]
        [InlineData("{\"floor_material\":\"concrte\"}", "did you mean 'concrete'?")]
        [InlineData("{\"width\":-3}", "'width': must be within")]
        [InlineData("{\"friction\":-1}", "'friction': must be within")]
        [InlineData("{\"ambient_c\":-500}", "'ambient_c': must be within")]
        [InlineData("{\"AirDensity\":-1}", "'air_density': must be within")]
        [InlineData("{\"gravity\":1e9}", "'gravity': must be within")]
        [InlineData("{\"wind_x\":1e9}", "'wind_x': must be within")]
        [InlineData("{\"wall_height\":-1}", "'wall_height': must be within")]
        [InlineData("{\"step_tolerance\":-1}", "'step_tolerance': must be within")]
        [InlineData("{\"obstacles\":[{\"x\":1,\"sizex\":0.5}]}", "did you mean 'size_x'?")]
        [InlineData("{\"obstacles\":[{\"x\":1,\"size_x\":-0.5}]}", "'size_x': must be within")]
        [InlineData("{\"obstacles\":[{\"x\":1,\"shape\":\"ramp\"}]}", "'shape': not a field of obstacles[0]")]
        [InlineData("{\"obstacles\":[5]}", "'obstacles[0]': expected an obstacle")]
        [InlineData("{\"obstacles\":{\"x\":1}}", "expected a list of obstacles")]
        [InlineData("{\"endless\":true,\"walls\":true}", "no edge for walls")]
        public void AValueNoWorldHasIsRefusedAndTheWorldStays(string environment, string says)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", Empty("{\"ambient_c\":31}"));
            var e = Send(s, "world.load", Empty(environment))["error"];
            Assert.True(e != null, "took " + environment);
            Assert.Contains(says, (string)e!["message"]!);
            Assert.Equal(31, (double)Ok(s, "world.describe")["environment"]!["ambient_c"]!);
        }

        [Fact]
        public void TheValuesAreTakenByAnyOfTheirSpellings()
        {
            using var s = new ApiSession();
            Assert.Equal("oval", (string)Ok(s, "world.load", Empty("{\"track\":\"Oval\"}"))["environment"]!["track"]!);
            foreach (string floor in new[] { "concrete", "Beton", "asphalt", "wood", "tile", "carpet", "grass", "sand", "ice", "steel", "rubber" })   // the app's list
                Assert.Equal(floor, (string)Ok(s, "world.load", Empty("{\"floor_material\":\"" + floor + "\"}"))["environment"]!["floor_material"]!);
            Assert.Null(Ok(s, "world.load", Empty("{\"floor_material\":null,\"air_density\":null}"))["environment"]!["floor_material"]);
            var up = Ok(s, "world.load", Empty("{\"gravity\":-9.81}"));
            Assert.Contains("drawn up", (string)up["warnings"]!.AsArray().Single()!);
            Assert.Null(Ok(s, "world.load", Empty("{\"gravity\":1.62}"))["warnings"]);
        }

        /// <summary>[sonsuz-taban] A new world's ground is endless: walls asked of it were left out, and so was a floor's size.</summary>
        [Theory]
        [InlineData("{}", true, false)]
        [InlineData("{\"walls\":true}", false, true)]
        [InlineData("{\"width\":6,\"depth\":4,\"walls\":false}", false, false)]
        [InlineData("{\"width\":6,\"endless\":true}", true, false)]
        [InlineData("{\"walls\":false}", true, false)]
        public void WallsAndASizeAreABoundedFloors(string environment, bool endless, bool walls)
        {
            using var s = new ApiSession();
            var env = Ok(s, "world.load", Empty(environment))["environment"]!;
            Assert.Equal(endless, (bool)env["endless"]!);
            Assert.Equal(walls, (bool)env["walls"]!);
        }

        /// <summary>An obstacle stands on the floor with the size it was given: what falls on it rests on its top.</summary>
        [Fact]
        public void AnObstacleStandsOnTheFloor()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", Empty("{\"obstacles\":[{\"x\":1,\"y\":0,\"size_x\":0.4,\"size_y\":0.4,\"height\":0.1}]}"));
            string Cube(string x) => "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[" + x + ",0,0.2]}";
            var made = Ok(s, "world.edit", "{\"ops\":[" + Cube("1") + "," + Cube("3") + "]}")["ids"]!.AsArray();
            Ok(s, "sim.step", "{\"duration\":1}");
            double Z(int i) => (double)Ok(s, "object.get_pose", new JsonObject { ["id"] = (string)made[i]! }.ToJsonString())["position"]![2]!;
            Assert.Equal(0.1, Z(0), 3);   // an object's place is its base
            Assert.Equal(0, Z(1), 3);
        }

        [Fact]
        public void ASettingOfAnotherKindOfProjectIsToldToBeUnused()
        {
            using var s = new ApiSession();
            var said = Ok(s, "world.load", "{\"example\":\"line-follower\",\"firmware\":false,\"arena\":\"Eight\",\"environment\":{\"gravity\":1.62},\"zzz\":1}")["warnings"]!.AsArray().Select(x => (string)x!).ToList();
            Assert.StartsWith("'zzz'", Assert.Single(said));   // beside what the names' own check says; the environment is the vehicle's own ground's [arac-alani]
            said = Ok(s, "world.load", "{\"example\":\"rc-filter\",\"environment\":{\"gravity\":1.62}}")["warnings"]!.AsArray().Select(x => (string)x!).ToList();
            Assert.Contains(said, x => x.StartsWith("'environment' was not used", StringComparison.Ordinal) && x.Contains("a circuit"));
            said = Ok(s, "world.load", "{\"example\":\"empty\",\"arena\":\"oval\",\"ambient\":60}")["warnings"]!.AsArray().Select(x => (string)x!).ToList();
            Assert.Equal(2, said.Count);
            Assert.Contains(said, x => x.Contains("ambient_c"));
            Assert.Contains("did you mean 'oval'?", (string)Send(s, "world.load", "{\"example\":\"line-follower\",\"firmware\":false,\"arena\":\"ovl\"}")["error"]!["message"]!);
        }

        /// <summary>An experiment sets the same settings: within the same bounds, by the same words.</summary>
        [Fact]
        public void AnExperimentsEnvironmentIsBoundTheSame()
        {
            var w = Sandbox.WorldDocument.Empty("x");
            ExperimentRunner.Apply(w, "environment.Gravity", "1.62");
            ExperimentRunner.Apply(w, "environment.Track", "Oval");
            Assert.Equal((1.62, "oval"), (w.Environment.Gravity, w.Environment.Track));
            Assert.Throws<ToldException>(() => ExperimentRunner.Apply(w, "environment.AmbientC", "-500"));
            Assert.Throws<ToldException>(() => ExperimentRunner.Apply(w, "environment.Track", "ovall"));
            Assert.Equal((25.0, "oval"), (w.Environment.AmbientC, w.Environment.Track));
        }
    }
}
