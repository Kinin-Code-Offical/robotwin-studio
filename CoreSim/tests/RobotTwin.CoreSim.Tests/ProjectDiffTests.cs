using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d16-9] Two versions of a project told apart in its own words (a value changed, a part renamed or added, a net that
    /// gained a pin, the code edited), the same for a world, and a file as stable text for git: two saves of one project
    /// read the same, a change reads as its lines.
    /// </summary>
    public sealed class ProjectDiffTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-diff-" + Guid.NewGuid().ToString("N"));

        public ProjectDiffTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose() => Directory.Delete(_dir, true);

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private string P(string name) => Path.Combine(_dir, name);

        private static string Q(string path) => JsonValue.Create(path)!.ToJsonString();

        /// <summary>[b56-arayuz-kucukler] What the comparison's drawings mark, each item once, and the details in Turkish beside the English ones.</summary>
        [Fact]
        public void TwoDrawingsAreMarkedWhereTheyDiffer()
        {
            static SchematicPart Part(string name, string id, double x) => new SchematicPart { RefDes = name, PartId = id, Position = new GridPoint(x, 0) };
            static SchematicWire Wire(double x) => new SchematicWire { Points = { new GridPoint(x, 0), new GridPoint(x + 5, 0) } };
            var a = new Schematic { Parts = { Part("R1", "resistor", 0), Part("D1", "led", 10), Part("C1", "capacitor", 20) }, Wires = { Wire(2), Wire(12) } };
            var b = new Schematic { Parts = { Part("R1", "resistor", 3), Part("D1", "led", 10), Part("L1", "inductor", 40) }, Wires = { Wire(12), Wire(30) } };
            var marks = ProjectDiff.Marks(a, b, PartLibrary.Default);
            Assert.Equal(new object[] { a.Parts[2], a.Wires[0] }, marks.Removed);
            Assert.Equal(new object[] { b.Parts[2], b.Wires[1] }, marks.Added);
            Assert.Equal((a.Parts[0], b.Parts[0]), Assert.Single(marks.Changed));
            Assert.False(ProjectDiff.Marks(a, a, PartLibrary.Default).Any);

            var moved = ProjectDiff.Projects(new ProjectPackage { Schematic = a }, new ProjectPackage { Schematic = b }, PartLibrary.Default).Single(c => c.Kind == "part_changed");
            _out.WriteLine(moved.Detail + " | " + moved.Turkish);
            Assert.StartsWith("moved", moved.Detail);
            Assert.StartsWith("taşındı", moved.Turkish);

            b.Parts[0].Position = a.Parts[0].Position;   // a value that was the part's own kind's until now
            b.Parts[0].Parameters["resistance"] = "4k7";
            var value = ProjectDiff.Projects(new ProjectPackage { Schematic = a }, new ProjectPackage { Schematic = b }, PartLibrary.Default).Single(c => c.Kind == "part_changed");
            _out.WriteLine(value.Detail + " | " + value.Turkish);
            string own = PartLibrary.Default.Get("resistor").Parameters.Single(d => d.Key == "resistance").DefaultValue;
            Assert.Equal("resistance " + own + " → 4k7", value.Detail);
            Assert.StartsWith("Direnç değeri " + own + " → 4k7", value.Turkish);
        }

        [Fact]
        public void TwoVersionsOfAProjectAreToldApartInItsWords()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"LED\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"470\"}},"
                + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"LED_A\"},"
                + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}");
            Ok(s, "circuit.save", "{\"path\":" + Q(P("a.rwproj")) + "}");
            Ok(s, "circuit.save", "{\"path\":" + Q(P("a-again.rwproj")) + "}");

            // the same project saved twice reads the same as text, its save time left out
            Assert.Equal(ProjectText.Canonical(P("a.rwproj")), ProjectText.Canonical(P("a-again.rwproj")));
            // the version that wrote it is the running one, not the 1.x numbering's "1.4"
            Assert.Contains("\"appVersion\": \"" + BuildInfo.Version + "\"", ProjectText.Canonical(P("a.rwproj")));
            Assert.True((bool)Ok(s, "project.diff", "{\"a\":" + Q(P("a.rwproj")) + ",\"b\":" + Q(P("a-again.rwproj")) + "}")["same"]!);

            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"set\",\"ref\":\"R1\",\"params\":{\"resistance\":\"1k\"}},{\"op\":\"set\",\"ref\":\"D1\",\"new_ref\":\"LED1\"},"
                + "{\"op\":\"add_part\",\"part\":\"capacitor\"},{\"op\":\"net\",\"pins\":[\"C1.A\"],\"name\":\"LED_A\"},{\"op\":\"net\",\"pins\":[\"C1.B\"],\"name\":\"GND\"}]}");
            Ok(s, "circuit.save", "{\"path\":" + Q(P("b.rwproj")) + "}");
            var r = Ok(s, "project.diff", "{\"a\":" + Q(P("a.rwproj")) + ",\"b\":" + Q(P("b.rwproj")) + "}");
            var changes = ((JsonArray)r["changes"]!).Select(c => (string)c!["kind"]! + " " + (string)c["subject"]! + ": " + (string)c["detail"]!).ToList();
            foreach (var c in changes) _out.WriteLine(c);
            Assert.False((bool)r["same"]!);
            Assert.Contains("part_changed R1: resistance 470 → 1k", changes);
            Assert.Contains("part_changed LED1: renamed from D1", changes);
            Assert.Contains(changes, c => c.StartsWith("part_added C1: capacitor", StringComparison.Ordinal));
            Assert.Contains("net_changed LED_A: + C1.A", changes);
            Assert.Contains("net_changed GND: + C1.B", changes);
            Assert.DoesNotContain(changes, c => c.StartsWith("net_changed N1", StringComparison.Ordinal));   // the renamed LED moves no net

            // as text: the change reads as the lines it changed, in the schematic's entry
            string ta = ProjectText.Canonical(P("a.rwproj")), tb = ProjectText.Canonical(P("b.rwproj"));
            Assert.Contains("=== schematic.json ===", tb);
            Assert.Contains("\"resistance\": \"1k\"", tb);
            Assert.DoesNotContain("\"resistance\": \"1k\"", ta);
        }

        [Fact]
        public void TheBoardsCodeIsComparedByItsLines()
        {
            var a = new ProjectPackage();
            a.Firmware.Add(new FirmwareSource { BoardRefDes = "U1", BoardUid = "u", FileName = "main.ino", Source = "void setup() {}\nvoid loop() {}\n" });
            var b = new ProjectPackage();
            b.Firmware.Add(new FirmwareSource { BoardRefDes = "U1", BoardUid = "u", FileName = "main.ino", Source = "void setup() { pinMode(13, OUTPUT); }\nvoid loop() {}\n// blink\n", Hex = ":00000001FF\n" });
            b.Firmware.Add(new FirmwareSource { BoardRefDes = "U2", FileName = "two.ino", Source = "" });
            var changes = ProjectDiff.Projects(a, b, Design.PartLibrary.Default).Select(c => c.ToString()).ToList();
            foreach (var c in changes) _out.WriteLine(c);
            Assert.Contains("firmware_changed U1: sketch +2 −1 lines; built", changes);
            Assert.Contains("firmware_added U2: two.ino", changes);
        }

        [Fact]
        public void TwoVersionsOfAWorld()
        {
            var a = new WorldDocument { Title = "Masa" };
            var box = a.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.5 }, "PLA");
            box.Name = "Kutu";
            a.Save(P("a" + WorldDocument.Extension));
            var b = WorldDocument.Load(P("a" + WorldDocument.Extension));
            var moved = b.Objects.Single(o => o.Name == "Kutu");
            moved.Pose = new WorldPose { X = 0.1, Z = 0.5 };
            moved.Material = "PETG";
            moved.Parameters["friction"] = "0.6";
            b.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { Z = 1 }, "Steel").Name = "Bilye";
            b.Save(P("b" + WorldDocument.Extension));
            var changes = ProjectDiff.Compare(P("a" + WorldDocument.Extension), P("b" + WorldDocument.Extension), Design.PartLibrary.Default).Select(c => c.ToString()).ToList();
            foreach (var c in changes) _out.WriteLine(c);
            var line = changes.Single(c => c.StartsWith("object_changed Kutu", StringComparison.Ordinal));
            Assert.Contains("moved (0, 0, 0.5) → (0.1, 0, 0.5) m", line);
            Assert.Contains("material PLA → PETG", line);
            Assert.Contains("friction – → 0.6", line);
            Assert.Contains(changes, c => c.StartsWith("object_added Bilye", StringComparison.Ordinal));
            Assert.Throws<ArgumentException>(() => ProjectDiff.Compare(P("a" + WorldDocument.Extension), P("x.rwproj"), Design.PartLibrary.Default));
            Assert.Contains("=== ", ProjectText.Canonical(P("b" + WorldDocument.Extension)));
        }
    }
}
