using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Industrial;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [belge-goruntu-kalan] doc.render draws a PLC's program in its graphical language: a ladder's rungs with each
    /// cell's symbol and operand, its parallel branch's link and the rails; a function block diagram's blocks, pins and
    /// links; as SVG (well-formed XML) and as a vector PDF.
    /// </summary>
    public sealed class PlcPlotTests
    {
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

        private static LdCell C(int row, int col, LdKind kind, string operand = "", string param = "", bool down = false) =>
            new LdCell { Row = row, Col = col, Kind = kind, Operand = operand, Param = param, LinkDown = down };

        private static string AddPlc(ApiSession s, string name, string language, string key, string program)
        {
            var op = new JsonObject
            {
                ["op"] = "add_part", ["part"] = "plc", ["name"] = name, ["position"] = new JsonArray(0, 0, 0.5),
                ["params"] = new JsonObject { ["language"] = language, [key] = program }
            };
            return Ok(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(op) }.ToJsonString()).ToJsonString();
        }

        private static XElement[] Classed(XDocument svg, string cls) =>
            svg.Descendants().Where(e => (string?)e.Attribute("class") == cls).ToArray();

        [Fact]
        public void APlcsLadderAndFunctionBlocksAreDrawn()
        {
            var ladder = new LdProgram
            {
                Declarations = "VAR Start AT %IX0.0 : BOOL; Stop AT %IX0.1 : BOOL; Motor AT %QX0.0 : BOOL; Lamp AT %QX0.1 : BOOL; Level : INT; High : BOOL; END_VAR",
                Rungs =
                {
                    new LdRung
                    {
                        Comment = "Başlat / durdur, kendini tutma",
                        Cells = { C(0, 0, LdKind.Contact, "Start", down: true), C(0, 1, LdKind.ContactNot, "Stop"), C(0, 2, LdKind.Coil, "Motor"), C(1, 0, LdKind.Contact, "Motor") }
                    },
                    new LdRung { Cells = { C(0, 0, LdKind.Contact, "Motor"), C(0, 1, LdKind.Ton, "T1", "T#2s"), C(0, 2, LdKind.Coil, "Lamp") } },
                    new LdRung { Cells = { C(0, 0, LdKind.Compare, "Level", ">= 50"), C(0, 1, LdKind.Set, "High") } }
                }
            };
            var fbd = new FbdProgram
            {
                Declarations = "VAR Start AT %IX0.0 : BOOL; Stop AT %IX0.1 : BOOL; Lamp AT %QX0.0 : BOOL; END_VAR",
                Networks =
                {
                    new FbdNetwork
                    {
                        Comment = "Gecikmeli lamba",
                        Blocks =
                        {
                            new FbdBlock { Id = "a", Kind = "in", Name = "Start", X = 40, Y = 40 },
                            new FbdBlock { Id = "b", Kind = "in", Name = "Stop", X = 40, Y = 140 },
                            new FbdBlock { Id = "n", Kind = "NOT", X = 280, Y = 140 },
                            new FbdBlock { Id = "g", Kind = "AND", X = 520, Y = 60 },
                            new FbdBlock { Id = "t", Kind = "TON", Name = "T1", Value = "T#1s", X = 760, Y = 60 },
                            new FbdBlock { Id = "o", Kind = "out", Name = "Lamp", X = 1000, Y = 60 }
                        },
                        Links =
                        {
                            new FbdLink { From = "a", To = "g", Input = "IN1" },
                            new FbdLink { From = "b", To = "n", Input = "IN" },
                            new FbdLink { From = "n", To = "g", Input = "IN2" },
                            new FbdLink { From = "g", To = "t", Input = "IN" },
                            new FbdLink { From = "t", Output = "Q", To = "o", Input = "IN" }
                        }
                    }
                }
            };
            Assert.Empty(Errors(ladder.Compile(out var e1), e1));
            Assert.Empty(Errors(fbd.Compile(out var e2), e2));

            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            AddPlc(s, "Pano", "Merdiven", "ladder", ladder.Save());
            var drawn = Ok(s, "doc.render", "{\"kind\":\"ladder\"}");   // the world's only PLC
            Assert.Equal(3, (int)drawn["rungs"]!);
            Assert.Equal("Merdiven", (string)drawn["language"]!);
            var svg = XDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String((string)drawn["data"]!)));
            Assert.Equal(new[] { "Start", "Stop", "Motor", "Motor", "Motor", "T1", "Lamp", "Level", "High" }, Classed(svg, "operand").Select(x => x.Value).ToArray());
            Assert.Equal(4 * 3, Classed(svg, "cell contact").Length);   // three contacts, four strokes each
            Assert.Equal(5, Classed(svg, "cell contact-not").Length);   // and the slash
            Assert.Equal(2, Classed(svg, "cell coil").Count(x => x.Name.LocalName == "circle"));
            Assert.Single(Classed(svg, "link-down"));
            Assert.Equal(2 * 3, Classed(svg, "rail").Length);
            Assert.Contains(Classed(svg, "param"), x => x.Value == "PT T#2s");
            Assert.Contains(Classed(svg, "cell compare"), x => x.Value == ">= 50");
            Assert.Contains(Classed(svg, "comment"), x => x.Value.StartsWith("Başlat", StringComparison.Ordinal));
            var pdf = Convert.FromBase64String((string)Ok(s, "doc.render", "{\"kind\":\"ladder\",\"format\":\"pdf\"}")["data"]!);
            string pdfText = Encoding.ASCII.GetString(pdf);
            Assert.StartsWith("%PDF-1.4", pdfText);
            Assert.Contains("(Start) Tj", pdfText);
            Assert.Contains("(Ba\\210lat / durdur, kendini tutma) Tj", pdfText);   // [pdf-harf] ş by its place in the encoding
            Assert.EndsWith("%%EOF\n", pdfText);

            AddPlc(s, "Lamba", "FBD", "fbd", fbd.Save());
            Assert.Equal("invalid_param", (string)Request(s, "doc.render", "{\"kind\":\"fbd\"}")["error"]!["data"]!["reason"]!);   // two PLCs: name one
            var f = Ok(s, "doc.render", "{\"kind\":\"fbd\",\"object\":\"Lamba\"}");
            Assert.Equal(1, (int)f["networks"]!);
            var fs = XDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String((string)f["data"]!)));
            Assert.Equal(6, fs.Descendants().Count(x => x.Name.LocalName == "rect" && ((string?)x.Attribute("class") ?? "").StartsWith("block ", StringComparison.Ordinal)));
            Assert.Equal(3 * 5, Classed(fs, "link").Length);   // five links, three strokes each
            var titles = Classed(fs, "title").Select(x => x.Value).ToArray();
            Assert.Equal(new[] { "Start", "Stop", "NOT", "AND", "TON", "→ Lamp" }, titles);
            Assert.Contains(Classed(fs, "pin-name"), x => x.Value == "PT = T#1s");   // an unlinked input shows its value
            Assert.Contains(Classed(fs, "instance"), x => x.Value == "T1");
            var fp = Encoding.ASCII.GetString(Convert.FromBase64String((string)Ok(s, "doc.render", "{\"kind\":\"fbd\",\"object\":\"Lamba\",\"format\":\"pdf\"}")["data"]!));
            Assert.Contains("(\\256) Tj /F1", fp);   // the arrow, from Symbol
            Assert.Contains("( Lamp) Tj", fp);
            Assert.Equal("invalid_param", (string)Request(s, "doc.render", "{\"kind\":\"fbd\",\"object\":\"Lamba\",\"network\":3}")["error"]!["data"]!["reason"]!);
            Assert.Equal("unsupported", (string)Request(s, "doc.render", "{\"kind\":\"ladder\",\"object\":\"Pano\",\"format\":\"png\"}")["error"]!["data"]!["reason"]!);
            Assert.NotNull(Request(s, "doc.render", "{\"kind\":\"ladder\",\"object\":\"Yok\"}")["error"]);
        }

        private static System.Collections.Generic.List<string> Errors(object? _, System.Collections.Generic.List<StError> errors) => errors.Select(x => x.Message).ToList();
    }
}
