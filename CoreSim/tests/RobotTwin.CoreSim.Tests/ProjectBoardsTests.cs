using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Pcb;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kart-secimi] A project's second board everywhere the first one is: chosen, renamed and removed through the API, an object of its
    /// own in the Montaj joined by its harness, followed when a part is renamed, copied or compared.
    /// </summary>
    public class ProjectBoardsTests
    {
        private static PartLibrary Lib => PartLibrary.Default;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Error(ApiSession s, string method, string paramsJson)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] != null, method + " should be refused");
            return (string)r["error"]!["message"]!;
        }

        /// <summary>A 5 V supply and a resistor on the main board, the LED on a front panel, a two-wire harness between their connectors.</summary>
        private static ApiSession FrontPanel()
        {
            var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"Panel: LED\"}");
            Ok(s, "circuit.edit", """
                {"ops":[
                  {"op":"add_part","part":"psu-5v","ref":"PS1"}, {"op":"add_part","part":"res-330","ref":"R1"}, {"op":"add_part","part":"hdr-1x2","ref":"J1"},
                  {"op":"add_part","part":"hdr-1x2","ref":"J2","board":"Front panel"}, {"op":"add_part","part":"led5-blue","ref":"D1","board":"front panel"},
                  {"op":"net","name":"5V","pins":["PS1.+","R1.A"]},
                  {"op":"net","name":"LED_A","pins":["R1.B","J1.1","J2.1","D1.A"]},
                  {"op":"net","name":"GND","pins":["PS1.-","J1.2","J2.2","D1.K"]},
                  {"op":"harness","a":"J1","b":"J2","length_mm":250,"awg":24}]}
                """);
            return s;
        }

        private static ProjectPackage Package(ApiSession s)
        {
            string path = Path.Combine(Path.GetTempPath(), "kart-secimi-" + Guid.NewGuid().ToString("N") + ".rwproj");
            try
            {
                Ok(s, "circuit.save", "{\"path\":" + JsonValue.Create(path)!.ToJsonString() + "}");
                return ProjectPackage.Load(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string[] Refs(JsonNode board) => ((JsonArray)board["components"]!).Select(c => (string)c!["ref"]!).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        [Fact]
        public void TheApiLaysOutEditsChecksAndWritesTheBoardItIsGiven()
        {
            using var s = FrontPanel();
            var draft = Ok(s, "circuit.netlist");
            Assert.Equal(new[] { "Main board", "Front panel" }, ((JsonArray)draft["boards"]!).Select(b => (string)b!["name"]!));
            Assert.Equal("Front panel", (string)((JsonArray)draft["parts"]!).Single(p => (string)p!["ref"]! == "D1")!["board"]!);   // the board there was, as it is written
            Assert.Equal("W1", (string)draft["harnesses"]![0]!["name"]!);

            Assert.Equal(new[] { "J1", "PS1", "R1" }, Refs(Ok(s, "pcb.layout")));
            Assert.Contains("Front panel", Error(s, "pcb.get", "{\"board\":\"Front panel\"}"));   // not laid out yet
            var panel = Ok(s, "pcb.layout", "{\"board\":\"front PANEL\",\"width\":40,\"height\":25}");
            Assert.Equal("Front panel", (string)panel["name"]!);
            Assert.Equal(new[] { "D1", "J2" }, Refs(panel));

            Ok(s, "pcb.edit", "{\"board\":\"Front panel\",\"ops\":[{\"op\":\"route\"},{\"op\":\"hole\",\"x\":3,\"y\":3,\"drill\":2.2}]}");
            panel = Ok(s, "pcb.get", "{\"board\":\"Front panel\"}");
            Assert.Equal(1, (int)panel["holes"]!);
            Assert.Empty((JsonArray)panel["unrouted"]!);
            var main = Ok(s, "pcb.get");
            Assert.Equal(0, (int)main["holes"]!);          // the main board is as it was
            Assert.NotEmpty((JsonArray)main["unrouted"]!);
            Assert.True((int)Ok(s, "pcb.drc", "{\"board\":\"Front panel\"}")["errors"]! < (int)Ok(s, "pcb.drc")["errors"]!);

            string zip = Path.Combine(Path.GetTempPath(), "kart-secimi-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                var files = (JsonArray)Ok(s, "pcb.gerber", "{\"board\":\"Front panel\",\"path\":" + JsonValue.Create(zip)!.ToJsonString() + "}")["files"]!;
                Assert.All(files, f => Assert.StartsWith("Panel_ LED Front panel-", (string)f!));   // no ':' in a file's name
            }
            finally
            {
                File.Delete(zip);
            }

            Assert.Contains("Front panel", Error(s, "pcb.get", "{\"board\":\"Rear panel\"}"));   // says which there are
        }

        [Fact]
        public void ABoardIsRenamedAndRemovedWithItsPartsKept()
        {
            using var s = FrontPanel();
            Ok(s, "pcb.layout");
            Ok(s, "pcb.layout", "{\"board\":\"Front panel\"}");
            var before = Ok(s, "pcb.get", "{\"board\":\"Front panel\"}")["components"]!.ToJsonString();
            Error(s, "circuit.edit", "{\"ops\":[{\"op\":\"rename_board\",\"name\":\"Front panel\",\"new_name\":\"ana kart\"}]}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"rename_board\",\"name\":\"Front panel\",\"new_name\":\"Display\"},{\"op\":\"rename_board\",\"name\":\"Ana kart\",\"new_name\":\"Power\"}]}");
            Assert.Equal(before, Ok(s, "pcb.get", "{\"board\":\"Display\"}")["components"]!.ToJsonString());   // its layout went with it
            Assert.Equal(new[] { "D1", "J2" }, Refs(Ok(s, "pcb.layout", "{\"board\":\"Display\"}")));
            Assert.Equal(new[] { "J1", "PS1", "R1" }, Refs(Ok(s, "pcb.layout", "{\"board\":\"Power\"}")));
            Assert.Contains("main board", Error(s, "circuit.edit", "{\"ops\":[{\"op\":\"remove_board\",\"name\":\"Power\"}]}"));

            // a connector renamed keeps its harness, on whichever board it is
            var draft = Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"set\",\"ref\":\"J2\",\"new_ref\":\"J9\"}]}");
            Assert.Equal("J9", (string)draft["harnesses"]![0]!["b"]!);
            Assert.DoesNotContain((JsonArray)draft["erc"]!, v => ((string)v!["code"]!).StartsWith("harness", StringComparison.Ordinal));

            draft = Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"remove_board\",\"name\":\"Display\"}]}");
            Assert.Single((JsonArray)draft["boards"]!);
            Assert.Empty((JsonArray)draft["harnesses"]!);   // nothing left for it to join
            Assert.Equal(new[] { "D1", "J1", "J9", "PS1", "R1" }, Refs(Ok(s, "pcb.layout")));
            Ok(s, "edit.undo");
            Ok(s, "edit.undo");
            Assert.Equal(new[] { "Power", "Display" }, ((JsonArray)Ok(s, "circuit.netlist")["boards"]!).Select(b => (string)b!["name"]!));
        }

        private static double Led(WorldDocument w)
        {
            var world = WorldCompiler.Compile(w, Lib);
            var sim = new AnalogSimulator(world.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var panel = w.Objects.Single(o => o.Kind == WorldObjectKind.Board && w.FindDesign(o.DesignId)!.Package.Schematic.FindPart("D1") != null);
            return world.Voltage(sim, new CableEnd { ObjectId = panel.Id, Pin = "D1.A" }) - world.Voltage(sim, new CableEnd { ObjectId = panel.Id, Pin = "D1.K" });
        }

        [Fact]
        public void EachBoardIsAnObjectOfTheMontajAndTheHarnessIsItsCables()
        {
            using var s = FrontPanel();
            Ok(s, "pcb.layout");
            Ok(s, "pcb.layout", "{\"board\":\"Front panel\"}");
            var w = ProjectAssembly.Build(Package(s), Lib);
            WorldObject[] Boards() => w.Objects.Where(o => o.Kind == WorldObjectKind.Board).ToArray();
            Assert.Equal(2, Boards().Length);
            Assert.Equal(2, w.Objects.Count);   // the LED and its connector are on their board, not parts of their own
            var (main, panel) = (Boards()[0], Boards()[1]);
            var harness = w.Cables.Where(c => new[] { c.A.ObjectId, c.B.ObjectId }.OrderBy(x => x).SequenceEqual(new[] { main.Id, panel.Id }.OrderBy(x => x))).ToList();
            Assert.Equal(new[] { "J1.1–J2.1", "J1.2–J2.2" }, harness.Select(c => c.A.Pin + "–" + c.B.Pin).OrderBy(x => x));
            Assert.All(harness, c => Assert.Equal((0.25, 24.0), (c.Length, c.Awg)));
            Assert.InRange(Led(w), 2.4, 3.6);          // it lights through the harness

            foreach (var c in harness) w.Cables.Remove(c);
            Assert.InRange(Led(w), -0.01, 0.01);       // and has nothing without it: the panel's ground is its own
            foreach (var c in harness) w.Cables.Add(c);

            // the project goes on: the panel put elsewhere stays there when its board is renamed, a part of it too, and the wires stay
            panel.Pose = new WorldPose { X = 0.3, Y = 0.2, Z = 0.1 };
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"rename_board\",\"name\":\"Front panel\",\"new_name\":\"Display\"},{\"op\":\"set\",\"ref\":\"D1\",\"params\":{\"color\":\"red\"}}]}");
            ProjectAssembly.Sync(w, Package(s), Lib);
            Assert.Equal(new[] { main.Id, panel.Id }, Boards().Select(o => o.Id));
            Assert.Equal(0.3, Boards()[1].Pose.X);
            Assert.All(harness, c => Assert.Contains(c, w.Cables));

            // a second copy laid by hand stays; the board taken out of the project goes, and its parts are the main board's
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"remove_board\",\"name\":\"Display\"}]}");
            Ok(s, "pcb.layout");
            var report = ProjectAssembly.Sync(w, Package(s), Lib);
            Assert.Equal(main.Id, Assert.Single(Boards()).Id);
            Assert.Equal(1, report.Removed);
            Assert.InRange(Led(w), 1.5, 3.6);
        }

        /// <summary>[b48-ikinci-kart] A project put into a world by itself shows every board it has, joined by the harness; one board stays one object.</summary>
        [Fact]
        public void AProjectOfTwoBoardsComesIntoAWorldWithBoth()
        {
            using var s = FrontPanel();
            var none = new WorldDocument { Title = "None" };
            Assert.Single(WorldRobots.PlaceProject(none, Package(s), Lib, null, new WorldPose()));   // nothing laid out yet: the circuit as one object
            Ok(s, "pcb.layout");
            Ok(s, "pcb.layout", "{\"board\":\"Front panel\"}");

            var w = new WorldDocument { Title = "Bench" };
            var put = WorldRobots.PlaceProject(w, Package(s), Lib, null, new WorldPose { X = 0.4 });
            Assert.Equal(new[] { WorldObjectKind.Board, WorldObjectKind.Board }, put.Select(o => o.Kind));
            Assert.Equal(w.Objects.OrderBy(o => o.Id), put.OrderBy(o => o.Id));
            Assert.Equal(2, w.Cables.Count);
            Assert.Empty(WorldRobots.Of(w));                 // no file: nothing to follow
            Assert.InRange(put.Average(o => o.Pose.X), 0.35, 0.45);
            Assert.InRange(Led(w), 2.4, 3.6);

            // from a file it follows the project: a third board made since comes with the update
            string path = Path.Combine(Path.GetTempPath(), "b48-" + Guid.NewGuid().ToString("N") + ".rwproj");
            try
            {
                Ok(s, "circuit.save", "{\"path\":" + JsonValue.Create(path)!.ToJsonString() + "}");
                var linked = new WorldDocument { Title = "Bench" };
                WorldRobots.PlaceProject(linked, ProjectPackage.Load(path), Lib, path, new WorldPose());
                var robot = Assert.Single(WorldRobots.Of(linked));
                Assert.Equal(RobotLinkState.UpToDate, WorldRobots.StateOf(robot, Lib, out _));
                Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"hdr-1x2\",\"ref\":\"J3\",\"board\":\"Rear\"}]}");
                Ok(s, "pcb.layout", "{\"board\":\"Rear\"}");
                Ok(s, "circuit.save", "{\"path\":" + JsonValue.Create(path)!.ToJsonString() + "}");
                Assert.Equal(RobotLinkState.SourceChanged, WorldRobots.StateOf(robot, Lib, out var source));
                WorldRobots.Refresh(linked, robot, source!);
                Assert.Equal(3, linked.Objects.Count(o => o.Kind == WorldObjectKind.Board));

                Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"remove_board\",\"name\":\"Rear\"},{\"op\":\"remove_board\",\"name\":\"Front panel\"}]}");
                Assert.Single(WorldRobots.PlaceProject(new WorldDocument(), Package(s), Lib, path, new WorldPose()));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A battery stands beside the boards: its leads go to the board it belongs to, though its nets are on both.</summary>
        [Fact]
        public void APartOffTheBoardsIsWiredToItsOwn()
        {
            using var s = FrontPanel();
            Ok(s, "circuit.edit", """
                {"ops":[{"op":"add_part","part":"bat-9v","ref":"BT1","board":"Front panel"}, {"op":"add_part","part":"res-330","ref":"R2","board":"Front panel"}, {"op":"add_part","part":"res-330","ref":"R3"},
                  {"op":"net","name":"AUX","pins":["BT1.+","R2.A","R3.A"]}, {"op":"net","name":"GND","pins":["BT1.-","R2.B","R3.B"]}]}
                """);
            Ok(s, "pcb.layout");
            Ok(s, "pcb.layout", "{\"board\":\"Front panel\"}");
            var w = ProjectAssembly.Build(Package(s), Lib);
            var battery = Assert.Single(w.Objects, o => o.Kind == WorldObjectKind.Component);
            var panel = w.Objects.Single(o => o.Kind == WorldObjectKind.Board && w.FindDesign(o.DesignId)!.Package.Schematic.FindPart("D1") != null);
            var leads = w.Cables.Where(c => c.B.ObjectId == battery.Id).ToList();
            Assert.Equal(new[] { "J2.2", "R2.A" }, leads.Select(c => c.A.Pin).OrderBy(x => x));
            Assert.All(leads, c => Assert.Equal(panel.Id, c.A.ObjectId));
            Assert.Equal(4, w.Cables.Count);
        }

        /// <summary>A board not laid out yet: its parts stand on their own, each pin wired once, and go onto the board when it is.</summary>
        [Fact]
        public void PartsOfABoardNotLaidOutStandOnTheirOwnUntilItIs()
        {
            using var s = FrontPanel();
            Ok(s, "pcb.layout");
            var w = ProjectAssembly.Build(Package(s), Lib);
            Assert.Equal(new[] { WorldObjectKind.Board, WorldObjectKind.Component, WorldObjectKind.Component }, w.Objects.Select(o => o.Kind).OrderBy(k => k == WorldObjectKind.Board ? 0 : 1));
            var pairs = w.Cables.Select(c => string.Join("–", new[] { c.A.ObjectId + "." + c.A.Pin, c.B.ObjectId + "." + c.B.Pin }.OrderBy(x => x, StringComparer.Ordinal))).ToList();
            Assert.Equal(4, pairs.Count);
            Assert.Equal(4, pairs.Distinct().Count());

            Ok(s, "pcb.layout", "{\"board\":\"Front panel\"}");
            var report = ProjectAssembly.Sync(w, Package(s), Lib);
            Assert.Equal(2, report.Removed);
            Assert.All(w.Objects, o => Assert.Equal(WorldObjectKind.Board, o.Kind));
            Assert.Equal(2, w.Objects.Count);
            Assert.Equal(2, w.Cables.Count);
            Assert.InRange(Led(w), 2.4, 3.6);
        }

        [Fact]
        public void WhatRefersToAPartFollowsItsNameOnEveryBoard()
        {
            using var s = FrontPanel();
            Ok(s, "pcb.layout");
            Ok(s, "pcb.layout", "{\"board\":\"Front panel\"}");
            var sch = Package(s).Schematic;
            var j1 = sch.FindPart("J1")!;
            var j2 = sch.FindPart("J2")!;
            (j1.RefDes, j2.RefDes) = ("J2", "J1");   // swapped
            Annotator.ApplyToLinkedData(sch, new[] { new RefDesChange(j1, "J1", "J2"), new RefDesChange(j2, "J2", "J1") });
            Assert.Equal(("J2", "J1"), (sch.Harnesses[0].A, sch.Harnesses[0].B));
            Assert.NotNull(sch.ExtraBoards[0].Document!.Find("J1"));
            Assert.Null(sch.ExtraBoards[0].Document!.Find("J2"));

            // two parts of one designator: the harness stays with the one that keeps it
            var copy = SchematicFragment.Copy(j1);
            sch.Parts.Add(copy);
            Annotator.ApplyToLinkedData(sch, Annotator.ResolveConflicts(sch, Lib, new[] { copy }));
            Assert.Equal("J3", copy.RefDes);
            Assert.Equal(("J2", "J1"), (sch.Harnesses[0].A, sch.Harnesses[0].B));

            // copied: onto the same board of the project it comes from, onto the main one of a project that has no such board
            var fragment = SchematicFragment.FromItems(new object[] { sch.FindPart("D1")! }, Lib, sch.Title);
            Assert.Equal("Front panel", Assert.Single(fragment.PasteInto(sch, Lib, new GridPoint(200, 200)).Parts).BoardName);
            var other = new Schematic { Title = "Another" };
            Assert.Null(Assert.Single(fragment.PasteInto(other, Lib, new GridPoint(0, 0)).Parts).BoardName);
        }

        [Fact]
        public void TwoVersionsAreComparedBoardByBoard()
        {
            using var s = FrontPanel();
            Ok(s, "pcb.layout");
            Ok(s, "pcb.layout", "{\"board\":\"Front panel\"}");
            var was = Package(s);
            Assert.Empty(ProjectDiff.Projects(was, Package(s), Lib));
            Ok(s, "pcb.edit", "{\"board\":\"Front panel\",\"ops\":[{\"op\":\"hole\",\"x\":3,\"y\":3}]}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"harness\",\"a\":\"J1\",\"b\":\"J2\",\"length_mm\":400},{\"op\":\"set\",\"ref\":\"R1\",\"board\":\"Front panel\"}]}");
            var changes = ProjectDiff.Projects(was, Package(s), Lib).Select(c => c.ToString()).ToList();
            Assert.Contains(changes, c => c.Contains("pcb Front panel"));
            Assert.Contains(changes, c => c.Contains("harnesses"));
            Assert.Contains(changes, c => c.Contains("R1") && c.Contains("Ana kart → Front panel"));
            Assert.DoesNotContain(changes, c => c.Contains("D1"));
        }
    }
}
