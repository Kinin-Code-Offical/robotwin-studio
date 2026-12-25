using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [montaj-yeri] Parts that come to a built rover later, by <see cref="Sync"/>: they go on its chassis. Each takes the place a build
    /// of today would give it, on the chassis as it stands now, or the nearest free one.
    /// </summary>
    public static partial class ProjectAssembly
    {
        /// <summary>Boxes that reach into each other less than this (m) only touch.</summary>
        private const double Touching = 0.0003;

        /// <summary>What lies on the deck is kept this far apart (m) when a place is looked for.</summary>
        private const double DeckGap = 0.003;

        private const string Leg = "sensör-ayağı-", Caster = "sarhoş-teker", CasterPost = "teker-ayağı";

        /// <summary>An IMU nobody gave a place: it measures as well wherever the deck has room for it.</summary>
        private static bool LiesAnywhere(Schematic sch, SensorMount s) => s.Kind == SensorKind.Imu && sch.Assembly!.Sensors.All(m => m.RefDes != s.RefDes);

        /// <summary>A part's box and turn in the chassis plate's own axes.</summary>
        private readonly struct Seat
        {
            public Seat(Vec3 at, Quat turned, Vec3 min, Vec3 max)
            {
                At = at;
                Turned = turned;
                Min = min;
                Max = max;
            }

            public Vec3 At { get; }
            public Quat Turned { get; }
            public Vec3 Min { get; }
            public Vec3 Max { get; }

            public Seat Moved(double dx, double dy)
            {
                var by = new Vec3(dx, dy, 0);
                return new Seat(At + by, Turned, Min + by, Max + by);
            }

            /// <summary>Whether it reaches into the other, kept apart by <paramref name="gap"/> along the deck.</summary>
            public bool Into(in Seat o, double gap = 0) =>
                Math.Min(Max.X, o.Max.X) - Math.Max(Min.X, o.Min.X) > Touching - gap && Math.Min(Max.Y, o.Max.Y) - Math.Max(Min.Y, o.Min.Y) > Touching - gap &&
                Math.Min(Max.Z, o.Max.Z) - Math.Max(Min.Z, o.Min.Z) > Touching;
        }

        private static string RefOf(WorldObject o, string pid) => o.ProjectRef!.Substring(pid.Length + 1);

        private static WorldObject? ChassisOf(WorldDocument w, string pid) => w.Objects.FirstOrDefault(o => o.ProjectRef == pid + Own + "şase");

        /// <summary>The added parts of a rover project, each fixed to its chassis; what finds no room stays where it is and is told.</summary>
        private static void OntoChassis(WorldDocument w, ProjectPackage package, PartLibrary library, string pid, List<Layout> layouts,
            List<(WorldObject Object, Layout? Board)> added, AssemblyGeometry? geometry, AssemblyReport report)
        {
            var plate = ChassisOf(w, pid);
            var sch = package.Schematic;
            if (plate == null || added.Count == 0) return;

            // the robot as it would be built now, on a plate as long as this one
            var model = new WorldDocument();
            var boards = layouts.Select(b => (Board: b, Object: AddBoard(model, package, library, b, null, new WorldPose()))).ToList();
            var onBoard = OnBoards(layouts);
            var loose = new Dictionary<string, WorldObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in PhysicalParts(sch, library).Where(p => !onBoard.Contains(p.RefDes))) loose[p.RefDes] = AddPart(model, package, library, p, pid, new WorldPose());
            if (!BuildRover(model, sch, library, pid, boards.Select(b => b.Object).ToList(), loose, geometry, new AssemblyReport(), plate.SizeX)) return;
            var built = ChassisOf(model, pid)!;

            // [dort-teker] two motors more: the caster makes way for the second axle
            if (model.Objects.All(o => o.ProjectRef != pid + Own + Caster)) w.Remove(w.Objects.Where(o => o.ProjectRef == pid + Own + Caster || o.ProjectRef == pid + Own + CasterPost).ToList());

            var here = new ApproximateGeometry(w, library);
            var there = new ApproximateGeometry(model, library);
            var fresh = new HashSet<WorldObject>(added.Select(a => a.Object));
            var standing = w.Objects.Where(o => o != plate && !fresh.Contains(o) && !WorldBuilding.IsProp(o)).Select(o => (o.ProjectRef, Seat: SeatOf(o, plate, here, geometry))).ToList();
            var asBuilt = model.Objects.Where(o => o != built).Select(o => (Object: o, Seat: SeatOf(o, built, there, geometry))).ToList();
            var wheels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var vehicle = sch.Assembly!.Placed(sch, library);
            foreach (var role in vehicle.WheelRoles)
                if (vehicle.MotorFor(role) is { } m) wheels.Add(m.RefDes);
            foreach (var s in vehicle.Sensors)
                if (!LiesAnywhere(sch, s)) seen.Add(s.RefDes);

            var beside = new List<string>();
            foreach (var (o, twin, kind) in added
                .Select(a =>
                {
                    string refDes = a.Board == null ? RefOf(a.Object, pid) : string.Empty;
                    var own = a.Board != null ? boards.First(b => b.Board == a.Board).Object : loose[refDes];
                    return (a.Object, Twin: own, Kind: wheels.Contains(refDes) ? 0 : seen.Contains(refDes) ? 1 : 2);
                })
                .OrderBy(x => x.Kind).ThenByDescending(x => Area(x.Twin, there, geometry)))
            {
                var seat = asBuilt.First(x => x.Object == twin).Seat;
                var leg = kind == 1 ? model.Objects.FirstOrDefault(x => x.ProjectRef == pid + Own + Leg + RefOf(o, pid)) : null;
                Seat? legSeat = leg != null ? asBuilt.First(x => x.Object == leg).Seat : (Seat?)null;

                // what reaches into it as it is built (a post at a sensor's foot) is no obstacle to it here
                var allowed = new HashSet<string?>(asBuilt.Where(x => x.Object != twin && x.Object != leg && x.Object.ProjectRef != null && x.Seat.Into(seat)).Select(x => x.Object.ProjectRef));
                bool Free(Seat s, double gap) => standing.All(x => !s.Into(x.Seat, gap) || allowed.Contains(x.ProjectRef));
                bool Fits(double dx, double dy, double gap) => Free(seat.Moved(dx, dy), gap) && (legSeat == null || Free(legSeat.Value.Moved(dx, dy), gap));

                Seat? found = null;
                double mx = 0, my = 0;
                bool onPlate = kind != 2 || model.Joints.Any(j => j.ObjectA == twin.Id && j.ObjectB == built.Id);
                if (onPlate && Fits(0, 0, 0))
                {
                    found = seat;
                }
                else if (kind == 1)
                {
                    double inward = seat.At.X >= 0 ? -1 : 1;
                    foreach (var (dx, dy) in Aside(plate.SizeY))
                    {
                        if (Math.Abs(seat.At.Y + dy) > plate.SizeY / 2 || !Fits(dx * inward, dy, 0)) continue;
                        (mx, my) = (dx * inward, dy);
                        found = seat.Moved(mx, my);
                        break;
                    }
                }
                else if (kind == 2)
                {
                    found = OnDeck(o, onPlate ? seat : (Seat?)null, library, plate, here, geometry, s => Free(s, DeckGap));
                }

                if (!(found is { } place))
                {
                    beside.Add(o.Name);
                    continue;
                }

                Put(o, place, plate);
                standing.Add((o.ProjectRef, place));
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = o.Id, ObjectB = plate.Id });
                if (leg != null)
                {
                    var made = w.AddBody(leg.Shape, leg.SizeX, leg.SizeY, leg.SizeZ, new WorldPose(), leg.Material);
                    made.Name = w.UniqueName(Words("Sensör ayağı"));
                    made.ProjectRef = leg.ProjectRef;
                    Put(made, legSeat!.Value.Moved(mx, my), plate);
                    standing.Add((made.ProjectRef, legSeat.Value.Moved(mx, my)));
                    w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = made.Id, ObjectB = plate.Id });
                }

                if (kind != 0) continue;
                o.MirroredLeads = twin.MirroredLeads;
                var turned = model.Joints.First(j => j.ObjectB == twin.Id && j.PortB == "shaft");
                var its = model.Objects.First(x => x.Id == turned.ObjectA);
                var wheel = w.Objects.FirstOrDefault(x => x.ProjectRef == its.ProjectRef);
                if (wheel == null && its.ProjectRef!.EndsWith("2", StringComparison.Ordinal))   // [dort-teker] a second axle's comes with its motor
                {
                    wheel = w.AddBody(its.Shape, its.SizeX, its.SizeY, its.SizeZ, new WorldPose(), its.Material);
                    wheel.Name = w.UniqueName(its.Name);
                    wheel.ProjectRef = its.ProjectRef;
                }

                if (wheel == null || w.Joints.Any(j => j.ObjectA == wheel.Id || j.ObjectB == wheel.Id)) continue;
                Put(wheel, asBuilt.First(x => x.Object == its).Seat, plate);
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = wheel.Id, ObjectB = o.Id, PortB = "shaft" });
            }

            if (beside.Count > 0) report.Notes.Add(string.Join(", ", beside) + " şaseye sığmadı, yanına kondu");
        }

        /// <summary>The first free place on the deck, from the front back and from the left, as it lies or a quarter turn round.</summary>
        private static Seat? OnDeck(WorldObject o, Seat? built, PartLibrary library, WorldObject plate, ApproximateGeometry approx, AssemblyGeometry? geometry, Func<Seat, bool> free)
        {
            var (lo, hi) = LocalBounds(o, approx, geometry);
            var part = library.Find(o.PartId ?? string.Empty);
            bool pins = o.Kind == WorldObjectKind.Component && part?.Symbol == SymbolKind.Board, imu = part != null && AssemblyDocument.SensorKindOf(part, o.Parameters) == SensorKind.Imu;
            var seat = built ?? Boxed(new Vec3(0, 0, (pins ? WorldExamples.OnPins(plate.SizeZ) : plate.SizeZ) - lo.Z), Quat.Identity, lo, hi);   // the build found it no room
            double front = plate.SizeX / 2 - 0.036, back = -plate.SizeX / 2 + 0.004, half = plate.SizeY / 2;
            const double step = 0.004;
            var turned = Boxed(new Vec3(0, 0, seat.At.Z), Quat.FromYaw(Math.PI / 2) * seat.Turned, lo, hi);
            foreach (var lying in imu ? new[] { seat } : new[] { seat, turned })   // (an IMU turned round would measure about other axes)
            {
                double sx = lying.Max.X - lying.Min.X, sy = lying.Max.Y - lying.Min.Y;
                if (sy > plate.SizeY + 0.03) continue;
                double slack = Math.Max(0, sy - plate.SizeY) / 2 + 0.004;   // as far over the edge as a build lets it
                for (double x = front; x - sx >= back - 1e-9; x -= step)
                    for (double y = half + slack - 0.004; y - sy >= -half - slack - 1e-9; y -= step)
                    {
                        var s = lying.Moved(x - lying.Max.X, y - lying.Max.Y);
                        if (free(s)) return s;
                    }
            }

            return null;
        }

        /// <summary>Steps aside, the nearest first: along the front edge, then further in.</summary>
        private static IEnumerable<(double Dx, double Dy)> Aside(double width)
        {
            const double step = 0.004;
            for (int i = 0; i <= 10; i++)
                for (int k = i == 0 ? 1 : 0; k * step <= width; k++)
                {
                    yield return (i * step, k * step);
                    if (k > 0) yield return (i * step, -k * step);
                }
        }

        private static Seat SeatOf(WorldObject o, WorldObject plate, ApproximateGeometry approx, AssemblyGeometry? geometry)
        {
            var (lo, hi) = LocalBounds(o, approx, geometry);
            var back = plate.Pose.Orientation.Conjugate;
            return Boxed(back.Rotate(o.Pose.Position - plate.Pose.Position), back * o.Pose.Orientation, lo, hi);
        }

        private static Seat Boxed(Vec3 at, Quat turned, Vec3 lo, Vec3 hi)
        {
            var min = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var max = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < 8; i++)
            {
                var p = at + turned.Rotate(new Vec3((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z));
                min = new Vec3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new Vec3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }

            return new Seat(at, turned, min, max);
        }

        private static void Put(WorldObject o, Seat seat, WorldObject plate)
        {
            var at = plate.Pose.ToWorld(seat.At);
            var (roll, pitch, yaw) = (plate.Pose.Orientation * seat.Turned).ToEuler();
            o.Pose = new WorldPose { X = at.X, Y = at.Y, Z = at.Z, Roll = roll * 180 / Math.PI, Pitch = pitch * 180 / Math.PI, Yaw = yaw * 180 / Math.PI };
        }

        /// <summary>A sensor's own post goes with it, unless something else was fixed to it.</summary>
        private static void RemoveLeg(WorldDocument w, string pid, string refDes)
        {
            var plate = ChassisOf(w, pid);
            foreach (var leg in w.Objects.Where(o => o.ProjectRef == pid + Own + Leg + refDes).ToList())
                if (w.Joints.Where(j => j.ObjectA == leg.Id || j.ObjectB == leg.Id).All(j => plate != null && (j.ObjectA == plate.Id || j.ObjectB == plate.Id))) Remove(w, leg);
        }
    }
}
