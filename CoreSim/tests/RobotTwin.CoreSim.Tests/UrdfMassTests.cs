using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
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
    /// [urdf-kutle] A robot runs with the masses its description gives: every link's mass, centre of mass and inertia, those of
    /// the links with nothing to see among them, and its joints' damping. The reference is worked out here from the file alone.
    /// </summary>
    public class UrdfMassTests
    {
        private readonly ITestOutputHelper _out;

        public UrdfMassTests(ITestOutputHelper output) => _out = output;

        private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static string N(Vec3 v) => N(v.X) + " " + N(v.Y) + " " + N(v.Z);

        /// <summary>A turn as URDF writes it: about the fixed x, then y, then z.</summary>
        private static Mat3 Rpy(Vec3 a)
        {
            double cr = Math.Cos(a.X), sr = Math.Sin(a.X), cp = Math.Cos(a.Y), sp = Math.Sin(a.Y), cy = Math.Cos(a.Z), sy = Math.Sin(a.Z);
            return new Mat3(cy * cp, cy * sp * sr - sy * cr, cy * sp * cr + sy * sr,
                sy * cp, sy * sp * sr + cy * cr, sy * sp * cr - cy * sr,
                -sp, cp * sr, cp * cr);
        }

        /// <summary>A few points' worth of mass: the mass, its first moment and its tensor about the world's origin.</summary>
        private struct Heap
        {
            public double Mass;
            public Vec3 Moment;
            public Mat3 AboutOrigin;

            public void Add(double m, Vec3 at, Mat3 aboutCentre)
            {
                Mass += m;
                Moment += at * m;
                AboutOrigin += aboutCentre + (Mat3.Identity * at.LengthSquared - Mat3.Outer(at, at)) * m;
            }

            public Vec3 Centre => Moment * (1 / Mass);
            public Mat3 Tensor => AboutOrigin - (Mat3.Identity * Centre.LengthSquared - Mat3.Outer(Centre, Centre)) * Mass;
        }

        internal sealed class Link
        {
            public string Name = string.Empty;
            public int Parent = -1;
            public bool Moves, Shape;
            public double Mass;
            public Vec3 At, Com;
            public Mat3 Turn, Tensor;
        }

        internal static (string Xml, List<Link> Links) Robot(int seed)
        {
            var random = new Random(seed);
            double U(double a, double b) => a + (b - a) * random.NextDouble();
            Vec3 V(double r) => new Vec3(U(-r, r), U(-r, r), U(-r, r));
            var links = new List<Link>();
            var xml = new StringBuilder("<robot name=\"r\">\n");
            int count = random.Next(2, 9);
            for (int i = 0; i < count; i++)
            {
                var link = new Link { Name = "l" + i, Parent = i == 0 ? -1 : random.Next(0, i), Mass = U(0.05, 3) };
                link.Moves = i > 0 && random.Next(3) > 0;
                link.Shape = i == 0 || random.Next(4) > 0;
                Vec3 xyz = V(0.3), rpy = V(3), com = V(0.05), comRpy = V(1.5);
                var frame = i == 0 ? Mat3.Identity : links[link.Parent].Turn;
                link.At = i == 0 ? Vec3.Zero : links[link.Parent].At + frame * xyz;
                link.Turn = i == 0 ? Mat3.Identity : frame * Rpy(rpy);
                // principal moments of some solid box, about axes turned in the link: a tensor with products
                double a = U(0.02, 0.2), b = U(0.02, 0.2), c = U(0.02, 0.2), k = link.Mass / 12;
                var principal = Mat3.Diagonal(new Vec3(k * (b * b + c * c), k * (a * a + c * c), k * (a * a + b * b)));
                var own = Rpy(V(1.5));
                var tensor = own * principal * own.Transpose();
                link.Com = link.At + link.Turn * com;
                var turn = link.Turn * Rpy(comRpy);
                link.Tensor = turn * tensor * turn.Transpose();
                links.Add(link);
                xml.Append($"<link name=\"{link.Name}\"><inertial><origin xyz=\"{N(com)}\" rpy=\"{N(comRpy)}\"/><mass value=\"{N(link.Mass)}\"/>"
                    + $"<inertia ixx=\"{N(tensor.M00)}\" iyy=\"{N(tensor.M11)}\" izz=\"{N(tensor.M22)}\" ixy=\"{N(tensor.M01)}\" ixz=\"{N(tensor.M02)}\" iyz=\"{N(tensor.M12)}\"/></inertial>");
                if (link.Shape)
                {
                    string shape = random.Next(3) switch
                    {
                        0 => $"<box size=\"{N(U(0.02, 0.2))} {N(U(0.02, 0.2))} {N(U(0.02, 0.2))}\"/>",
                        1 => $"<cylinder radius=\"{N(U(0.01, 0.08))}\" length=\"{N(U(0.02, 0.2))}\"/>",
                        _ => $"<sphere radius=\"{N(U(0.01, 0.08))}\"/>"
                    };
                    xml.Append($"<visual><origin xyz=\"{N(V(0.05))}\" rpy=\"{N(V(3))}\"/><geometry>{shape}</geometry></visual>");
                }

                xml.Append("</link>\n");
                if (i > 0)
                    xml.Append($"<joint name=\"j{i}\" type=\"{(link.Moves ? "revolute" : "fixed")}\"><parent link=\"l{link.Parent}\"/><child link=\"{link.Name}\"/><origin xyz=\"{N(xyz)}\" rpy=\"{N(rpy)}\"/>"
                        + $"<axis xyz=\"{N(V(1))}\"/><limit lower=\"-1\" upper=\"1\" effort=\"5\" velocity=\"2\"/></joint>\n");
            }

            return (xml.Append("</robot>").ToString(), links);
        }

        private static WorldPhysics Build(WorldDocument world) => WorldPhysics.Build(world, new ApproximateGeometry(world, PartLibrary.Default).GeometryOf, null);

        private static double Off(Mat3 a, Mat3 b)
        {
            double Size(Mat3 m) => Math.Sqrt((m.Transpose() * m) is var s ? s.M00 + s.M11 + s.M22 : 0);
            return Size(a - b) / Size(b);
        }

        [Fact]
        public void RandomRobotsWeighWhatTheirDescriptionSays()
        {
            int wrong = 0;
            double worstMass = 0, worstCentre = 0, worstTensor = 0;
            for (int seed = 0; seed < 200; seed++)
            {
                var (xml, links) = Robot(seed);
                var world = new WorldDocument();
                var robot = UrdfRobot.Parse(System.Xml.Linq.XDocument.Parse(xml));
                var made = UrdfImport.AddToWorld(robot, ".", world, new UrdfImportOptions { FixedBase = false, Placement = new WorldPose { Z = 5 } });
                var bodies = Build(world).Scene.Bodies.Where(b => b.Tag is WorldObject).ToList();

                // what turns together from each moving joint outwards (and the whole robot), by the file and in the physics
                bool Under(int link, int top) => link == top || (links[link].Parent is >= 0 and var p && Under(p, top));
                bool bad = false;
                for (int top = 0; top < links.Count; top++)
                {
                    if (top > 0 && !links[top].Moves) continue;
                    Heap told = default, found = default;
                    for (int i = 0; i < links.Count; i++)
                        if (Under(i, top)) told.Add(links[i].Mass, links[i].Com + new Vec3(0, 0, 5), links[i].Tensor);
                    foreach (var b in bodies)
                        if (Under(links.FindIndex(l => l.Name == ((WorldObject)b.Tag!).Link), top)) found.Add(b.Mass, b.Position, Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia));
                    double mass = Math.Abs(found.Mass / told.Mass - 1), centre = (found.Centre - told.Centre).Length, tensor = Off(found.Tensor, told.Tensor);
                    worstMass = Math.Max(worstMass, mass);
                    worstCentre = Math.Max(worstCentre, centre);
                    worstTensor = Math.Max(worstTensor, tensor);
                    bad |= mass > 1e-9 || centre > 1e-9 || tensor > 1e-8;
                }

                if (bad) wrong++;
            }

            _out.WriteLine($"{wrong} of 200 robots wrong; worst: mass {worstMass:P1}, centre {worstCentre * 1000:F2} mm, inertia {worstTensor:P1}");
            Assert.Equal(0, wrong);
        }

        /// <summary>A bob whose centre and inertia only the description knows, hung on a damped joint: its period and its decay by the textbook.</summary>
        [Fact]
        public void APendulumSwingsByTheInertiaAndTheDampingOfItsDescription()
        {
            const double m = 0.8, d = 0.21, own = 0.012, c = 0.01, g = 9.80665;
            string xml = "<robot name=\"p\"><link name=\"world\"/><link name=\"post\"><visual><geometry><box size=\"0.02 0.02 0.02\"/></geometry></visual></link>"
                + $"<link name=\"bob\"><inertial><origin xyz=\"0 0 {N(-d)}\"/><mass value=\"{N(m)}\"/><inertia ixx=\"0.008\" iyy=\"{N(own)}\" izz=\"0.007\" ixy=\"0\" ixz=\"0\" iyz=\"0\"/></inertial>"
                + "<visual><origin xyz=\"0 0 -0.05\"/><geometry><box size=\"0.01 0.01 0.1\"/></geometry></visual></link>"
                + "<joint name=\"bolt\" type=\"fixed\"><parent link=\"world\"/><child link=\"post\"/><origin xyz=\"0 0 1\"/></joint>"
                + $"<joint name=\"swing\" type=\"continuous\"><parent link=\"post\"/><child link=\"bob\"/><axis xyz=\"0 1 0\"/><dynamics damping=\"{N(c)}\" friction=\"0\"/></joint>"
                + "<ros2_control name=\"none\" type=\"system\"><joint name=\"other\"><command_interface name=\"position\"/></joint></ros2_control></robot>";
            var world = new WorldDocument();
            UrdfImport.AddToWorld(UrdfRobot.Parse(System.Xml.Linq.XDocument.Parse(xml)), ".", world, new UrdfImportOptions());
            Assert.Null(Assert.Single(world.Joints, j => j.Name == "swing").Drive);
            var physics = Build(world);
            var bob = physics.Scene.Bodies.Single(b => (b.Tag as WorldObject)?.Link == "bob");
            var hinge = physics.Scene.Joints.Single(j => j.Kind == JointKind.Hinge);
            const double start = 0.05;
            double about = own + m * d * d;
            bob.AngularVelocity = new Vec3(0, start, 0);
            bob.Velocity = bob.AngularVelocity.Cross(bob.Position - new Vec3(0, 0, 1));
            var zero = new List<double>();
            var peaks = new List<double>();
            double last = 0, peak = 0;
            const double h = 5e-4;
            for (int i = 1; i <= 16000; i++)
            {
                physics.Advance(h, null);
                double now = hinge.Angle;
                if (last < 0 && now >= 0) zero.Add((i - 1 + last / (last - now)) * h);
                if (now * last < 0)
                {
                    peaks.Add(peak);
                    peak = 0;
                }

                peak = Math.Max(peak, Math.Abs(now));
                last = now;
            }

            double decay = c / (2 * about), omega = Math.Sqrt(m * g * d / about - decay * decay);
            double period = (zero[^1] - zero[0]) / (zero.Count - 1), loss = Math.Log(peaks[1] / peaks[^1]) / ((peaks.Count - 2) * period / 2);
            _out.WriteLine($"period {period:F5} s ({2 * Math.PI / omega:F5}), decay {loss:F4} /s ({decay:F4})");
            Assert.InRange(period * omega / (2 * Math.PI), 0.998, 1.002);
            Assert.InRange(loss / decay, 0.97, 1.03);
        }

        /// <summary>[eklem-baslangic] A joint at the world's own origin turns about it, not about the part's middle.</summary>
        [Fact]
        public void AJointAtTheWorldsOriginStaysThere()
        {
            const string xml = "<robot name=\"p\"><link name=\"world\"/><link name=\"bob\"><visual><origin xyz=\"0 0 -0.1\"/><geometry><box size=\"0.01 0.01 0.2\"/></geometry></visual></link>"
                + "<joint name=\"swing\" type=\"continuous\"><parent link=\"world\"/><child link=\"bob\"/><axis xyz=\"0 1 0\"/></joint></robot>";
            var world = new WorldDocument();
            UrdfImport.AddToWorld(UrdfRobot.Parse(System.Xml.Linq.XDocument.Parse(xml)), ".", world, new UrdfImportOptions());
            var read = WorldDocument.FromJson(world.ToJson());
            Assert.True(Assert.Single(read.Joints).Anchor!.Value.Length < 1e-9);
            var physics = Build(read);
            var joint = physics.Scene.Joints.Single(j => j.Kind == JointKind.Hinge);
            Assert.True(physics.Scene.Bodies.Single(b => b.Tag is WorldObject).Position.Z < -0.09);
            Assert.InRange((joint.WorldAnchor - Vec3.Zero).Length, 0, 1e-9);
        }

        /// <summary>[eklem-baslangic] A part carried or turned until its joint lies on the world's origin keeps the joint where it is on it.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AJointBroughtToTheWorldsOriginStaysOnItsPart(bool turned)
        {
            var world = new WorldDocument();
            var arm = new WorldObject { Id = "O1", Name = "arm", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.4, SizeY = 0.02, SizeZ = 0.02, MassKg = 0.1, Pose = new WorldPose { X = turned ? 0.3 : 1.2, Y = turned ? 0.5 : 0 } };
            world.Objects.Add(arm);
            world.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = arm.Id, AnchorX = turned ? 0.5 : 1, AnchorY = turned ? 0.5 : 0, AxisY = 1 });
            if (turned) world.RotateAssembly(arm, Quat.FromAxisAngle(Vec3.UnitZ, Math.PI), new Vec3(0.25, 0.25, 0));   // the joint from (0.5, 0.5) to (0, 0)
            else world.MoveAssembly(arm, -1, 0, 0);
            var physics = Build(world);
            var joint = physics.Scene.Joints.Single(j => j.Kind == JointKind.Hinge);
            Assert.InRange(joint.WorldAnchor.Length, 0, 1e-9);
            Assert.InRange((physics.Scene.Bodies.Single(b => b.Tag is WorldObject).Position - joint.WorldAnchor).Length, 0.199, 0.201);
        }

        /// <summary>The API's mass of a part whose mass lies askew to its axes: the tensor its mesh has.</summary>
        [Fact]
        public void TheApiTellsTheTensorOfAnAskewPart()
        {
            var mesh = MeshModel.CreateBox(new Vec3(0.2, 0.05, 0.02));
            mesh.Transform(Transform3Of(0.7, -0.4, 0.9), Vec3.Zero);   // a bar askew in its own frame
            var expected = MassProperties.FromMeshWithMass(mesh, 0.4).Inertia;
            var world = new WorldDocument();
            var bar = world.AddModel(mesh, "bar", new WorldPose { Z = 1 }, "PLA");
            bar.MassKg = 0.4;
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-askew-" + Guid.NewGuid().ToString("N") + ".rwworld");
            world.Save(file);
            try
            {
                using var s = new ApiSession();
                JsonNode Ok(string method, JsonObject args) => JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!["result"]!;
                Ok("world.load", new JsonObject { ["path"] = file });
                var rows = (JsonArray)Ok("geometry.mass", new JsonObject { ["object"] = "bar" })["inertia_kg_m2"]!;
                double At(int i, int k) => (double)rows[i]![k]!;
                var told = new Mat3(At(0, 0), At(0, 1), At(0, 2), At(1, 0), At(1, 1), At(1, 2), At(2, 0), At(2, 1), At(2, 2));
                _out.WriteLine($"off by {Off(told, expected):P3}");
                Assert.InRange(Off(told, expected), 0, 1e-6);
            }
            finally
            {
                System.IO.File.Delete(file);
            }

            static Quat Transform3Of(double r, double p, double y) => Robotics.Transform3.Rpy(r, p, y);
        }
    }
}
