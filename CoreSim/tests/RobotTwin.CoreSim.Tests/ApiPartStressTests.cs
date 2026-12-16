using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-yukler] A part's strength through the API: a steel cantilever under each kind of load, what each put on it as asked,
    /// its tip's deflection beam theory's, and each wrong load named.
    /// </summary>
    public class ApiPartStressTests
    {
        private readonly ITestOutputHelper _out;

        public ApiPartStressTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Send(ApiSession s, string method, string paramsJson = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Send(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static double[] Arr(JsonNode n) => ((JsonArray)n).Select(v => (double)v!).ToArray();

        private static ApiSession Bar()
        {
            var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":100,\"y\":10,\"z\":10}}]}");
            return s;
        }

        [Fact]
        public void EachKindOfLoadPutsOnWhatWasAsked()
        {
            using var s = Bar();
            string Run(string loads) => "{\"fixed\":\"-x\",\"material\":\"ÇELİK\",\"element_size\":2.5,\"loads\":[" + loads + "]}";
            var steel = StructuralMaterial.For("ÇELİK");
            var r = Ok(s, "part.stress", Run("{\"kind\":\"force\",\"faces\":\"+x\",\"force\":[0,0,-100]},{\"kind\":\"torque\",\"faces\":\"+x\",\"torque\":[2,0,0]},{\"kind\":\"acceleration\",\"acceleration\":[0,0,-49.05]},{\"kind\":\"spin\",\"rpm\":600,\"axis\":\"z\",\"at\":[-50,0,0]}"));
            var applied = (JsonArray)r["applied"]!;
            Assert.Equal(new[] { "force", "torque", "acceleration", "spin" }, applied.Select(a => (string)a!["kind"]!));
            double mass = steel.Density * 1e-5;
            Assert.Equal(-100, Arr(applied[0]!["force"]!)[2], 6);
            Assert.Equal(0, Arr(applied[1]!["force"]!)[2], 6);
            Assert.Equal(2, Arr(applied[1]!["moment"]!)[0], 6);
            Assert.Equal(-mass * 49.05, Arr(applied[2]!["force"]!)[2], 6);
            _out.WriteLine(r["applied"]!.ToJsonString());

            // a force on the tip alone: F·L³/3EI with shear, read at the tip
            var tip = Ok(s, "part.stress", Run("{\"faces\":\"+x\",\"force\":[0,0,-100]}").Replace("\"loads\"", "\"field\":\"stress\",\"probe\":[50,0,5],\"loads\""));
            double i = 1e-8 / 12, down = 100 * 1e-3 / (3 * steel.E * i) * 1000;
            double got = -Arr(tip["probe"]!["displacement"]!)[2];
            _out.WriteLine($"tip {got:F5} mm (FL³/3EI {down:F5}), safety {(double)tip["safety_factor"]!:F2}");
            Assert.InRange(got / down, 0.98, 1.03);
            Assert.Equal((double)tip["max_stress"]!, Arr(tip["field"]!["values"]!).Max(), 9);
        }

        /// <summary>[fem-yer-degistirme] A tip taken down without a load: the force it takes in the answer, and an axis it does not hold named.</summary>
        [Fact]
        public void AFaceIsTakenAsFarAsAsked()
        {
            using var s = Bar();
            string Run(string axes, string move) => "{\"fixed\":\"-x\",\"material\":\"ÇELİK\",\"element_size\":2.5,\"fixtures\":[{\"faces\":\"+x\",\"axes\":\"" + axes + "\",\"move\":" + move + "}]}";
            var r = Ok(s, "part.stress", Run("z", "[0,0,-0.2]"));
            var holds = (JsonArray)r["holds"]!;
            _out.WriteLine(holds.ToJsonString());
            Assert.Equal(2, holds.Count);
            Assert.InRange(-Arr(holds[1]!)[2], 98, 102);   // beam theory 99.2 N
            Assert.Equal(Arr(holds[0]!)[2], -Arr(holds[1]!)[2], 3);
            Assert.Contains("fixtures[0].move", Send(s, "part.stress", Run("z", "[0.1,0,0]"))["error"]!.ToJsonString());
        }

        /// <summary>A bar welded to a wall, a weight on its end: its study takes what the run put on it, needs no fixture, and reads beam theory's stress at its middle.</summary>
        [Fact]
        public void APartTakesTheLoadsItCarriedInTheWorld()
        {
            using var s = Bar();
            string Error(string load) => Send(s, "part.stress", "{\"loads\":[" + load + "]}")["error"]!.ToJsonString();
            Assert.Contains("analysis.run", Error("{\"kind\":\"world\",\"object\":\"Bar\"}"));
            var w = new WorldDocument { Title = "bracket" };
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() }.ToJsonString());
            Ok(s, "world.edit", "{\"ops\":[" +
                "{\"op\":\"add_body\",\"name\":\"Wall\",\"size\":[0.02,0.02,0.1],\"position\":[-0.06,0,0],\"fixed\":true,\"material\":\"steel\"}," +
                "{\"op\":\"add_body\",\"name\":\"Bar\",\"size\":[0.1,0.01,0.01],\"position\":[0,0,0.05],\"material\":\"steel\"}," +
                "{\"op\":\"add_body\",\"name\":\"Weight\",\"size\":[0.02,0.02,0.02],\"position\":[0.06,0,0.045],\"material\":\"steel\",\"mass_g\":2000}," +
                "{\"op\":\"join\",\"kind\":\"fixed\",\"a\":\"Bar\",\"b\":\"Wall\"}," +
                "{\"op\":\"join\",\"kind\":\"fixed\",\"a\":\"Weight\",\"b\":\"Bar\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.1,\"stress\":[\"Bar\"],\"fem\":{\"cells\":100,\"instants\":1}}");
            string Study(string moments) => "{\"material\":\"ÇELİK\",\"element_size\":2.5,\"probe\":[0,0,10],\"loads\":[{\"kind\":\"world\",\"object\":\"Bar\"," + moments + "}]}";
            var r = Ok(s, "part.stress", Study("\"time\":0.1"));
            double g = 9.81, bar = 7850 * 1e-5, moment = bar * g * 0.1 / 8 + 2 * g * 0.06, sigma = moment * 0.005 / (1e-8 / 12) / 1e6;   // over the middle: half the bar, the weight 60 mm off
            double got = (double)r["probe"]!["stress"]!, off = (double)r["applied"]![0]!["unbalanced"]!;
            _out.WriteLine($"{got:F2} MPa, beam theory {sigma:F2}; off balance {off:E2}");
            Assert.InRange(got / sigma, 0.97, 1.03);
            Assert.True(off < 1e-3);

            // three moments: each solved, the one with the highest stress first in view
            var several = Ok(s, "part.stress", Study("\"moments\":3"));
            var cases = (JsonArray)several["cases"]!;
            Assert.Equal(3, cases.Count);
            Assert.Equal((double)several["max_stress"]!, cases.Max(c => (double)c!["max_stress"]!), 9);
            Assert.Equal(0.1, (double)cases[2]!["time"]!, 6);
            Assert.Contains("loads[0].object", Error("{\"kind\":\"world\",\"object\":\"Weight\"}"));
            Assert.Contains("loads[0].from", Error("{\"kind\":\"world\",\"object\":\"Bar\",\"from\":5}"));
        }

        /// <summary>The creep, viscoelastic and crack studies take the same loads: their answer before any time has passed is part.stress's, and a crack sees a force the same however it is given.</summary>
        [Fact]
        public void TheLongStudiesTakeTheSameLoads()
        {
            using var s = Bar();
            const string setup = "\"fixed\":\"-x\",\"material\":\"PLA\",\"element_size\":3.4,\"probe\":[50,5,10],";
            const string loads = "\"loads\":[{\"kind\":\"torque\",\"faces\":\"+x\",\"torque\":[0.5,0,0]},{\"kind\":\"remote\",\"faces\":\"+x\",\"force\":[0,0,-5],\"at\":[80,0,5]}]";
            double Length(JsonNode v) => Math.Sqrt(Arr(v).Sum(x => x * x));
            double still = Length(Ok(s, "part.stress", "{" + setup + loads + "}")["probe"]!["displacement"]!);
            double creep = Arr(Ok(s, "part.creep", "{" + setup + loads + ",\"A\":1e-12,\"n\":3,\"hours\":1,\"frames\":2}")["displacement"]!)[0];
            var slow = Ok(s, "part.viscoelastic", "{" + setup + loads + ",\"prony\":{\"e_inf_mpa\":1000,\"arms\":[[1000,10]]},\"seconds\":1000,\"frames\":2}");
            double instant = Arr(slow["displacement"]!)[0] * 2000e6 / StructuralMaterial.For("PLA").E, late = Arr(slow["displacement"]!)[2];
            _out.WriteLine($"held still {still:F4} mm, creep at first {creep:F4}, viscoelastic at first {instant:F4} and {late / Arr(slow["displacement"]!)[0]:F3} times as far after its arm let go");
            Assert.Equal(still, creep, still * 1e-3);
            Assert.Equal(still, instant, still * 1e-3);
            Assert.InRange(late / Arr(slow["displacement"]!)[0], 1.98, 2.01);

            // a crack across the bar's top under the same pull on its tip, given as a force and as a remote load at the tip's middle
            string Crack(string load, string cycles = "") => "{\"fixed\":\"-x\",\"material\":\"ÇELİK\",\"element_size\":3.4,\"loads\":[" + load + "],\"crack\":{\"point\":[0,0,10],\"normal\":[1,0,0],\"front\":[0,1,0],\"length_mm\":2}" + cycles + "}";
            double force = (double)Ok(s, "part.crack", Crack("{\"faces\":\"+x\",\"force\":[1000,0,0]}"))["k_i"]!, remote = (double)Ok(s, "part.crack", Crack("{\"kind\":\"remote\",\"faces\":\"+x\",\"force\":[1000,0,0],\"at\":[50,0,5]}"))["k_i"]!;
            _out.WriteLine($"K_I {force:F4} by a force, {remote:F4} MPa√m by a remote load");
            Assert.Equal(force, remote, force * 1e-3);
            string Error(string p) => Send(s, "part.crack", p)["error"]!.ToJsonString();
            Assert.Contains("cycles.swing", Error(Crack("{\"kind\":\"torque\",\"faces\":\"+x\",\"torque\":[1,0,0]}", ",\"cycles\":{\"delta_force\":1}")));
            Assert.Contains("ivme", Error(Crack("{\"kind\":\"acceleration\",\"acceleration\":[0,0,-9.81]}")));
        }

        [Fact]
        public void AWrongLoadIsNamed()
        {
            using var s = Bar();
            string Error(string loads) => Send(s, "part.stress", "{\"fixed\":\"-x\",\"loads\":[" + loads + "]}")["error"]!.ToJsonString();
            Assert.Contains("loads[0].kind", Error("{\"kind\":\"wind\"}"));
            Assert.Contains("loads[0].at", Error("{\"kind\":\"remote\",\"faces\":\"+x\",\"force\":[1,0,0]}"));
            Assert.Contains("loads[1].rpm", Error("{\"faces\":\"+x\",\"force\":[1,0,0]},{\"kind\":\"spin\"}"));
            Assert.Contains("loads[0].preload", Error("{\"kind\":\"bolt\",\"faces\":\"+x\"}"));
            Assert.Contains("loads[0].faces", Error("{\"kind\":\"bolt\",\"faces\":\"+x\",\"preload\":1000}"));
            Assert.Contains("radius", Error("{\"faces\":\"+x\",\"force\":[1,0,0],\"radius\":2}"));
        }

        [Fact]
        public void CombinationsGiveEachAnswerAndTheWorst()
        {
            using var s = Bar();
            const string loads = "\"fixed\":\"-x\",\"material\":\"ÇELİK\",\"element_size\":5,\"loads\":[{\"faces\":\"+x\",\"force\":[0,0,-100],\"case\":\"dead\"},{\"faces\":\"+x\",\"force\":[0,60,0],\"case\":\"live\"}]";
            var each = Ok(s, "part.stress", "{" + loads + "}");
            Assert.Equal(new[] { "dead", "live" }, ((JsonArray)each["cases"]!).Select(c => (string)c!["name"]!));
            var r = Ok(s, "part.stress", "{" + loads + ",\"combinations\":[{\"factors\":{\"dead\":1.35}},{\"name\":\"ULS\",\"factors\":{\"dead\":1.35,\"live\":1.5}}]}");
            Assert.Equal("ULS", (string)r["worst_case"]!);
            Assert.Equal("1.35·dead", (string)r["cases"]![0]!["name"]!);
            Assert.Equal((double)r["cases"]![1]!["max_stress"]!, (double)r["max_stress"]!);
            Assert.Equal(1.35, (double)r["cases"]![0]!["max_stress"]! / (double)each["cases"]![0]!["max_stress"]!, 6);
            // the limits of the worst combination: the live load alone can go further than both together
            var l = Ok(s, "part.stress", "{\"limits\":true," + loads + ",\"combinations\":[{\"factors\":{\"dead\":1.35,\"live\":1.5}}]}")["limits"]!;
            Assert.Equal((double)r["safety_factor"]!, (double)l["all"]!, 6);
            Assert.Equal(60 * (double)l["loads"]![1]!["factor"]!, (double)l["loads"]![1]!["size"]!, 6);
            Assert.True((double)l["loads"]![1]!["factor"]! > (double)l["all"]!);
            Assert.Contains("factors.wind", Send(s, "part.stress", "{" + loads + ",\"combinations\":[{\"factors\":{\"wind\":1}}]}")["error"]!.ToJsonString());
        }

        [Fact]
        public void EachLoadOfATransientTakesItsOwnHistory()
        {
            // the load along Y put on slowly while the one along Z never comes: the tip goes where the first alone puts it
            using var s = Bar();
            var r = Ok(s, "part.transient", "{\"fixed\":\"-x\",\"material\":\"ÇELİK\",\"element_size\":5,\"duration\":0.06,\"loads\":[{\"faces\":\"+x\",\"force\":[0,60,0],\"history\":\"ramp:0.05\"},{\"faces\":\"+x\",\"force\":[0,0,-100],\"history\":[[0,0]]}]}");
            var y = Arr(r["displacement"]!["y"]!);
            var z = Arr(r["displacement"]!["z"]!);
            var held = Arr(r["static"]!);
            _out.WriteLine($"y {y.Last():F5} mm (held still {held[1]:F5}), z at most {z.Max(Math.Abs):G2}");
            Assert.InRange(y.Last() / held[1], 0.98, 1.02);
            Assert.True(z.Max(Math.Abs) < 0.01 * Math.Abs(held[2]));
        }

        [Fact]
        public void AShakenPartTakesAnAccelerationInTime()
        {
            // half a 5 g shock's worth put on at once: the tip goes to nearly twice where the same acceleration held still puts it
            using var s = Bar();
            var r = Ok(s, "part.transient", "{\"fixed\":\"-x\",\"material\":\"ÇELİK\",\"element_size\":5,\"loads\":[{\"kind\":\"acceleration\",\"acceleration\":[0,0,-49.05]}]}");
            double factor = (double)r["dynamic_factor"]!;
            _out.WriteLine($"dynamic factor {factor:F3}");
            Assert.InRange(factor, 1.8, 2.05);
        }
    }
}
