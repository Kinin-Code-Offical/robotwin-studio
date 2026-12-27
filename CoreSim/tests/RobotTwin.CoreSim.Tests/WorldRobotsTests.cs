using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [l1-l2] A robot placed in a world from its project follows the project: it is put where it was asked, turned with its
    /// joints, the world notices the project changed, and the robot brought up to date keeps its place and the cable made in
    /// the world to it; a missing project leaves the robot as it is.
    /// </summary>
    public sealed class WorldRobotsTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-robots-" + Guid.NewGuid().ToString("N"));

        public WorldRobotsTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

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

        private const string LedCircuit = "{\"ops\":["
            + "{\"op\":\"add_part\",\"part\":\"bat-9v\"},"
            + "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"470\"}},"
            + "{\"op\":\"add_part\",\"part\":\"led5-red\"},"
            + "{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\"},"
            + "{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"LED_A\"},"
            + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}";

        private static bool IsBattery(JsonObject o) => (string?)o["preset"] == "bat-9v" || (string?)o["part"] == "bat-9v";

        private static JsonObject Robot(ApiSession s) => ((JsonArray)Ok(s, "world.links")["robots"]!).Single()!.AsObject();

        /// <summary>[bos-yer] Montajs put one after another at the same spot stand apart, whichever way each is turned; one with room stays where it was asked.</summary>
        [Fact]
        public void MontajsPutAtOneSpotStandApart()
        {
            var random = new Random(5);
            for (int round = 0; round < 40; round++)
            {
                var world = new WorldDocument();
                var boxes = new System.Collections.Generic.List<(Vec3 Min, Vec3 Max)>();
                for (int n = 0; n < 6; n++)
                {
                    var montaj = new WorldDocument { IsAssembly = true };
                    for (int k = 0; k < 1 + random.Next(3); k++)
                        montaj.AddBody("box", 0.01 + 0.1 * random.NextDouble(), 0.01 + 0.1 * random.NextDouble(), 0.02, new WorldPose { X = 0.1 * k, Y = 0.05 * random.NextDouble() });
                    var asked = new WorldPose { X = 0.02 * random.NextDouble(), Y = 0.02 * random.NextDouble(), Yaw = 90 * random.Next(4) };
                    var at = WorldRobots.FreePlace(world, montaj, PartLibrary.Default, asked);
                    if (n == 0) Assert.Equal((asked.X, asked.Y, asked.Yaw), (at.X, at.Y, at.Yaw));
                    Assert.True(at.X == asked.X || at.Y == asked.Y);
                    int before = world.Objects.Count;
                    WorldRobots.Place(world, montaj, Path.Combine(_dir, "m.rwworld"), at);
                    var mine = ProjectAssembly.Extent(world, PartLibrary.Default, world.Objects.Skip(before))!.Value;
                    foreach (var (min, max) in boxes)
                    {
                        double apart = Math.Max(Math.Max(min.X - mine.Max.X, mine.Min.X - max.X), Math.Max(min.Y - mine.Max.Y, mine.Min.Y - max.Y));
                        Assert.True(apart > 0.029, $"round {round}, montaj {n}: {apart * 1000:F1} mm apart");
                    }

                    // each object's own box: a Montaj may stand in another's empty corner
                    boxes.AddRange(world.Objects.Skip(before).Select(o => ProjectAssembly.Extent(world, PartLibrary.Default, new[] { o })!.Value));
                }
            }
        }

        /// <summary>
        /// [bos-yer] Parts added one after another at one spot stand beside one another whatever their sizes, a group keeps its
        /// arrangement and takes its joints' anchors along, and what is joined to something there stays on it.
        /// </summary>
        [Fact]
        public void PartsAddedAtOneSpotStandBesideWhatIsThere()
        {
            var random = new Random(8);
            for (int round = 0; round < 40; round++)
            {
                var world = new WorldDocument();
                var there = new System.Collections.Generic.List<(Vec3 Min, Vec3 Max)>();
                for (int n = 0; n < 6; n++)
                {
                    int before = world.Objects.Count;
                    var a = world.AddBody(random.Next(2) == 0 ? "box" : "cylinder", 0.01 + 0.2 * random.NextDouble(), 0.01 + 0.2 * random.NextDouble(), 0.02 + 0.1 * random.NextDouble(), new WorldPose { Yaw = 90 * random.Next(4) });
                    WorldJoint? hinge = null;
                    if (random.Next(2) == 0)
                    {
                        var b = world.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = a.SizeZ });
                        hinge = new WorldJoint { Id = world.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = b.Id, ObjectB = a.Id, Anchor = new Vec3(0.01, 0, a.SizeZ) };
                        world.Joints.Add(hinge);
                    }

                    var added = world.Objects.Skip(before).ToList();
                    bool moved = WorldRobots.StandClear(world, PartLibrary.Default, added);
                    Assert.Equal(n > 0, moved);
                    Assert.All(added, o => Assert.Equal((a.Pose.X, a.Pose.Y), (o.Pose.X, o.Pose.Y)));
                    if (hinge != null) Assert.Equal((a.Pose.X + 0.01, a.Pose.Y), (hinge.AnchorX, hinge.AnchorY));
                    // each object's own box at its own height: a low part may stand under another's overhang
                    var mine = added.Select(o => ProjectAssembly.Extent(world, PartLibrary.Default, new[] { o })!.Value).ToList();
                    foreach (var (min, max) in there)
                    {
                        foreach (var own in mine.Where(b => b.Min.Z < max.Z - 1e-6 && b.Max.Z > min.Z + 1e-6))
                        {
                            double apart = Math.Max(Math.Max(min.X - own.Max.X, own.Min.X - max.X), Math.Max(min.Y - own.Max.Y, own.Min.Y - max.Y));
                            Assert.True(apart > 0.0199, $"round {round}, part {n}: {apart * 1000:F1} mm apart");
                        }
                    }

                    there.AddRange(mine);
                }

                var plate = world.Objects[0];
                var lid = world.AddBody("box", 0.02, 0.02, 0.02, plate.Pose.Clone());
                world.Joints.Add(new WorldJoint { Id = world.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = lid.Id, ObjectB = plate.Id });
                Assert.False(WorldRobots.StandClear(world, PartLibrary.Default, new[] { lid }));
                Assert.Equal((plate.Pose.X, plate.Pose.Y), (lid.Pose.X, lid.Pose.Y));
            }
        }

        [Fact]
        public void ARobotFollowsItsProject()
        {
            string project = Path.Combine(_dir, "fener.rwproj");
            using (var c = new ApiSession())
            {
                Ok(c, "circuit.new", "{\"title\":\"Fener\"}");
                Ok(c, "circuit.edit", LedCircuit);
                Ok(c, "circuit.save", "{\"path\":" + Q(project) + "}");
            }

            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var placed = Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_robot\",\"path\":" + Q(project) + ",\"position\":[0.5,0.2,0],\"yaw_deg\":90},"
                + "{\"op\":\"add_part\",\"part\":\"bat-9v\",\"name\":\"Ek pil\",\"position\":[1,0,0]}]}");
            string id = (string)placed["ids"]![0]!;
            var robot = Robot(s);
            _out.WriteLine(robot.ToJsonString());
            Assert.Equal(id, (string)robot["id"]!);
            Assert.Equal("Fener", (string)robot["name"]!);
            Assert.Equal("up_to_date", (string)robot["state"]!);
            var mine = ((JsonArray)robot["objects"]!).Select(x => (string)x!).ToList();
            Assert.Equal(3, mine.Count);   // the battery, the resistor and the LED, each a part of its own

            // put round (0.5, 0.2): their middle there
            var objects = ((JsonArray)Ok(s, "world.describe")["objects"]!).Select(x => x!.AsObject()).ToList();
            var placedObjects = objects.Where(o => mine.Contains((string)o["id"]!)).ToList();
            double mx = placedObjects.Average(o => (double)o["position"]![0]!), my = placedObjects.Average(o => (double)o["position"]![1]!);
            _out.WriteLine($"middle {mx:F3}, {my:F3}");
            Assert.InRange(mx, 0.3, 0.7);
            Assert.InRange(my, 0.0, 0.4);
            string battery = (string)placedObjects.Single(o => IsBattery(o))["name"]!;

            // a cable made in the world from the robot's battery to the world's own
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"connect\",\"a\":" + Q(battery + ":-") + ",\"b\":\"Ek pil:-\"}]}");

            // the project changes: a second LED on the same resistor
            using (var c = new ApiSession())
            {
                Ok(c, "circuit.open", "{\"path\":" + Q(project) + "}");
                Ok(c, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D2.A\"},{\"op\":\"connect\",\"a\":\"D2.K\",\"b\":\"BT1.-\"}]}");
                Ok(c, "circuit.save", "{\"path\":" + Q(project) + "}");
            }

            Assert.Equal("source_changed", (string)Robot(s)["state"]!);
            var batteryBefore = objects.Single(o => (string)o["name"]! == battery)["position"]!;
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"refresh_robot\",\"robot\":\"Fener\"}]}");
            robot = Robot(s);
            Assert.Equal("up_to_date", (string)robot["state"]!);
            mine = ((JsonArray)robot["objects"]!).Select(x => (string)x!).ToList();
            Assert.Equal(4, mine.Count);

            // where it stood is kept (the battery where it was), and the world's cable is on the new battery
            var described = Ok(s, "world.describe");
            objects = ((JsonArray)described["objects"]!).Select(x => x!.AsObject()).ToList();
            var newBattery = objects.Single(o => mine.Contains((string)o["id"]!) && IsBattery(o));
            Assert.Equal((double)batteryBefore[0]!, (double)newBattery["position"]![0]!, 6);
            Assert.Equal((double)batteryBefore[1]!, (double)newBattery["position"]![1]!, 6);
            var cables = ((JsonArray)described["cables"]!).Select(x => x!.ToJsonString()).ToList();
            Assert.Contains(cables, c => c.Contains((string)newBattery["id"]! + ":-", StringComparison.Ordinal) || c.Contains("\"" + (string)newBattery["id"]! + "\"", StringComparison.Ordinal));

            // the project gone: the robot stays as it is, and says so
            File.Delete(project);
            Assert.Equal("source_missing", (string)Robot(s)["state"]!);
            Assert.Equal("unknown_path", (string)Request(s, "world.edit", "{\"ops\":[{\"op\":\"refresh_robot\",\"robot\":" + Q(id) + "}]}")["error"]!["data"]!["reason"]!);

            // taken apart from its project: the objects stay, the link goes
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"unlink_robot\",\"robot\":" + Q(id) + "}]}");
            Assert.Empty((JsonArray)Ok(s, "world.links")["robots"]!);
            Assert.Equal(objects.Count, ((JsonArray)Ok(s, "world.describe")["objects"]!).Count);
        }

        [Fact]
        public void TwoRobotsRunTheirOwnCodeInOneWorld()
        {
            // [l3] the released line follower (saved before identities: read anew it gets new ones) placed twice: both stay
            // up to date, each runs its own board's code and drives on its own
            string project = Path.Combine(_dir, "lf.rwproj");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy", "v1.7.0", "line-follower.rwproj"), project);
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_robot\",\"path\":" + Q(project) + ",\"position\":[-0.4,0,0]},"
                + "{\"op\":\"add_robot\",\"path\":" + Q(project) + ",\"position\":[0.4,0.3,0],\"yaw_deg\":90}]}");
            var robots = ((JsonArray)Ok(s, "world.links")["robots"]!).Select(x => x!.AsObject()).ToList();
            Assert.Equal(2, robots.Count);
            Assert.All(robots, r => Assert.Equal("up_to_date", (string)r["state"]!));

            JsonObject Battery(JsonNode described, JsonObject robot) => ((JsonArray)described["objects"]!).Select(x => x!.AsObject())
                .Single(o => ((JsonArray)robot["objects"]!).Any(id => (string)id! == (string)o["id"]!) && IsBattery9V4AA(o));
            var before = Ok(s, "world.describe");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":150}");
            var after = Ok(s, "world.describe");
            double Moved(JsonObject r, int axis) => (double)Battery(after, r)["position"]![axis]! - (double)Battery(before, r)["position"]![axis]!;
            _out.WriteLine($"R1 moved {Moved(robots[0], 0):F3} m along x, R2 {Moved(robots[1], 1):F3} m along y");
            Assert.True(Math.Abs(Moved(robots[0], 0)) > 0.1);   // the first drives along x
            Assert.True(Math.Abs(Moved(robots[1], 1)) > 0.1);   // the second, turned by 90°, along y
        }

        private static bool IsBattery9V4AA(JsonObject o) => ((string?)o["part"] ?? "").StartsWith("bat", StringComparison.OrdinalIgnoreCase)
                                                          || ((string?)o["preset"] ?? "").StartsWith("bat", StringComparison.OrdinalIgnoreCase)
                                                          || ((string?)o["name"] ?? "").StartsWith("BT1", StringComparison.Ordinal);

        [Fact]
        public void ASavedMontajStaysUpToDateAndItsCircuitChangesReachTheRobot()
        {
            // a project saved with its Montaj: the robot is up to date until the circuit changes, though the Montaj was not opened since
            string project = Path.Combine(_dir, "montajli.rwproj");
            using (var c = new ApiSession())
            {
                Ok(c, "circuit.new", "{\"title\":\"Montajlı\"}");
                Ok(c, "circuit.edit", LedCircuit);
                Ok(c, "circuit.save", "{\"path\":" + Q(project) + "}");
            }

            var package = ProjectPackage.Load(project);
            package.Montaj = ProjectAssembly.Build(package, PartLibrary.Default, project).ToBytes();
            package.Save(project);
            var world = new WorldDocument();
            var source = WorldRobots.SourceOf(ProjectPackage.Load(project), PartLibrary.Default, project);
            var robot = WorldRobots.Place(world, source.Montaj, project, new WorldPose(), sourceHash: source.Hash);
            Assert.Equal(RobotLinkState.UpToDate, WorldRobots.StateOf(robot, PartLibrary.Default, out _));
            Assert.Equal(RobotLinkState.UpToDate, WorldRobots.StateOf(robot, PartLibrary.Default, out _));

            using (var c = new ApiSession())
            {
                Ok(c, "circuit.open", "{\"path\":" + Q(project) + "}");
                Ok(c, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D2.A\"},{\"op\":\"connect\",\"a\":\"D2.K\",\"b\":\"BT1.-\"}]}");
                Ok(c, "circuit.save", "{\"path\":" + Q(project) + "}");
            }

            Assert.Equal(RobotLinkState.SourceChanged, WorldRobots.StateOf(robot, PartLibrary.Default, out var changed));
            WorldRobots.Refresh(world, robot, changed!);
            Assert.Equal(4, WorldRobots.ObjectsOf(world, robot.Id).Count);
            Assert.Equal(RobotLinkState.UpToDate, WorldRobots.StateOf(robot, PartLibrary.Default, out _));
        }

        [Fact]
        public void AFoldersMapTellsWhereEachProjectIsUsed()
        {
            // [l10] [l11] a project used as a robot in one world of the folder (in a subfolder), not in another
            string project = Path.Combine(_dir, "fener.rwproj");
            Directory.CreateDirectory(Path.Combine(_dir, "dunyalar"));
            string used = Path.Combine(_dir, "dunyalar", "pist.rwworld"), other = Path.Combine(_dir, "bos.rwworld");
            using (var c = new ApiSession())
            {
                Ok(c, "circuit.new", "{\"title\":\"Fener\"}");
                Ok(c, "circuit.edit", LedCircuit);
                Ok(c, "circuit.save", "{\"path\":" + Q(project) + "}");
            }

            using (var s = new ApiSession())
            {
                Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
                Ok(s, "world.save", "{\"path\":" + Q(other) + "}");
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_robot\",\"path\":" + Q(project) + "}]}");
                Ok(s, "world.save", "{\"path\":" + Q(used) + "}");
                var map = Ok(s, "project.map", "{\"folder\":" + Q(_dir) + "}");
                _out.WriteLine(map.ToJsonString());
                var docs = ((JsonArray)map["documents"]!).Select(x => x!.AsObject()).ToList();
                Assert.Equal(new[] { "project", "world", "world" }, docs.Select(d => (string)d["kind"]!).ToArray());
                var p = docs[0];
                Assert.Equal("Fener", (string)p["title"]!);
                var use = ((JsonArray)p["used_in"]!).Single()!;
                Assert.Equal(("robot", "Fener", "up_to_date"), ((string)use["as"]!, (string)use["name"]!, (string)use["state"]!));
                Assert.EndsWith("pist.rwworld", (string)use["world"]!, StringComparison.Ordinal);
                Assert.Single((JsonArray)docs.Single(d => ((string)d["path"]!).EndsWith("pist.rwworld", StringComparison.Ordinal))["uses"]!);
                Assert.Empty((JsonArray)docs.Single(d => ((string)d["path"]!).EndsWith("bos.rwworld", StringComparison.Ordinal))["uses"]!);

                // [bos-yer] a second one with no place given stands beside the first
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_robot\",\"path\":" + Q(project) + "}]}");
                var batteries = ((JsonArray)Ok(s, "world.describe")["objects"]!).Select(o => o!.AsObject()).Where(IsBattery).Select(o => o["position"]!).ToList();
                _out.WriteLine(string.Join(" | ", ((JsonArray)Ok(s, "world.describe")["objects"]!).Select(o => o!["name"] + " " + o["position"]!.ToJsonString())));
                Assert.Equal(2, batteries.Count);
                Assert.True(Math.Abs((double)batteries[0][0]! - (double)batteries[1][0]!) + Math.Abs((double)batteries[0][1]! - (double)batteries[1][1]!) > 0.04);
            }

            Assert.Single(ProjectMap.WhereUsed(project, new[] { used, other, Path.Combine(_dir, "yok.rwworld") }, PartLibrary.Default));
        }

        [Fact]
        public void ABoardPlacedOnItsOwnFollowsItsProjectToo()
        {
            string project = Path.Combine(_dir, "kart.rwproj");
            using (var c = new ApiSession())
            {
                Ok(c, "circuit.new", "{\"title\":\"Kart\"}");
                Ok(c, "circuit.edit", LedCircuit);
                Ok(c, "circuit.save", "{\"path\":" + Q(project) + "}");
            }

            var world = new WorldDocument();
            var design = world.AddDesign(ProjectPackage.Load(project), project);
            var board = world.AddBoard(design, new WorldPose());
            var supply = world.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.2 });
            world.Connect(new CableEnd { ObjectId = board.Id, Pin = "D1.A" }, new CableEnd { ObjectId = supply.Id, Pin = "x" });
            world.Connect(new CableEnd { ObjectId = board.Id, Pin = "BT1.+" }, new CableEnd { ObjectId = supply.Id, Pin = "y" });
            Assert.Equal(new[] { design }, WorldRobots.LinkedDesigns(world));
            Assert.Equal(RobotLinkState.UpToDate, WorldRobots.DesignState(design, out _));

            // the LED taken off the board in its project: the board follows, the cable to the LED goes, the battery's stays
            using (var c = new ApiSession())
            {
                Ok(c, "circuit.open", "{\"path\":" + Q(project) + "}");
                Ok(c, "circuit.edit", "{\"ops\":[{\"op\":\"remove\",\"ref\":\"D1\"}]}");
                Ok(c, "circuit.save", "{\"path\":" + Q(project) + "}");
            }

            Assert.Equal(RobotLinkState.SourceChanged, WorldRobots.DesignState(design, out var source));
            var dropped = WorldRobots.RefreshDesign(world, design, source!);
            Assert.Single(dropped);
            Assert.Null(design.Package.Schematic.FindPart("D1"));
            Assert.Equal("BT1.+", world.Cables.Single().A.Pin);
            Assert.Equal(RobotLinkState.UpToDate, WorldRobots.DesignState(design, out _));
        }

        [Fact]
        public void ValuesChangedOnARobotInTheWorldAreKeptAndCanBeReverted()
        {
            // [ui-gecersiz] a robot's part made heavier, of another material and with a parameter changed in the world: those
            // are its overrides; brought up to date from its project they stay; reverted they are the robot's again
            var montaj = new WorldDocument { Title = "Kol — montaj", IsAssembly = true, ProjectId = "p1" };
            var a = montaj.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.05 });
            var b = montaj.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.2, Z = 0.05 });
            a.Parameters["infill"] = "0.2";
            var world = new WorldDocument();
            var robot = WorldRobots.Place(world, montaj, Path.Combine(_dir, "kol.rwproj"), new WorldPose());
            var pa = WorldRobots.ObjectsOf(world, robot.Id).Single(o => o.RobotPart == a.Id);
            Assert.Empty(WorldRobots.Overrides(pa));
            pa.MassKg = 0.5;
            pa.Material = "ALÜMİNYUM";
            pa.Parameters["infill"] = "1";
            var changed = WorldRobots.Overrides(pa);
            Assert.Equal(new[] { "mass", "material", "param:infill" }, changed.Select(c => c.Field).ToArray());
            Assert.Equal(("0.2", "1"), (changed[2].Robot, changed[2].Now));

            b.Pose.X = 0.3;   // the project changes elsewhere
            var report = WorldRobots.Refresh(world, robot, montaj);
            Assert.Equal(3, report.KeptOverrides);
            pa = WorldRobots.ObjectsOf(world, robot.Id).Single(o => o.RobotPart == a.Id);
            Assert.Equal((0.5, "ALÜMİNYUM", "1"), (pa.MassKg, pa.Material, pa.Parameters["infill"]));

            Assert.Equal(1, WorldRobots.Revert(pa, "material"));
            Assert.Equal("PLA", pa.Material);
            Assert.Equal(2, WorldRobots.Revert(pa));
            Assert.Equal((null, "0.2"), (pa.MassKg, pa.Parameters["infill"]));
            Assert.Empty(WorldRobots.Overrides(pa));
        }

        [Fact]
        public void ObstaclesStrewnApartWithinTheirCircle()
        {
            // [fir-sacma] 40 stones and boxes of 3–8 cm within 0.6 m: none inside another, all within the circle, the same seed the same field
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var ids = (JsonArray)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"scatter\",\"shape\":\"box\",\"count\":40,\"center\":[0.5,0,0],\"radius\":0.6,\"size_min\":0.03,\"size_max\":0.08,\"seed\":4}]}")["ids"]![0]!;
            Assert.Equal(40, ids.Count);
            var world = new WorldDocument();
            var a = WorldScatter.Scatter(world, "sphere", 40, 0.5, 0, 0.6, 0.03, 0.08, seed: 4);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.InRange(Math.Sqrt((a[i].Pose.X - 0.5) * (a[i].Pose.X - 0.5) + a[i].Pose.Y * a[i].Pose.Y), 0, 0.6);
                Assert.InRange(a[i].SizeX, 0.03, 0.08);
                Assert.True(a[i].IsStatic);
                for (int j = 0; j < i; j++)
                {
                    double d = Math.Sqrt(Math.Pow(a[i].Pose.X - a[j].Pose.X, 2) + Math.Pow(a[i].Pose.Y - a[j].Pose.Y, 2));
                    Assert.True(d > (a[i].SizeX + a[j].SizeX) / 2, $"{a[i].Name} inside {a[j].Name}");
                }
            }

            var again = WorldScatter.Scatter(new WorldDocument(), "sphere", 40, 0.5, 0, 0.6, 0.03, 0.08, seed: 4);
            Assert.Equal(a.Select(o => o.Pose.X), again.Select(o => o.Pose.X));
        }

        [Fact]
        public void APlacedMontajKeepsItsJointsTurnedWithIt()
        {
            // a Montaj of two boxes hinged on a vertical axis, placed turned by 90°: the hinge's axis and anchor turn with it
            var montaj = new WorldDocument { Title = "Kol — montaj", IsAssembly = true, ProjectId = "p1" };
            var a = montaj.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 0, Y = 0, Z = 0.05 });
            var b = montaj.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 0.2, Y = 0, Z = 0.05 });
            montaj.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = b.Id, ObjectB = a.Id, AnchorX = 0.1, AnchorY = 0, AnchorZ = 0.05, AxisX = 1, AxisY = 0, AxisZ = 0 });
            var world = new WorldDocument();
            world.AddBody("box", 1, 1, 0.02, new WorldPose());
            var robot = WorldRobots.Place(world, montaj, Path.Combine(_dir, "kol.rwproj"), new WorldPose { X = 1, Y = 1, Yaw = 90 });
            var placed = WorldRobots.ObjectsOf(world, robot.Id);
            Assert.Equal(2, placed.Count);
            var pa = placed.Single(o => o.RobotPart == a.Id);
            var pb = placed.Single(o => o.RobotPart == b.Id);
            Assert.Equal(1.0, pa.Pose.X, 6);   // the middle (0.1, 0) at (1, 1), turned: a at (1, 0.9), b at (1, 1.1)
            Assert.Equal(0.9, pa.Pose.Y, 6);
            Assert.Equal(1.1, pb.Pose.Y, 6);
            Assert.Equal(90, pb.Pose.Yaw, 6);
            var j = world.Joints.Single();
            Assert.Equal((pb.Id, pa.Id, robot.Id), (j.ObjectA, j.ObjectB, j.Robot));
            Assert.Equal(0.0, j.AxisX, 6);
            Assert.Equal(1.0, j.AxisY, 6);
            Assert.Equal(1.0, j.AnchorX, 6);
            Assert.Equal(1.0, j.AnchorY, 6);

            // the same Montaj again: up to date (read back from its file too); moved in it: the robot follows, the hinge stays one
            Assert.Equal(robot.SourceHash, WorldRobots.HashOf(montaj));
            Assert.Equal(robot.SourceHash, WorldRobots.HashOf(WorldDocument.FromBytes(montaj.ToBytes())));
            // [d16-9] a world saved again unchanged reads the same for git (its creation time kept)
            var saved = montaj.ToBytes();
            System.Threading.Thread.Sleep(20);
            Assert.Equal(ProjectText.Canonical(saved), ProjectText.Canonical(WorldDocument.FromBytes(saved).ToBytes()));
            b.Pose.X = 0.25;
            Assert.NotEqual(robot.SourceHash, WorldRobots.HashOf(montaj));
            var report = WorldRobots.Refresh(world, robot, montaj);
            Assert.Equal((2, 0, 0), (report.Objects, report.Added, report.Removed));
            Assert.Single(world.Joints);
            Assert.Equal(1.15, WorldRobots.ObjectsOf(world, robot.Id).Single(o => o.RobotPart == b.Id).Pose.Y, 6);   // the board-less anchor: the larger box, a
        }
    }
}
