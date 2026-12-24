using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Formats
{
    public sealed class UrdfExportOptions
    {
        /// <summary>A part of the robot to begin with (its base link); null: what stands on the ground, or the part most is joined to.</summary>
        public WorldObject? Root { get; set; }

        /// <summary>The robot's name; empty: the world's title.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>The base link's name when it is to be another than its part's (ROS's base_link).</summary>
        public string RootLink { get; set; } = string.Empty;

        /// <summary>The ROS package the mesh files will stand in (<c>package://name/meshes/…</c>); empty: beside the file (<c>meshes/…</c>).</summary>
        public string Package { get; set; } = string.Empty;

        /// <summary>Whether shapes are written as mesh files; without them a part that is no box, cylinder or ball is its bounding box.</summary>
        public bool Meshes { get; set; } = true;
    }

    public sealed class UrdfExportResult
    {
        public string Xml { get; internal set; } = string.Empty;

        /// <summary>The base link's name.</summary>
        public string Root { get; internal set; } = string.Empty;

        /// <summary>The part the base link is.</summary>
        public WorldObject RootPart { get; internal set; } = null!;

        /// <summary>The link each part became, by the part's id.</summary>
        public Dictionary<string, string> LinkOf { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The mesh files, by their path beside the description (binary STL, metres).</summary>
        public Dictionary<string, byte[]> Meshes { get; } = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        public int Links { get; internal set; }
        public int Joints { get; internal set; }

        /// <summary>What a robot description cannot hold, and was left out or simplified.</summary>
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>
    /// [urdf-yaz] Writes the parts joined to one another as a robot description (ROS URDF), standing as they do in the world:
    /// each part a link with its shape, colour, mass, centre of mass and inertia as the physics has them, each hinge, slider
    /// and weld a joint at its own point and about its own axis with its limits, damping, friction and motor; a motor's shaft
    /// and a servo's horn are links of their own. <see cref="UrdfImport"/> reads the same robot back.
    /// </summary>
    public static class UrdfExport
    {
        /// <summary>One rigid piece: a part, a part's turning shaft (<see cref="Port"/>), or the ground.</summary>
        private sealed class Node
        {
            public WorldObject? Part;
            public string Port = string.Empty;
            public string Name = string.Empty;

            /// <summary>Its frame in the world, set where the joint above it is.</summary>
            public Transform3 Frame;

            public bool Ground => Part == null;
        }

        private sealed class Edge
        {
            /// <summary>The joint's value is <see cref="A"/>'s turn or travel seen from <see cref="B"/>.</summary>
            public Node A = null!, B = null!;
            public WorldJointKind Kind;
            public string Name = string.Empty;
            public Vec3 Anchor, Axis = Vec3.UnitZ;
            public double? Lower, Upper;   // rad or m
            public double Effort, Velocity, Damping, Friction;
            public string? Command;
            public WorldJoint? Joint;
        }

        public static UrdfExportResult Export(WorldDocument world, Func<WorldObject, WorldBodyGeometry> geometry, UrdfExportOptions? options = null)
        {
            options ??= new UrdfExportOptions();
            var result = new UrdfExportResult();
            var parts = Joined(world, options.Root);
            if (parts.Count == 0) throw new InvalidDataException("Dünyada robot tanımına yazılacak, birbirine bağlı parça yok.");
            var inside = new HashSet<string>(parts.Select(o => o.Id), StringComparer.Ordinal);

            // the robot alone, as the physics builds it where it stands: its parts' masses, centres and inertias (its joints too:
            // what a motor carries tells how much of the motor turns with its shaft)
            var alone = new WorldDocument { Environment = world.Environment };
            alone.Objects.AddRange(parts);
            alone.Joints.AddRange(world.Joints.Where(j => inside.Contains(j.ObjectA) && (j.ObjectB == null || inside.Contains(j.ObjectB))));
            var physics = WorldPhysics.Build(alone, geometry, null);

            var taken = new HashSet<string>(StringComparer.Ordinal);
            string Unique(string wanted, string fallback)
            {
                string name = wanted.Length > 0 ? wanted : fallback;
                for (int n = 2; !taken.Add(name); n++) name = (wanted.Length > 0 ? wanted : fallback) + "_" + n.ToString(CultureInfo.InvariantCulture);
                return name;
            }

            var ground = new Node();
            var main = new Dictionary<string, Node>(StringComparer.Ordinal);
            var shaft = new Dictionary<string, Node>(StringComparer.Ordinal);
            var edges = new List<Edge>();
            foreach (var o in parts)
            {
                var g = geometry(o);
                var node = main[o.Id] = new Node { Part = o, Frame = LinkFrame(o) };
                if (o.IsStatic) edges.Add(new Edge { A = node, B = ground, Kind = WorldJointKind.Fixed, Anchor = node.Frame.P, Name = string.Empty });
                if (g.PortName == null) continue;
                var turning = shaft[o.Id] = new Node { Part = o, Port = g.PortName, Frame = new Transform3(o.Pose.ToWorld(g.PortPivot), o.Pose.Orientation) };
                var rotor = new Edge { A = turning, B = node, Kind = WorldJointKind.Hinge, Anchor = turning.Frame.P, Axis = o.Pose.Orientation.Rotate(g.PortAxis).Normalized(), Name = Plain(o.Id + "_" + g.PortName) + "_joint", Command = "velocity" };
                if (g.PortName == "horn")
                {
                    var motor = ServoMotor.ForModel(o.Parameters.TryGetValue("model", out var model) ? model : o.PresetId);
                    (rotor.Lower, rotor.Upper, rotor.Effort, rotor.Velocity, rotor.Command) = (-Math.PI / 2, Math.PI / 2, motor.StallTorque, motor.NoLoadSpeed, "position");
                }

                edges.Add(rotor);
            }

            var names = new HashSet<string>(edges.Select(e => e.Name).Where(n => n.Length > 0), StringComparer.Ordinal);
            foreach (var j in world.Joints)
            {
                if (!inside.Contains(j.ObjectA) || (j.ObjectB != null && !inside.Contains(j.ObjectB))) continue;
                var a = main[j.ObjectA];
                var b = j.ObjectB == null ? ground : !string.IsNullOrEmpty(j.PortB) && shaft.TryGetValue(j.ObjectB, out var s) && s.Port == j.PortB ? s : main[j.ObjectB];
                bool turns = j.Kind == WorldJointKind.Hinge;
                double unit = turns ? Math.PI / 180 : 1;
                var e = new Edge
                {
                    A = a, B = b, Kind = j.Kind, Joint = j, Axis = new Vec3(j.AxisX, j.AxisY, j.AxisZ), Lower = j.Lower * unit, Upper = j.Upper * unit,
                    Anchor = j.Anchor ?? physics.BodiesOf(j.ObjectA).Select(x => x.Position).DefaultIfEmpty(a.Frame.P).First(),
                    Effort = j.DriveForce > 0 ? j.DriveForce : turns ? 10 : 200,
                    Velocity = j.DriveSpeed > 0 ? j.DriveSpeed * unit : turns ? Math.PI : 0.5,
                    Damping = j.SpringDamping, Friction = j.Friction,
                    Command = j.Drive == null || j.MimicOf != null ? null : j.Drive == WorldJoint.DriveSpeedMode ? "velocity" : "position"
                };
                if (e.Axis.Length < 1e-9) e.Axis = Vec3.UnitZ;
                e.Axis = e.Axis.Normalized();
                string wanted = j.Name is { Length: > 0 } named ? named : Plain(j.Id);
                e.Name = wanted;
                for (int n = 2; !names.Add(e.Name); n++) e.Name = wanted + "_" + n.ToString(CultureInfo.InvariantCulture);
                if (!j.Axial && j.Kind != WorldJointKind.Fixed) result.Notes.Add($"'{e.Name}': robot tanımında karşılığı olmayan bir eklem (mafsal); sabit yazıldı.");
                if (j.SpringStiffness > 0 && j.Axial) result.Notes.Add($"'{e.Name}': eklemin yayı robot tanımına yazılamaz; atlandı.");
                edges.Add(e);
            }

            // The tree: from the ground when the robot stands on it, else from the base part. A joint that closes a loop has no place in it.
            var rootPart = options.Root != null && inside.Contains(options.Root.Id) ? options.Root : parts[0];
            bool grounded = edges.Any(e => e.B.Ground);
            var root = grounded ? ground : main[rootPart.Id];
            string baseName = options.RootLink.Length > 0 ? options.RootLink : LinkName(rootPart);
            if (grounded) taken.Add(ground.Name = "world");
            main[rootPart.Id].Name = Unique(baseName, rootPart.Id);
            foreach (var n in main.Values.Where(n => n.Name.Length == 0)) n.Name = Unique(LinkName(n.Part!), n.Part!.Id);
            foreach (var n in shaft.Values) n.Name = Unique(Plain(n.Part!.Id + "_" + n.Port), n.Part.Id);
            ground.Frame = Transform3.Identity;

            var reached = new HashSet<Node> { root };
            var order = new List<(Node Parent, Node Child, Edge Edge)>();
            var used = new HashSet<Edge>();
            var queue = new Queue<Node>(new[] { root });
            var touching = edges.SelectMany(e => new[] { (Node: e.A, Edge: e), (Node: e.B, Edge: e) }).GroupBy(x => x.Node).ToDictionary(g => g.Key, g => g.Select(x => x.Edge).ToList());
            while (queue.Count > 0)
            {
                var at = queue.Dequeue();
                if (!touching.TryGetValue(at, out var here)) continue;
                foreach (var e in here)
                {
                    var next = ReferenceEquals(e.A, at) ? e.B : e.A;
                    if (used.Contains(e) || !reached.Add(next)) continue;
                    used.Add(e);
                    if (!next.Ground && e.Kind == WorldJointKind.Hinge) next.Frame = new Transform3(e.Anchor, next.Frame.Q);   // its frame stands on the axis it turns about
                    order.Add((at, next, e));
                    queue.Enqueue(next);
                }
            }

            foreach (var e in edges.Where(e => !used.Contains(e) && e.Name.Length > 0))
                result.Notes.Add($"'{e.Name}' eklemi bir çevrimi kapatıyor; robot tanımı ağaçtır, yazılmadı.");

            string title = options.Name.Length > 0 ? options.Name : Plain(world.Title);
            var robot = new XElement("robot", new XAttribute("name", title.Length > 0 ? title : "robot"));
            var links = new List<Node> { root };
            links.AddRange(order.Select(x => x.Child));
            foreach (var n in links) robot.Add(Link(n, physics, geometry, options, result));
            foreach (var (parent, child, e) in order) robot.Add(Joint(parent, child, e, Followed(world, e, edges, used, result.Notes)));

            var driven = order.Select(x => x.Edge).Where(e => e.Command != null && e.Kind is WorldJointKind.Hinge or WorldJointKind.Slider && e.Command != null).ToList();
            robot.Add(new XElement("ros2_control", new XAttribute("name", "robotwin"), new XAttribute("type", "system"),
                driven.Select(e => new XElement("joint", new XAttribute("name", e.Name),
                    new XElement("command_interface", new XAttribute("name", e.Command!)),
                    new XElement("state_interface", new XAttribute("name", "position")),
                    new XElement("state_interface", new XAttribute("name", "velocity"))))));
            foreach (var n in links.Where(n => n.Part?.RobotSensors != null && n.Port.Length == 0))
                robot.Add(new XElement("gazebo", new XAttribute("reference", n.Name), n.Part!.RobotSensors!.Select(s => Sensor(s, n))));
            if (!parts.Any(o => o.Parameters.TryGetValue(WorldPhysics.AssemblyCollisionKey, out var told) && told == "off"))
                robot.Add(new XElement("gazebo", new XElement("selfCollide", "true")));

            foreach (var (id, node) in main.Select(kv => (kv.Key, kv.Value))) result.LinkOf[id] = node.Name;
            result.Root = main[rootPart.Id].Name;
            result.RootPart = rootPart;
            result.Links = links.Count;
            result.Joints = order.Count;
            result.Xml = "<?xml version=\"1.0\"?>\n" + robot.ToString().Replace("\r\n", "\n") + "\n";
            return result;
        }

        /// <summary>The parts joined to <paramref name="root"/> (or to the part most is joined to), it first.</summary>
        private static List<WorldObject> Joined(WorldDocument world, WorldObject? root)
        {
            var beside = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            void Add(string a, string b)
            {
                if (!beside.TryGetValue(a, out var list)) beside[a] = list = new List<string>();
                list.Add(b);
            }

            foreach (var j in world.Joints.Where(j => j.ObjectB != null))
            {
                Add(j.ObjectA, j.ObjectB!);
                Add(j.ObjectB!, j.ObjectA);
            }

            var solid = world.Objects.Where(o => o.Kind != WorldObjectKind.Empty).ToDictionary(o => o.Id, StringComparer.Ordinal);
            root ??= solid.Values.Where(o => beside.ContainsKey(o.Id) || world.Joints.Any(j => j.ObjectA == o.Id))
                .OrderByDescending(o => o.IsStatic).ThenByDescending(o => beside.TryGetValue(o.Id, out var b) ? b.Count : 0).FirstOrDefault();
            if (root == null && solid.Count == 1) root = solid.Values.First();   // a robot of one part
            if (root == null) return new List<WorldObject>();
            var found = new List<WorldObject> { root };
            var seen = new HashSet<string>(StringComparer.Ordinal) { root.Id };
            for (int i = 0; i < found.Count; i++)
                if (beside.TryGetValue(found[i].Id, out var next))
                    foreach (var id in next)
                        if (seen.Add(id) && solid.TryGetValue(id, out var o)) found.Add(o);
            return found;
        }

        /// <summary>Where a part's own link frame stands: the description's it came from, else its own origin.</summary>
        private static Transform3 LinkFrame(WorldObject o) =>
            new Transform3(o.ModelOrigin is { Length: 3 } m ? o.Pose.ToWorld(new Vec3(m[0], m[1], m[2])) : o.Pose.Position, o.Pose.Orientation);

        private static string LinkName(WorldObject o) => o.Link is { Length: > 0 } link ? link : Plain(o.Name);

        /// <summary>A name ROS takes everywhere: letters of the plain alphabet, digits and underscores.</summary>
        private static string Plain(string name)
        {
            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                int k = "çğıöşüÇĞİÖŞÜ".IndexOf(c);
                char p = k >= 0 ? "cgiosuCGIOSU"[k] : c;
                sb.Append(p is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' ? p : '_');
            }

            string made = sb.ToString().Trim('_');
            while (made.Contains("__")) made = made.Replace("__", "_");
            return made;
        }

        private static XElement Link(Node n, WorldPhysics physics, Func<WorldObject, WorldBodyGeometry> geometry, UrdfExportOptions options, UrdfExportResult result)
        {
            var link = new XElement("link", new XAttribute("name", n.Name));
            if (n.Ground) return link;
            var o = n.Part!;
            var bodies = n.Port.Length > 0 ? physics.Scene.Bodies.Where(b => b.Id == o.Id + ":" + n.Port).ToList() : physics.BodiesOf(o.Id).ToList();
            double mass = bodies.Sum(b => b.Mass);
            if (mass > 0)
            {
                var centre = bodies.Aggregate(Vec3.Zero, (sum, b) => sum + b.Position * (b.Mass / mass));
                var tensor = Mat3.Zero;
                foreach (var b in bodies)
                {
                    var r = b.Position - centre;
                    tensor += Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) + (Mat3.Identity * r.LengthSquared - Mat3.Outer(r, r)) * b.Mass;
                }

                var back = n.Frame.Inverse();
                var own = tensor.Rotated(back.Q);

                // A thin plate's largest moment is the sum of the other two: a digit rounded away and a strict reader refuses the
                // robot (its bodies must have thickness). A billionth more settles it.
                var i = own.SymmetricEigen().Values;
                double largest = Math.Max(i.X, Math.Max(i.Y, i.Z)), over = i.X + i.Y + i.Z - 2 * largest;
                if (Math.Abs(over) < 1e-9 * largest) own += Mat3.Identity * (1e-9 * largest);
                link.Add(new XElement("inertial", Origin(back.Apply(centre), Quat.Identity), new XElement("mass", new XAttribute("value", N(mass))),
                    new XElement("inertia", new XAttribute("ixx", N(own.M00)), new XAttribute("ixy", N(own.M01)), new XAttribute("ixz", N(own.M02)),
                        new XAttribute("iyy", N(own.M11)), new XAttribute("iyz", N(own.M12)), new XAttribute("izz", N(own.M22)))));
            }

            if (n.Port.Length > 0) return link;
            var g = geometry(o);
            var inLink = n.Frame.Inverse() * new Transform3(o.Pose.Position, o.Pose.Orientation);
            var (shape, at) = Shape(n, g, inLink, options, result);
            link.Add(new XElement("visual", Origin(at.P, at.Q), new XElement("geometry", new XElement(shape)), Material(o)));
            link.Add(new XElement("collision", Origin(at.P, at.Q), new XElement("geometry", shape)));
            return link;
        }

        private static (XElement Shape, Transform3 At) Shape(Node n, WorldBodyGeometry g, Transform3 inLink, UrdfExportOptions options, UrdfExportResult result)
        {
            var size = g.Max - g.Min;
            var middle = inLink * Transform3.Translation((g.Min.X + g.Max.X) / 2, (g.Min.Y + g.Max.Y) / 2, (g.Min.Z + g.Max.Z) / 2);
            XElement Round(double radius, double length) => new XElement("cylinder", new XAttribute("radius", N(radius)), new XAttribute("length", N(length)));
            switch (g.Shape)
            {
                case "sphere":
                    return (new XElement("sphere", new XAttribute("radius", N(Math.Max(size.X, Math.Max(size.Y, size.Z)) / 2))), middle);
                case "cylinder-z":
                    return (Round(Math.Max(size.X, size.Y) / 2, size.Z), middle);
                case "cylinder-y" or "omni-y" or "mecanum-y":
                    return (Round(Math.Max(size.X, size.Z) / 2, size.Y), middle * Transform3.Rotation(Vec3.UnitX, Math.PI / 2));
                case "cylinder-x":
                    return (Round(Math.Max(size.Y, size.Z) / 2, size.X), middle * Transform3.Rotation(Vec3.UnitY, Math.PI / 2));
            }

            var mesh = g.Mesh ?? (g.Hull is { Count: > 3 } points && ConvexHull.Compute(points) is { IsDegenerate: false } hull ? hull.ToMesh() : null);
            if (mesh == null || !options.Meshes)
                return (new XElement("box", new XAttribute("size", N(size.X) + " " + N(size.Y) + " " + N(size.Z))), middle);
            string file = "meshes/" + Plain(n.Name) + ".stl";
            for (int k = 2; result.Meshes.ContainsKey(file); k++) file = "meshes/" + Plain(n.Name) + "_" + k.ToString(CultureInfo.InvariantCulture) + ".stl";
            using (var stream = new MemoryStream())
            {
                mesh.SaveStl(stream, new MeshSaveOptions { Units = MeshUnits.Meter });
                result.Meshes[file] = stream.ToArray();
            }

            return (new XElement("mesh", new XAttribute("filename", options.Package.Length > 0 ? "package://" + options.Package + "/" + file : file)), inLink);
        }

        private static XElement? Material(WorldObject o)
        {
            string hex = (o.Color ?? string.Empty).TrimStart('#');
            if (hex.Length == 8) hex = hex.Substring(2);   // #AARRGGBB
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)) return null;
            string Part(int shift) => (((rgb >> shift) & 255) / 255.0).ToString("0.####", CultureInfo.InvariantCulture);
            return new XElement("material", new XAttribute("name", "c_" + hex.ToLowerInvariant()), new XElement("color", new XAttribute("rgba", Part(16) + " " + Part(8) + " " + Part(0) + " 1")));
        }

        private static XElement Joint(Node parent, Node child, Edge e, (string Joint, double Factor, double Offset)? follows)
        {
            var at = parent.Frame.Inverse() * child.Frame;
            bool moves = e.Kind is WorldJointKind.Hinge or WorldJointKind.Slider;
            string type = !moves ? "fixed" : e.Kind == WorldJointKind.Slider ? "prismatic" : e.Lower == null && e.Upper == null ? "continuous" : "revolute";
            string name = e.Name.Length > 0 ? e.Name : parent.Name + "_to_" + child.Name;
            var joint = new XElement("joint", new XAttribute("name", name), new XAttribute("type", type),
                new XElement("parent", new XAttribute("link", parent.Name)), new XElement("child", new XAttribute("link", child.Name)), Origin(at.P, at.Q));
            if (!moves) return joint;
            // the value is A's motion seen from B; standing on A and looking at B it is the other way about the same axis
            var axis = child.Frame.Inverse().ApplyVector(ReferenceEquals(e.A, child) ? e.Axis : -e.Axis);
            joint.Add(new XElement("axis", new XAttribute("xyz", N(axis))));
            var limit = new XElement("limit");
            if (type != "continuous")
            {
                limit.Add(new XAttribute("lower", N(e.Lower ?? -Unlimited)));
                limit.Add(new XAttribute("upper", N(e.Upper ?? Unlimited)));
            }

            if (e.Effort > 0) limit.Add(new XAttribute("effort", N(e.Effort)));
            if (e.Velocity > 0) limit.Add(new XAttribute("velocity", N(e.Velocity)));
            if (limit.HasAttributes) joint.Add(limit);
            if (e.Damping > 0 || e.Friction > 0) joint.Add(new XElement("dynamics", new XAttribute("damping", N(e.Damping)), new XAttribute("friction", N(e.Friction))));
            if (follows is { } f)
                joint.Add(new XElement("mimic", new XAttribute("joint", f.Joint), new XAttribute("multiplier", N(f.Factor)), new XAttribute("offset", N(f.Offset))));
            return joint;
        }

        /// <summary>A side without a limit, where a description has to have one: a turn or a travel nothing reaches.</summary>
        private const double Unlimited = 1000;

        /// <summary>What a joint follows: its master as a gripper's second finger does, or the joint a gear, a belt or a screw ties it to.</summary>
        private static (string, double, double)? Followed(WorldDocument world, Edge e, List<Edge> edges, HashSet<Edge> used, List<string> notes)
        {
            if (e.Joint is not { } j) return null;
            string? NameOf(string? id) => edges.FirstOrDefault(x => x.Joint?.Id == id && used.Contains(x))?.Name;
            if (j.MimicOf != null) return NameOf(j.MimicOf) is { } master ? (master, j.MimicFactor ?? 1, j.MimicOffset) : ((string, double, double)?)null;
            foreach (var c in world.Couplings ?? new List<WorldCoupling>())
            {
                if (c.JointB != j.Id || NameOf(c.JointA) is not { } driving) continue;
                var a = world.Joints.First(x => x.Id == c.JointA);
                if (c.Ratio(a.Kind, j.Kind) is not double ratio) continue;
                if (e.Command != null)
                {
                    notes.Add($"'{e.Name}': hem motorlu hem '{driving}' eklemine bağlı; robot tanımında yalnız motoru yazıldı.");
                    return null;
                }

                return (driving, ratio, 0);
            }

            return null;
        }

        /// <summary>[ros] A sensor the part carries, as Gazebo and <see cref="UrdfSensorReader"/> read it.</summary>
        private static XElement Sensor(RobotSensor s, Node n)
        {
            // kept in the part's frame; written in the link's
            var part = new Transform3(n.Part!.Pose.Position, n.Part.Pose.Orientation);
            var at = n.Frame.Inverse() * part * new Transform3(new Vec3(s.Pose[0], s.Pose[1], s.Pose[2]), Transform3.Rpy(s.Pose[3], s.Pose[4], s.Pose[5]));
            var (roll, pitch, yaw) = at.Q.ToEuler();
            XElement Noise(double sigma) => new XElement("noise", new XElement("type", "gaussian"), new XElement("stddev", N(sigma)));
            // [robot-algilayici] a distance or a scanner's points alone are a ROS plugin's to publish
            bool plugged = s.Kind == "range" || s.Kind == "lidar" && s.Topic.Length == 0;
            var sensor = new XElement("sensor", new XAttribute("name", s.Name), new XAttribute("type", s.Kind switch { "imu" => "imu", "camera" => "camera", "depth" => "depth_camera", "contact" => "contact", _ => plugged ? "ray" : "gpu_lidar" }),
                new XElement("pose", N(at.P) + " " + N(roll) + " " + N(pitch) + " " + N(yaw)), new XElement("update_rate", N(s.Rate)));
            if (!plugged) sensor.Add(new XElement("topic", s.Topic));
            if (s.Frame.Length > 0) sensor.Add(new XElement("gz_frame_id", s.Frame));
            if (s.Kind == "imu")
                sensor.Add(new XElement("imu", new XElement("angular_velocity", new XElement("x", Noise(s.Noise))), new XElement("linear_acceleration", new XElement("x", Noise(s.AccelNoise)))));
            else if (s.Kind == "contact")
                sensor.Add(new XElement("contact", new XElement("topic", s.Topic)));
            else if (s.Kind is "camera" or "depth")
            {
                // [robot-algilayici]
                var camera = new XElement("camera", new XElement("horizontal_fov", N(s.HorizontalFov)),
                    new XElement("image", new XElement("width", s.Width), new XElement("height", s.Height)),
                    new XElement("clip", new XElement("near", N(s.MinRange)), new XElement("far", N(s.MaxRange))));
                if (s.Noise > 0) camera.Add(Noise(s.Noise));
                if (s.Lens is { Length: 4 } l) camera.Add(new XElement("distortion", new XElement("k1", N(l[0])), new XElement("k2", N(l[1])), new XElement("k3", 0), new XElement("p1", N(l[2])), new XElement("p2", N(l[3]))));
                if (s.InfoTopic.Length > 0) camera.Add(new XElement("camera_info_topic", s.InfoTopic));
                sensor.Add(camera);
            }
            else
            {
                sensor.Add(new XElement(plugged ? "ray" : "lidar",
                    new XElement("scan", new XElement("horizontal", new XElement("samples", s.Samples), new XElement("min_angle", N(s.MinAngle)), new XElement("max_angle", N(s.MaxAngle))),
                        s.Layers > 1 ? new XElement("vertical", new XElement("samples", s.Layers), new XElement("min_angle", N(s.MinElevation)), new XElement("max_angle", N(s.MaxElevation))) : null),
                    new XElement("range", new XElement("min", N(s.MinRange)), new XElement("max", N(s.MaxRange))), Noise(s.Noise)));
                if (s.Kind == "range")
                    sensor.Add(new XElement("plugin", new XAttribute("name", s.Name + "_ros"), new XAttribute("filename", "libgazebo_ros_range.so"), new XElement("topicName", s.Topic),
                        new XElement("frameName", s.Frame), new XElement("fov", N(s.HorizontalFov)), new XElement("radiation", s.Sound ? "ultrasound" : "infrared"), new XElement("gaussianNoise", N(s.Noise))));
                else if (plugged)
                    sensor.Add(new XElement("plugin", new XAttribute("name", s.Name + "_ros"), new XAttribute("filename", "libgazebo_ros_ray_sensor.so"),
                        new XElement("ros", new XElement("remapping", "~/out:=" + s.PointsTopic)), new XElement("output_type", "sensor_msgs/PointCloud2"), new XElement("frame_name", s.Frame)));
            }

            return sensor;
        }

        private static XElement Origin(Vec3 xyz, Quat turn)
        {
            var (roll, pitch, yaw) = turn.ToEuler();
            return new XElement("origin", new XAttribute("xyz", N(xyz)), new XAttribute("rpy", N(roll) + " " + N(pitch) + " " + N(yaw)));
        }

        private static string N(double v) => (Math.Abs(v) < 1e-15 ? 0 : v).ToString("G12", CultureInfo.InvariantCulture);

        private static string N(Vec3 v) => N(v.X) + " " + N(v.Y) + " " + N(v.Z);
    }
}
