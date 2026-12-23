using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [h11] H11 of the 0.8.0 review: headless, a world's cables silently ran without physics (no plug positions without the
    /// app's models), and a baked geometry file from another state of the world was applied without a word.
    /// </summary>
    public class CablePhysicsStatusTests
    {
        [Fact]
        public void CablesWithoutPlugPositionsAreSaidToRunWithoutPhysics()
        {
            var world = WorldExamples.CarDetailed(PartLibrary.Default);
            Assert.NotEmpty(world.Cables);
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false }, new ApproximateGeometry(world, PartLibrary.Default));
            var s = r.Status();
            Assert.Equal("off", (string)s["cable_physics"]!);
            Assert.Equal(world.Cables.Count, (int)s["cables_without_physics"]!);
            Assert.Equal("approximate", (string)s["geometry"]!);
            var warning = r.DrainEvents().Single(e => e.Source == "cables");
            Assert.Equal(RunnerEventKind.Warning, warning.Kind);
            Assert.Contains("--bake-geometry", warning.Message);
            Assert.Contains("cable_ropes", warning.Message);
        }

        /// <summary>
        /// [yalniz-elektrik] A cable told to carry its current alone has no rope, by choice and without a warning: it is still a wire of
        /// the circuit, and the way it was laid rides with the parts at its two ends, its ends at its plugs.
        /// </summary>
        [Fact]
        public void ACableToldToCarryItsCurrentAloneHasNoRopeAndRidesWithItsParts()
        {
            var world = WorldExamples.CarDetailed(PartLibrary.Default);
            Assert.NotEmpty(world.Cables);
            foreach (var c in world.Cables) c.ElectricalOnly = true;
            var geometry = new ApproximateGeometry(world, PartLibrary.Default);
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false, CableRopes = true }, geometry);
            var s = r.Status();
            Assert.Equal("off", (string)s["cable_physics"]!);
            Assert.Null(s["cables_without_physics"]);
            Assert.DoesNotContain(r.DrainEvents(), e => e.Source == "cables");
            Assert.Empty(r.Physics!.Ropes);
            Assert.Equal(world.Cables.Count, r.Physics.CarriedCables);

            RobotTwin.CoreSim.Mechanics.SceneBody Body(string id) => r.Physics.Scene.Bodies.First(b => b.Id == id);
            var before = world.Cables.ToDictionary(c => c.Id, c =>
            {
                var pts = r.Physics.CablePoints(c.Id)!;
                var a = Body(c.A.ObjectId);
                var b = Body(c.B.ObjectId);
                return (Count: pts.Count, A: a.Orientation.InverseRotate(pts[0] - a.Position), B: b.Orientation.InverseRotate(pts[pts.Count - 1] - b.Position));
            });
            var chassis = Body(world.Cables[0].A.ObjectId);
            var start = chassis.Position;
            r.Step(0.5);   // the car drops onto its wheels and settles
            Assert.True((chassis.Position - start).Length > 1e-5, "the car has not moved");
            foreach (var c in world.Cables)
            {
                Assert.True((bool)r.CableState(c)["electrical_only"]!);
                Assert.True(r.Circuit!.CableDevices.ContainsKey(c.Id), c.Name + " is no wire of the circuit");
                var pts = r.Physics.CablePoints(c.Id)!;
                var (count, inA, inB) = before[c.Id];
                Assert.Equal(count, pts.Count);
                var a = Body(c.A.ObjectId);
                var b = Body(c.B.ObjectId);
                Assert.True((a.Orientation.InverseRotate(pts[0] - a.Position) - inA).Length < 1e-9, c.Name + ": end A left its plug");
                Assert.True((b.Orientation.InverseRotate(pts[pts.Count - 1] - b.Position) - inB).Length < 1e-9, c.Name + ": end B left its plug");
            }
        }

        /// <summary>
        /// [api-fis] Asked to (cable_ropes), a headless run without the app's baked geometry plugs every cable in where its
        /// parts' pins are (a board's headers from its PCB, a part's where the app's model generators put them: the app's own
        /// places, both) and runs it as a rope.
        /// </summary>
        [Fact]
        public void AskedToHeadlessCablesPlugInWhereTheirPartsPinsAreAndRunAsRopes()
        {
            var world = WorldExamples.CarDetailed(PartLibrary.Default);
            Assert.NotEmpty(world.Cables);
            var geometry = new ApproximateGeometry(world, PartLibrary.Default);
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false, CableRopes = true }, geometry);
            Assert.True(geometry.Pins);
            var s = r.Status();
            Assert.Equal("on", (string)s["cable_physics"]!);
            Assert.Null(s["cables_without_physics"]);
            Assert.Equal("approximate", (string)s["geometry"]!);
            Assert.DoesNotContain(r.DrainEvents(), e => e.Source == "cables");
            foreach (var c in world.Cables)
                foreach (var end in new[] { c.A, c.B })
                {
                    var o = world.Find(end.ObjectId)!;
                    var at = geometry.PinPlace(o, end.Pin);
                    var body = geometry.GeometryOf(o);
                    if (o.Kind == WorldObjectKind.Board)
                    {
                        // over the board, on a header 6 mm above its part's body
                        Assert.InRange(at.X, body.Min.X, body.Max.X);
                        Assert.InRange(at.Y, body.Min.Y, body.Max.Y);
                        Assert.InRange(at.Z, 0.0086, 0.033);
                    }
                    else
                    {
                        // where the app's model generators put the pin, on the body the core has
                        var app = ModelBody.Of(o);
                        Assert.NotNull(app);
                        Assert.True(app!.Pins.ContainsKey(end.Pin), o.PartId + " has no pin " + end.Pin + " in the app's table");
                        Assert.True((ModelBody.PlaceOn(o, end.Pin, body)!.Value - at).Length < 1e-12);
                        // the battery's body is the app's own: its pin is the generator's, to the micrometre
                        if (Math.Abs(body.Max.Z - app.Max.Z) < 1e-6 && Math.Abs(body.Min.X - app.Min.X) < 1e-6 && Math.Abs(body.Max.Y - app.Max.Y) < 1e-6)
                            Assert.True((app.Pins[end.Pin] - at).Length < 1e-9, "the generator's own place");
                    }
                }

            // two pins of one part lie apart, as its pads do
            var twoPinned = world.Cables.SelectMany(c => new[] { c.A, c.B }).GroupBy(e => e.ObjectId).FirstOrDefault(g => g.Select(e => e.Pin).Distinct().Count() > 1);
            if (twoPinned != null)
            {
                var o = world.Find(twoPinned.Key)!;
                var pins = twoPinned.Select(e => e.Pin).Distinct().Take(2).Select(p => geometry.PinPlace(o, p)).ToList();
                Assert.True((pins[0] - pins[1]).Length > 1e-4, "two pins, two places");
            }

            r.Step(0.5);
            Assert.All(world.Cables, c => Assert.NotNull(r.Physics!.CablePoints(c.Id)));
        }

        [Fact]
        public void ABakedGeometryWithPlugsMakesRopesAndSaysWhenTheWorldHasChanged()
        {
            var world = WorldExamples.CarDetailed(PartLibrary.Default);
            var approx = new ApproximateGeometry(world, PartLibrary.Default);
            var root = JsonNode.Parse(BakedGeometry.Export(world, approx))!.AsObject();
            Assert.Equal(BakedGeometry.KeyOf(world), (string)root["world"]!);
            // Plug positions as the app's models would give them (here: a centimetre above each object's origin).
            var pins = new JsonObject();
            foreach (var c in world.Cables) pins[c.Id] = new JsonObject { ["a"] = new JsonArray(0, 0, 0.01), ["b"] = new JsonArray(0, 0, 0.01) };
            root["pins"] = pins;
            string json = root.ToJsonString();

            using (var r = new WorldRunner(world, new RunnerOptions { Firmware = false }, BakedGeometry.Parse(json, approx)))
            {
                var s = r.Status();
                Assert.Equal("on", (string)s["cable_physics"]!);
                Assert.Null(s["cables_without_physics"]);
                Assert.Equal("baked", (string)s["geometry"]!);
                Assert.DoesNotContain(r.DrainEvents(), e => e.Source == "cables" || e.Source == "geometry");
            }

            // The world changed after the file was made (a part made bigger): the file is still used, and says it is old.
            world.Objects.First(o => !o.IsStatic).SizeX += 0.01;
            using (var r = new WorldRunner(world, new RunnerOptions { Firmware = false }, BakedGeometry.Parse(json, new ApproximateGeometry(world, PartLibrary.Default))))
            {
                Assert.Equal("stale", (string)r.Status()["geometry"]!);
                Assert.Contains(r.DrainEvents(), e => e.Source == "geometry" && e.Kind == RunnerEventKind.Warning);
            }
        }
    

        /// <summary>
        /// [baslangic-denetimi] A cable shorter than the way between its plugs starts taut and pulls: the app said so, a
        /// headless run did not. One left to find its own length says nothing.
        /// </summary>
        [Theory]
        [InlineData(0.05, true)]
        [InlineData(0, false)]
        public void ACableShorterThanItsWayIsToldAtTheStart(double length, bool told)
        {
            var w = new WorldDocument();
            var a = w.AddComponent(PartLibrary.Default, "psu-12v", new WorldPose());
            var b = w.AddComponent(PartLibrary.Default, "heater-12v-40w", new WorldPose { X = 0.3 });
            var cable = w.Connect(new CableEnd { ObjectId = a.Id, Pin = "+" }, new CableEnd { ObjectId = b.Id, Pin = "A" });
            cable.Length = length;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true });
            Assert.Equal("on", (string)r.Status()["cable_physics"]!);
            var events = r.DrainEvents().Where(e => e.Code == EventCodes.CableMisfit).ToList();
            if (!told)
            {
                Assert.Empty(events);
                return;
            }

            var one = Assert.Single(events);
            Assert.Contains("50 mm long", one.English);
            Assert.Contains("Kablo kısa", one.Message);
            Assert.InRange(one.Value, 0.1, 0.4);   // the way between two parts 0.3 m apart, less the cable
        }

        /// <summary>[d19-9] A value no part can have is replaced by the physics and said by the runner: in its status and as a warning.</summary>
        [Fact]
        public void ReplacedInputsAreInTheStatusAndTheEvents()
        {
            var w = new WorldDocument();
            var bad = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.1 }, "PLA");
            bad.Name = "Kutu";
            bad.SizeX = double.NaN;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var issues = r.Status()["input_issues"] as JsonArray;
            Assert.NotNull(issues);
            Assert.Contains("Kutu: its size is not valid", (string)issues![0]!);
            var told = Assert.Single(r.DrainEvents(), e => e.Source == "inputs" && e.Kind == RunnerEventKind.Warning);
            Assert.Equal((string)issues[0]!, told.English);
            Assert.Contains("boyutu geçersiz", told.Message);

            var fine = new WorldDocument();
            fine.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.1 }, "PLA");
            using var ok = new WorldRunner(fine, new RunnerOptions { Firmware = false });
            Assert.Null(ok.Status()["input_issues"]);
        }
    }
}
