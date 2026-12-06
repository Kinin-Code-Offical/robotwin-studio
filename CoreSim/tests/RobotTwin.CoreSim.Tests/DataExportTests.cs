using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [buyuk-veri] A fall's results as data files: the raw series, a reduced one and the statistics as CSV, JSON and Parquet
    /// (its magic, its footer, its rows), a solved part's field as a VTK grid, the world at a moment as STL and glTF. Set
    /// ROBOTWIN_DATA_OUT to keep the files (an outside reader such as pyarrow checks them).
    /// </summary>
    public sealed class DataExportTests : IDisposable
    {
        private readonly string _dir = Environment.GetEnvironmentVariable("ROBOTWIN_DATA_OUT") is { Length: > 0 } keep ? keep : Path.Combine(Path.GetTempPath(), "rw-data-" + Guid.NewGuid().ToString("N"));

        public DataExportTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            if (Environment.GetEnvironmentVariable("ROBOTWIN_DATA_OUT") is not { Length: > 0 }) Directory.Delete(_dir, true);
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private string P(string name) => JsonValue.Create(Path.Combine(_dir, name))!.ToJsonString();

        [Fact]
        public void TheResultsGoOutAsDataFiles()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true,\"firmware\":false}");
            string box = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.2],\"name\":\"Kutu\"}]}")["ids"]![0]!;
            Ok(s, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":100,\"stress\":[\"" + box + "\"],\"fem\":{\"instants\":2}}");

            var raw = Ok(s, "analysis.data", "{\"path\":" + P("fall.parquet") + ",\"channels\":[\"body/\"]}");
            int rows = (int)raw["rows"]!;
            Assert.True(rows >= 30, raw.ToJsonString());
            var pq = File.ReadAllBytes(Path.Combine(_dir, "fall.parquet"));
            Assert.Equal("PAR1", Encoding.ASCII.GetString(pq, 0, 4));
            Assert.Equal("PAR1", Encoding.ASCII.GetString(pq, pq.Length - 4, 4));
            int footer = BitConverter.ToInt32(pq, pq.Length - 8);
            Assert.InRange(footer, 20, pq.Length - 12);
            Assert.Equal("world: x east, y north, z up; metres, seconds", (string)raw["metadata"]!["frame"]!);

            var reduced = Ok(s, "analysis.data", "{\"path\":" + P("fall.csv") + ",\"level\":\"reduced\",\"points\":10,\"channels\":[\"body/\"]}");
            Assert.Equal(10, (int)reduced["rows"]!);
            var csv = File.ReadAllLines(Path.Combine(_dir, "fall.csv")).Where(l => !l.StartsWith("#")).ToList();
            Assert.StartsWith("time,", csv[0]);
            Assert.Equal(11, csv.Count);

            var stats = Ok(s, "analysis.data", "{\"path\":" + P("stats.json") + ",\"level\":\"stats\",\"channels\":[\"body/\"]}");
            var st = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "stats.json")))!;
            Assert.Equal(9, ((JsonArray)st["columns"]!["stat"]!).Count);
            Ok(s, "analysis.data", "{\"path\":" + P("stats.parquet") + ",\"level\":\"stats\",\"channels\":[\"body/\"]}");
            Assert.Equal("invalid_param", (string)Request(s, "analysis.data", "{\"path\":" + P("x.csv") + ",\"level\":\"region\"}")["error"]!["data"]!["reason"]!);

            var vtu = Ok(s, "analysis.data", "{\"path\":" + P("stress.vtu") + ",\"time\":0.3}");
            string grid = File.ReadAllText(Path.Combine(_dir, "stress.vtu"));
            Assert.Contains("<UnstructuredGrid>", grid);
            Assert.Contains("Name=\"von_mises_pa\"", grid);
            Assert.True((int)vtu["rows"]! > 4);

            var stl = Ok(s, "analysis.data", "{\"path\":" + P("moment.stl") + ",\"time\":0.1}");
            var sb = File.ReadAllBytes(Path.Combine(_dir, "moment.stl"));
            Assert.Equal(84 + 50 * (int)stl["rows"]!, sb.Length);   // binary STL: a header, a count, 50 bytes a triangle
            Ok(s, "analysis.data", "{\"path\":" + P("moment.glb") + ",\"time\":0.1}");
            var glb = File.ReadAllBytes(Path.Combine(_dir, "moment.glb"));
            Assert.Equal("glTF", Encoding.ASCII.GetString(glb, 0, 4));
            Assert.Equal(glb.Length, BitConverter.ToInt32(glb, 8));
        }
    }
}
