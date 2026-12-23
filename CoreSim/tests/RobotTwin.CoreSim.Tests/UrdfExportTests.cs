using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[urdf-yaz] A robot written as a description and read again is the robot it was: its parts where they stood, weighing what they did, its joints about the same lines.</summary>
    public class UrdfExportTests
    {
        private readonly ITestOutputHelper _out;

        public UrdfExportTests(ITestOutputHelper output) => _out = output;

        private static Func<WorldObject, WorldBodyGeometry> Shapes(WorldDocument w) => new ApproximateGeometry(w, PartLibrary.Default).GeometryOf;

        private static (WorldDocument World, UrdfExportResult Written, UrdfImportResult Read) Again(WorldDocument world, UrdfExportOptions? options = null)
        {
            var written = UrdfExport.Export(world, Shapes(world), options);
            string dir = Directory.CreateTempSubdirectory("rw-urdf").FullName;
            try
            {
                Directory.CreateDirectory(Path.Combine(dir, "meshes"));
                foreach (var (name, bytes) in written.Meshes) File.WriteAllBytes(Path.Combine(dir, name), bytes);
                string file = Path.Combine(dir, "r.urdf");
                File.WriteAllText(file, written.Xml);
                var back = new WorldDocument();
                // a robot on the ground is written from the world's origin; a free one from its base link
                var at = new WorldPose();
                if (!written.Xml.Contains("<link name=\"world\"", StringComparison.Ordinal))
                {
                    var root = written.RootPart;
                    at = new WorldPose { Roll = root.Pose.Roll, Pitch = root.Pose.Pitch, Yaw = root.Pose.Yaw };
                    var p = root.ModelOrigin is { Length: 3 } m ? root.Pose.ToWorld(new Vec3(m[0], m[1], m[2])) : root.Pose.Position;
                    (at.X, at.Y, at.Z) = (p.X, p.Y, p.Z);
                }

                return (back, written, UrdfImport.Import(file, back, new UrdfImportOptions { Placement = at, FixedBase = written.Xml.Contains("<link name=\"world\"", StringComparison.Ordinal) }));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>What a part is in the physics: its mass, its centre and its tensor in the world, and the box round its shape.</summary>
        private static (double Mass, Vec3 Centre, Mat3 Tensor, Vec3 Min, Vec3 Max) Solid(WorldPhysics p, WorldDocument w, WorldObject o)
        {
            var bodies = p.BodiesOf(o.Id);
            double m = bodies.Sum(b => b.Mass);
            var c = bodies.Aggregate(Vec3.Zero, (s, b) => s + b.Position * (b.Mass / m));
            var t = Mat3.Zero;
            foreach (var b in bodies)
                t += Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) + (Mat3.Identity * (b.Position - c).LengthSquared - Mat3.Outer(b.Position - c, b.Position - c)) * b.Mass;
            var g = Shapes(w)(o);
            if (g.Shape == "sphere")
            {
                Vec3 middle = o.Pose.ToWorld((g.Min + g.Max) * 0.5), reach = new Vec3(1, 1, 1) * ((g.Max.X - g.Min.X) / 2);
                return (m, c, t, middle - reach, middle + reach);
            }

            Vec3 min = new Vec3(1e9, 1e9, 1e9), max = -min;
            var points = g.Mesh?.Vertices ?? (IEnumerable<Vec3>)new[] { 0, 1, 2, 3, 4, 5, 6, 7 }.Select(i => new Vec3((i & 1) == 0 ? g.Min.X : g.Max.X, (i & 2) == 0 ? g.Min.Y : g.Max.Y, (i & 4) == 0 ? g.Min.Z : g.Max.Z));
            foreach (var v in points.Select(v => o.Pose.ToWorld(v)))
                (min, max) = (new Vec3(Math.Min(min.X, v.X), Math.Min(min.Y, v.Y), Math.Min(min.Z, v.Z)), new Vec3(Math.Max(max.X, v.X), Math.Max(max.Y, v.Y), Math.Max(max.Z, v.Z)));
            return (m, c, t, min, max);
        }

        private static double Size(Mat3 m) => Math.Sqrt((m.Transpose() * m) is var s ? s.M00 + s.M11 + s.M22 : 0);

        [Fact]
        public void RandomRobotsComeBackAsTheyWere()
        {
            int wrong = 0;
            var said = new List<string>();
            for (int seed = 0; seed < 150; seed++)
            {
                var random = new Random(seed);
                double U(double a, double b) => a + (b - a) * random.NextDouble();
                var world = new WorldDocument { Title = "r" + seed };
                bool standing = random.Next(2) == 0;
                UrdfImport.AddToWorld(UrdfRobot.Parse(XDocument.Parse(UrdfMassTests.Robot(seed).Xml)), ".", world, new UrdfImportOptions
                {
                    FixedBase = standing, SelfCollide = random.Next(2) == 0,
                    Placement = new WorldPose { X = U(-1, 1), Y = U(-1, 1), Z = U(1, 3), Roll = U(-170, 170), Pitch = U(-80, 80), Yaw = U(-170, 170) }
                });
                foreach (var j in world.Joints.Where(j => j.Kind != WorldJointKind.Fixed))
                {
                    if (random.Next(3) == 0) j.Kind = WorldJointKind.Slider;
                    double k = j.Kind == WorldJointKind.Slider ? 0.01 : 1;
                    if (random.Next(4) == 0) j.Lower = j.Upper = null;
                    else (j.Lower, j.Upper) = (random.Next(3) == 0 ? 0 : -U(1, 90) * k, U(1, 90) * k);
                    (j.Friction, j.SpringDamping) = (random.Next(2) * U(0.01, 1), random.Next(2) * U(0.01, 1));
                    (j.DriveForce, j.DriveSpeed) = (U(1, 20), U(10, 200) * k);
                    if (random.Next(3) == 0) (j.Drive, j.DriveForce, j.DriveSpeed) = (null, 0, 0);
                    else if (random.Next(2) == 0) j.Drive = WorldJoint.DriveSpeedMode;
                    if (random.Next(4) == 0 && j.ObjectB != null) (j.ObjectA, j.ObjectB) = (j.ObjectB, j.ObjectA);   // held the other way round
                }

                var (back, written, _) = Again(world);
                var wrongs = new List<string>();
                void Same(string what, double a, double b, double within) { if (!(Math.Abs(a - b) <= within)) wrongs.Add($"{what}: {a:G6} -> {b:G6}"); }
                if (back.Objects.Count != world.Objects.Count || back.Joints.Count(j => j.Kind != WorldJointKind.Fixed) != world.Joints.Count(j => j.Kind != WorldJointKind.Fixed)) wrongs.Add("parts or joints missing");
                else
                {
                    var (p1, p2) = (WorldPhysics.Build(world, Shapes(world), null), WorldPhysics.Build(back, Shapes(back), null));
                    foreach (var a in world.Objects)
                    {
                        var b = back.Objects.Single(o => o.Link == a.Link);
                        var (x, y) = (Solid(p1, world, a), Solid(p2, back, b));
                        Same(a.Link + " mass", x.Mass, y.Mass, 1e-9 * x.Mass);
                        Same(a.Link + " centre", 0, (x.Centre - y.Centre).Length, 1e-8);
                        Same(a.Link + " inertia", 0, Size(x.Tensor - y.Tensor) / Size(x.Tensor), 1e-7);
                        Same(a.Link + " shape", 0, Math.Max((x.Min - y.Min).Length, (x.Max - y.Max).Length), Shapes(world)(a).Shape == "sphere" ? 1e-4 : 1e-6);   // STL keeps single precision; a ball comes back in facets
                        if (a.IsStatic != b.IsStatic) wrongs.Add(a.Link + " fixed to the ground: " + a.IsStatic + " -> " + b.IsStatic);
                    }

                    foreach (var a in world.Joints.Where(j => j.Kind != WorldJointKind.Fixed))
                    {
                        var b = back.Joints.Single(j => j.RosName == a.RosName);
                        string n = a.RosName;
                        Vec3 at = a.Anchor!.Value, bt = b.Anchor!.Value, axis = new Vec3(a.AxisX, a.AxisY, a.AxisZ), other = new Vec3(b.AxisX, b.AxisY, b.AxisZ);
                        bool turned = back.Find(b.ObjectA)!.Link != world.Find(a.ObjectA)!.Link;
                        Same(n + " axis", 0, (axis - (turned ? -other : other)).Length, 1e-9);
                        if (a.Kind == WorldJointKind.Hinge) Same(n + " line", 0, (at - bt).Cross(axis).Length, 1e-9);
                        if (a.Kind != b.Kind) wrongs.Add(n + " kind");
                        double open = a.Kind == WorldJointKind.Slider ? 1000 : double.NaN;   // a slider without an end has a far one
                        Same(n + " lower", a.Lower ?? 7777, b.Lower == -open ? 7777 : b.Lower ?? 7777, 1e-8);
                        Same(n + " upper", a.Upper ?? 7777, b.Upper == open ? 7777 : b.Upper ?? 7777, 1e-8);
                        Same(n + " friction", a.Friction, b.Friction, 1e-9);
                        Same(n + " damping", a.SpringDamping, b.SpringDamping, 1e-9);
                        if (a.Drive != b.Drive) wrongs.Add($"{n} drive {a.Drive} -> {b.Drive}");
                        if (a.Drive != null) Same(n + " effort", a.DriveForce, b.DriveForce, 1e-9);
                        if (a.Drive != null) Same(n + " speed", a.DriveSpeed, b.DriveSpeed, 1e-8);
                    }

                    if (WorldPhysics.AssemblyQuiet(world.Objects[0]) != WorldPhysics.AssemblyQuiet(back.Objects[0]) && world.Objects.Count > 1) wrongs.Add("collision with itself");
                }

                if (wrongs.Count == 0) continue;
                wrong++;
                if (said.Count < 12) said.Add($"{seed}: {string.Join("; ", wrongs.Take(4))}");
            }

            foreach (var line in said) _out.WriteLine(line);
            _out.WriteLine($"{wrong} of 150 robots changed");
            Assert.Equal(0, wrong);
        }

        /// <summary>A door held by its frame: written from the frame outwards it opens the same way as far.</summary>
        [Fact]
        public void AJointHeldTheOtherWayRoundOpensTheSameWay()
        {
            double Opened(WorldDocument w)
            {
                var leaf = w.Objects.Single(o => o.Name == "door");
                leaf.Parameters[WorldPhysics.ConstantTorqueKey] = "0,0,0.02";
                var p = WorldPhysics.Build(w, Shapes(w), null);
                var door = p.BodiesOf(leaf.Id)[0];
                for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);

                return Math.Atan2(door.Orientation.Rotate(Vec3.UnitX).Y, door.Orientation.Rotate(Vec3.UnitX).X) * 180 / Math.PI;
            }

            var world = new WorldDocument();
            WorldObject Part(string name, double x, double sx, bool standing)
            {
                var o = new WorldObject { Id = world.NextId("O"), Name = name, Kind = WorldObjectKind.Body, Shape = "box", SizeX = sx, SizeY = 0.02, SizeZ = 0.2, MassKg = 0.3, IsStatic = standing, Pose = new WorldPose { X = x, Z = 0.5 } };
                world.Objects.Add(o);
                return o;
            }

            var frame = Part("frame", 0, 0.02, true);
            var leaf = Part("door", 0.12, 0.2, false);
            world.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = frame.Id, ObjectB = leaf.Id, AnchorX = 0.015, AnchorZ = 0.6, AxisZ = -1, Lower = 0, Upper = 60, SpringDamping = 0.01 });
            var (back, written, _) = Again(world);
            double first = Opened(world), second = Opened(back);
            _out.WriteLine($"{first:F2} and {second:F2} degrees; {written.Links} links");
            Assert.InRange(first, 59, 61);
            Assert.InRange(second - first, -0.05, 0.05);
        }

        /// <summary>[api] The same through world.export_urdf and add_urdf: with a path the file and its meshes, without one the text alone.</summary>
        [Fact]
        public void TheApiWritesARobotAndReadsItBack()
        {
            string dir = Directory.CreateTempSubdirectory("rw-urdf").FullName;
            try
            {
                using var s = new ApiSession();
                JsonNode Send(string method, string args) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!;
                JsonNode Ok(string method, string args = "{}") => Send(method, args) is var r && r["error"] == null ? r["result"]! : throw new Xunit.Sdk.XunitException(method + ": " + r["error"]!.ToJsonString());
                Ok("world.load", "{\"example\":\"empty\"}");
                var none = Send("world.export_urdf", "{}")["error"]!;
                Assert.Contains("no parts joined", (string)none["message"]!, StringComparison.Ordinal);
                Ok("world.edit", """
                    {"ops":[{"op":"add_body","shape":"box","name":"Ayak","size":[0.1,0.1,0.02],"position":[0.2,0,0.01],"fixed":true},
                    {"op":"add_body","shape":"cylinder","name":"Kol","size":[0.02,0.02,0.2],"position":[0.2,0,0.12],"mass_g":250},
                    {"op":"join","a":"Kol","b":"Ayak","kind":"hinge","anchor":[0.2,0,0.02],"axis":[0,1,0]}]}
                    """);
                var text = Ok("world.export_urdf");
                Assert.Contains("<link name=\"Kol\"", (string)text["urdf"]!, StringComparison.Ordinal);
                Assert.Empty((JsonArray)text["files"]!);
                string file = Path.Combine(dir, "kol.urdf");
                var made = Ok("world.export_urdf", new JsonObject { ["path"] = file, ["object"] = "Ayak", ["package"] = "kol_tanimi" }.ToJsonString());
                Assert.True((int)made["links"]! == 3 && (int)made["joints"]! == 2, made.ToJsonString());
                foreach (var f in (JsonArray)made["files"]!) Assert.True(File.Exists(Path.Combine(dir, (string)f!)));

                double[] Mass(string name) => Ok("geometry.mass", "{\"object\":\"" + name + "\"}") is var m ? ((JsonArray)m["com"]!).Select(x => (double)x!).Append((double)m["mass_kg"]!).Append((double)m["inertia_kg_m2"]![0]![0]!).ToArray() : null!;
                var before = Mass("Kol");
                Ok("world.load", "{\"example\":\"empty\"}");
                Ok("world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_urdf", ["path"] = file }) }.ToJsonString());
                var after = Mass("Kol");
                for (int i = 0; i < before.Length; i++) Assert.Equal(before[i], after[i], 9);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>A motor's shaft is a link of its own, and what it carries hangs on it.</summary>
        [Fact]
        public void AMotorsShaftCarriesItsWheel()
        {
            var library = PartLibrary.Default;
            var world = WorldExamples.Car(library);
            var (back, written, read) = Again(world, new UrdfExportOptions { RootLink = "base_link", Name = "car" });
            var xml = XDocument.Parse(written.Xml).Root!;
            _out.WriteLine($"{written.Links} links, {written.Joints} joints, {written.Meshes.Count} meshes; {string.Join(" | ", written.Notes)}");
            Assert.Equal("base_link", written.Root);
            Assert.Equal(written.Links - 1, written.Joints);
            Assert.Equal(written.Links, xml.Elements("link").Select(l => (string)l.Attribute("name")!).Distinct().Count());
            var turning = xml.Elements("joint").Where(j => ((string)j.Attribute("name")!).EndsWith("_shaft_joint", StringComparison.Ordinal)).ToList();
            Assert.NotEmpty(turning);
            foreach (var j in turning)
            {
                string link = (string)j.Element("child")!.Attribute("link")!;
                Assert.Contains(xml.Elements("joint"), x => (string)x.Element("parent")!.Attribute("link")! == link);   // its wheel
            }

            double Weight(WorldDocument w) => WorldPhysics.Build(w, Shapes(w), null) is var p ? p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass) : 0;
            var robot = world.Clone();
            robot.Objects.RemoveAll(o => !written.LinkOf.ContainsKey(o.Id));
            double onRobot = XDocument.Parse(written.Xml).Descendants("mass").Sum(m => double.Parse((string)m.Attribute("value")!, CultureInfo.InvariantCulture));
            Assert.InRange(Weight(back) / onRobot, 1 - 1e-9, 1 + 1e-9);
            Assert.InRange(Weight(robot) / onRobot, 1 - 1e-9, 1 + 1e-9);   // a shaft's mass is the motor's, not beside it
        }

        /// <summary>Strict readers refuse a link whose largest moment of inertia is more than the other two together; a propeller's is just that.</summary>
        [Fact]
        public void EveryReadyRobotsInertiaIsABodys()
        {
            int robots = 0, links = 0;
            foreach (string id in WorldCatalog.Names)
            {
                var world = WorldCatalog.Build(id, PartLibrary.Default)!;
                UrdfExportResult written;
                try
                {
                    written = UrdfExport.Export(world, Shapes(world));
                }
                catch (InvalidDataException)
                {
                    continue;   // no robot in it
                }

                robots++;
                var xml = XDocument.Parse(written.Xml).Root!;
                Assert.Equal(written.Links - 1, xml.Elements("joint").Count());
                foreach (var link in xml.Elements("link").Where(l => l.Element("inertial") != null))
                {
                    double V(string name) => double.Parse((string)link.Element("inertial")!.Element("inertia")!.Attribute(name)!, CultureInfo.InvariantCulture);
                    var m = Mat3.Symmetric(V("ixx"), V("iyy"), V("izz"), V("ixy"), V("ixz"), V("iyz")).SymmetricEigen().Values;
                    double largest = Math.Max(m.X, Math.Max(m.Y, m.Z));
                    Assert.True(Math.Min(m.X, Math.Min(m.Y, m.Z)) > 0 && m.X + m.Y + m.Z - 2 * largest > 0, $"{id}: {(string)link.Attribute("name")!} {m}");
                    links++;
                }
            }

            _out.WriteLine($"{robots} robots, {links} links");
            Assert.True(robots > 25);
        }
    }
}
