using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [su-donuk] [ruzgar-yonu] [temas-hucre] [kanat-sirasi] A world does not know where in the room it stands, which way it faces or in
    /// what order its parts are written: moved whole, turned whole about the vertical or listed backwards, everything in it goes as it went,
    /// and in a mirror as its image.
    /// </summary>
    public class TurnedWorldTests
    {
        /// <summary>A ready world moved and turned as one: its parts, joints, loads, wind, fields and obstacles.</summary>
        private static WorldDocument Turned(string name, double dx, double dy, double deg)
        {
            var w = WorldCatalog.Build(name, PartLibrary.Default);
            w.Environment.Endless = true;
            var q = Quat.FromAxisAngle(Vec3.UnitZ, deg * Math.PI / 180);
            Vec3 At(double x, double y, double z) => q.Rotate(new Vec3(x, y, z)) + new Vec3(dx, dy, 0);
            foreach (var o in w.Objects)
            {
                var p = At(o.Pose.X, o.Pose.Y, o.Pose.Z);
                (o.Pose.X, o.Pose.Y, o.Pose.Z) = (p.X, p.Y, p.Z);
                o.Pose.Yaw += deg;
            }

            foreach (var j in w.Joints)
            {
                if (j.Anchor is { } a) j.Anchor = At(a.X, a.Y, a.Z);
                var axis = q.Rotate(new Vec3(j.AxisX, j.AxisY, j.AxisZ));
                (j.AxisX, j.AxisY, j.AxisZ) = (axis.X, axis.Y, axis.Z);
                var swing = q.Rotate(new Vec3(j.SwingAxisX, j.SwingAxisY, j.SwingAxisZ));
                (j.SwingAxisX, j.SwingAxisY, j.SwingAxisZ) = (swing.X, swing.Y, swing.Z);
            }

            foreach (var l in w.Loads ?? new List<TimedLoad>())
                if (!l.Local) l.Turn(q);
            w.Sdk.Wind.DirectionDeg += deg;
            var wind = q.Rotate(new Vec3(w.Environment.WindX, w.Environment.WindY, w.Environment.WindZ));
            (w.Environment.WindX, w.Environment.WindY) = (wind.X, wind.Y);
            foreach (var f in w.Sdk.Fields)
            {
                var c = At(f.X, f.Y, f.Z);
                (f.X, f.Y, f.Z) = (c.X, c.Y, c.Z);
                var d = q.Rotate(new Vec3(f.DirX, f.DirY, f.DirZ));
                (f.DirX, f.DirY, f.DirZ) = (d.X, d.Y, d.Z);
                f.Yaw += deg;
            }

            foreach (var o in w.Environment.Obstacles)
            {
                var c = At(o.X, o.Y, 0);
                (o.X, o.Y) = (c.X, c.Y);
                o.Yaw += deg;
            }

            return w;
        }

        [Theory]
        [InlineData("lake")]            // waves, a current, boats and a buoy
        [InlineData("wind-lab")]        // turbulence, a fan's field, sails and plates
        [InlineData("surfaces")]        // hot blocks on a table's cells
        [InlineData("glider")]
        [InlineData("hydraulic-press")]
        [InlineData("sarkac")]
        public void AWorldMovedOrTurnedWholeRunsTheSame(string name)
        {
            const double seconds = 0.5;
            Dictionary<string, (Vec3 At, Quat Q, double T)> After(double dx, double dy, double deg, bool backwards = false)
            {
                var w = Turned(name, dx, dy, deg);
                if (backwards)
                {
                    w.Objects.Reverse();
                    w.Joints.Reverse();
                    w.Sdk.Fields.Reverse();
                }

                using var r = new WorldRunner(w, new RunnerOptions { Clock = 0 });
                r.Step(seconds);
                var back = Quat.FromAxisAngle(Vec3.UnitZ, -deg * Math.PI / 180);
                var d = new Dictionary<string, (Vec3, Quat, double)>();
                foreach (var o in r.World.Objects)
                    if (r.Physics!.PoseOf(o.Id) is { } p) d[o.Id] = (back.Rotate(p.Position - new Vec3(dx, dy, 0)), back * p.Orientation, r.Physics.TemperatureOf(o.Id));
                return d;
            }

            var still = After(0, 0, 0);
            Assert.NotEmpty(still);
            foreach (var (dx, dy, deg, backwards) in new[] { (12.7, -8.3, 0.0, false), (0, 0, 37, false), (-3.1, 5.9, 200, false), (0, 0, 0, true) })
            {
                var other = After(dx, dy, deg, backwards);
                foreach (var (id, a) in still)
                {
                    var b = other[id];
                    double dot = Math.Abs(a.Q.W * b.Q.W + a.Q.X * b.Q.X + a.Q.Y * b.Q.Y + a.Q.Z * b.Q.Z);
                    Assert.True((a.At - b.At).Length < 1e-5, $"{name} {id}, {deg}°{(backwards ? " backwards" : string.Empty)}: {(a.At - b.At).Length * 1e3:0.######} mm");
                    Assert.True(2 * Math.Acos(Math.Min(1, dot)) < 1e-3, $"{name} {id}, {deg}°: {2 * Math.Acos(Math.Min(1, dot)) * 180 / Math.PI:0.####}°");
                    Assert.True(Math.Abs(a.T - b.T) < 1e-3, $"{name} {id}, {deg}°: {a.T - b.T:0.#####} K");
                }
            }
        }

        /// <summary>A ready world as it is seen in a mirror that stands along its x axis: its places, axes, loads, wind, fields and obstacles.</summary>
        private static WorldDocument Mirrored(string name)
        {
            var w = Turned(name, 0, 0, 0);
            foreach (var o in w.Objects) (o.Pose.Y, o.Pose.Yaw, o.Pose.Roll) = (-o.Pose.Y, -o.Pose.Yaw, -o.Pose.Roll);
            foreach (var j in w.Joints)
            {
                if (j.Anchor is { } a) j.Anchor = new Vec3(a.X, -a.Y, a.Z);
                // a way goes to the other side; what turns about a way turns the other way about its image
                if (j.Kind == WorldJointKind.Slider) j.AxisY = -j.AxisY;
                else (j.AxisX, j.AxisZ) = (-j.AxisX, -j.AxisZ);
                (j.SwingAxisX, j.SwingAxisZ) = (-j.SwingAxisX, -j.SwingAxisZ);
            }

            foreach (var l in w.Loads ?? new List<TimedLoad>())
            {
                if (l.Kind is TimedLoadKind.Torque or TimedLoadKind.Twist or TimedLoadKind.Spin) (l.X, l.Z) = (-l.X, -l.Z);
                else l.Y = -l.Y;
                if (l.At is { } at) at[1] = -at[1];
            }

            (w.Sdk.Wind.DirectionDeg, w.Environment.WindY) = (-w.Sdk.Wind.DirectionDeg, -w.Environment.WindY);
            foreach (var f in w.Sdk.Fields) (f.Y, f.DirY, f.Yaw) = (-f.Y, -f.DirY, -f.Yaw);
            foreach (var o in w.Environment.Obstacles) (o.Y, o.Yaw) = (-o.Y, -o.Yaw);
            return w;
        }

        /// <summary>
        /// [su-donus] Nothing in a world tells left from right: seen in a mirror it runs as its own image does. (Its parts are bodies: a motor
        /// or a board is no mirror image of itself.) A boat heading into the waves of its lake lay over by 14° in a second, to the
        /// side its hull's faces happened to be split.
        /// </summary>
        [Theory]
        [InlineData("lake")]
        [InlineData("wind-lab")]
        [InlineData("water-rocket")]
        [InlineData("sarkac")]
        [InlineData("kagit-dusurme")]
        [InlineData("hydraulic-press")]
        public void AWorldSeenInAMirrorRunsAsItsImage(string name)
        {
            Dictionary<string, (Vec3 At, Quat Q)> After(bool mirrored)
            {
                var w = mirrored ? Mirrored(name) : Turned(name, 0, 0, 0);
                w.Sdk.Wind.Turbulence = "none";   // (its gusts are drawn at random, to whichever side)
                using var r = new WorldRunner(w, new RunnerOptions { Clock = 0 });
                r.Step(0.5);
                return r.World.Objects.Where(o => r.Physics!.PoseOf(o.Id) != null).ToDictionary(o => o.Id, o =>
                {
                    var p = r.Physics!.PoseOf(o.Id)!.Value;
                    var (at, q) = (p.Position, p.Orientation);
                    return mirrored ? (new Vec3(at.X, -at.Y, at.Z), new Quat(q.W, -q.X, q.Y, -q.Z)) : (at, q);
                });
            }

            var seen = After(false);
            var image = After(true);
            Assert.NotEmpty(seen);
            foreach (var (id, a) in seen)
            {
                var b = image[id];
                double dot = Math.Abs(a.Q.W * b.Q.W + a.Q.X * b.Q.X + a.Q.Y * b.Q.Y + a.Q.Z * b.Q.Z);
                Assert.True((a.At - b.At).Length < 1e-6, $"{name} {id}: {(a.At - b.At).Length * 1e3:0.######} mm");
                Assert.True(2 * Math.Acos(Math.Min(1, dot)) < 1e-3, $"{name} {id}: {2 * Math.Acos(Math.Min(1, dot)) * 180 / Math.PI:0.####}°");
            }
        }

        /// <summary>A long pool turned by 37°: what floats at its far end floats, its current runs along the pool, and beside it there is no water.</summary>
        [Fact]
        public void ATurnedPoolHoldsItsWaterWhereItStands()
        {
            const double deg = 37;
            var along = Quat.FromAxisAngle(Vec3.UnitZ, deg * Math.PI / 180).Rotate(Vec3.UnitX);
            var across = Vec3.UnitZ.Cross(along);
            var w = new WorldDocument();
            w.Environment.Endless = true;
            var pool = w.AddBody("box", 4, 0.8, 0.5, new WorldPose { Yaw = deg }, "BETON");
            pool.IsStatic = true;
            pool.Parameters["water"] = "water";
            pool.Parameters["water.current.x"] = "0.2";
            WorldObject Float(Vec3 at)
            {
                var o = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = at.X, Y = at.Y, Z = 0.45, Yaw = deg }, "AHŞAP");
                return o;
            }

            var end = Float(along * -1.8);
            var beside = Float(across * 0.7 + along * 1.0);   // (within the box round the turned pool, outside the pool)
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0 });
            r.Step(4.0);
            var there = r.Physics!.PoseOf(end.Id)!.Value.Position;
            Assert.InRange(there.Z, 0.35, 0.55);
            Assert.True((there - along * -1.8).Dot(along) > 0.2, $"the current does not carry it along the pool: {(there - along * -1.8).Dot(along):F3} m, across {(there - along * -1.8).Dot(across):F4}");
            Assert.InRange((there - along * -1.8).Dot(across), -0.01, 0.01);
            Assert.True(r.Physics.PoseOf(beside.Id)!.Value.Position.Z < 0.1, "it floats where there is no water");
        }

        /// <summary>A hot block on a plate of many cells: the plate warms as much, and as hot at its hottest, whichever way the two face.</summary>
        [Fact]
        public void APlateWarmsAlikeWhicheverWayItFaces()
        {
            (double Hottest, double Block) After(double deg)
            {
                var w = new WorldDocument();
                var plate = w.AddBody("box", 0.30, 0.20, 0.01, new WorldPose { Yaw = deg }, "MDF");
                plate.IsStatic = true;
                var at = Quat.FromAxisAngle(Vec3.UnitZ, deg * Math.PI / 180).Rotate(new Vec3(0.043, 0.021, 0));
                var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = at.X, Y = at.Y, Z = 0.01, Yaw = deg + 11 }, "ALÜMİNYUM");
                block.Parameters["temperature"] = "150";
                using var r = new WorldRunner(w, new RunnerOptions { Clock = 0 });
                r.Step(5.0);
                return (r.Physics!.TemperatureOf(plate.Id), r.Physics.TemperatureOf(block.Id));
            }

            var (hot, block0) = After(0);
            Assert.True(hot > 26, $"{hot}");
            foreach (double deg in new[] { 15.0, 37, 45, 90, 200 })
            {
                var (h, b) = After(deg);
                Assert.True(Math.Abs(h - hot) < 2e-3 && Math.Abs(b - block0) < 2e-3, $"{deg}°: plate {h:F5} for {hot:F5}, block {b:F5} for {block0:F5} °C");
            }
        }
    }
}
