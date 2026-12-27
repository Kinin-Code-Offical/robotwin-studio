using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [l1-l2] A robot placed in a world from its project: the project's Montaj (its board, parts, chassis, joints and cables)
    /// copied in as one linked piece. The world keeps its copy (it opens and runs without the project), and remembers where
    /// it came from and what it was, so a project changed since is noticed and the robot brought up to date in place.
    /// </summary>
    public sealed class WorldRobot
    {
        /// <summary>Its id in the world ("R1"); every object it brought carries it (<see cref="WorldObject.Robot"/>).</summary>
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>The project (.rwproj) whose Montaj this is; read again to bring the robot up to date.</summary>
        public string SourcePath { get; set; } = string.Empty;

        /// <summary>The project's identity (its Montaj's), so a moved project file is still recognised as this robot's.</summary>
        public string? ProjectId { get; set; }

        /// <summary>The Montaj it was copied from, as a SHA-256 of its stable text (<see cref="WorldRobots.HashOf"/>).</summary>
        public string SourceHash { get; set; } = string.Empty;

        /// <summary>Where the Montaj was put: its frame in the world (position m, orientation °), kept for a robot brought up to date.</summary>
        public WorldPose Placement { get; set; } = new WorldPose();
    }

    /// <summary>[l1-l2] A project's Montaj as a robot is made from it, and the hash that tells it changed.</summary>
    public sealed class RobotSource
    {
        public RobotSource(WorldDocument montaj, string hash)
        {
            Montaj = montaj;
            Hash = hash;
        }

        public WorldDocument Montaj { get; }

        public string Hash { get; }
    }

    /// <summary>[l1-l2] A placed robot against its project.</summary>
    public enum RobotLinkState
    {
        /// <summary>The project's Montaj is the one the robot was made from.</summary>
        UpToDate,

        /// <summary>The project's Montaj changed since: the robot can be brought up to date.</summary>
        SourceChanged,

        /// <summary>The project is not where it was (moved, deleted, on another computer): the robot keeps its copy.</summary>
        SourceMissing,

        /// <summary>The file is there but could not be read as a project.</summary>
        SourceUnreadable,

        /// <summary>[calisma-klasoru] The file lies outside the folder an API session may read: not looked at.</summary>
        OutsideWorkspace
    }

    /// <summary>[l1-l2] What bringing a robot up to date did.</summary>
    public sealed class RobotRefresh
    {
        public int Objects { get; set; }

        /// <summary>Its objects that are new in the project's Montaj.</summary>
        public int Added { get; set; }

        /// <summary>Its objects the project's Montaj no longer has.</summary>
        public int Removed { get; set; }

        /// <summary>Joints and cables made in the world between the robot and the world (a bolt to a table, a supply's cable), kept.</summary>
        public int KeptLinks { get; set; }

        /// <summary>[ui-gecersiz] Values changed in the world on the robot's parts (a heavier battery, another material), kept.</summary>
        public int KeptOverrides { get; set; }

        /// <summary>Those whose part of the robot is gone: their names, dropped.</summary>
        public List<string> Dropped { get; } = new List<string>();
    }

    public static class WorldRobots
    {
        /// <summary>The robots in a world (an empty list when it has none).</summary>
        public static IReadOnlyList<WorldRobot> Of(WorldDocument w) => (IReadOnlyList<WorldRobot>?)w.Robots ?? Array.Empty<WorldRobot>();

        public static WorldRobot? Find(WorldDocument w, string id) =>
            w.Robots?.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>The objects a robot brought.</summary>
        public static List<WorldObject> ObjectsOf(WorldDocument w, string robotId) =>
            w.Objects.Where(o => string.Equals(o.Robot, robotId, StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>
        /// A Montaj's content as a SHA-256 of its stable text (Formats/ProjectDiff.cs), its preview and screen layout left out:
        /// the same Montaj saved again hashes the same, a moved part or a changed value does not.
        /// </summary>
        public static string HashOf(WorldDocument montaj)
        {
            var preview = montaj.Preview;
            var settings = montaj.Settings;
            try
            {
                montaj.Preview = null;
                montaj.Settings = null;
                // the manifests out too (its own and its boards'): when it was made and by which version is not what it is
                return ProjectText.Sha256(Encoding.UTF8.GetBytes(WithoutManifests(ProjectText.Canonical(montaj.ToBytes()))));
            }
            finally
            {
                montaj.Preview = preview;
                montaj.Settings = settings;
            }
        }

        /// <summary>A board's project as a SHA-256 of its stable text, its Montaj, preview, screen layout and manifest left out.</summary>
        public static string PackageHash(ProjectPackage package)
        {
            var (montaj, preview, settings) = (package.Montaj, package.Preview, package.Settings);
            try
            {
                package.Montaj = null;
                package.Preview = null;
                package.Settings = null;
                return ProjectText.Sha256(Encoding.UTF8.GetBytes(WithoutManifests(ProjectText.Canonical(package.ToBytes()))));
            }
            finally
            {
                (package.Montaj, package.Preview, package.Settings) = (montaj, preview, settings);
            }
        }

        /// <summary>
        /// [l1-l2] A board placed on its own (from the Boards tab) against the project it was copied from: the world's copy
        /// and the project's file compared. Not for a robot's board (its robot follows the whole Montaj).
        /// </summary>
        public static RobotLinkState DesignState(WorldDesign design, out ProjectPackage? source)
        {
            source = null;
            if (string.IsNullOrEmpty(design.SourcePath) || !File.Exists(design.SourcePath)) return RobotLinkState.SourceMissing;
            try
            {
                source = ProjectPackage.Load(design.SourcePath!);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                return RobotLinkState.SourceUnreadable;
            }

            return PackageHash(source) == PackageHash(design.Package) ? RobotLinkState.UpToDate : RobotLinkState.SourceChanged;
        }

        /// <summary>The boards placed on their own whose projects are known (a robot's boards and the world's own designs left out).</summary>
        public static List<WorldDesign> LinkedDesigns(WorldDocument world) =>
            world.Designs.Where(d => !string.IsNullOrEmpty(d.SourcePath)
                                     && world.Objects.Any(o => o.DesignId == d.Id)
                                     && world.Objects.Where(o => o.DesignId == d.Id).All(o => o.Robot == null)).ToList();

        /// <summary>
        /// [l1-l2] A board brought up to date from its project: every copy of it in the world takes the project's circuit,
        /// PCB and code where it stands; a cable to a part the board no longer has is dropped and named.
        /// </summary>
        public static List<string> RefreshDesign(WorldDocument world, WorldDesign design, ProjectPackage source)
        {
            var copy = ProjectPackage.FromBytes(source.ToBytes());
            copy.Montaj = null;   // as WorldDocument.AddDesign: a board inside a world does not carry its project's Montaj
            design.Package = copy;
            if (!string.IsNullOrWhiteSpace(copy.Schematic.Title)) design.Name = copy.Schematic.Title;
            var boards = new HashSet<string>(world.Objects.Where(o => o.DesignId == design.Id).Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            var dropped = new List<string>();
            bool Gone(CableEnd end)
            {
                if (!boards.Contains(end.ObjectId)) return false;
                int dot = end.Pin.IndexOf('.');
                string refDes = dot > 0 ? end.Pin.Substring(0, dot) : end.Pin;
                return copy.Schematic.FindPart(refDes) == null;
            }

            foreach (var c in world.Cables.Where(c => Gone(c.A) || Gone(c.B)).ToList())
            {
                world.Cables.Remove(c);
                dropped.Add(string.IsNullOrEmpty(c.Name) ? c.Id : c.Name);
            }

            return dropped;
        }

        private static string WithoutManifests(string canonical)
        {
            var kept = new StringBuilder();
            int skipAbove = -1;
            foreach (var line in canonical.Split('\n'))
            {
                int indent = line.Length - line.TrimStart(' ').Length;
                string head = line.TrimStart(' ');
                if (head.StartsWith("=== ", StringComparison.Ordinal))
                {
                    if (skipAbove >= 0 && indent <= skipAbove) skipAbove = -1;
                    if (skipAbove < 0 && head.EndsWith("manifest.json ===", StringComparison.Ordinal)) skipAbove = indent;
                }
                else if (skipAbove >= 0 && indent < skipAbove)
                {
                    skipAbove = -1;
                }

                if (skipAbove < 0) kept.Append(line).Append('\n');
            }

            return kept.ToString();
        }

        /// <summary>A project's Montaj: the one saved with it, else one put together from its circuit and PCB as the Montaj page would.</summary>
        public static WorldDocument MontajOf(ProjectPackage package, PartLibrary library, string? path = null) => SourceOf(package, library, path).Montaj;

        /// <summary>
        /// A project's Montaj and what it is made from: a saved Montaj brought up to its circuit as the Montaj page does when it
        /// opens (a circuit changed since reaches the robot) and hashed; a project without one hashed before it is put together
        /// (a project saved before identities gets new ones each time it is read, so its Montaj never hashes the same twice).
        /// </summary>
        public static RobotSource SourceOf(ProjectPackage package, PartLibrary library, string? path = null)
        {
            package.RegisterParts(library);   // [parca-al-api] the parts the project brings stand in its Montaj too
            if (package.Montaj != null)
            {
                var saved = WorldDocument.FromBytes(package.Montaj);
                if (!string.IsNullOrEmpty(saved.ProjectId) && string.Equals(saved.ProjectId, package.Schematic.ProjectId, StringComparison.OrdinalIgnoreCase))
                    ProjectAssembly.Sync(saved, package, library, path);
                return new RobotSource(saved, HashOf(saved));
            }

            string hash = "circuit:" + PackageHash(package);
            return new RobotSource(ProjectAssembly.Build(package, library, path), hash);
        }

        /// <summary>
        /// [bos-yer] Where a Montaj asked for at <paramref name="at"/> goes with nothing of it inside what stands there: the
        /// nearest free place straight along x or y, a little apart (put into another assembly, the two were thrown apart or
        /// jammed as soon as the world ran). The ground's flat props are stood on, not gone round.
        /// </summary>
        public static WorldPose FreePlace(WorldDocument world, WorldDocument montaj, PartLibrary library, WorldPose at, AssemblyGeometry? geometry = null, double gap = 0.03)
        {
            var free = at.Clone();
            if (montaj.Objects.Count == 0 || ProjectAssembly.Extent(montaj, library, montaj.Objects) is not { } own) return free;
            double cx = (montaj.Objects.Min(o => o.Pose.X) + montaj.Objects.Max(o => o.Pose.X)) / 2;
            double cy = (montaj.Objects.Min(o => o.Pose.Y) + montaj.Objects.Max(o => o.Pose.Y)) / 2;
            var q = Quat.FromAxisAngle(Vec3.UnitZ, at.Yaw * Math.PI / 180);
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
            foreach (double x in new[] { own.Min.X, own.Max.X })
            foreach (double y in new[] { own.Min.Y, own.Max.Y })
            {
                var c = q.Rotate(new Vec3(x - cx, y - cy, 0));
                (x0, x1) = (Math.Min(x0, at.X + c.X), Math.Max(x1, at.X + c.X));
                (y0, y1) = (Math.Min(y0, at.Y + c.Y), Math.Max(y1, at.Y + c.Y));
            }

            var (dx, dy) = Aside(world, library, world.Objects, (x0, x1, y0, y1, at.Z + own.Min.Z, at.Z + own.Max.Z), at.Z, geometry, gap);
            free.X += dx;
            free.Y += dy;
            return free;
        }

        /// <summary>
        /// [bos-yer] Moves what was just added (<paramref name="added"/>, together, with the joints between them and the points
        /// their behaviours name) clear of everything that stood there: the shortest way straight along x or y. Left alone when
        /// it is joined to something there. Returns whether it moved.
        /// </summary>
        public static bool StandClear(WorldDocument world, PartLibrary library, IReadOnlyCollection<WorldObject> added, AssemblyGeometry? geometry = null, double gap = 0.02)
        {
            if (added.Count == 0) return false;
            var ids = new HashSet<string>(added.Select(o => o.Id), StringComparer.Ordinal);
            if (world.Joints.Any(j => j.ObjectB != null && ids.Contains(j.ObjectA) != ids.Contains(j.ObjectB))) return false;
            if (ProjectAssembly.Extent(world, library, added, geometry) is not { } own) return false;
            var others = world.Objects.Where(o => !ids.Contains(o.Id));
            var (dx, dy) = Aside(world, library, others, (own.Min.X, own.Max.X, own.Min.Y, own.Max.Y, own.Min.Z, own.Max.Z), own.Min.Z, geometry, gap);
            if (dx == 0 && dy == 0) return false;
            foreach (var o in added)
            {
                o.Pose.X += dx;
                o.Pose.Y += dy;
            }

            var by = new Vec3(dx, dy, 0);
            foreach (var j in world.Joints)
                if (ids.Contains(j.ObjectA) && j.Anchor is { } a) j.Anchor = a + by;
            foreach (var b in world.Sdk.Behaviors)
                if (b.ObjectId != null && ids.Contains(b.ObjectId)) WorldBelongings.Move(b, p => p + by, d => d);
            return true;
        }

        /// <summary>The shortest shift along x or y that takes a box out of what stands at its height; the floor's flat props are stood on.</summary>
        private static (double Dx, double Dy) Aside(WorldDocument world, PartLibrary library, IEnumerable<WorldObject> others,
            (double X0, double X1, double Y0, double Y1, double Z0, double Z1) box, double floor, AssemblyGeometry? geometry, double gap)
        {
            var (x0, x1, y0, y1, z0, z1) = box;
            var alongX = new List<(double Lo, double Hi)>();
            var alongY = new List<(double Lo, double Hi)>();
            foreach (var o in others)
            {
                if (ProjectAssembly.Extent(world, library, new[] { o }, geometry) is not { } b) continue;
                if (b.Max.Z <= z0 + 1e-6 || b.Min.Z >= z1 - 1e-6) continue;
                if (WorldBuilding.IsProp(o) && b.Max.Z < floor + 0.02) continue;
                if (b.Min.Y < y1 + gap && b.Max.Y > y0 - gap) alongX.Add((b.Min.X - gap, b.Max.X + gap));
                if (b.Min.X < x1 + gap && b.Max.X > x0 - gap) alongY.Add((b.Min.Y - gap, b.Max.Y + gap));
            }

            double dx = Nearest(alongX, x0, x1), dy = Nearest(alongY, y0, y1);
            return Math.Abs(dx) <= Math.Abs(dy) ? (dx, 0) : (0, dy);
        }

        /// <summary>The smallest shift that takes the span out of all the taken ones (either way along the line).</summary>
        private static double Nearest(List<(double Lo, double Hi)> taken, double lo, double hi)
        {
            double up = 0, down = 0;
            foreach (var (a, b) in taken.OrderBy(t => t.Lo))
                if (a < hi + up - 1e-9 && b > lo + up + 1e-9) up = b - lo;
            foreach (var (a, b) in taken.OrderByDescending(t => t.Hi))
                if (a < hi + down - 1e-9 && b > lo + down + 1e-9) down = a - hi;
            return up <= -down ? up : down;
        }

        /// <summary>
        /// Places a project's Montaj in the world as a robot: everything in it copied with new ids, turned by
        /// <paramref name="at"/>'s yaw about the Montaj's middle and put with that middle at <paramref name="at"/> (its height
        /// added to the Montaj's own), the joints' anchors and axes with it.
        /// </summary>
        public static WorldRobot Place(WorldDocument world, WorldDocument montaj, string sourcePath, WorldPose at, string? name = null, string? sourceHash = null)
        {
            var objects = montaj.Objects;
            double cx = objects.Count > 0 ? (objects.Min(o => o.Pose.X) + objects.Max(o => o.Pose.X)) / 2 : 0;
            double cy = objects.Count > 0 ? (objects.Min(o => o.Pose.Y) + objects.Max(o => o.Pose.Y)) / 2 : 0;
            // the frame: the Montaj's middle goes to at, turned by its yaw; T(p) = q·(p − c) + at
            var q = Quat.FromAxisAngle(Vec3.UnitZ, at.Yaw * Math.PI / 180);
            var t = new Vec3(at.X, at.Y, at.Z) - q.Rotate(new Vec3(cx, cy, 0));
            var robot = new WorldRobot
            {
                Id = NextRobotId(world),
                Name = UniqueRobotName(world, string.IsNullOrWhiteSpace(name) ? Title(montaj) : name!.Trim()),
                SourcePath = Path.GetFullPath(sourcePath),
                ProjectId = montaj.ProjectId,
                SourceHash = sourceHash ?? HashOf(montaj),
                Placement = PoseOf(t, q),
            };
            (world.Robots ??= new List<WorldRobot>()).Add(robot);
            CopyIn(world, montaj, robot, t, q);
            return robot;
        }

        /// <summary>
        /// [b48-ikinci-kart] A circuit project put into a world. One board (or none laid out yet): one object with the whole circuit on
        /// it. Several boards: the project's assembly, every board an object with the harness between them (one object showed the main
        /// board only), linked to the project when it has a file. Returns what was put in, the main board first.
        /// </summary>
        public static List<WorldObject> PlaceProject(WorldDocument world, ProjectPackage package, PartLibrary library, string? path, WorldPose at)
        {
            var s = package.Schematic;
            var boards = Design.MultiBoard.Names(s);
            if (boards.Count < 2 || !boards.Any(n => Design.MultiBoard.Existing(s, n)?.Components.Count > 0))
                return new List<WorldObject> { world.AddBoard(world.AddDesign(package, path), at) };
            var source = SourceOf(package, library, path);
            var robot = Place(world, source.Montaj, path ?? "proje" + RobotWinFormats.ProjectExtension, at, sourceHash: source.Hash);
            var objects = ObjectsOf(world, robot.Id).OrderBy(o => o.Kind == WorldObjectKind.Board ? 0 : 1).ToList();
            if (path == null) Unlink(world, robot.Id);   // a project without a file has nothing to follow
            return objects;
        }

        /// <summary>
        /// [l6] A robot's source read from its file: a circuit project (its Montaj) or a robot document of its own, a world file
        /// that is a Montaj (it may take boards from several projects; they stay linked to theirs).
        /// </summary>
        public static RobotSource SourceOfFile(string path, PartLibrary library)
        {
            if (string.Equals(Path.GetExtension(path), RobotWinFormats.WorldExtension, StringComparison.OrdinalIgnoreCase))
            {
                var robot = WorldDocument.Load(path);
                if (!robot.IsAssembly) throw new InvalidDataException("'" + Path.GetFileName(path) + "' bir robot belgesi değil (Montaj olmayan bir dünya)");
                return new RobotSource(robot, HashOf(robot));
            }

            return SourceOf(ProjectPackage.Load(path), library, path);
        }

        /// <summary>[l6] Whether a world file is a robot document (a Montaj of its own), without keeping it.</summary>
        public static bool IsRobotFile(string path)
        {
            try
            {
                return string.Equals(Path.GetExtension(path), RobotWinFormats.WorldExtension, StringComparison.OrdinalIgnoreCase) && WorldDocument.Load(path).IsAssembly;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                return false;
            }
        }

        /// <summary>Where a robot stands against its source (a project or a robot document, read from its path; nothing is changed).</summary>
        public static RobotLinkState StateOf(WorldRobot robot, PartLibrary library, out RobotSource? source)
        {
            source = null;
            if (string.IsNullOrEmpty(robot.SourcePath) || !File.Exists(robot.SourcePath)) return RobotLinkState.SourceMissing;
            try
            {
                source = SourceOfFile(robot.SourcePath, library);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                return RobotLinkState.SourceUnreadable;
            }

            return source.Hash == robot.SourceHash ? RobotLinkState.UpToDate : RobotLinkState.SourceChanged;
        }

        /// <summary>
        /// Brings a robot up to date from its project's Montaj: its objects, joints and cables are the Montaj's again, where the
        /// robot stands in the world is kept (found by an object both have, the board first; else the robot's placement), and
        /// joints and cables made between the robot and the world are kept on the same parts — dropped, and named, when a
        /// part is gone.
        /// </summary>
        public static RobotRefresh Refresh(WorldDocument world, WorldRobot robot, RobotSource source) => Refresh(world, robot, source.Montaj, source.Hash);

        public static RobotRefresh Refresh(WorldDocument world, WorldRobot robot, WorldDocument montaj, string? sourceHash = null)
        {
            var report = new RobotRefresh();
            var old = ObjectsOf(world, robot.Id);
            var oldIds = new HashSet<string>(old.Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            var partOf = old.Where(o => o.RobotPart != null).ToDictionary(o => o.Id, o => o.RobotPart!, StringComparer.OrdinalIgnoreCase);

            // where it stands now: an object in both, the board (or the heaviest-looking) first
            var t = robot.Placement.Position;
            var q = robot.Placement.Orientation;
            var anchor = old.Where(o => o.RobotPart != null && montaj.Find(o.RobotPart) != null)
                .OrderByDescending(o => o.Kind == WorldObjectKind.Board).ThenByDescending(o => o.SizeX * o.SizeY * o.SizeZ).FirstOrDefault();
            if (anchor != null)
            {
                var m = montaj.Find(anchor.RobotPart)!;
                q = (anchor.Pose.Orientation * m.Pose.Orientation.Conjugate).Normalized();
                t = anchor.Pose.Position - q.Rotate(m.Pose.Position);
            }

            // what was made in the world on the robot (a bolt to a table, a supply's cable): not its own copies, touching it
            bool Inside(string? id) => id != null && oldIds.Contains(id);
            bool Own(string? tag) => string.Equals(tag, robot.Id, StringComparison.OrdinalIgnoreCase);
            var keptJoints = world.Joints.Where(j => !Own(j.Robot) && (Inside(j.ObjectA) || Inside(j.ObjectB))).ToList();
            var keptCables = world.Cables.Where(c => !Own(c.Robot) && (Inside(c.A.ObjectId) || Inside(c.B.ObjectId))).ToList();
            var keptMates = (world.Mates ?? new List<WorldMate>()).Where(m => !Own(m.Robot) && (Inside(m.A.Object) || Inside(m.B.Object))).ToList();
            var keptRopes = (world.Ropes ?? new List<WorldRope>()).Where(r => !Own(r.Robot) && WorldReferences.PartsOf(r).Any(Inside)).ToList();
            var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // its joints, by the parts they hold
            foreach (var j in world.Joints.Where(j => Own(j.Robot)))
                if (partOf.TryGetValue(j.ObjectA, out var held)) links[j.Id] = held + "|" + (j.ObjectB != null && partOf.TryGetValue(j.ObjectB, out var by) ? by : j.ObjectB) + "|" + j.Kind;
            var keptLoads = (world.Loads ?? new List<TimedLoad>()).Where(l => !Own(l.Robot) && l.OfJoint && links.ContainsKey(l.Target)).ToList();
            world.Ropes?.RemoveAll(r => Own(r.Robot) || keptRopes.Contains(r));

            // the old copy out (its own joints, cables, mates and couplings with it), the Montaj in again
            // [ui-gecersiz] the values changed in the world on its parts, to keep on the new copy's same parts
            var overrides = old.Where(o => o.RobotPart != null).ToDictionary(o => o.RobotPart!, o => Overrides(o), StringComparer.OrdinalIgnoreCase);
            // what its Montaj brought in the world's lists goes with it; what else names one of its parts waits for the new copy's id
            // [b41-montaj-eksiksiz] under a name no object has: the new ids may be the old ones in another order
            const string Waiting = "~";
            TakeOwn(world, robot.Id);
            WorldBelongings.Renumber(world, old.ToDictionary(o => o.Id, o => Waiting + o.Id, StringComparer.OrdinalIgnoreCase));
            world.TakeOut(old);
            world.Joints.AddRange(keptJoints.Where(j => !world.Joints.Contains(j)));
            world.Cables.AddRange(keptCables.Where(c => !world.Cables.Contains(c)));
            if (keptMates.Count > 0) (world.Mates ??= new List<WorldMate>()).AddRange(keptMates.Where(m => !world.Mates.Contains(m)));
            var map = CopyIn(world, montaj, robot, t, q);

            // [kopya-baglar] what names one of its parts names the new copy's: a controller paired with its board, a camera's host, a constraint
            var moved = partOf.Where(p => map.ContainsKey(p.Value)).ToDictionary(p => p.Key, p => map[p.Value], StringComparer.OrdinalIgnoreCase);
            var were = old.ToDictionary(o => Waiting + o.Id, o => o.Name, StringComparer.OrdinalIgnoreCase);
            WorldBelongings.Renumber(world, moved.ToDictionary(p => Waiting + p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase), id => id.StartsWith(Waiting, StringComparison.Ordinal),
                id => were.TryGetValue(id, out var name) ? name : null);
            foreach (var o in ObjectsOf(world, robot.Id))
            {
                if (o.RobotPart == null || !overrides.TryGetValue(o.RobotPart, out var changed)) continue;
                foreach (var c in changed)
                {
                    string now = c.Now;
                    if (c.Field.StartsWith("param:", StringComparison.Ordinal) && WorldReferences.IsReference(c.Field.Substring(6)))
                    {
                        if (WorldReferences.Renewed(now, moved) is { } renewed) now = renewed;
                        else if (oldIds.Contains(WorldReferences.IdOf(now))) continue;   // the part it named is no longer on the robot
                    }

                    Apply(o, c.Field, now);
                    report.KeptOverrides++;
                }
            }

            robot.Placement = PoseOf(t, q);
            robot.SourceHash = sourceHash ?? HashOf(montaj);
            robot.ProjectId = montaj.ProjectId ?? robot.ProjectId;

            var fresh = ObjectsOf(world, robot.Id);
            report.Objects = fresh.Count;
            var oldParts = new HashSet<string>(partOf.Values, StringComparer.OrdinalIgnoreCase);
            report.Added = fresh.Count(o => o.RobotPart != null && !oldParts.Contains(o.RobotPart));
            report.Removed = partOf.Values.Count(p => !map.ContainsKey(p));

            // those onto the new copy's same parts; one whose part is gone is dropped and named
            bool Moved(ref string id)
            {
                if (!Inside(id)) return true;
                if (!partOf.TryGetValue(id, out var part) || !map.TryGetValue(part, out var now)) return false;
                id = now;
                return true;
            }

            foreach (var j in keptJoints)
            {
                string a = j.ObjectA, b = j.ObjectB ?? string.Empty;
                if (Moved(ref a) && Moved(ref b))
                {
                    j.ObjectA = a;
                    if (j.ObjectB != null) j.ObjectB = b;
                    report.KeptLinks++;
                }
                else
                {
                    world.Joints.Remove(j);
                    report.Dropped.Add(string.IsNullOrEmpty(j.Name) ? j.Id : j.Name!);
                }
            }

            foreach (var c in keptCables)
            {
                string a = c.A.ObjectId, b = c.B.ObjectId;
                if (Moved(ref a) && Moved(ref b))
                {
                    c.A.ObjectId = a;
                    c.B.ObjectId = b;
                    report.KeptLinks++;
                }
                else
                {
                    world.Cables.Remove(c);
                    report.Dropped.Add(string.IsNullOrEmpty(c.Name) ? c.Id : c.Name);
                }
            }

            foreach (var m in keptMates)
            {
                string a = m.A.Object, b = m.B.Object;
                if (Moved(ref a) && Moved(ref b))
                {
                    m.A.Object = a;
                    m.B.Object = b;
                    report.KeptLinks++;
                }
                else
                {
                    world.Mates!.Remove(m);
                    report.Dropped.Add(m.Id);
                }
            }

            foreach (var r in keptRopes)
            {
                string a = r.A.ObjectId, b = r.B.ObjectId;
                var round = r.Wraps.Select(w => w.ObjectId).ToList();
                bool all = Moved(ref a) && Moved(ref b);
                for (int i = 0; i < round.Count && all; i++)
                {
                    string w = round[i];
                    all = Moved(ref w);
                    round[i] = w;
                }

                if (!all)
                {
                    report.Dropped.Add(string.IsNullOrEmpty(r.Name) ? r.Id : r.Name);
                    continue;
                }

                (r.A.ObjectId, r.B.ObjectId) = (a, b);
                for (int i = 0; i < round.Count; i++) r.Wraps[i].ObjectId = round[i];
                (world.Ropes ??= new List<WorldRope>()).Add(r);
                report.KeptLinks++;
            }

            foreach (var l in keptLoads)
            {
                // (a load on one of its joints made in the world: onto the joint between the same parts)
                string link = links[l.Target];
                var now = world.Joints.FirstOrDefault(j => Own(j.Robot) && moved.Any(p => p.Value == j.ObjectA && link.StartsWith(partOf[p.Key] + "|", StringComparison.OrdinalIgnoreCase))
                                                           && link.EndsWith("|" + j.Kind, StringComparison.Ordinal)
                                                           && link.Contains("|" + (j.ObjectB == null ? string.Empty : moved.FirstOrDefault(p => p.Value == j.ObjectB).Key is { } k ? partOf[k] : "?") + "|", StringComparison.OrdinalIgnoreCase));
                if (now == null) continue;
                l.Target = now.Id;
                l.When?.Rename(id => moved.TryGetValue(id.TrimStart('~'), out var part) ? part : null);
                (world.Loads ??= new List<TimedLoad>()).Add(l);
            }

            if (world.Mates is { Count: 0 }) world.Mates = null;
            if (world.Ropes is { Count: 0 }) world.Ropes = null;
            return report;
        }

        /// <summary>Takes a robot out of the world: its objects (their joints and cables with them) and its record.</summary>
        public static int Remove(WorldDocument world, string robotId)
        {
            var objects = ObjectsOf(world, robotId);
            world.Remove(objects);
            TakeOwn(world, robotId);
            world.Robots?.RemoveAll(r => string.Equals(r.Id, robotId, StringComparison.OrdinalIgnoreCase));
            if (world.Robots is { Count: 0 }) world.Robots = null;
            return objects.Count;
        }

        /// <summary>
        /// Leaves the robot's objects in the world as its own, no longer following the project (Unity's "unpack prefab"):
        /// they lose their robot, the record goes.
        /// </summary>
        public static int Unlink(WorldDocument world, string robotId)
        {
            var objects = ObjectsOf(world, robotId);
            foreach (var o in objects)
            {
                o.Robot = null;
                o.RobotPart = null;
            }

            bool Own(string? tag) => string.Equals(tag, robotId, StringComparison.OrdinalIgnoreCase);
            foreach (var j in world.Joints.Where(j => Own(j.Robot))) j.Robot = null;
            foreach (var c in world.Cables.Where(c => Own(c.Robot))) c.Robot = null;
            foreach (var m in (world.Mates ?? new List<WorldMate>()).Where(m => Own(m.Robot))) m.Robot = null;
            foreach (var r in (world.Ropes ?? new List<WorldRope>()).Where(r => Own(r.Robot))) r.Robot = null;
            foreach (var l in (world.Loads ?? new List<TimedLoad>()).Where(l => Own(l.Robot))) l.Robot = null;
            foreach (var b in world.Sdk.Behaviors.Where(b => Own(b.Robot))) b.Robot = null;
            foreach (var a in world.Sdk.ObjectAero.Where(a => Own(a.Robot))) a.Robot = null;
            foreach (var f in world.Sdk.Fields.Where(f => Own(f.Robot))) f.Robot = null;
            foreach (var s in (world.Sensors ?? new List<System.Text.Json.Nodes.JsonObject>()).Where(s => Own((string?)s["robot"]))) s.Remove("robot");
            world.Robots?.RemoveAll(r => string.Equals(r.Id, robotId, StringComparison.OrdinalIgnoreCase));
            if (world.Robots is { Count: 0 }) world.Robots = null;
            return objects.Count;
        }

        // ------------------------------------------------------------------ overrides

        /// <summary>[ui-gecersiz] One value of a robot's part changed in the world: the field, the robot's value, the world's.</summary>
        public readonly struct Override
        {
            public Override(string field, string robot, string now)
            {
                Field = field;
                Robot = robot;
                Now = now;
            }

            public string Field { get; }

            public string Robot { get; }

            public string Now { get; }
        }

        /// <summary>The values of an object a robot's part is compared by.</summary>
        public static Dictionary<string, string> Comparable(WorldObject o)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["name"] = o.Name,
                ["material"] = o.Material,
                ["mass"] = o.MassKg is double m ? m.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : string.Empty,
                ["static"] = o.IsStatic ? "true" : "false",
                ["color"] = o.Color ?? string.Empty,
            };
            foreach (var kv in o.Parameters) d["param:" + kv.Key] = kv.Value;
            return d;
        }

        /// <summary>The values of a robot's part the world changed (none for the world's own objects).</summary>
        public static List<Override> Overrides(WorldObject o)
        {
            var list = new List<Override>();
            if (o.Robot == null || o.RobotBase == null) return list;
            var now = Comparable(o);
            foreach (var key in now.Keys.Union(o.RobotBase.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                string a = o.RobotBase.TryGetValue(key, out var x) ? x : string.Empty, b = now.TryGetValue(key, out var y) ? y : string.Empty;
                if (!string.Equals(a, b, StringComparison.Ordinal)) list.Add(new Override(key, a, b));
            }

            return list;
        }

        /// <summary>[ui-gecersiz] Puts a robot's part back as its robot brought it: one field, or every one changed.</summary>
        public static int Revert(WorldObject o, string? field = null)
        {
            if (o.RobotBase == null) return 0;
            int n = 0;
            foreach (var c in Overrides(o))
            {
                if (field != null && !string.Equals(field, c.Field, StringComparison.Ordinal)) continue;
                Apply(o, c.Field, c.Robot);
                n++;
            }

            return n;
        }

        /// <summary>Sets one compared field of an object ("param:x" empty: the parameter taken off).</summary>
        public static void Apply(WorldObject o, string field, string value)
        {
            switch (field)
            {
                case "name":
                    if (value.Length > 0) o.Name = value;
                    break;
                case "material":
                    if (value.Length > 0) o.Material = value;
                    break;
                case "mass":
                    o.MassKg = double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double m) ? m : (double?)null;
                    break;
                case "static":
                    o.IsStatic = value == "true";
                    break;
                case "color":
                    o.Color = value.Length > 0 ? value : null;
                    break;
                default:
                    if (!field.StartsWith("param:", StringComparison.Ordinal)) break;
                    string key = field.Substring(6);
                    if (value.Length == 0) o.Parameters.Remove(key);
                    else o.Parameters[key] = value;
                    break;
            }
        }

        // ------------------------------------------------------------------ copying

        /// <summary>[kopya-baglar] A robot copied whole in the world: another one from the same project, moved. Returns its id.</summary>
        internal static string AddCopy(WorldDocument world, WorldRobot robot, Vec3 offset)
        {
            var at = robot.Placement.Clone();
            at.X += offset.X;
            at.Y += offset.Y;
            at.Z += offset.Z;
            var copy = new WorldRobot
            {
                Id = NextRobotId(world), Name = UniqueRobotName(world, robot.Name), SourcePath = robot.SourcePath, ProjectId = robot.ProjectId,
                SourceHash = robot.SourceHash, Placement = at
            };
            (world.Robots ??= new List<WorldRobot>()).Add(copy);
            return copy.Id;
        }

        /// <summary>[kopya-baglar] A copied part's base: what its original has changed in the world is changed on the copy too, its new name and ids are not.</summary>
        internal static void KeepBase(WorldObject copy, WorldObject original, IReadOnlyDictionary<string, string> ids)
        {
            copy.RobotBase = Comparable(copy);
            foreach (var c in Overrides(original))
            {
                bool param = c.Field.StartsWith("param:", StringComparison.Ordinal);
                string was = param && WorldReferences.IsReference(c.Field.Substring(6)) ? WorldReferences.Renewed(c.Robot, ids) ?? c.Robot : c.Robot;
                if (param && was.Length == 0) copy.RobotBase.Remove(c.Field);
                else copy.RobotBase[c.Field] = was;
            }
        }

        /// <summary>[b41-montaj-eksiksiz] Takes out what a robot brought in the world's lists: its loads, behaviours, air settings, fields and sensors.</summary>
        private static void TakeOwn(WorldDocument world, string robotId)
        {
            bool Own(string? tag) => string.Equals(tag, robotId, StringComparison.OrdinalIgnoreCase);
            world.Loads?.RemoveAll(l => Own(l.Robot));
            if (world.Loads is { Count: 0 }) world.Loads = null;
            world.Sdk.Behaviors.RemoveAll(b => Own(b.Robot));
            world.Sdk.ObjectAero.RemoveAll(a => Own(a.Robot));
            world.Sdk.Fields.RemoveAll(f => Own(f.Robot));
            world.Sensors?.RemoveAll(s => Own((string?)s["robot"]));
            if (world.Sensors is { Count: 0 }) world.Sensors = null;
        }

        /// <summary>The Montaj's objects, boards, parts, joints, cables, couplings, mates and what belongs to them into the world through T(p) = q·p + t; its ids → the new ones.</summary>
        private static Dictionary<string, string> CopyIn(WorldDocument world, WorldDocument montaj, WorldRobot robot, Vec3 t, Quat q)
        {
            using var names = world.BeginAdding();
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var designs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in montaj.Parts)
                if (world.Parts.All(p => !string.Equals(p.Id, part.Id, StringComparison.OrdinalIgnoreCase))) world.Parts.Add(part);

            // [b41-montaj-eksiksiz] what belongs to its parts, as a paste takes it: loads, sensors, behaviours, air, materials, friction
            var own = new WorldFragment();
            own.TakeBelongings(montaj, montaj.Objects, new HashSet<string>(montaj.Objects.Select(o => o.Id), StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(montaj.Joints.Select(j => j.Id), StringComparer.OrdinalIgnoreCase));
            own.TakeWholes(montaj);
            var materials = own.BringMaterials(world);
            foreach (var src in montaj.Objects)
            {
                var o = src.Clone();
                o.Id = world.NextId("O");
                o.Robot = robot.Id;
                o.RobotPart = src.Id;
                o.Name = world.UniqueName(src.Name);
                o.Material = WorldFragment.MadeOf(o.Material, materials);
                Transform(o.Pose, t, q);
                if (src.DesignId != null && montaj.FindDesign(src.DesignId) is { } design)
                {
                    if (!designs.TryGetValue(design.Id, out var newDesign))
                    {
                        var d = new WorldDesign { Id = world.NextId("D"), Name = design.Name, SourcePath = design.SourcePath ?? robot.SourcePath, Package = design.Package };
                        world.Designs.Add(d);
                        designs[design.Id] = newDesign = d.Id;
                    }

                    o.DesignId = newDesign;
                }

                world.Objects.Add(o);
                map[src.Id] = o.Id;
            }

            var placed = world.Objects.Skip(world.Objects.Count - montaj.Objects.Count).ToList();
            var renamed = WorldFragment.Named(montaj.Objects, placed);
            WorldReferences.RenewGroups(world, placed);
            foreach (var o in placed)
            {
                WorldReferences.Move(o, p => q.Rotate(p) + t);
                WorldReferences.Renew(o, map, renamed, _ => true);   // [kopya-baglar] the Montaj's ids are other objects' in the world
                o.RobotBase = Comparable(o);   // [ui-gecersiz] what it is as the robot brought it
            }

            var joints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in montaj.Joints)
            {
                if (!map.TryGetValue(src.ObjectA, out var a)) continue;
                string? b = null;
                if (src.ObjectB != null && !map.TryGetValue(src.ObjectB, out b)) continue;
                var j = src.Clone();
                j.Id = world.NextId("J");
                j.Robot = robot.Id;
                j.ObjectA = a;
                j.ObjectB = b;
                if (j.Anchor is { } an) j.Anchor = q.Rotate(an) + t;
                var ax = q.Rotate(new Vec3(j.AxisX, j.AxisY, j.AxisZ));
                j.AxisX = ax.X;
                j.AxisY = ax.Y;
                j.AxisZ = ax.Z;
                world.Joints.Add(j);
                joints[src.Id] = j.Id;
            }

            foreach (var j in world.Joints)
                if (j.MimicOf != null && string.Equals(j.Robot, robot.Id, StringComparison.OrdinalIgnoreCase)) j.MimicOf = joints.TryGetValue(j.MimicOf, out var lead) ? lead : null;

            foreach (var src in montaj.Ropes ?? new List<WorldRope>())
            {
                if (WorldReferences.Renew(src, map, p => q.Rotate(p) + t) is not { } r) continue;
                r.Id = world.NextId("R");
                r.Robot = robot.Id;
                (world.Ropes ??= new List<WorldRope>()).Add(r);
            }

            foreach (var src in montaj.Cables)
            {
                if (!map.TryGetValue(src.A.ObjectId, out var a) || !map.TryGetValue(src.B.ObjectId, out var b)) continue;
                var c = JsonSerializer.Deserialize<WorldCable>(JsonSerializer.Serialize(src, RobotWinFormats.Json), RobotWinFormats.Json)!;
                c.Id = world.NextId("C");
                c.Robot = robot.Id;
                c.A.ObjectId = a;
                c.B.ObjectId = b;
                world.Cables.Add(c);
            }

            foreach (var src in montaj.Couplings ?? new List<WorldCoupling>())
            {
                if (!joints.TryGetValue(src.JointA, out var a) || !joints.TryGetValue(src.JointB, out var b)) continue;
                var c = JsonSerializer.Deserialize<WorldCoupling>(JsonSerializer.Serialize(src, RobotWinFormats.Json), RobotWinFormats.Json)!;
                c.Id = NextIn((world.Couplings ?? new List<WorldCoupling>()).Select(x => x.Id), Prefix(src.Id, "G"));
                c.JointA = a;
                c.JointB = b;
                (world.Couplings ??= new List<WorldCoupling>()).Add(c);
            }

            foreach (var src in montaj.Mates ?? new List<WorldMate>())
            {
                if (!map.TryGetValue(src.A.Object, out var a) || !map.TryGetValue(src.B.Object, out var b)) continue;
                var m = JsonSerializer.Deserialize<WorldMate>(JsonSerializer.Serialize(src, RobotWinFormats.Json), RobotWinFormats.Json)!;
                m.Robot = robot.Id;
                m.Id = NextIn((world.Mates ?? new List<WorldMate>()).Select(x => x.Id), Prefix(src.Id, "M"));
                m.A.Object = a;
                m.B.Object = b;
                if (m.C != null && map.TryGetValue(m.C.Object, out var c)) m.C.Object = c;
                if (m.D != null && map.TryGetValue(m.D.Object, out var d)) m.D.Object = d;
                (world.Mates ??= new List<WorldMate>()).Add(m);
            }

            own.BringBelongings(world, map, joints, renamed, _ => robot.Id, t, q);
            foreach (var src in own.Fields)
            {
                // a field that acts on its parts alone goes where they go
                var f = src.Clone();
                f.Id = world.Sdk.NextId("F");
                f.Robot = robot.Id;
                f.Targets = src.Targets.Where(map.ContainsKey).Select(x => map[x]).ToList();
                var (at, along) = (q.Rotate(src.Center) + t, q.Rotate(new Vec3(src.DirX, src.DirY, src.DirZ)));
                (f.X, f.Y, f.Z, f.DirX, f.DirY, f.DirZ) = (at.X, at.Y, at.Z, along.X, along.Y, along.Z);
                f.Yaw = src.Yaw + q.Normalized().ToEuler().Yaw * 180 / Math.PI;
                world.Sdk.Fields.Add(f);
            }

            return map;
        }

        private static void Transform(WorldPose pose, Vec3 t, Quat q)
        {
            var at = q.Rotate(pose.Position) + t;
            pose.X = at.X + 0.0;   // + 0.0: no "-0"
            pose.Y = at.Y + 0.0;
            pose.Z = at.Z + 0.0;
            if (q.X == 0 && q.Y == 0 && q.Z == 0) return;   // not turned: its angles stay as they are written, to the bit
            var (roll, pitch, yaw) = (q * pose.Orientation).Normalized().ToEuler();
            pose.Roll = roll * 180 / Math.PI;
            pose.Pitch = pitch * 180 / Math.PI;
            pose.Yaw = (yaw * 180 / Math.PI + 360) % 360;
        }

        private static WorldPose PoseOf(Vec3 t, Quat q)
        {
            var (roll, pitch, yaw) = q.Normalized().ToEuler();
            return new WorldPose { X = t.X, Y = t.Y, Z = t.Z, Roll = roll * 180 / Math.PI, Pitch = pitch * 180 / Math.PI, Yaw = yaw * 180 / Math.PI };
        }

        private static string Title(WorldDocument montaj)
        {
            string title = montaj.Title ?? string.Empty;
            foreach (string suffix in new[] { " — montaj", CatalogueEnglish.Of(" — montaj") })   // [api-metin] as the app or the API titled it
                if (title.EndsWith(suffix, StringComparison.Ordinal))
                {
                    title = title.Substring(0, title.Length - suffix.Length);
                    break;
                }

            return title.Trim().Length > 0 ? title.Trim() : "Robot";
        }

        private static string NextRobotId(WorldDocument w) => NextIn(Of(w).Select(r => r.Id), "R");

        private static string UniqueRobotName(WorldDocument w, string name)
        {
            if (Of(w).All(r => !string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
            for (int i = 2; ; i++)
            {
                string n = name + " " + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (Of(w).All(r => !string.Equals(r.Name, n, StringComparison.OrdinalIgnoreCase))) return n;
            }
        }

        private static string Prefix(string id, string fallback)
        {
            int k = 0;
            while (k < id.Length && char.IsLetter(id[k])) k++;
            return k > 0 ? id.Substring(0, k) : fallback;
        }

        private static string NextIn(IEnumerable<string> ids, string prefix)
        {
            int max = 0;
            foreach (var id in ids)
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(id.Substring(prefix.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n))
                    max = Math.Max(max, n);
            return prefix + (max + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
