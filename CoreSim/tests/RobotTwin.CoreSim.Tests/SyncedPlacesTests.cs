using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[montaj-yeri] A part that comes to a built rover later goes on its chassis: where a build would put it, or in the nearest free place.</summary>
    public class SyncedPlacesTests
    {
        private readonly ITestOutputHelper _out;
        private static readonly PartLibrary Lib = PartLibrary.Default;

        public SyncedPlacesTests(ITestOutputHelper output) => _out = output;

        private static Schematic Rover()
        {
            var sch = VehicleTemplates.ObstacleAvoider(Lib);
            sch.Parts.First(p => Lib.Find(p.PartId)!.Symbol == SymbolKind.Board).Parameters.Remove("firmware");
            sch.EnsureProjectId();
            return sch;
        }

        private static WorldObject Of(WorldDocument w, Schematic sch, string own) => w.Objects.Single(o => o.ProjectRef == sch.ProjectId + "/" + own);

        private static WorldObject Plate(WorldDocument w, Schematic sch) => Of(w, sch, "~şase");

        /// <summary>Where an object is and which way it is turned, in the chassis's own axes.</summary>
        private static (Vec3 At, Quat Turned) InPlate(WorldObject o, WorldObject plate)
        {
            var back = plate.Pose.Orientation.Conjugate;
            return (back.Rotate(o.Pose.Position - plate.Pose.Position), back * o.Pose.Orientation);
        }

        private static double Apart((Vec3 At, Quat Turned) a, (Vec3 At, Quat Turned) b) =>
            (a.At - b.At).Length + (a.Turned.Rotate(Vec3.UnitX) - b.Turned.Rotate(Vec3.UnitX)).Length + (a.Turned.Rotate(Vec3.UnitZ) - b.Turned.Rotate(Vec3.UnitZ)).Length;

        private static bool OnChassis(WorldDocument w, WorldObject o, WorldObject plate) =>
            w.Joints.Any(j => j.Kind == WorldJointKind.Fixed && ((j.ObjectA == o.Id && j.ObjectB == plate.Id) || (j.ObjectB == o.Id && j.ObjectA == plate.Id)));

        /// <summary>Turns and moves the whole robot, as a user does: everything keeps its place on the plate.</summary>
        private static void Carry(WorldDocument w, WorldObject plate, Vec3 by, Quat turn)
        {
            var about = plate.Pose.Position;
            foreach (var o in w.Objects.Where(o => !o.IsStatic && !WorldBuilding.IsProp(o)))
            {
                var at = about + by + turn.Rotate(o.Pose.Position - about);
                var (r, p, y) = (turn * o.Pose.Orientation).ToEuler();
                o.Pose = new WorldPose { X = at.X, Y = at.Y, Z = at.Z, Roll = r * 180 / Math.PI, Pitch = p * 180 / Math.PI, Yaw = y * 180 / Math.PI };
            }
        }

        [Theory]
        [InlineData("hc-sr04", 0, 0)]
        [InlineData("qtr-8a", 0, 0)]
        [InlineData("mpu6050", 0, 0)]
        [InlineData("hc-sr04", 130, 0)]
        [InlineData("qtr-8a", -40, 12)]
        public void ALaterSensorStandsWhereABuildPutsIt(string part, double yaw, double pitch)
        {
            var sch = Rover();
            var package = new ProjectPackage { Schematic = sch };
            var w = ProjectAssembly.Build(package, Lib);
            var plate = Plate(w, sch);
            Carry(w, plate, new Vec3(0.3, -0.2, 0.1), Quat.FromAxisAngle(Vec3.UnitZ, yaw * Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitY, pitch * Math.PI / 180));
            var before = w.Objects.ToDictionary(o => o.Id, o => o.Pose.Clone());

            var added = sch.AddPart(Lib, part, new GridPoint(60, 0));
            var report = ProjectAssembly.Sync(w, package, Lib);
            var there = Of(w, sch, added.RefDes);
            var whole = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
            var wanted = InPlate(Of(whole, sch, added.RefDes), Plate(whole, sch));
            var got = InPlate(there, plate);
            _out.WriteLine($"{part}: {got.At.X * 1000:F1}, {got.At.Y * 1000:F1}, {got.At.Z * 1000:F1} mm on the plate; {string.Join("; ", report.Notes)}");
            Assert.Equal(1, report.Added);
            Assert.True(OnChassis(w, there, plate));
            Assert.InRange(Apart(got, wanted), 0, 1e-9);
            foreach (var (id, pose) in before) Assert.Equal(pose.Position, w.Objects.Single(o => o.Id == id).Pose.Position);

            string leg = "~sensör-ayağı-" + added.RefDes;
            var post = whole.Objects.SingleOrDefault(o => o.ProjectRef == sch.ProjectId + "/" + leg);
            Assert.Equal(post != null, w.Objects.Any(o => o.ProjectRef == sch.ProjectId + "/" + leg));
            if (post != null)
            {
                Assert.InRange(Apart(InPlate(Of(w, sch, leg), plate), InPlate(post, Plate(whole, sch))), 0, 1e-9);
                Assert.True(OnChassis(w, Of(w, sch, leg), plate));
            }

            Assert.False(ProjectAssembly.Sync(w, package, Lib).Changed);

            // renamed, its post keeps to it; taken out, the post goes with it
            added.RefDes = "U77";
            ProjectAssembly.Sync(w, package, Lib);
            Assert.Equal(post != null, w.Objects.Any(o => o.ProjectRef == sch.ProjectId + "/~sensör-ayağı-U77"));
            sch.Parts.Remove(added);
            ProjectAssembly.Sync(w, package, Lib);
            Assert.Equal(before.Count, w.Objects.Count);
        }

        /// <summary>A build puts the board out of the way of the LiDAR's post; the board that stands already stays, and the LiDAR steps aside.</summary>
        [Fact]
        public void ALidarStepsAsideForTheBoardThatStands()
        {
            var sch = Rover();
            var package = new ProjectPackage { Schematic = sch };
            var w = ProjectAssembly.Build(package, Lib);
            var plate = Plate(w, sch);
            var lidar = sch.AddPart(Lib, "lidar-a1", new GridPoint(60, 0));
            Assert.Empty(ProjectAssembly.Sync(w, package, Lib).Notes);
            var whole = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
            foreach (var one in new[] { w, whole })
            {
                var deck = Plate(one, sch);
                var on = one.Objects.Where(o => o != deck && OnChassis(one, o, deck)).ToList();
                foreach (var o in on.Where(o => o.ProjectRef!.EndsWith("/" + lidar.RefDes) || o.ProjectRef!.EndsWith("-" + lidar.RefDes)))
                    foreach (var other in on.Where(x => x != o)) Assert.True(Reach(one, o, other) <= 0.0004, $"{o.Name} reaches {Reach(one, o, other) * 1000:F1} mm into {other.Name}");
                foreach (var p in ProjectAssembly.PhysicalParts(sch, Lib)) Assert.True(OnChassis(one, Of(one, sch, p.RefDes), deck), p.RefDes + (one == w ? " synced" : " built"));
            }
        }

        [Fact]
        public void EveryLaterPartFindsRoomOrIsTold()
        {
            var sch = Rover();
            var package = new ProjectPackage { Schematic = sch };
            var w = ProjectAssembly.Build(package, Lib);
            var plate = Plate(w, sch);
            var told = new List<string>();
            foreach (var part in new[] { "hc-sr04", "hc-sr04", "hc-sr04", "motor-driver", "lcd1602", "servo-sg90", "arduino-uno", "hc-05", "arduino-uno", "mpu6050" })
            {
                if (Lib.Find(part) == null && Lib.FindPreset(part) == null) continue;
                var p = sch.AddPart(Lib, part, new GridPoint(60, 0));
                var report = ProjectAssembly.Sync(w, package, Lib);
                var o = Of(w, sch, p.RefDes);
                bool on = OnChassis(w, o, plate);
                var at = InPlate(o, plate).At;
                _out.WriteLine($"{part} {p.RefDes}: {(on ? "on" : "beside")} {at.X * 1000:F0}, {at.Y * 1000:F0}, {at.Z * 1000:F0} mm {string.Join("; ", report.Notes)}");
                Assert.Equal(!on, report.Notes.Any(n => n.Contains(o.Name) && n.Contains("sığmadı")));
                if (on)
                    foreach (var other in w.Objects.Where(x => x != o && x != plate && OnChassis(w, x, plate)))
                        Assert.True(Reach(w, o, other) <= 0.0004, $"{o.Name} reaches {Reach(w, o, other) * 1000:F1} mm into {other.Name}");
                else told.Add(p.RefDes);
            }

            Assert.NotEmpty(told);   // a deck of 18 cm² does not take two Unos
        }

        [Fact]
        public void SensorsFillTheFrontAndThenTheTail()
        {
            var sch = Rover();
            for (int i = 0; i < 7; i++) sch.AddPart(Lib, "hc-sr04", new GridPoint(60, 6 * i));
            var a = sch.Assembly!.Placed(sch, Lib);
            var rangers = a.Sensors.Where(s => s.Kind == SensorKind.Ultrasonic).ToList();
            foreach (var s in rangers) _out.WriteLine($"{s.RefDes}: {s.X * 1000:F0}, {s.Y * 1000:F0} mm, {s.Yaw:F0}°");
            Assert.Equal(8, rangers.Count);
            Assert.All(rangers, s => Assert.InRange(Math.Abs(s.Y), 0, a.Width / 2));
            Assert.All(rangers, s => Assert.InRange(Math.Abs(s.X), 0, a.Length / 2));
            Assert.Equal(3, rangers.Count(s => s.X < 0));
            Assert.All(rangers, s => Assert.Equal(s.X < 0 ? 180 : 0, s.Yaw));
            for (int i = 0; i < rangers.Count; i++)
                for (int k = 0; k < i; k++) Assert.True(Math.Abs(rangers[i].X - rangers[k].X) > 0.02 || Math.Abs(rangers[i].Y - rangers[k].Y) > 0.04, rangers[i].RefDes + " " + rangers[k].RefDes);
        }

        /// <summary>How far two parts' boxes reach into each other (m), 0 when they do not.</summary>
        private static double Reach(WorldDocument w, WorldObject a, WorldObject b)
        {
            var (x, y) = (ProjectAssembly.Extent(w, Lib, new[] { a })!.Value, ProjectAssembly.Extent(w, Lib, new[] { b })!.Value);
            double dx = Math.Min(x.Max.X, y.Max.X) - Math.Max(x.Min.X, y.Min.X), dy = Math.Min(x.Max.Y, y.Max.Y) - Math.Max(x.Min.Y, y.Min.Y), dz = Math.Min(x.Max.Z, y.Max.Z) - Math.Max(x.Min.Z, y.Min.Z);
            return Math.Max(0, Math.Min(dx, Math.Min(dy, dz)));
        }

        [Fact]
        public void AMotorPutInForAnotherTakesItsWheel()
        {
            var sch = Rover();
            var package = new ProjectPackage { Schematic = sch };
            var w = ProjectAssembly.Build(package, Lib);
            var plate = Plate(w, sch);
            string role = "R";
            var old = sch.FindPart(sch.Assembly!.MotorFor(role)!.RefDes)!;
            var (pose, leads) = (InPlate(Of(w, sch, old.RefDes), plate), Of(w, sch, old.RefDes).MirroredLeads);
            sch.Parts.Remove(old);
            var one = sch.AddPart(Lib, old.PresetId ?? old.PartId, new GridPoint(60, 20));
            one.RefDes = "M9";
            ProjectAssembly.Sync(w, package, Lib);
            var there = Of(w, sch, "M9");
            Assert.InRange(Apart(InPlate(there, plate), pose), 0, 1e-9);
            Assert.Equal(leads, there.MirroredLeads);
            Assert.True(OnChassis(w, there, plate));
            var wheel = Of(w, sch, "~tekerlek-sağ");
            Assert.Contains(w.Joints, j => j.ObjectA == wheel.Id && j.ObjectB == there.Id && j.PortB == "shaft");
        }

        [Fact]
        public void ALaterSensorRidesOnTheRobot()
        {
            var sch = VehicleTemplates.ObstacleAvoider(Lib);
            sch.EnsureProjectId();
            var package = new ProjectPackage { Schematic = sch };
            var w = ProjectAssembly.Build(package, Lib);
            w.Environment.Obstacles.Clear();
            w.Environment.Walls = false;
            var added = sch.AddPart(Lib, "hc-sr04", new GridPoint(60, 0));
            ProjectAssembly.Sync(w, package, Lib);
            var (there, plate) = (Of(w, sch, added.RefDes), Plate(w, sch));
            var options = new RunnerOptions();
            if (FirmwareDir() is { } dir) options.FirmwareSearchPath.Add(dir);
            using var r = new WorldRunner(w, options);
            (Vec3 At, Quat Turned) Seat()
            {
                Assert.True(r.TryGetBody(plate.Id, out var p) & r.TryGetBody(there.Id, out var s));
                return (p.Orientation.Conjugate.Rotate(s.Position - p.Position), p.Orientation.Conjugate * s.Orientation);
            }

            var first = Seat();
            Assert.InRange(Apart(first, InPlate(there, plate)), 0, 1e-6);
            Assert.True(r.TryGetBody(plate.Id, out var from));
            r.Step(2.0);
            Assert.True(r.TryGetBody(plate.Id, out var to));
            double driven = (to.Position - from.Position).Length;
            _out.WriteLine($"driven {driven * 1000:F0} mm, the sensor {Apart(first, Seat()) * 1000:F4} mm out of its place");
            Assert.True(driven > 0.08);
            Assert.InRange(Apart(first, Seat()), 0, 1e-3);
        }

        private static string? FirmwareDir()
        {
            for (var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = System.IO.Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware");
                if (System.IO.Directory.Exists(candidate)) return candidate;
            }

            return null;
        }
    }
}
