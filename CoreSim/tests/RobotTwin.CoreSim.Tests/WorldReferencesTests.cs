using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kopya-baglar] What is copied or placed keeps to its own: a lid is screwed to its own box's copy, a rudder follows its own
    /// servo's, a gripper's second finger its own first. A copy that pointed at the original's was screwed to it across the room.
    /// </summary>
    public class WorldReferencesTests
    {
        private readonly ITestOutputHelper _out;

        public WorldReferencesTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.02 };

        /// <summary>A 120×80×40 mm box with 2 mm walls and its lid screwed on.</summary>
        private static (WorldDocument W, WorldObject Box, WorldObject Lid) BoxWithLid()
        {
            var w = new WorldDocument();
            var box = w.AddBody("box", 0.12, 0.08, 0.04, new WorldPose(), "PLA");
            box.Name = "Kutu";
            box.Parameters["shell"] = "true";
            box.Parameters["wall"] = "0.002";
            var lid = w.AddBody("box", 0.12, 0.08, 0.002, new WorldPose { Z = 0.04 }, "PLA");
            lid.Name = "Kapak";
            lid.Parameters["lid.of"] = box.Id;
            lid.Parameters["screwed"] = "true";
            return (w, box, lid);
        }

        [Fact]
        public void ACopiedBoxHasItsOwnLid()
        {
            var (w, box, lid) = BoxWithLid();
            WorldFragment.Take(w, new[] { box.Id, lid.Id }).PasteInto(w, new Vec3(0.5, 0, 0));
            var box2 = w.Objects.Single(o => o.Name == "Kutu 2");
            var lid2 = w.Objects.Single(o => o.Name == "Kapak 2");
            Assert.Equal(box2.Id, WorldPhysics.LidOf(lid2));
            Assert.Equal(box.Id, WorldPhysics.LidOf(lid));

            // the first box is carried off: the copy stands where it was, with its lid
            var p = WorldPhysics.Build(w, Geometry, null);
            Assert.True(p.IsScrewed(lid.Id) && p.IsScrewed(lid2.Id));
            foreach (var body in p.Scene.Bodies.Where(b => ReferenceEquals(b.Tag, box) || ReferenceEquals(b.Tag, lid))) body.Velocity = new Vec3(0, 1, 2);
            for (int i = 0; i < 200; i++) p.Scene.Step(0.001);
            double gone = p.PoseOf(lid.Id)!.Value.Position.Y, stays = p.PoseOf(lid2.Id)!.Value.Position.Y;
            _out.WriteLine($"the first lid went {gone * 1000:F0} mm, the copy's {stays * 1000:F2} mm");
            Assert.True(gone > 0.1);
            Assert.InRange(Math.Abs(stays), 0, 0.001);
        }

        [Fact]
        public void ALidIsScrewedToTheBoxItSitsOn()
        {
            // as a file written before keeps it: the copy's lid names the first box, half a metre aside
            var (w, box, lid) = BoxWithLid();
            WorldFragment.Take(w, new[] { box.Id, lid.Id }).PasteInto(w, new Vec3(0.5, 0, 0));
            var box2 = w.Objects.Single(o => o.Name == "Kutu 2");
            var lid2 = w.Objects.Single(o => o.Name == "Kapak 2");
            lid2.Parameters["lid.of"] = box.Id;
            var p = WorldPhysics.Build(w, Geometry, null);
            var screws = p.Scene.Joints.Single(j => j.Id == lid2.Id + ":vida");
            Assert.Contains(box2, new[] { screws.A?.Tag, screws.B?.Tag });
            Assert.True(p.IsScrewed(lid.Id));

            // with no box under it the screws hold nothing, however level it is with a rim
            var alone = w.Clone();
            alone.Remove(alone.Find(box2.Id)!);
            var q = WorldPhysics.Build(alone, Geometry, null);
            Assert.False(q.IsScrewed(lid2.Id));
            Assert.True(q.IsScrewed(lid.Id));
        }

        /// <summary>Every ready world copied whole and placed as a robot: no value of a copy names an object of the original.</summary>
        [Fact]
        public void EveryReadyWorldIsCopiedWithItsOwnLinks()
        {
            var missed = new List<string>();
            int links = 0;
            foreach (var name in WorldCatalog.Names)
            {
                WorldDocument? world = null;
                try
                {
                    world = WorldCatalog.Build(name, PartLibrary.Default);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is NotSupportedException || ex is ArgumentException)
                {
                    _out.WriteLine(name + ": " + ex.Message);
                }

                if (world == null) continue;
                var ids = world.Objects.Select(o => o.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                bool Names(string value) => ids.Contains(value.Split('/')[0].Trim());
                var keys = world.Objects.SelectMany(o => o.Parameters.Where(p => Names(p.Value)).Select(p => p.Key)).ToList();
                links += keys.Count;

                int before = world.Objects.Count;
                WorldFragment.Take(world, ids.ToList()).PasteInto(world, new Vec3(20, 0, 0));
                var called = world.Objects.Take(before).Select(o => o.Name).Where(n => n.Length > 1).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var copy in world.Objects.Skip(before))
                    foreach (var p in copy.Parameters)
                        if (Names(p.Value) || called.Contains(p.Value.Trim())) missed.Add($"{name} pasted: {copy.Name} {p.Key}={p.Value}");

                // a world that has other objects under the same ids
                var montaj = WorldCatalog.Build(name, PartLibrary.Default)!;
                var other = new WorldDocument();
                for (int i = 0; i < 5; i++) other.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = 5 + i }, "PLA");
                var robot = WorldRobots.Place(other, montaj, "robot.rwproj", new WorldPose());
                var mine = WorldRobots.ObjectsOf(other, robot.Id).ToDictionary(o => o.RobotPart!, o => o, StringComparer.OrdinalIgnoreCase);
                foreach (var o in montaj.Objects)
                    foreach (var p in o.Parameters)
                    {
                        string head = p.Value.Split('/')[0].Trim();
                        if (!mine.TryGetValue(head, out var meant)) continue;
                        string now = mine[o.Id].Parameters.TryGetValue(p.Key, out var v) ? v : "(none)";
                        if (now.Split('/')[0] != meant.Id) missed.Add($"{name} placed: {o.Name} {p.Key}={now}, meant {meant.Id}");
                    }

                Assert.All(WorldRobots.ObjectsOf(other, robot.Id), o => Assert.Empty(WorldRobots.Overrides(o)));
            }

            foreach (var m in missed.Take(20)) _out.WriteLine(m);
            _out.WriteLine($"{links} links between objects in the ready worlds");
            Assert.True(links > 10);
            Assert.Empty(missed);
        }

        [Fact]
        public void AFollowingJointARopeAndASensorGoWithTheCopy()
        {
            var w = new WorldDocument();
            var hand = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 1 }, "PLA");
            var first = w.AddBody("box", 0.02, 0.02, 0.05, new WorldPose { X = 0.03, Z = 0.9 }, "PLA");
            var second = w.AddBody("box", 0.02, 0.02, 0.05, new WorldPose { X = -0.03, Z = 0.9 }, "PLA");
            first.Name = "Parmak";
            var lead = new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = first.Id, ObjectB = hand.Id };
            w.Joints.Add(lead);
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = second.Id, ObjectB = hand.Id, MimicOf = lead.Id, MimicFactor = -1 });
            w.Ropes = new List<WorldRope>
            {
                new WorldRope { Id = w.NextId("R"), Name = "Askı", A = new WorldRopeEnd { X = 0, Y = 0, Z = 2 }, B = new WorldRopeEnd { ObjectId = hand.Id, Z = 0.05 }, Wraps = { new WorldRopeWrap { ObjectId = first.Id } } }
            };
            w.Sensors = new List<JsonObject> { new JsonObject { ["type"] = "imu", ["name"] = "ivme", ["object"] = "Parmak" } };

            var ids = w.Objects.Select(o => o.Id).ToList();
            WorldFragment.FromJson(WorldFragment.Take(w, ids).ToJson())!.PasteInto(w, new Vec3(0, 3, 0));
            var copies = w.Objects.Skip(3).ToList();
            Assert.Equal(4, w.Joints.Count);
            Assert.Equal(w.Joints[2].Id, w.Joints[3].MimicOf);

            Assert.Equal(2, w.Ropes!.Count);
            var rope = w.Ropes[1];
            Assert.NotEqual(w.Ropes[0].Id, rope.Id);
            Assert.Equal(copies[0].Id, rope.B.ObjectId);
            Assert.Equal(copies[1].Id, rope.Wraps.Single().ObjectId);
            Assert.Equal(3, rope.A.Y, 9);       // hung from its own place on the ceiling
            Assert.Equal(0.05, rope.B.Z, 9);    // on the part: in the part's own frame

            Assert.Equal(2, w.Sensors!.Count);
            Assert.Equal(copies[1].Id, (string)w.Sensors[1]["object"]!);
            Assert.NotEqual("ivme", (string)w.Sensors[1]["name"]!);
        }

        /// <summary>A load that waits for a joint to break waits in the copy for the copy's own joint: the ids of the parts alone were renewed.</summary>
        [Fact]
        public void ACopiedLoadWaitsForItsOwnJointToBreak()
        {
            var w = new WorldDocument();
            var shelf = w.AddBody("box", 0.2, 0.2, 0.02, new WorldPose { Z = 1 }, "PLA");
            var hook = w.AddBody("box", 0.02, 0.02, 0.05, new WorldPose { Z = 0.96 }, "PLA");
            var pin = new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = hook.Id, ObjectB = shelf.Id };
            w.Joints.Add(pin);
            w.Loads = new List<TimedLoad>
            {
                new TimedLoad { Id = w.NextId("L"), Target = shelf.Id, Z = 5, When = new LoadTrigger { Event = LoadEvent.Break, Of = pin.Id } },
                new TimedLoad { Id = w.NextId("L"), Target = shelf.Id, Z = 5, When = new LoadTrigger { Event = LoadEvent.Break, Of = hook.Id } }
            };

            WorldFragment.FromJson(WorldFragment.Take(w, new[] { shelf.Id, hook.Id }).ToJson())!.PasteInto(w, new Vec3(0, 3, 0));
            Assert.Equal(4, w.Loads.Count);
            Assert.Equal(w.Joints[1].Id, w.Loads[2].When!.Of);
            Assert.Equal(w.Objects[3].Id, w.Loads[3].When!.Of);
            Assert.Equal(pin.Id, w.Loads[0].When!.Of);
        }

        [Fact]
        public void ACopiedGroupIsAGroupOfItsOwn()
        {
            var w = new WorldDocument();
            var parts = Enumerable.Range(0, 3).Select(i => w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = i }, "PLA")).ToList();
            foreach (var o in parts) WorldBuilding.SetGroup(o, "Grup 1");
            WorldPatterns.Linear(w, parts.Select(o => o.Id).ToList(), 3, new Vec3(0, 1, 0));
            Assert.Equal(new[] { "Grup 1", "Grup 2", "Grup 3" }, w.Objects.Select(o => WorldBuilding.GroupOf(o)).Distinct());
            Assert.All(w.Objects, o => Assert.Equal(2, WorldBuilding.GroupMates(w, o).Count));

            // one of them alone stands free
            Assert.Null(WorldBuilding.GroupOf(WorldFragment.Take(w, new[] { parts[0].Id }).PasteInto(w, new Vec3(0, 5, 0)).Single()));

            // an assembly placed twice, in a world with a group of that name
            var montaj = new WorldDocument();
            foreach (int i in new[] { 0, 1 }) WorldBuilding.SetGroup(montaj.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = i }, "PLA"), "Grup 1");
            var robots = new[] { 0, 1 }.Select(_ => WorldRobots.Place(w, montaj, "araba.rwproj", new WorldPose())).ToList();
            var names = robots.Select(r => WorldRobots.ObjectsOf(w, r.Id).Select(o => WorldBuilding.GroupOf(o)).Distinct().Single()).ToList();
            Assert.Equal(new[] { "Grup 4", "Grup 5" }, names);
            WorldRobots.Refresh(w, robots[0], montaj);
            Assert.Equal("Grup 4", WorldRobots.ObjectsOf(w, robots[0].Id).Select(o => WorldBuilding.GroupOf(o)).Distinct().Single());
            Assert.All(WorldRobots.ObjectsOf(w, robots[0].Id), o => Assert.Empty(WorldRobots.Overrides(o)));
        }

        [Fact]
        public void APumpsHoseGoesWithItsCopyAndRoundWithItsPattern()
        {
            var w = new WorldDocument();
            var pump = w.AddBody("cylinder", 0.05, 0.05, 0.05, new WorldPose { X = 1 }, "ABS");
            pump.Parameters["hose.x"] = "1.2";
            pump.Parameters["hose.y"] = "0";
            pump.Parameters["hose.z"] = "0.3";
            pump.Parameters["hose.dir"] = "+x";
            var beside = Assert.Single(WorldFragment.Take(w, new[] { pump.Id }).PasteInto(w, new Vec3(0, 0.5, 0)));
            Assert.Equal(new[] { "1.2", "0.5", "0.3", "+x" }, new[] { "hose.x", "hose.y", "hose.z", "hose.dir" }.Select(k => beside.Parameters[k]));

            var round = WorldPatterns.Circular(w, new[] { pump.Id }, 4, 360, Vec3.UnitZ, Vec3.Zero);
            double At(WorldObject o, string key) => double.Parse(o.Parameters[key], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(0, At(round[0], "hose.x"), 9);
            Assert.Equal(1.2, At(round[0], "hose.y"), 9);
            Assert.Equal(new[] { "+y", "-x", "-y" }, round.Select(o => o.Parameters["hose.dir"]));
        }

        [Fact]
        public void WhatTheWorldTiesToARobotFollowsItsNewParts()
        {
            var montaj = new WorldDocument { Title = "Araba" };
            var body = montaj.AddBody("box", 0.2, 0.1, 0.05, new WorldPose { Z = 0.1 }, "PLA");
            var arm = montaj.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = 0.2, Z = 0.1 }, "PLA");
            var w = new WorldDocument();
            var camera = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 1 }, "ABS");
            var robot = WorldRobots.Place(w, montaj, "araba.rwproj", new WorldPose());
            WorldObject Part(WorldObject of) => WorldRobots.ObjectsOf(w, robot.Id).Single(o => o.RobotPart == of.Id);
            camera.Parameters["aim"] = Part(body).Id;
            camera.Parameters["follow.pos"] = Part(arm).Id;
            Part(body).Parameters["aim"] = Part(arm).Id;   // an override that names another part of it
            w.Ropes = new List<WorldRope> { new WorldRope { Id = "R1", A = new WorldRopeEnd { ObjectId = camera.Id }, B = new WorldRopeEnd { ObjectId = Part(body).Id } } };
            w.Sensors = new List<JsonObject> { new JsonObject { ["type"] = "imu", ["name"] = "ivme", ["object"] = Part(body).Id } };

            // the project gains a part in front of the others, so that every id moves on
            var more = montaj.Clone();
            var front = more.Find(arm.Id)!.Clone();
            (front.Id, front.Name) = ("O99", "Kapak");
            more.Objects.Insert(0, front);
            WorldRobots.Refresh(w, robot, more);
            Assert.Equal(Part(body).Id, camera.Parameters["aim"]);
            Assert.Equal(Part(arm).Id, camera.Parameters["follow.pos"]);
            Assert.Equal(Part(arm).Id, Part(body).Parameters["aim"]);
            Assert.Equal(Part(body).Id, w.Ropes!.Single().B.ObjectId);
            Assert.Equal(Part(body).Id, (string)w.Sensors!.Single()["object"]!);

            // the arm goes from the project: what named it lets go, instead of taking whatever has its id now
            more.Remove(more.Find(arm.Id)!);
            WorldRobots.Refresh(w, robot, more);
            Assert.Equal(Part(body).Id, camera.Parameters["aim"]);
            Assert.False(camera.Parameters.ContainsKey("follow.pos"));
            Assert.False(Part(body).Parameters.ContainsKey("aim"));
        }

        [Fact]
        public void ABoardPastedIntoAnotherWorldBringsItsDesign()
        {
            var w = WorldCatalog.Build("two-boards", PartLibrary.Default)!;
            var board = w.Objects.First(o => o.DesignId != null);
            var piece = WorldFragment.Take(w, new[] { board.Id });
            var other = new WorldDocument();
            var made = piece.PasteInto(other, Vec3.Zero);
            var copy = other.Objects.Single(o => o.Name == board.Name);
            Assert.Contains(copy, made);
            Assert.NotNull(other.FindDesign(copy.DesignId!));
            Assert.Same(w.FindDesign(board.DesignId!)!.Package, other.FindDesign(copy.DesignId!)!.Package);

            // a second one, and one beside the first in its own world: the same design
            piece.PasteInto(other, new Vec3(1, 0, 0));
            Assert.Single(other.Designs);
            int designs = w.Designs.Count;
            piece.PasteInto(w, new Vec3(1, 0, 0));
            Assert.Equal(designs, w.Designs.Count);
        }

        [Fact]
        public void ACopyOfARobotsPartIsTheWorldsOwnAndAWholeCopyARobotOfItsOwn()
        {
            var montaj = WorldCatalog.Build("motor-glider", PartLibrary.Default)!;
            var w = new WorldDocument();
            var robot = WorldRobots.Place(w, montaj, "robot.rwproj", new WorldPose());
            var mine = WorldRobots.ObjectsOf(w, robot.Id);

            // one part of it: the robot is brought up to date without being taken for two
            var alone = mine.First(o => w.MountedOn(o.Id).Count == 0);
            var piece = Assert.Single(WorldFragment.Take(w, new[] { alone.Id }).PasteInto(w, new Vec3(1, 0, 0)));
            Assert.Null(piece.Robot);
            Assert.Null(piece.RobotPart);
            WorldRobots.Refresh(w, robot, montaj);
            Assert.NotNull(w.Find(piece.Id));

            // all of it: another robot from the same project
            WorldFragment.Take(w, WorldRobots.ObjectsOf(w, robot.Id).Select(o => o.Id).ToList()).PasteInto(w, new Vec3(0, 2, 0));
            Assert.Equal(2, w.Robots!.Count);
            var twin = w.Robots[1];
            Assert.NotEqual(robot.Id, twin.Id);
            Assert.NotEqual(robot.Name, twin.Name);
            Assert.Equal(robot.SourcePath, twin.SourcePath);
            Assert.Equal(mine.Count, WorldRobots.ObjectsOf(w, twin.Id).Count);
            Assert.Equal(mine.Count, WorldRobots.ObjectsOf(w, robot.Id).Count);
            WorldRobots.Remove(w, robot.Id);
            Assert.Equal(mine.Count, WorldRobots.ObjectsOf(w, twin.Id).Count);
            Assert.All(w.Joints, j => Assert.NotNull(w.Find(j.ObjectA)));
        }
    }
}
