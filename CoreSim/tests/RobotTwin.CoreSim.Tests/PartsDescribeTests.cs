using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[parca-ayarlari] The API says what a part is and which settings it takes: only the list in a refusal named them, without units, values or choices.</summary>
    public class PartsDescribeTests
    {
        private static JsonObject Of(ApiSession s, string part) => s.Call("parts.describe", new JsonObject { ["part"] = part })!.AsObject();

        private static JsonObject Setting(JsonObject part, string key) => part["params"]!.AsArray().Single(x => (string?)x!["key"] == key)!.AsObject();

        [Fact]
        public void APartTellsItsSettings()
        {
            using var s = new ApiSession();
            var pack = Of(s, "bat-3s-lipo");
            Assert.Equal(("battery", "WIRE-2"), ((string?)pack["part"], (string?)pack["footprint"]));
            Assert.Equal(new[] { "+", "-" }, pack["pins"]!.AsArray().Select(x => (string?)x!["name"]).OrderBy(x => x, System.StringComparer.Ordinal));
            var cells = Setting(pack, "cells");
            Assert.Equal(("1", "3"), ((string?)cells["default"], (string?)cells["value"]));
            var capacity = Setting(pack, "capacity");
            Assert.Equal(("Ah", "2.2"), ((string?)capacity["unit"], (string?)capacity["value"]));
            Assert.Contains("LithiumIon", Setting(pack, "chemistry")["choices"]!.AsArray().Select(x => (string?)x));
            Assert.Equal("Cycle count", (string?)Setting(pack, "age_cycles")["name_en"]);
            Assert.Equal(new[] { "age_days", "age_cycles" }, Setting(pack, "age_soc")["needs"]!.AsArray().Select(x => (string?)x!["key"]));
            var port = Setting(Of(s, "plc"), "opcua_port")["needs"]![0]!;
            Assert.Equal("opcua", (string?)port["key"]);
            Assert.Equal("unknown_part", Assert.Throws<ApiException>(() => Of(s, "bat-3s-lipoo")).Reason);
        }

        /// <summary>Every part of the list has an answer, and each value it tells is one the part takes back.</summary>
        [Fact]
        public void EveryPartOfTheListIsDescribed()
        {
            using var s = new ApiSession();
            var lib = PartLibrary.Default;
            var wrong = new List<string>();
            foreach (string id in s.Call("parts.list", new JsonObject())!.AsArray().Select(x => (string)x!["id"]!))
            {
                var o = Of(s, id);
                if (string.IsNullOrEmpty((string?)o["name_en"]) || (string?)o["id"] != id) wrong.Add(id);
                if (lib.Find((string)o["part"]!) is not { } def) continue;
                foreach (var x in o["params"]!.AsArray())
                {
                    var p = def.Parameters.Single(d => d.Key == (string?)x!["key"]);
                    if (PartValues.Read(p, (string)x!["value"]!) == null) wrong.Add(id + "." + p.Key);
                    if (x["choices"] is JsonArray list && !list.Any(c => (string?)c == (string?)x["value"]) && !double.TryParse((string?)x["value"], out _)) wrong.Add(id + "." + p.Key + " not in its choices");
                }
            }

            Assert.Empty(wrong);
        }
    }
}
