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
    /// [sentetik-veri] A labelled dataset of two boxes: COCO's boxes are the instance masks' bounds, YOLO's lines are
    /// normalised into the picture, NumPy's arrays have their shapes, the same seed gives the same labels, and the world is
    /// as it was.
    /// </summary>
    public sealed class DatasetTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-dataset-" + Guid.NewGuid().ToString("N"));

        public DatasetTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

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

        private static string Q(string s) => JsonValue.Create(s)!.ToJsonString();

        /// <summary>A .npy's header and its data's bytes.</summary>
        private static (string Header, byte[] Data) Npy(string path)
        {
            var b = File.ReadAllBytes(path);
            int len = b[8] | b[9] << 8;
            return (Encoding.ASCII.GetString(b, 10, len), b.Skip(10 + len).ToArray());
        }

        [Fact]
        public void TheLabelsAreTheMasksAndTheWorldStays()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.2],\"position\":[0,0,0],\"name\":\"Kırmızı\"},{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.15,0.15,0.3],\"position\":[0.4,0.2,0],\"name\":\"Uzun\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.001,\"steps\":1}");
            var before = Ok(s, "world.describe").ToJsonString();
            string cam = "\"eye\":[-1.2,-0.8,0.9],\"target\":[0.2,0.1,0.1],\"width\":96,\"height\":72";
            string coco = Path.Combine(_dir, "coco");
            var r = Ok(s, "dataset.generate", "{\"path\":" + Q(coco) + ",\"frames\":3," + cam + ",\"seed\":5}");
            Assert.Equal(before, Ok(s, "world.describe").ToJsonString());   // only the pictures varied
            var ann = JsonNode.Parse(File.ReadAllText(Path.Combine(coco, "annotations.json")))!;
            Assert.Equal(3, ((JsonArray)ann["images"]!).Count);
            Assert.Equal(2, ((JsonArray)ann["categories"]!).Count);
            foreach (var a in (JsonArray)ann["annotations"]!)
            {
                int image = (int)a!["image_id"]!, instance = (int)a["instance_id"]!;
                var (header, data) = Npy(Path.Combine(coco, "images", "frame_" + (image - 1).ToString("D5") + "_instance.npy"));
                Assert.Contains("'<u2'", header);
                Assert.Contains("(72, 96)", header);
                int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, area = 0;
                for (int i = 0; i < 96 * 72; i++)
                    if ((data[2 * i] | data[2 * i + 1] << 8) == instance)
                    {
                        x0 = Math.Min(x0, i % 96);
                        x1 = Math.Max(x1, i % 96);
                        y0 = Math.Min(y0, i / 96);
                        y1 = Math.Max(y1, i / 96);
                        area++;
                    }

                var box = (JsonArray)a["bbox"]!;
                Assert.Equal(new[] { x0, y0, x1 - x0 + 1, y1 - y0 + 1 }, box.Select(v => (int)v!));
                Assert.Equal(area, (int)a["area"]!);
            }

            var again = Ok(s, "dataset.generate", "{\"path\":" + Q(Path.Combine(_dir, "coco2")) + ",\"frames\":3," + cam + ",\"seed\":5}");
            Assert.Equal(r["images"]!.ToJsonString(), again["images"]!.ToJsonString());   // the same seed, the same views

            string yolo = Path.Combine(_dir, "yolo");
            Ok(s, "dataset.generate", "{\"path\":" + Q(yolo) + ",\"frames\":2,\"format\":\"yolo\"," + cam + "}");
            Assert.Equal(2, File.ReadAllLines(Path.Combine(yolo, "classes.txt")).Length);
            foreach (var line in File.ReadAllLines(Path.Combine(yolo, "labels", "frame_00000.txt")))
            {
                var f = line.Split(' ');
                Assert.Equal(5, f.Length);
                foreach (var v in f.Skip(1)) Assert.InRange(double.Parse(v, System.Globalization.CultureInfo.InvariantCulture), 0, 1);
            }

            string np = Path.Combine(_dir, "np");
            Ok(s, "dataset.generate", "{\"path\":" + Q(np) + ",\"frames\":2,\"format\":\"numpy\",\"outputs\":[\"rgb\",\"depth\",\"instance\"]," + cam + "}");
            Assert.Contains("(2, 72, 96, 3)", Npy(Path.Combine(np, "rgb.npy")).Header);
            Assert.Contains("'<f4'", Npy(Path.Combine(np, "depth.npy")).Header);
            Assert.Equal(2 * 72 * 96 * 2, Npy(Path.Combine(np, "instance.npy")).Data.Length);
        }
    }
}
