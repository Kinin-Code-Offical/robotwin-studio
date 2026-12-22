using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[api-dil] The catalogues are written in Turkish; a program finds and reads them in English too.</summary>
    public class ApiCatalogueLanguageTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCatalogueLanguageTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static IEnumerable<string> Ids(JsonNode parts) => parts.AsArray().Select(x => x!["id"]!.GetValue<string>());

        [Fact]
        public void APartIsFoundByItsEnglishName()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            var turkish = Ids(Ok(s, "parts.list", "{\"query\":\"direnç\",\"max\":5000}")).ToList();
            var english = Ids(Ok(s, "parts.list", "{\"query\":\"resistor\",\"max\":5000}")).ToList();
            _out.WriteLine($"direnç {turkish.Count}, resistor {english.Count}");
            Assert.NotEmpty(turkish);
            var ten = Ok(s, "parts.list", "{\"query\":\"Resistor 10 Ω\"}").AsArray().First(x => x!["name"]!.GetValue<string>() == "Direnç 10 Ω")!;
            Assert.Equal("Resistor 10 Ω", ten["name_en"]!.GetValue<string>());
            Assert.Contains(ten["id"]!.GetValue<string>(), turkish);
            string category = ten["category_en"]!.GetValue<string>();
            Assert.Equal(Ids(Ok(s, "parts.list", "{\"category\":\"" + ten["category"]!.GetValue<string>() + "\",\"max\":5000}")),
                Ids(Ok(s, "parts.list", "{\"category\":\"" + category + "\",\"max\":5000}")));
        }

        /// <summary>Whatever a catalogue answer calls name_en, category_en, about_en, choices_en, label or unit reads as English.</summary>
        [Fact]
        public void EveryCatalogueEntryHasItsEnglish()
        {
            using var s = new ApiSession();
            var left = new SortedSet<string>();
            int seen = 0;
            void Walk(JsonNode? n, string key, string where)
            {
                switch (n)
                {
                    case JsonObject o:
                        foreach (var kv in o) Walk(kv.Value, kv.Key, where);
                        break;
                    case JsonArray a:
                        foreach (var x in a) Walk(x, key, where);
                        break;
                    case JsonValue v when v.TryGetValue(out string? text) && (key.EndsWith("_en") || key is "label" or "unit"):
                        seen++;
                        if (Regex.IsMatch(text!, "[çğışÇĞİŞ]")) left.Add(where + " " + key + ": " + text);
                        break;
                }
            }

            Ok(s, "world.load", "{\"example\":\"production-line\"}");
            Walk(Ok(s, "parts.list", "{\"max\":5000}"), "", "parts.list");
            Walk(Ok(s, "model.library"), "", "model.library");
            Walk(Ok(s, "machine.list"), "", "machine.list");
            _out.WriteLine(seen + " texts\n" + string.Join("\n", left));
            Assert.True(seen > 1000, seen + " texts");
            Assert.Empty(left);
        }

        [Fact]
        public void TheOperatorsAndTheirEnergySitesAreInEnglish()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"two-boards\"}");
            Ok(s, "sim.step", "{\"dt\":0.2}");
            string all = Ok(s, "sim.operators").ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            Assert.DoesNotMatch("[çğışöüÇĞİŞÖÜ]", all);
            foreach (var site in Ok(s, "energy.balance")["sites"]!.AsArray()) Assert.DoesNotMatch("[çğışöüÇĞİŞÖÜ]", site!["site"]!.GetValue<string>());
        }
    }
}
