using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [b40-davranis-izlesin] [b41-montaj-eksiksiz] What stands in a list of the world's for a part goes where the part goes: a
    /// copy of a hovering plate fell, a ball with its own air fell as another, a box added after the plate was deleted hung in the
    /// air, and an assembly put into a world left its material, loads, sensors and behaviours behind.
    /// </summary>
    public class WorldBelongingsTests
    {
        private const string Builtin = "builtin:RobotTwin.CoreSim.Sdk.Builtins.";
        private readonly ITestOutputHelper _out;

        public WorldBelongingsTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o)
        {
            // its mass from its material, as the app and the API weigh it
            double mass = o.MassKg ?? o.SizeX * o.SizeY * o.SizeZ * StructuralMaterial.For(o.Material).Density;
            if (o.Shape == "sphere") return new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeX / 2, -o.SizeX / 2), Max = new Vec3(o.SizeX / 2, o.SizeX / 2, o.SizeX / 2), Shape = "sphere", MassKg = mass };
            return new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, -o.SizeZ / 2), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ / 2), MassKg = mass };
        }

        private static WorldPhysics Run(WorldDocument w, double seconds)
        {
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < (int)Math.Round(seconds / 1e-3); i++) p.Advance(1e-3, null);
            return p;
        }

        private static Vec3 At(WorldPhysics p, WorldObject o) => p.PoseOf(o.Id)!.Value.Position;

        private static BehaviorAttachment Attach(WorldDocument w, WorldObject? o, string type, params (string Key, string Value)[] settings)
        {
            var b = new BehaviorAttachment { Id = w.Sdk.NextId("B"), ObjectId = o?.Id, Type = Builtin + type };
            foreach (var (key, value) in settings) b.Parameters[key] = value;
            w.Sdk.Behaviors.Add(b);
            return b;
        }

        /// <summary>A 50 g plate held in the air by a push of its own weight.</summary>
        private static (WorldDocument W, WorldObject Plate) Hovering()
        {
            var w = new WorldDocument();
            w.Sdk.Aero.Drag = false;
            var plate = w.AddBody("box", 0.1, 0.1, 0.01, new WorldPose { Z = 0.3 });
            plate.Name = "Plaka";
            plate.MassKg = 0.05;
            Attach(w, plate, "ConstantForce", ("Force", "0,0," + (0.05 * w.Environment.Gravity).ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
            return (w, plate);
        }

        // ------------------------------------------------------------------ copies

        [Fact]
        public void ACopyHoversAsItsOriginalDoes()
        {
            var (w, plate) = Hovering();
            var copy = WorldFragment.FromJson(WorldFragment.Take(w, new[] { plate.Id }).ToJson())!.PasteInto(w, new Vec3(0.5, 0, 0)).Single();
            Assert.Equal(2, w.Sdk.Behaviors.Count);
            Assert.Equal(2, w.Sdk.Behaviors.Select(b => b.Id).Distinct().Count());
            var p = Run(w, 0.5);
            _out.WriteLine($"the plate at {At(p, plate).Z * 1000:F1} mm, its copy at {At(p, copy).Z * 1000:F1} mm");
            Assert.InRange(At(p, plate).Z, 0.299, 0.301);
            Assert.Equal(At(p, plate).Z, At(p, copy).Z, 9);
        }

        [Fact]
        public void ACopyFallsThroughTheAirAsItsOriginalDoes()
        {
            var w = new WorldDocument();
            var ball = w.AddBody("sphere", 0.1, 0.1, 0.1, new WorldPose { Z = 2 });
            ball.MassKg = 0.005;
            w.Sdk.AeroFor(ball.Id).Cd = 6;
            var copy = WorldFragment.Take(w, new[] { ball.Id }).PasteInto(w, new Vec3(1, 0, 0)).Single();
            Assert.Equal(6, w.Sdk.AeroOf(copy.Id)!.Cd);
            var p = Run(w, 0.5);
            _out.WriteLine($"the ball at {At(p, ball).Z:F3} m, its copy at {At(p, copy).Z:F3} m");
            Assert.Equal(At(p, ball).Z, At(p, copy).Z, 6);
            Assert.InRange(At(p, ball).Z, 1.2, 1.9);   // (0.77 m with nothing in the way)
        }

        [Fact]
        public void WhatIsCutAndPastedKeepsItAll()
        {
            var (w, plate) = Hovering();
            w.Sdk.AeroFor(plate.Id).Cd = 3;
            w.Sdk.Fields.Add(new ForceFieldSpec { Id = "F1", Name = "Rüzgâr odası", Kind = "uniform", Strength = 0, Targets = { plate.Id } });
            (w.Loads ??= new List<TimedLoad>()).Add(new TimedLoad { Id = "L1", Target = plate.Id, Kind = TimedLoadKind.Force, X = 0.1, Duration = 1 });
            (w.Sensors ??= new List<JsonObject>()).Add(new JsonObject { ["name"] = "ivme", ["type"] = "imu", ["object"] = plate.Id });
            string cut = WorldFragment.Take(w, new[] { plate.Id }).ToJson();
            WorldFragment.RemoveFrom(w, new[] { plate.Id });
            Assert.Empty(w.Sdk.Behaviors);
            Assert.Empty(w.Sdk.ObjectAero);
            Assert.Null(w.Loads);
            Assert.Null(w.Sensors);
            Assert.False(w.Sdk.Fields.Single().Enabled);   // it acted on the plate alone, not on every part there is

            var back = WorldFragment.FromJson(cut)!.PasteInto(w, Vec3.Zero).Single();
            Assert.Equal(back.Id, w.Sdk.Behaviors.Single().ObjectId);
            Assert.Equal(3, w.Sdk.AeroOf(back.Id)!.Cd);
            Assert.Equal(back.Id, w.Loads!.Single().Target);
            Assert.Equal(back.Id, (string?)w.Sensors!.Single()["object"]);
            Assert.True(w.Sdk.Fields.Single().Enabled);
            Assert.Equal(new[] { back.Id }, w.Sdk.Fields.Single().Targets);
        }

        [Fact]
        public void ANewPartGetsNothingOfADeletedOnes()
        {
            var (w, plate) = Hovering();
            var other = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 1, Z = 0.01 });
            var spring = Attach(w, other, "SpringDamper", ("Other", plate.Id));
            other.Parameters["aim"] = plate.Id;
            w.Sdk.AeroFor(plate.Id).Cd = 9;
            (w.CameraViews ??= new List<WorldCameraView>()).Add(new WorldCameraView { Name = "Yakın", Follow = plate.Id });
            string id = plate.Id;
            w.Remove(plate);
            w.Remove(other);   // (so the highest number is free again)
            w.Objects.Add(other);
            w.Sdk.Behaviors.Add(spring);
            w.Objects.Remove(other);

            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.33 });
            Assert.Equal(id, box.Id);   // the id is given again
            Assert.Empty(w.Sdk.BehaviorsOf(box.Id));
            Assert.Null(w.Sdk.AeroOf(box.Id));
            Assert.Null(w.CameraViews.Single().Follow);
            Assert.False(other.Parameters.ContainsKey("aim"));
            Assert.Equal("Plaka", spring.Parameters["Other"]);   // it says what it misses, not the new box
            w.Sdk.Behaviors.Clear();
            Assert.InRange(At(Run(w, 1.5), box).Z, 0.04, 0.06);   // it lies on the floor
        }

        [Fact]
        public void AnOpenedFileLosesWhatADeletedPartLeft()
        {
            var (w, plate) = Hovering();
            w.Sdk.AeroFor("O77").Cd = 9;
            Attach(w, null, "ConstantForce");   // the world's own
            Attach(w, plate, "ConstantForce").ObjectId = "O77";
            w = WorldDocument.FromBytes(w.ToBytes());
            Assert.Equal(new[] { plate.Id, null }, w.Sdk.Behaviors.Select(b => b.ObjectId));
            Assert.Empty(w.Sdk.ObjectAero);
        }

        // ------------------------------------------------------------------ names

        private static (WorldDocument W, WorldObject Magnet, WorldObject Ball) Magnet(bool byName)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Sdk.Aero.Drag = false;
            var magnet = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { Z = 1 }, "ÇELİK");
            magnet.Name = "Mıknatıs";
            magnet.IsStatic = true;
            var ball = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { X = 0.1, Z = 1 }, "ÇELİK");
            ball.Name = "Bilye";
            ball.MassKg = 0.03;
            Attach(w, ball, "MagneticAttraction", ("Target", byName ? magnet.Name : magnet.Id), ("Strength", "2"), ("Exponent", "2"), ("Range", "0.4"));
            return (w, magnet, ball);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ANewNameChangesNothing(bool byName)
        {
            var (w, magnet, ball) = Magnet(byName);
            double before = At(Run(w, 0.15), ball).X;
            w.Rename(magnet, "Büyük mıknatıs");
            double after = At(Run(w, 0.15), ball).X;
            _out.WriteLine($"pulled from 100 mm to {before * 1000:F2} mm, renamed {after * 1000:F2} mm");
            Assert.InRange(before, 0.02, 0.095);
            Assert.Equal(before, after);
        }

        [Fact]
        public void ACopiedMagnetPullsItsOwnBall()
        {
            foreach (bool byName in new[] { true, false })
            {
                var (w, magnet, ball) = Magnet(byName);
                var made = WorldFragment.Take(w, new[] { magnet.Id, ball.Id }).PasteInto(w, new Vec3(0, 3, 0));
                var ball2 = made.Single(o => o.Shape == "sphere");
                var p = Run(w, 0.15);
                Assert.Equal(At(p, ball).X, At(p, ball2).X, 9);
                Assert.Equal(3, At(p, ball2).Y, 9);
            }
        }

        [Fact]
        public void ACylinderKeepsItsPowerUnitUnderANewName()
        {
            var w = WorldExamples.HydraulicPress(PartLibrary.Default);
            w.Rename(w.Objects.Single(o => o.Name == "HPU1"), "Hidrolik ünite");
            Assert.Equal("Hidrolik ünite", w.Objects.Single(o => o.Name == "Silindir").Parameters["unit"]);
            Assert.DoesNotContain(WorldPhysics.Build(w, Geometry, null).DrainMachineMessages(), m => m.Code == EventCodes.HydraulicUnitMissing);
        }

        [Fact]
        public void ASettingThatNamesNoPartIsLeftAlone()
        {
            // a part called "20" and a spring of 20 N/m: the number is no part
            var w = new WorldDocument();
            var a = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 1 });
            a.Name = "20";
            Attach(w, a, "SpringDamper", ("K", "20"), ("Other", "20"));
            w.Rename(a, "Kütle");
            Assert.Equal("20", w.Sdk.Behaviors[0].Parameters["K"]);
            Assert.Equal("Kütle", w.Sdk.Behaviors[0].Parameters["Other"]);
        }

        // ------------------------------------------------------------------ assemblies

        private static ProjectMaterial Heavy(string name, double density)
        {
            var m = ProjectMaterial.From("PLA", name);
            m.Density = density;
            return m;
        }

        /// <summary>An assembly with one of everything a part of it can have in the world's lists.</summary>
        private static WorldDocument Assembly()
        {
            var m = new WorldDocument { IsAssembly = true, Title = "Deney" };
            m.Sdk.Aero.Drag = false;
            m.Materials = new List<ProjectMaterial> { Heavy("Ağır karışım", 7000) };
            var block = m.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.8 }, "Ağır karışım");
            block.Name = "Blok";
            var plate = m.AddBody("box", 0.1, 0.1, 0.01, new WorldPose { X = 0.4, Z = 0.5 }, "PLA");
            plate.Name = "Plaka";
            plate.MassKg = 0.05;
            Attach(m, plate, "ConstantForce", ("Force", "0.02,0," + (0.05 * m.Environment.Gravity).ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
            Attach(m, block, "SpringDamper", ("K", "200"), ("AnchorAtStart", "false"), ("Anchor", "0,0,0.9"));
            var turning = Attach(m, null, "SpringDamper", ("Other", plate.Id));   // on no part, but it names one
            turning.Enabled = false;
            var ball = m.AddBody("sphere", 0.1, 0.1, 0.1, new WorldPose { Y = 0.5, Z = 1.2 }, "PLA");
            ball.Name = "Top";
            ball.MassKg = 0.02;
            m.Sdk.AeroFor(ball.Id).Cd = 6;
            m.Sdk.AeroFor(ball.Id).Drag = true;
            m.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = ball.Id, Kind = TimedLoadKind.Force, X = 0.05, Duration = 1 }, new TimedLoad { Id = "L2", Target = plate.Id, Kind = TimedLoadKind.Force, XOf = "0.01*t", Y = 0.005, Duration = 1 } };
            m.Sensors = new List<JsonObject> { new JsonObject { ["name"] = "ivme", ["type"] = "imu", ["object"] = block.Id } };
            m.FrictionPairs = new List<FrictionPair> { new FrictionPair { A = "Ağır karışım", B = "ÇELİK", StaticFriction = 0.9, KineticFriction = 0.8 } };
            m.Sdk.Fields.Add(new ForceFieldSpec { Id = "F1", Name = "İtici", Kind = "uniform", DirX = 0, DirY = 1, Strength = 0.03, Targets = { ball.Id } });
            return m;
        }

        [Theory]
        [InlineData(0)]
        [InlineData(90)]
        [InlineData(37)]
        public void AnAssemblyRunsInAWorldAsItDoesAlone(double yaw)
        {
            var alone = Assembly();
            var w = new WorldDocument();
            w.Sdk.Aero.Drag = false;
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -3, Z = 0.025 });   // (its ids are taken)
            w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -3.2, Z = 0.025 });
            var robot = WorldRobots.Place(w, alone, "deney.rwworld", new WorldPose { X = 2, Y = 1, Yaw = yaw });
            w = WorldDocument.FromBytes(w.ToBytes());   // saved and opened again

            Assert.Equal(7000, w.Materials!.Single().Density);
            Assert.Equal("Ağır karışım", w.FrictionPairs!.Single().A);
            Assert.Equal(3, w.Sdk.Behaviors.Count);
            Assert.Equal(2, w.Loads!.Count);
            Assert.Single(w.Sensors!);
            Assert.Single(w.Sdk.Fields);
            Assert.Single(w.Sdk.ObjectAero);

            var a = Run(alone, 0.3);
            var b = Run(w, 0.3);
            var q = robot.Placement.Orientation;
            foreach (var o in alone.Objects)
            {
                var there = w.Objects.Single(x => x.RobotPart == o.Id);
                Vec3 from = q.Rotate(At(a, o)) + robot.Placement.Position, to = At(b, there);
                _out.WriteLine($"{o.Name}: {o.Pose.Position} → {At(a, o)}, in the world {(to - from).Length * 1e6:F3} µm away");
                Assert.Equal(a.Scene.FindBody(o.Id)!.Mass, b.Scene.FindBody(there.Id)!.Mass, 9);
                Assert.True((to - from).Length < 1e-6, o.Name + " is " + (to - from).Length * 1000 + " mm from where it is alone");
                Assert.True((At(a, o) - o.Pose.Position).Length > 1e-3, o.Name + " did not move");
            }
        }

        [Fact]
        public void AnAssemblyBroughtUpToDateHasEachOfThemOnce()
        {
            var montaj = Assembly();
            var w = new WorldDocument();
            var robot = WorldRobots.Place(w, montaj, "deney.rwworld", new WorldPose { X = 2 });
            var ball = w.Objects.Single(o => o.Name == "Top");
            var post = w.AddBody("box", 0.05, 0.05, 0.5, new WorldPose { X = 5, Z = 0.25 });

            // made in the world on its parts: these stay
            w.Loads!.Add(new TimedLoad { Id = w.NextId("L"), Target = ball.Id, Kind = TimedLoadKind.Force, Z = 1, Start = 2, Duration = 1 });
            Attach(w, post, "MagneticAttraction", ("Target", ball.Id), ("Strength", "0"));
            Attach(w, ball, "CustomDrag").Name = "Dünyada eklendi";
            w.Sensors!.Add(new JsonObject { ["name"] = "kendi", ["type"] = "imu", ["object"] = ball.Id });
            montaj.Objects.Reverse();   // the parts in another order take other ids
            montaj.Sdk.Behaviors[0].Parameters["Force"] = "0,0,1";
            for (int i = 0; i < 3; i++) WorldRobots.Refresh(w, robot, montaj);

            ball = w.Objects.Single(o => o.Name == "Top");
            var plate = w.Objects.Single(o => o.Name == "Plaka");
            Assert.Equal(new[] { "ConstantForce", "SpringDamper", "SpringDamper", "MagneticAttraction", "CustomDrag" }.OrderBy(x => x), w.Sdk.Behaviors.Select(b => b.Type.Substring(Builtin.Length)).OrderBy(x => x));
            Assert.Equal("0,0,1", w.Sdk.BehaviorsOf(plate.Id).Single().Parameters["Force"]);
            Assert.Equal("Dünyada eklendi", w.Sdk.BehaviorsOf(ball.Id).Single().Name);
            Assert.Equal(ball.Id, w.Sdk.BehaviorsOf(post.Id).Single().Parameters["Target"]);
            Assert.Equal(plate.Id, w.Sdk.Behaviors.Single(b => b.ObjectId == null).Parameters["Other"]);
            Assert.Equal(3, w.Loads!.Count);
            Assert.Equal(2, w.Loads.Count(l => l.Target == ball.Id));
            Assert.Equal(new[] { "ivme", "kendi" }, w.Sensors!.Select(s => (string)s["name"]!).OrderBy(x => x));
            Assert.Equal(ball.Id, (string?)w.Sensors!.Single(s => (string)s["name"]! == "kendi")["object"]);
            Assert.Single(w.Materials!);
            Assert.Single(w.FrictionPairs!);
            Assert.Single(w.Sdk.ObjectAero);
            Assert.Equal(new[] { ball.Id }, w.Sdk.Fields.Single().Targets);

            Assert.Equal(3, WorldRobots.Remove(w, robot.Id));
            Assert.Equal(post.Id, w.Sdk.Behaviors.Single().ObjectId);
            Assert.Null(w.Loads);
            Assert.Null(w.Sensors);
            Assert.Empty(w.Sdk.ObjectAero);
            Assert.Empty(w.Sdk.Fields);
        }

        [Fact]
        public void AMaterialOfTheSameNameWithOtherValuesGetsItsOwn()
        {
            var w = new WorldDocument { Materials = new List<ProjectMaterial> { Heavy("Ağır karışım", 2000) } };
            WorldRobots.Place(w, Assembly(), "deney.rwworld", new WorldPose());
            WorldRobots.Place(w, Assembly(), "deney.rwworld", new WorldPose { X = 3 });
            Assert.Equal(new[] { ("Ağır karışım", 2000.0), ("Ağır karışım 2", 7000.0) }, w.Materials!.Select(m => (m.Name, m.Density)));
            Assert.All(w.Objects.Where(o => o.Name.StartsWith("Blok", StringComparison.Ordinal)), o => Assert.Equal("Ağır karışım 2", o.Material));
            Assert.Equal("Ağır karışım 2", w.FrictionPairs!.Single().A);
        }

        [Fact]
        public void AMaterialNothingKnowsIsSaid()
        {
            var w = new WorldDocument();
            w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.05 }, "Kayıp alaşım").Name = "Blok";
            w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 1, Z = 0.05 }, "ÇELİK");
            var said = Assert.Single(WorldPhysics.Build(w, Geometry, null).InputIssuesTold);
            Assert.Contains("Kayıp alaşım", said.English);
            Assert.Contains("Blok", said.English);
            w.Materials = new List<ProjectMaterial> { Heavy("Kayıp alaşım", 5000) };
            Assert.Empty(WorldPhysics.Build(w, Geometry, null).InputIssues);
        }

        /// <summary>
        /// Every list of a world is either carried by a copy and an assembly, or known to be the world's own: a list added later
        /// has to be put in one of the two.
        /// </summary>
        [Fact]
        public void EveryListOfAWorldIsDecidedAbout()
        {
            var carried = new HashSet<string>
            {
                "Objects", "Cables", "Joints", "Couplings", "Mates", "ToleranceChains", "Ropes", "Loads", "Sensors", "FrictionPairs", "Materials", "Designs", "Parts",
                "Sdk.Behaviors", "Sdk.ObjectAero", "Sdk.Fields", "Sdk.Scripts", "Sdk.EnabledPlugins"
            };
            var ofTheWorld = new HashSet<string> { "Explode", "LayerNames", "LayerIgnores", "CameraViews", "Hmi", "HmiAlarms", "Robots", "AssemblySources" };
            IEnumerable<string> Lists(Type t, string prefix) => t.GetProperties()
                .Where(p => p.CanRead && p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>)).Select(p => prefix + p.Name);
            var all = Lists(typeof(WorldDocument), string.Empty).Concat(Lists(typeof(WorldSdkSettings), "Sdk.")).ToList();
            _out.WriteLine(string.Join(", ", all));
            Assert.Empty(all.Where(x => !carried.Contains(x) && !ofTheWorld.Contains(x)));
            Assert.Empty(carried.Concat(ofTheWorld).Where(x => !all.Contains(x)));
        }
    }
}
