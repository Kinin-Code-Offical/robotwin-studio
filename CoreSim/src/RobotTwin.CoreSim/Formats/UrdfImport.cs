using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Formats
{
    public sealed class UrdfImportOptions
    {
        /// <summary>Where the robot's base goes in the world.</summary>
        public WorldPose Placement { get; set; } = new WorldPose();

        /// <summary>Base fixed to the world (an arm on its pedestal); null: fixed unless it rolls on wheels of its own.</summary>
        public bool? FixedBase { get; set; }

        /// <summary>Folders searched for ROS packages (<c>package://</c>, <c>$(find …)</c>) besides the file's own and its parents'.</summary>
        public List<string> PackagePaths { get; } = new List<string>();

        /// <summary>[calisma-klasoru] The folder the files the description names must lie in (an API session's workspace); null: anywhere on the description's own computer.</summary>
        public string? Within { get; set; }

        /// <summary>A xacro's arguments (<c>$(arg name)</c>).</summary>
        public Dictionary<string, string> XacroArgs { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Material of the links (density only counts where the URDF gives no mass).</summary>
        public string Material { get; set; } = "ALÜMİNYUM";

        /// <summary>
        /// [urdf-kendine] Whether the robot's links collide with each other; null: as the description says
        /// (<see cref="UrdfRobot.SelfCollide"/>: not, unless it asks for it).
        /// </summary>
        public bool? SelfCollide { get; set; }
    }

    public sealed class UrdfImportResult
    {
        public UrdfRobot Robot { get; internal set; } = new UrdfRobot();
        public List<WorldObject> Objects { get; } = new List<WorldObject>();
        public List<WorldJoint> Joints { get; } = new List<WorldJoint>();
        public bool FixedBase { get; internal set; }

        /// <summary>What was left out or approximated (meshes not found, unsupported formats, xacro features).</summary>
        public List<string> Notes { get; } = new List<string>();

        public int MovingJoints => Joints.Count(j => j.Kind != WorldJointKind.Fixed);

        /// <summary>The moving joints with a motor (all of them, unless the description names its actuators).</summary>
        public int MotorisedJoints => Joints.Count(j => j.Kind != WorldJointKind.Fixed && j.Drive != null);

        /// <summary>[ros] Sensors the description declares, put on their parts.</summary>
        public int Sensors { get; internal set; }

        public string Summary =>
            $"{Robot.Name}: {Objects.Count} parça · {MovingJoints} hareketli eklem ({MotorisedJoints} motorlu) · taban {(FixedBase ? "sabit" : "serbest")}" +
            (Sensors > 0 ? $" · {Sensors} algılayıcı" : string.Empty) + (Notes.Count > 0 ? $" · {Notes.Count} not" : string.Empty);
    }

    /// <summary>
    /// [urdf] Puts a robot description into a world: every link with a shape becomes a part (its visual meshes, or its
    /// collision ones where a visual cannot be read), placed at the zero configuration; every revolute, continuous and
    /// prismatic joint becomes a hinge or slider with its limits and a drive as strong and fast as the URDF's effort and
    /// velocity (a position drive holding 0, a speed drive for continuous joints), fixed joints weld the parts. Links without
    /// shapes (frames such as tool0) are folded into their parent.
    /// </summary>
    public static class UrdfImport
    {
        private static readonly string[] Readable = { ".stl", ".obj", ".ply", ".dae", ".wrl", ".vrml", ".step", ".stp", ".iges", ".igs", ".brep" };

        public static UrdfImportResult Import(string path, WorldDocument world, UrdfImportOptions? options = null)
        {
            options ??= new UrdfImportOptions();
            string full = Path.GetFullPath(path);
            UrdfRobot robot;
            var notes = new List<string>();
            var doc = XDocument.Load(full);
            if (full.EndsWith(".xacro", StringComparison.OrdinalIgnoreCase) || Xacro.Uses(doc))
            {
                var expanded = Xacro.Expand(full, options.XacroArgs, out var xacroNotes, options.PackagePaths, options.Within);
                notes.AddRange(xacroNotes);
                robot = UrdfRobot.Parse(expanded);
            }
            else
            {
                robot = UrdfRobot.Parse(doc);
            }

            var result = AddToWorld(robot, Path.GetDirectoryName(full) ?? ".", world, options);
            result.Notes.InsertRange(0, notes.Concat(robot.Notes));
            return result;
        }

        public static UrdfImportResult AddToWorld(UrdfRobot robot, string baseDir, WorldDocument world, UrdfImportOptions options)
        {
            var result = new UrdfImportResult { Robot = robot };
            var root = robot.Root ?? throw new InvalidDataException("URDF'de kök bağlantı yok (her bağlantı bir eklemin altında).");
            var byParent = robot.Joints.GroupBy(j => j.Parent).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            // Each link's frame at the zero configuration, from the base's placement down the tree.
            var placement = new Transform3(options.Placement.Position, options.Placement.Orientation);
            var frame = new Dictionary<string, Transform3>(StringComparer.Ordinal) { [root.Name] = placement };
            var order = new List<UrdfJoint>();
            var queue = new Queue<string>();
            queue.Enqueue(root.Name);
            while (queue.Count > 0)
            {
                string parent = queue.Dequeue();
                if (!byParent.TryGetValue(parent, out var joints)) continue;
                foreach (var j in joints)
                {
                    if (frame.ContainsKey(j.Child)) continue;
                    frame[j.Child] = frame[parent] * j.Origin.ToTransform();
                    order.Add(j);
                    queue.Enqueue(j.Child);
                }
            }

            foreach (var l in robot.Links.Where(l => !frame.ContainsKey(l.Name)))
                result.Notes.Add($"'{l.Name}' bağlantısı kökten ulaşılamıyor (ayrı bir ağaç); alınmadı.");

            // ROS's "world" link as the root is the world itself: what it holds with a fixed joint is the robot's base, bolted
            // down. Any other root with nothing to see is a frame on the robot (a mobile robot's base_footprint). Otherwise an
            // arm stands fixed, a robot on wheels of its own stays free.
            bool worldRoot = !root.HasGeometry && string.Equals(root.Name, "world", StringComparison.OrdinalIgnoreCase)
                && byParent.TryGetValue(root.Name, out var fromRoot) && fromRoot.Any(j => j.Type == "fixed");
            bool fixedBase = options.FixedBase ?? (worldRoot || !robot.Joints.Any(j => j.Type == "continuous" && j.Child.IndexOf("wheel", StringComparison.OrdinalIgnoreCase) >= 0));
            result.FixedBase = fixedBase;

            // Which links become parts: those with shapes, a base with shapes, and every link a moving joint carries.
            var moved = new HashSet<string>(robot.Joints.Where(j => j.Moves).Select(j => j.Child), StringComparer.Ordinal);
            var objectOf = new Dictionary<string, WorldObject>(StringComparer.Ordinal);
            var partFrame = new Dictionary<string, Transform3>(StringComparer.Ordinal);   // each part's own frame (its pose point)
            var meshCache = new Dictionary<string, MeshModel?>(StringComparer.OrdinalIgnoreCase);
            var meshOf = new Dictionary<string, MeshModel>(StringComparer.Ordinal);
            foreach (var link in robot.Links)
            {
                if (!frame.TryGetValue(link.Name, out var t)) continue;
                bool needed = (link.Name == root.Name && link.HasGeometry) || moved.Contains(link.Name);
                var mesh = LinkMesh(link, baseDir, options.PackagePaths, options.Within, meshCache, result.Notes, out string? color);
                if (mesh == null && !needed) continue;
                WorldObject o;
                if (mesh == null)
                {
                    // A frame a moving joint carries but with nothing to see (a wrist between two axes): a small ball.
                    o = world.AddBody("sphere", 0.01, 0.01, 0.01, Pose(t), options.Material);
                    partFrame[link.Name] = t;
                    o.MassKg = 0.01;
                    o.ModelOrigin = new[] { 0.0, 0.0, 0.0 };
                }
                else
                {
                    // The world rests a model's mesh on its lowest point, centred: the part's pose is moved by as much, so
                    // the mesh stays where the link's frame puts it.
                    var b = mesh.Bounds;
                    var rest = new Vec3((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2, b.Min.Z);
                    meshOf[link.Name] = mesh.Clone();
                    o = world.AddModel(mesh, link.Name, Pose(new Transform3(t.Apply(rest), t.Q)), options.Material);
                    partFrame[link.Name] = new Transform3(t.Apply(rest), t.Q);
                    if (color != null) o.Color = color;
                    o.ModelOrigin = new[] { -rest.X, -rest.Y, -rest.Z };   // [ros] the link's frame in the part's
                }

                o.Link = link.Name;

                o.Name = string.Empty;   // the link's own name (AddModel shortened one with a dot in it), unique in the world
                o.Name = world.UniqueName(link.Name);
                objectOf[link.Name] = o;
                result.Objects.Add(o);
            }

            // [urdf-govde] A base with mass but nothing to see (its mesh file is not there) and nothing round it that is a part:
            // the robot's joints and weight are on it all the same, so it is a part too, a small ball where its mass is.
            var CarrierOf = Carriers(robot, objectOf);
            foreach (var link in new[] { root }.Concat(order.SelectMany(j => robot.Links.Where(l => l.Name == j.Child).Take(1))))
            {
                if (!(link.Mass > 0) || objectOf.ContainsKey(link.Name) || string.Equals(link.Name, "world", StringComparison.OrdinalIgnoreCase) || CarrierOf(link.Name) != null) continue;
                var t = frame[link.Name];
                var o = world.AddBody("sphere", 0.01, 0.01, 0.01, Pose(t), options.Material);
                partFrame[link.Name] = t;
                o.ModelOrigin = new[] { 0.0, 0.0, 0.0 };
                o.Link = link.Name;
                o.Name = string.Empty;
                o.Name = world.UniqueName(link.Name);
                objectOf[link.Name] = o;
                result.Objects.Add(o);
            }

            if (fixedBase && objectOf.TryGetValue(root.Name, out var baseObject)) baseObject.IsStatic = true;

            Weigh(robot, frame, objectOf, partFrame, meshOf, CarrierOf, result.Notes);

            // No part from this link up to the root: what is fixed to it stands where the root does.
            bool Bare(string link)
            {
                for (int guard = 0; guard < 1000; guard++)
                {
                    if (objectOf.ContainsKey(link)) return false;
                    var up = robot.Joints.FirstOrDefault(j => j.Child == link);
                    if (up == null) return true;
                    link = up.Parent;
                }

                return true;
            }

            foreach (var j in order)
            {
                if (!objectOf.TryGetValue(j.Child, out var child)) continue;
                // Joints, parent first; a link with no part of its own passes on the one it is fixed to, and an empty root
                // (base_link over a chassis) the one fixed to it: a wheel on that root turns on the chassis, not on the ground.
                string? parentLink = CarrierOf(j.Parent);
                if (parentLink == j.Child) parentLink = null;
                if (j.Type == "fixed" && (parentLink == null || fixedBase && !objectOf.ContainsKey(root.Name) && Bare(j.Parent)))
                {
                    // Held by the root frame (a "world" link, a base_footprint): the robot's base.
                    if (fixedBase)
                    {
                        child.IsStatic = true;
                    }
                    else if (j.Parent == root.Name && Transform3.AngleBetween(frame[root.Name].Q, frame[j.Child].Q) < 1e-6 && child.ModelOrigin is { Length: 3 } mo)
                    {
                        // [ros] ROS knows a mobile robot by its root (base_footprint, on the ground under base_link): the base
                        // carries that frame for /odom and /tf, robot_state_publisher the rest.
                        var tc = frame[j.Child];
                        var up = tc.Q.InverseRotate(frame[root.Name].P - tc.P);
                        child.ModelOrigin = new[] { mo[0] + up.X, mo[1] + up.Y, mo[2] + up.Z };
                        child.Link = root.Name;
                    }

                    continue;
                }

                var parent = parentLink != null ? objectOf[parentLink] : null;   // null: a joint to the ground
                if (j.Type is "floating" or "planar")
                {
                    result.Notes.Add($"'{j.Name}' ({j.Type}) eklemi serbest bırakıldı.");
                    continue;
                }

                var jf = frame[j.Child];   // the joint frame is the child's frame
                var axis = jf.ApplyVector(j.Axis).Normalized();
                var w = new WorldJoint
                {
                    Id = world.NextId("J"),
                    Name = j.Name,   // [ros] ROS knows it by this name (joint_states, joint_command)
                    ObjectA = child.Id,
                    ObjectB = parent?.Id,
                    Anchor = jf.P,
                    AxisX = axis.X, AxisY = axis.Y, AxisZ = axis.Z
                };
                // A description that names its actuators (ros2_control, transmissions) drives only those, the way they are
                // commanded; the rest turn freely (a caster's swivel and wheel). One that names none drives every moving joint.
                bool actuated = !robot.NamesActuators || robot.Actuated.ContainsKey(j.Name);
                robot.Actuated.TryGetValue(j.Name, out string? mode);
                switch (j.Type)
                {
                    case "revolute":
                    case "continuous":
                        w.Kind = WorldJointKind.Hinge;
                        if (j.Type == "revolute" && j.Lower.HasValue && j.Upper.HasValue && j.Upper >= j.Lower)   // equal: held there
                        {
                            w.Lower = j.Lower.Value * 180 / Math.PI;
                            w.Upper = j.Upper.Value * 180 / Math.PI;
                        }

                        if (!actuated) break;
                        w.Drive = mode == "velocity" || (mode != "position" && j.Type == "continuous") ? WorldJoint.DriveSpeedMode : WorldJoint.DrivePosition;
                        w.DriveForce = j.Effort;
                        w.DriveSpeed = j.Velocity * 180 / Math.PI;
                        // A joint whose zero lies outside its limits starts at the nearest one.
                        if (w.Lower is { } lo && w.Upper is { } hi && w.Drive == WorldJoint.DrivePosition) w.DriveTarget = Math.Max(lo, Math.Min(hi, 0));
                        break;
                    case "prismatic":
                        w.Kind = WorldJointKind.Slider;
                        if (j.Lower.HasValue && j.Upper.HasValue && j.Upper >= j.Lower)
                        {
                            w.Lower = j.Lower.Value;
                            w.Upper = j.Upper.Value;
                        }

                        if (!actuated) break;
                        w.Drive = mode == "velocity" ? WorldJoint.DriveSpeedMode : WorldJoint.DrivePosition;
                        w.DriveForce = j.Effort;
                        w.DriveSpeed = j.Velocity;
                        if (w.Drive == WorldJoint.DrivePosition && w.Lower is { } plo && w.Upper is { } phi) w.DriveTarget = Math.Max(plo, Math.Min(phi, 0));
                        break;
                    default:
                        w.Kind = WorldJointKind.Fixed;
                        break;
                }

                if (j.Friction > 0 && w.Kind != WorldJointKind.Fixed) w.Friction = j.Friction;
                if (j.Damping > 0 && w.Kind != WorldJointKind.Fixed) w.SpringDamping = j.Damping;   // [urdf-kutle] N·m·s/rad or N·s/m, as URDF has it
                world.Joints.Add(w);
                result.Joints.Add(w);
            }

            // A mimic joint follows its master through a motor as strong as its own limit (the linkage that couples them).
            foreach (var j in robot.Joints.Where(x => x.Mimic != null))
            {
                var follower = result.Joints.FirstOrDefault(w => w.Name == j.Name);
                var master = result.Joints.FirstOrDefault(w => w.Name == j.Mimic);
                if (follower == null || follower.Kind == WorldJointKind.Fixed) continue;
                if (master == null || master.Kind == WorldJointKind.Fixed)
                {
                    result.Notes.Add($"'{j.Name}' izlediği '{j.Mimic}' eklemini bulamadı; serbest döner.");
                    continue;
                }

                follower.MimicOf = master.Id;
                follower.MimicFactor = Math.Abs(j.MimicMultiplier - 1) < 1e-12 ? null : j.MimicMultiplier;
                follower.MimicOffset = j.MimicOffset;
                follower.Drive = WorldJoint.DrivePosition;
                if (follower.DriveForce <= 0) follower.DriveForce = j.Effort > 0 ? j.Effort : master.DriveForce;
                if (follower.DriveSpeed <= 0) follower.DriveSpeed = master.DriveSpeed * Math.Abs(j.MimicMultiplier);
            }

            // [ros] The description's sensors ride on the part that carries their link, where the link and their pose put them.
            foreach (var sensor in robot.Sensors)
            {
                if (!frame.TryGetValue(sensor.Link, out var linkFrame) || CarrierOf(sensor.Link) is not { } carrier)
                {
                    result.Notes.Add($"'{sensor.Name}' algılayıcısının bağlantısı '{sensor.Link}' bir parçada değil; alınmadı.");
                    continue;
                }

                var mount = partFrame[carrier].Inverse() * linkFrame * sensor.Pose.ToTransform();
                var (roll, pitch, yaw) = mount.Q.ToEuler();
                var part = objectOf[carrier];
                (part.RobotSensors ??= new List<RobotSensor>()).Add(new RobotSensor
                {
                    Kind = sensor.Kind, Name = sensor.Name, Topic = sensor.Topic, Frame = sensor.Frame, Rate = sensor.Rate,
                    Pose = new[] { mount.P.X, mount.P.Y, mount.P.Z, roll, pitch, yaw },
                    Samples = sensor.Samples, MinAngle = sensor.MinAngle, MaxAngle = sensor.MaxAngle, MinRange = sensor.MinRange, MaxRange = sensor.MaxRange,
                    Noise = sensor.Noise, AccelNoise = sensor.AccelNoise,
                    Layers = sensor.Layers, MinElevation = sensor.MinElevation, MaxElevation = sensor.MaxElevation,
                    Width = sensor.Width, Height = sensor.Height, HorizontalFov = sensor.HorizontalFov, Lens = sensor.Lens, InfoTopic = sensor.InfoTopic, PointsTopic = sensor.PointsTopic, Sound = sensor.Sound
                });
                result.Sensors++;
            }

            // [urdf-kendine] A robot's links do not collide with each other unless its description asks for it (or the caller
            // does): one part told so keeps its whole assembly from colliding with itself; the floor and other objects meet it.
            if (!(options.SelfCollide ?? robot.SelfCollide) && result.Objects.Count > 1)
                result.Objects[0].Parameters[WorldPhysics.AssemblyCollisionKey] = "off";
            return result;
        }

        /// <summary>
        /// [urdf-kutle] Each part's mass, centre of mass and inertia as the description gives them: its own link's and those of
        /// the links with nothing to see that are fixed to it (a battery, a frame that carries the whole chassis' inertia). A
        /// part none of them gives a mass keeps its material's.
        /// </summary>
        private static void Weigh(UrdfRobot robot, Dictionary<string, Transform3> frame, Dictionary<string, WorldObject> objectOf,
            Dictionary<string, Transform3> partFrame, Dictionary<string, MeshModel> meshOf, Func<string, string?> CarrierOf, List<string> notes)
        {
            foreach (var group in robot.Links.Where(l => l.Mass > 0 && frame.ContainsKey(l.Name)).GroupBy(l => CarrierOf(l.Name) ?? string.Empty))
            {
                if (group.Key.Length == 0)
                {
                    foreach (var l in group.Where(l => !string.Equals(l.Name, "world", StringComparison.OrdinalIgnoreCase)))
                        notes.Add($"'{l.Name}' bağlantısının kütlesi ({l.Mass:0.###} kg) bir parçaya bağlı değil; alınmadı.");
                    continue;
                }

                var o = objectOf[group.Key];
                var part = partFrame[group.Key];
                var shares = new List<MassProperties>();
                foreach (var l in group)
                {
                    var at = part.Inverse() * frame[l.Name] * l.InertialOrigin.ToTransform();
                    if (l.Inertia is { } own && own.SymmetricEigen().Values is var v && Math.Min(v.X, Math.Min(v.Y, v.Z)) > 0)
                    {
                        shares.Add(MassProperties.FromTensor(l.Mass, at.P, own.Rotated(at.Q)));
                        continue;
                    }

                    // No tensor a body could have: its shape's, with the mass it was given (about the centre the description names).
                    if (l.Inertia != null) notes.Add($"'{l.Name}': tanımdaki eylemsizlik bir cismin olamaz; biçiminden hesaplandı.");
                    var shape = meshOf.TryGetValue(l.Name, out var mesh) ? MassProperties.FromMeshWithMass(mesh, l.Mass).Inertia : Mat3.Zero;
                    shares.Add(MassProperties.FromTensor(l.Mass, at.P, shape.Rotated((part.Inverse() * frame[l.Name]).Q)));
                }

                double mass = shares.Sum(s => s.Mass);
                var centre = shares.Aggregate(Vec3.Zero, (sum, s) => sum + s.CenterOfMass * (s.Mass / mass));
                var tensor = Mat3.Zero;
                foreach (var s in shares)
                {
                    var r = s.CenterOfMass - centre;
                    tensor += s.Inertia + (Mat3.Identity * r.LengthSquared - Mat3.Outer(r, r)) * s.Mass;
                }

                o.MassKg = mass;
                o.Parameters[WorldPhysics.RigidbodyCentreKey] = WorldPhysics.VectorText(centre);
                WorldPhysics.SetInertia(o, tensor);
            }
        }

        /// <summary>
        /// The part a link moves with: its own, the one it is fixed to, or (a root with nothing to see) the nearest one fixed to
        /// it; null: none. The parts are asked as they are then.
        /// </summary>
        private static Func<string, string?> Carriers(UrdfRobot robot, Dictionary<string, WorldObject> objectOf)
        {
            var above = robot.Joints.GroupBy(j => j.Child, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var below = robot.Joints.Where(j => j.Type == "fixed").GroupBy(j => j.Parent, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            return link =>
            {
                string at = link;
                for (int guard = 0; guard < 1000; guard++)
                {
                    if (objectOf.ContainsKey(at)) return at;
                    if (!above.TryGetValue(at, out var up) || up.Type != "fixed") break;
                    at = up.Parent;
                }

                var queue = new Queue<string>(new[] { at });
                for (int guard = 0; queue.Count > 0 && guard < 1000; guard++)
                {
                    string next = queue.Dequeue();
                    if (objectOf.ContainsKey(next)) return next;
                    if (below.TryGetValue(next, out var fixedTo)) foreach (var j in fixedTo) queue.Enqueue(j.Child);
                }

                return null;
            };
        }

        private static WorldPose Pose(Transform3 t)
        {
            var (roll, pitch, yaw) = t.Q.ToEuler();
            const double deg = 180 / Math.PI;
            return new WorldPose { X = t.P.X, Y = t.P.Y, Z = t.P.Z, Roll = roll * deg, Pitch = pitch * deg, Yaw = yaw * deg };
        }

        /// <summary>A link's shapes as one mesh in its own frame: the visuals, or the collision shapes where no visual can be read.</summary>
        private static MeshModel? LinkMesh(UrdfLink link, string baseDir, List<string> packages, string? within, Dictionary<string, MeshModel?> cache, List<string> notes, out string? color)
        {
            color = null;
            var mesh = Shapes(link.Visuals, link.Name, baseDir, packages, within, cache, notes, ref color, out int missing);
            if (mesh == null || missing > 0)
            {
                string? none = null;
                var collision = Shapes(link.Collisions, link.Name, baseDir, packages, within, cache, notes, ref none, out int missingCollision);
                if (collision != null && (mesh == null || missingCollision == 0))
                {
                    if (mesh != null) notes.Add($"{link.Name}: görsel ağ okunamadı, çarpışma ağı gösteriliyor.");
                    mesh = collision;
                }
            }

            return mesh;
        }

        private static MeshModel? Shapes(List<UrdfShape> shapes, string link, string baseDir, List<string> packages, string? within, Dictionary<string, MeshModel?> cache, List<string> notes, ref string? color, out int missing)
        {
            missing = 0;
            MeshModel? all = null;
            foreach (var s in shapes)
            {
                MeshModel? part = s.Geometry.Kind switch
                {
                    UrdfGeometryKind.Box => MeshModel.CreateBox(s.Geometry.Size),
                    UrdfGeometryKind.Cylinder => MeshModel.CreateCylinder(s.Geometry.Radius, s.Geometry.Length, 32),
                    UrdfGeometryKind.Sphere => MeshModel.CreateSphere(s.Geometry.Radius, 24, 12),
                    _ => MeshFile(s.Geometry, link, baseDir, packages, within, cache, notes)
                };
                if (part == null)
                {
                    missing++;
                    continue;
                }

                var t = s.Origin.ToTransform();
                part.Transform(t.Q, t.P);
                if (s.Rgba is { } c)
                {
                    var mc = MeshColor.FromFloat(c[0], c[1], c[2]);
                    color ??= mc.ToHex();
                    // Each shape in its own material's colour (an orange arm with a graphite hub), unless its file has colours.
                    if (part.TriangleColors == null && part.VertexColors == null) part.TriangleColors = Enumerable.Repeat(mc, part.TriangleCount).ToList();
                }
                if (all == null) all = part;
                else all.Append(part);
            }

            return all;
        }

        private static MeshModel? MeshFile(UrdfGeometry g, string link, string baseDir, List<string> packages, string? within, Dictionary<string, MeshModel?> cache, List<string> notes)
        {
            string file = g.Filename ?? string.Empty;
            string? path = ResolveMesh(file, baseDir, packages, within);
            if (path == null)
            {
                notes.Add($"{link}: ağ dosyası bulunamadı: {file}");
                return null;
            }

            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (!Readable.Contains(ext))
            {
                notes.Add($"{link}: {ext} ağ biçimi okunamıyor ({Path.GetFileName(path)}).");
                return null;
            }

            if (!cache.TryGetValue(path, out var loaded))
            {
                try
                {
                    // URDF meshes are in metres whatever the format (an STL included), then scaled by the element; a COLLADA file
                    // carries its own unit
                    loaded = ext == ".stl" || ext == ".obj" || ext == ".ply"
                        ? MeshModel.Load(path, new MeshLoadOptions { Units = MeshUnits.Meter })
                        : ext == ".dae" ? MeshModel.Load(path)
                        : Libraries.PartModelFiles.LoadMesh(path);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is NotSupportedException || ex is FormatException)
                {
                    notes.Add($"{link}: {Path.GetFileName(path)} okunamadı: {Told.Of(ex).Turkish}");
                    loaded = null;
                }

                cache[path] = loaded;
            }

            if (loaded == null) return null;
            var mesh = loaded.Clone();
            var sc = g.Scale;
            if (Math.Abs(sc.X - 1) > 1e-12 || Math.Abs(sc.Y - 1) > 1e-12 || Math.Abs(sc.Z - 1) > 1e-12)
            {
                for (int i = 0; i < mesh.Vertices.Count; i++)
                {
                    var v = mesh.Vertices[i];
                    mesh.Vertices[i] = new Vec3(v.X * sc.X, v.Y * sc.Y, v.Z * sc.Z);
                }

                if (sc.X * sc.Y * sc.Z < 0) mesh.FlipWinding();
                mesh.Normals = null;
            }

            return mesh;
        }

        /// <summary>A mesh reference's file: <c>package://pkg/…</c>, <c>file://…</c>, or a path relative to the URDF.</summary>
        /// <param name="within">the folder it must lie in; null: anywhere on the description's own computer</param>
        public static string? ResolveMesh(string filename, string baseDir, IEnumerable<string> packages, string? within = null)
        {
            string? Existing(string p) => NamedFile.Find(p, baseDir, within);
            if (string.IsNullOrWhiteSpace(filename)) return null;
            string f = filename.Trim();
            if (f.StartsWith("package://", StringComparison.OrdinalIgnoreCase))
            {
                string rest = f.Substring("package://".Length);
                int slash = rest.IndexOf('/');
                if (slash <= 0) return null;
                string pkg = rest.Substring(0, slash), inside = rest.Substring(slash + 1);
                string? dir = FindPackage(pkg, baseDir, packages);
                // (a package folder the client named may lie on another computer: its own files are looked for from it)
                if (dir != null && NamedFile.Find(Path.Combine(dir, inside.Replace('/', Path.DirectorySeparatorChar)), dir, within) is { } p) return p;
                // Shipped without its package folder: the same path under the URDF's folder, or the file's name next to it.
                return Existing(Path.Combine(baseDir, inside)) ?? Existing(Path.Combine(baseDir, Path.GetFileName(inside)));
            }

            if (f.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                f = f.Substring("file://".Length);
                if (f.Length > 2 && f[0] == '/' && f[2] == ':') f = f.Substring(1);   // file:///C:/…
            }

            if (Path.IsPathRooted(f)) return Existing(f) ?? Existing(Path.Combine(baseDir, Path.GetFileName(f)));
            return Existing(Path.Combine(baseDir, f)) ?? Existing(Path.Combine(baseDir, Path.GetFileName(f)));
        }

        /// <summary>
        /// A ROS package's folder: the given search folders (with two levels of folders in them), then from the URDF's folder up
        /// a folder named so or whose package.xml gives that name, then, when the URDF is in a package itself, the packages
        /// beside it and those of the repositories beside its own, whatever their folders are called.
        /// </summary>
        public static string? FindPackage(string name, string startDir, IEnumerable<string> extra)
        {
            if (name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) return null;   // [ag-yolu] a package has a name, not a path
            foreach (var root in extra)
            {
                string direct = Path.Combine(root, name);
                if (Directory.Exists(direct)) return direct;
                int most = 5000;
                if (NamedPackage(root, name, 2, ref most) is { } found) return found;
            }

            DirectoryInfo? own = null;
            var dir = new DirectoryInfo(Path.GetFullPath(startDir));
            for (int up = 0; dir != null && up < 8; up++, dir = dir.Parent)
            {
                if (string.Equals(dir.Name, name, StringComparison.OrdinalIgnoreCase) || PackageName(dir.FullName) == name) return dir.FullName;
                string sibling = Path.Combine(dir.FullName, name);
                if (Directory.Exists(sibling)) return sibling;
                if (own == null && File.Exists(Path.Combine(dir.FullName, "package.xml"))) own = dir;
            }

            int left = 1500;
            for (int depth = 1; depth <= 2 && own?.Parent != null; depth++)
            {
                own = own.Parent;
                if (NamedPackage(own.FullName, name, depth, ref left) is { } found) return found;
            }

            return null;
        }

        private static string? NamedPackage(string root, string name, int depth, ref int left)
        {
            if (depth < 0 || --left < 0 || !Directory.Exists(root)) return null;
            if (PackageName(root) == name) return root;
            try
            {
                foreach (var d in Directory.EnumerateDirectories(root))
                    if (depth > 0 && !Path.GetFileName(d).StartsWith(".", StringComparison.Ordinal) && NamedPackage(d, name, depth - 1, ref left) is { } found) return found;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
            }

            return null;
        }

        private static string? PackageName(string dir)
        {
            string xml = Path.Combine(dir, "package.xml");
            if (!File.Exists(xml)) return null;
            try
            {
                return XDocument.Load(xml).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value.Trim();
            }
            catch (Exception ex) when (ex is IOException || ex is System.Xml.XmlException)
            {
                return null;
            }
        }
    }
}
