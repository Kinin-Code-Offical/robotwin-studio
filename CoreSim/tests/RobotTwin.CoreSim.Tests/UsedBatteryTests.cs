using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [pil-gecmisi] What a battery has lived is among its settings: the model read it and no list held it, so an editor did not
    /// show it and the API did not name it.
    /// </summary>
    public class UsedBatteryTests
    {
        private static Battery Of(params (string Key, string Value)[] past)
        {
            var sch = new Schematic();
            var part = sch.AddPart(PartLibrary.Default, "bat-18650", new GridPoint(0, 0));
            foreach (var (key, value) in past) part.Parameters[key] = value;
            return CircuitCompiler.Compile(sch, PartLibrary.Default).Circuit.Devices.OfType<Battery>().Single();
        }

        [Fact]
        public void ItsPastTakesCapacity()
        {
            Assert.Equal(1, Of().Ageing.Health);
            var cycled = Of(("age_cycles", "300"));
            var old = Of(("age_days", "730"));
            var hot = Of(("age_days", "730"), ("age_temp", "45"));
            Assert.InRange(cycled.Ageing.Health, 0.5, 0.99);
            Assert.True(cycled.EffectiveCapacityAh < 3);
            Assert.True(hot.Ageing.Health < old.Ageing.Health && old.Ageing.Health < 1);
        }

        /// <summary>How its years were is asked for once it has some.</summary>
        [Fact]
        public void HowItLivedIsShownOnceItHas()
        {
            var def = PartLibrary.Default.Get("battery");
            bool Shown(string key, params (string Key, string Value)[] given) =>
                def.Parameters.Single(p => p.Key == key).IsShown(def, given.ToDictionary(g => g.Key, g => g.Value));
            Assert.True(Shown("age_days") && Shown("age_cycles") && Shown("cells"));
            foreach (string key in new[] { "age_temp", "age_soc", "age_depth" })
            {
                Assert.False(Shown(key));
                Assert.False(Shown(key, ("age_days", "0"), ("age_cycles", "0")));
                Assert.True(Shown(key, ("age_days", "30")));
                Assert.True(Shown(key, ("age_cycles", "12")));
            }
        }

        [Fact]
        public void TheApiListsItAndTakesNumbersOnly()
        {
            using var s = new ApiSession();
            JsonNode? Edit(string ops) => s.Call("circuit.edit", JsonNode.Parse("{\"ops\":" + ops + "}")!.AsObject());
            var listed = s.Call("parts.describe", new JsonObject { ["part"] = "bat-18650" })!.ToJsonString();
            Assert.Contains("age_cycles", listed);
            Assert.Contains("Cycle count", listed);
            s.Call("circuit.new", new JsonObject { ["name"] = "used" });
            Edit("[{\"op\":\"add_part\",\"part\":\"bat-18650\",\"ref\":\"BT1\",\"params\":{\"age_cycles\":300,\"age_temp\":45}}]");
            var refused = Assert.Throws<ApiException>(() => Edit("[{\"op\":\"set\",\"ref\":\"BT1\",\"params\":{\"cells\":\"two\"}}]"));
            Assert.Contains("'params.cells': a number", refused.Message);
            Assert.DoesNotContain("a number in", refused.Message);
        }
    }
}
