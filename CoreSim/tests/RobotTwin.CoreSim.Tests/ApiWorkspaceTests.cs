using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[calisma-klasoru] A path that comes inside a world (a board's program, a robot's project) is held to the API's workspace like one given to a method.</summary>
    public class ApiWorkspaceTests
    {
        private readonly string _root = Path.Combine(TestTempFolder.Run, "workspace-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        private readonly List<string> _built = new List<string>();

        private string Inside => Path.Combine(_root, "ws");

        private string Outside => Path.Combine(_root, "else");

        private ApiSession Session(bool confined = true)
        {
            Directory.CreateDirectory(Inside);
            Directory.CreateDirectory(Outside);
            string? Take(string source)
            {
                _built.Add(source);
                return null;
            }

            var host = new ApiHostOptions { Esp32Builder = Take, AvrBuilder = (source, _) => Take(source) };
            if (confined) host.Workspace = Inside;
            return new ApiSession(host);
        }

        private static JsonObject Request(ApiSession s, string method, JsonObject? p = null)
        {
            bool auth = false;
            return (JsonObject)JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p ?? new JsonObject() }.ToJsonString(), ref auth)!)!;
        }

        private static JsonNode Ok(ApiSession s, string method, JsonObject? p = null)
        {
            var r = Request(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonObject World(params WorldObject[] objects)
        {
            var w = WorldDocument.Empty("Boards");
            w.Objects.AddRange(objects);
            return new JsonObject { ["world_json"] = w.ToJson() };
        }

        private static WorldObject Board(string part, string firmware) => new WorldObject
        {
            Id = "B", Name = "Board", Kind = WorldObjectKind.Component, PartId = part, Parameters = { ["firmware"] = firmware },
        };

        private static string Events(ApiSession s) => string.Join("\n", ((JsonArray)Ok(s, "events.poll")).Select(e => (string)e!["code"]! + ": " + (string)e["message"]!));

        /// <summary>A board's program is looked for in the workspace: it was looked for in the folder the server was started in.</summary>
        [Theory]
        [InlineData("esp32-devkit-v1")]
        [InlineData("arduino-uno")]
        public void ABoardsProgramIsReadFromTheWorkspace(string part)
        {
            using var s = Session();
            Directory.CreateDirectory(Path.Combine(Inside, "code"));
            File.WriteAllText(Path.Combine(Inside, "code", "here.ino"), "// mine\nvoid setup() {}\nvoid loop() {}\n");
            Ok(s, "world.load", World(Board(part, "code/here.ino")));
            Assert.Contains(_built, b => b.Contains("// mine"));
            Assert.DoesNotContain("firmware_missing", Events(s));

            // an experiment's and an analysis' runs, made from a copy of the world, look in the same place
            using var copy = new WorldRunner(((WorldRunner)s.Runner!).World.Clone(), new RunnerOptions());
            Assert.DoesNotContain(copy.EventsSince(0), e => e.Code == EventCodes.FirmwareMissing);
        }

        /// <summary>One outside it is not read, whatever its name: an ESP32's sketch may be any file, and its lines came back in the compiler's answer.</summary>
        [Theory]
        [InlineData("esp32-devkit-v1", "secret.txt")]
        [InlineData("esp32-devkit-v1", "secret.ino")]
        [InlineData("arduino-uno", "secret.ino")]
        [InlineData("arduino-uno", "secret.hex")]
        public void AFileOutsideTheWorkspaceIsNotReadForABoard(string part, string name)
        {
            using var s = Session();
            string secret = Path.Combine(Outside, name);
            File.WriteAllText(secret, "the secret");
            foreach (string path in new[] { secret, "../else/" + name })
            {
                Ok(s, "world.load", World(Board(part, path)));
                Assert.Empty(_built);
                string told = Events(s);
                Assert.Contains("firmware_missing", told);
                Assert.Contains("workspace", told);
                Assert.DoesNotContain("the secret", told);
            }

            using var free = Session(false);   // a host that sets no workspace reads what its user names
            if (!name.EndsWith(".hex", StringComparison.Ordinal))
            {
                Ok(free, "world.load", World(Board(part, secret)));
                Assert.Contains(_built, b => b.Contains("the secret"));
            }
        }

        /// <summary>A program that is not there is said, for an ESP32 as for an Uno: it idled, or ran its old sketch, without a word.</summary>
        [Theory]
        [InlineData("esp32-devkit-v1")]
        [InlineData("arduino-uno")]
        public void AMissingProgramIsSaid(string part)
        {
            using var s = Session(false);
            Ok(s, "world.load", World(Board(part, "nowhere.ino")));
            Assert.Contains("nowhere.ino", Events(s));
        }

        /// <summary>A robot's or a board's project outside the workspace is neither opened nor said to be there.</summary>
        [Fact]
        public void ALinkedProjectOutsideTheWorkspaceIsNotOpened()
        {
            using var s = Session();
            string elsewhere = Path.Combine(Outside, "board" + ProjectPackage.Extension);
            File.WriteAllText(elsewhere, "not a project");
            var w = WorldDocument.Empty("Linked");
            w.Robots = new List<WorldRobot> { new WorldRobot { Id = "R1", Name = "Arm", SourcePath = elsewhere, SourceHash = "x" } };
            w.Objects.Add(new WorldObject { Id = "A", Name = "Part", Kind = WorldObjectKind.Body, Robot = "R1" });
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() });
            Assert.Equal("outside_workspace", (string)Ok(s, "world.links")["robots"]![0]!["state"]!);
            var refused = Request(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "refresh_robot", ["robot"] = "R1" }) });
            Assert.Equal("outside_workspace", (string)refused["error"]!["data"]!["reason"]!);

            w.Save(Path.Combine(Inside, "linked" + WorldDocument.Extension));
            var map = Ok(s, "project.map", new JsonObject { ["folder"] = "." });
            Assert.Contains("outside_workspace", map.ToJsonString());
            Assert.DoesNotContain("source_unreadable", map.ToJsonString());
            var check = Ok(s, "project.validate", new JsonObject { ["path"] = "." });
            Assert.Contains("outside_workspace", check.ToJsonString());
            Assert.DoesNotContain("does not read", check.ToJsonString());
        }

        private const string Cube = "solid c\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 0.1 0 0\nvertex 0 0.1 0\nendloop\nendfacet\nfacet normal 0 0 -1\nouter loop\nvertex 0 0 0\nvertex 0 0.1 0\nvertex 0 0 0.1\nendloop\nendfacet\n"
            + "facet normal 0 0 -1\nouter loop\nvertex 0 0 0\nvertex 0 0 0.1\nvertex 0.1 0 0\nendloop\nendfacet\nfacet normal 1 1 1\nouter loop\nvertex 0.1 0 0\nvertex 0 0 0.1\nvertex 0 0.1 0\nendloop\nendfacet\nendsolid c\n";

        /// <summary>
        /// What a robot description names (a table it reads, a file it takes in, its meshes) stays in the workspace too. The
        /// table's values came back in the parts' names.
        /// </summary>
        [Fact]
        public void ARobotDescriptionReadsOnlyTheWorkspace()
        {
            using var s = Session();
            File.WriteAllText(Path.Combine(Outside, "secret.yaml"), "word: thesecret\n");
            File.WriteAllText(Path.Combine(Outside, "part.xacro"), "<robot xmlns:xacro='http://www.ros.org/wiki/xacro'><link name='taken_in'><visual><geometry><box size='.1 .1 .1'/></geometry></visual></link></robot>");
            File.WriteAllText(Path.Combine(Outside, "shape.stl"), Cube);
            File.WriteAllText(Path.Combine(Inside, "near.yaml"), "word: near\n");
            File.WriteAllText(Path.Combine(Inside, "shape.stl"), Cube);
            JsonObject Add(string name, string body)
            {
                File.WriteAllText(Path.Combine(Inside, name), "<robot name='r' xmlns:xacro='http://www.ros.org/wiki/xacro'>" + body + "</robot>");
                return Request(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_urdf", ["path"] = name }) });
            }

            static string Table(string file) => "<link name=\"l_${xacro.load_yaml('" + file.Replace('\\', '/') + "')['word']}\"><visual><geometry><box size='.1 .1 .1'/></geometry></visual></link>";
            Ok(s, "world.load", World());
            Assert.Null(Add("a.xacro", Table("near.yaml"))["error"]);
            Assert.Contains("l_near", ((WorldRunner)s.Runner!).World.Objects.Select(o => o.Name));
            foreach (string file in new[] { Path.Combine(Outside, "secret.yaml"), "../else/secret.yaml" })
            {
                string answer = Add("b.xacro", Table(file)).ToJsonString();
                Assert.Contains("error", answer);
                Assert.DoesNotContain("thesecret", answer);
            }

            const string Box = "<link name='base'><visual><geometry><box size='.1 .1 .1'/></geometry></visual></link>";
            Add("c.xacro", Box + "<xacro:include filename='../else/part.xacro'/>");
            Assert.DoesNotContain("taken_in", ((WorldRunner)s.Runner!).World.ToJson());

            static string Mesh(string file) => Box + "<link name='m'><visual><geometry><mesh filename='" + file.Replace('\\', '/') + "'/></geometry></visual></link><joint name='j' type='fixed'><parent link='base'/><child link='m'/></joint>";
            Assert.DoesNotContain("not found", Add("d.urdf", Mesh("shape.stl")).ToJsonString());
            File.Move(Path.Combine(Inside, "shape.stl"), Path.Combine(Inside, "moved.stl"));   // (a file of that name beside the description stands in for one that is not where it says)
            foreach (string file in new[] { Path.Combine(Outside, "shape.stl"), "../else/shape.stl", "file:///" + Path.Combine(Outside, "shape.stl"), "package://else/shape.stl" })
                Assert.Contains("not found", Add("e.urdf", Mesh(file)).ToJsonString());
        }

        /// <summary>A file someone wrote does not make this computer call another one: looking for a network path signs the user in to its host.</summary>
        [Fact]
        public void AFileNamedInAFileIsNotLookedForOnAnotherComputer()
        {
            string here = Path.Combine(_root, "ws");
            Assert.True(NamedFile.May(Path.Combine(here, "..", "x.stl"), here, null));
            Assert.False(NamedFile.May(Path.Combine(here, "..", "x.stl"), here, here));
            Assert.True(NamedFile.May(Path.Combine(here, "a", "x.stl"), here, here));
            Assert.Null(UrdfImport.FindPackage("../else", here, new string[0]));
            if (!OperatingSystem.IsWindows()) return;
            Assert.False(NamedFile.May("\\\\other\\share\\x.stl", here, null));
            Assert.False(NamedFile.May("//other/share/x.stl", here, null));
            Assert.False(NamedFile.May("\\\\?\\UNC\\other\\share\\x.stl", here, null));
            Assert.True(NamedFile.May("\\\\nas\\robots\\arm\\x.stl", "\\\\NAS\\robots\\arm", null));   // a project on a shared drive, its own files
        }
    }
}
