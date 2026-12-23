using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kanat-model] A wing as it is drawn: the solid the physics weighs cut at its hinges, its control surfaces turning the way
    /// the air then pushes it, the slices of a bending one meeting, in pictures made live and from a recording.
    /// </summary>
    public class WingShapeTests
    {
        private readonly ITestOutputHelper _out;

        public WingShapeTests(ITestOutputHelper output) => _out = output;

        private static WorldObject Wing(WorldDocument w, string control, bool pair = true, double tip = 0.15, double sweep = 0, double dihedral = 0, string airfoil = "naca2412")
        {
            var o = w.AddBody("wing", 0.15, 0.8, 0.018, new WorldPose { Z = 1 }, "BALSA");
            string S(double v) => v.ToString(CultureInfo.InvariantCulture);
            (o.Parameters["airfoil"], o.Parameters["control"], o.Parameters["tipchord"]) = (airfoil, control, S(tip));
            (o.Parameters["sweep"], o.Parameters["dihedral"]) = (S(sweep), S(dihedral));
            if (!pair) o.Parameters["symmetric"] = "false";
            return o;
        }

        private static (double Volume, double Against) Solid(MeshBuilder m)
        {
            double volume = 0, against = 0;
            for (int i = 0; i + 2 < m.Indices.Count; i += 3)
            {
                Point3D a = m.Positions[m.Indices[i]], b = m.Positions[m.Indices[i + 1]], c = m.Positions[m.Indices[i + 2]];
                var n = Vector3D.CrossProduct(b - a, c - a);
                volume += (a.X * n.X + a.Y * n.Y + a.Z * n.Z) / 6;
                var given = m.Normals[m.Indices[i]] + m.Normals[m.Indices[i + 1]] + m.Normals[m.Indices[i + 2]];
                if (Vector3D.DotProduct(n, given) < 0) against += n.Length / 2;
            }

            return (volume * 1e-9, against);
        }

        [Theory]
        [InlineData("none", true, 0.15, 0, 0)]
        [InlineData("flap", true, 0.15, 0, 0)]
        [InlineData("aileron", true, 0.15, 0, 0)]
        [InlineData("elevator", true, 0.09, 20, 6)]
        [InlineData("aileron", true, 0.09, 20, 6)]
        [InlineData("rudder", false, 0.08, 25, 0)]
        [InlineData("none", false, 0.0, 25, 0)]
        public void AWingAndItsSurfacesAreTheSolidThatIsWeighed(string control, bool pair, double tip, double sweep, double dihedral)
        {
            var o = Wing(new WorldDocument(), control, pair, tip, sweep, dihedral);
            var (skin, flaps) = WingShape.Drawn(o);
            var pieces = flaps.Select(f => Solid(f.Mesh)).Prepend(Solid(skin)).ToList();
            double whole = WingShape.Volume(o), drawn = pieces.Sum(p => p.Volume);
            _out.WriteLine($"{control}: {flaps.Count} surfaces, {string.Join(" + ", pieces.Select(p => (p.Volume * 1e6).ToString("F2")))} cm³ of {whole * 1e6:F2}, faces lit from inside {pieces.Sum(p => p.Against):F2} mm²");
            Assert.Equal(control == "none" ? 0 : pair ? 2 : 1, flaps.Count);
            Assert.All(pieces, p => Assert.True(p.Volume > 0));
            Assert.InRange(drawn / whole, 0.997, 1.004);
            Assert.All(pieces, p => Assert.Equal(0, p.Against, 1e-6));
            // together they reach as far as the solid does
            var box = WingShape.Mesh(o).Bounds;
            var all = flaps.SelectMany(f => f.Mesh.Positions).Concat(skin.Positions).Select(p => new Vec3(p.X, p.Y, p.Z) * 1e-3).ToList();
            var got = Aabb.FromPoints(all);
            Assert.True((got.Min - box.Min).Length < 2e-4 && (got.Max - box.Max).Length < 2e-4, $"{got} for {box}");
        }

        /// <summary>From the narrowest surface to the widest a wing takes, on a thin and on a thick section, the drawn solid is the weighed one.</summary>
        [Theory]
        [InlineData(0.05, "naca2412")]
        [InlineData(0.8, "naca2412")]
        [InlineData(0.05, "naca0030")]
        [InlineData(0.8, "naca0030")]
        public void ASurfaceIsAsWideAsAsked(double chord, string airfoil)
        {
            var o = Wing(new WorldDocument(), "elevator", true, airfoil: airfoil);
            o.Parameters["control.chord"] = chord.ToString(CultureInfo.InvariantCulture);
            var (skin, flaps) = WingShape.Drawn(o);
            double whole = WingShape.Volume(o), drawn = Solid(skin).Volume + flaps.Sum(f => Solid(f.Mesh).Volume);
            _out.WriteLine($"{airfoil}, {chord:P0}: {drawn / whole:P2} of the solid");
            Assert.InRange(drawn / whole, 0.98, 1.02);
            var flap = flaps[0].Mesh.Positions;
            double root = o.SizeX * 1000;
            Assert.InRange((flap.Max(p => p.X) - flap.Min(p => p.X)) / root, chord - 0.01, chord + 0.2);   // its round nose lies in the wing
        }

        /// <summary>The tail goes to the side the air's push grows away from: up lift, tail down; a fin's the same way sideways.</summary>
        [Theory]
        [InlineData("elevator", true)]
        [InlineData("rudder", false)]
        [InlineData("aileron", true)]
        public void ASurfaceTurnsTheWayTheAirThenPushes(string control, bool pair)
        {
            (Vec3 Force, Vec3 Moment) Loads(double degrees)
            {
                var w = new WorldDocument();
                w.Environment.Gravity = 0;
                var o = Wing(w, control, pair, airfoil: "naca0012");
                o.IsStatic = true;
                o.Parameters["control.deflection"] = degrees.ToString(CultureInfo.InvariantCulture);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                p.Scene.Wind = new Vec3(-15, 0, 0);
                for (int i = 0; i < 20; i++) p.Advance(1e-3, null);
                Assert.Equal(degrees, p.WingDeflection(o.Id), 1e-9);
                var l = p.WingLoads(o.Id)!.Value;
                return (l.Force, l.Moment);
            }

            var still = Loads(0);
            var turned = Loads(12);
            Vec3 push = turned.Force - still.Force, roll = turned.Moment - still.Moment;
            // how far each surface's tail goes, and where along the span
            var shape = Wing(new WorldDocument(), control, pair, airfoil: "naca0012");
            var tails = WingShape.Drawn(shape).Flaps.Select(f =>
            {
                var back = f.Mesh.Positions.Select(p => new Vec3(p.X, p.Y, p.Z) * 1e-3).OrderBy(p => p.X).First();
                var turn = Quat.FromAxisAngle(f.Axis, 12 * Math.PI / 180);
                return (At: f.Mesh.Positions.Average(p => p.Y) * 1e-3, Moved: turn.Rotate(back - f.Hinge) - (back - f.Hinge));
            }).ToList();
            _out.WriteLine($"{control}: push {push}, roll {roll.X:F4} N·m; tails {string.Join(", ", tails.Select(t => t.Moved.ToString()))}");
            Assert.All(tails, t => Assert.InRange(t.Moved.Length, 0.008, 0.011));   // 45 mm of chord behind the hinge, 12°
            if (control == "aileron")
            {
                Assert.InRange(Math.Abs(push.Z), 0, 0.02 * Math.Abs(roll.X) / 0.1);
                Assert.All(tails, t => Assert.True(-t.At * t.Moved.Z * roll.X > 0, "each side's tail goes against its own lift"));
                return;
            }

            Assert.True(push.Length > 0.5);
            Assert.All(tails, t => Assert.True(t.Moved.Normalized().Dot(push.Normalized()) < -0.95));
        }

        [Fact]
        public void APictureShowsTheSurfaceWhereItIsTurnedTo()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var o = Wing(w, "elevator");
            o.IsStatic = true;
            o.Parameters["control.deflection"] = "20";
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Step(0.01);
            // the wing seen from below, and from above: its lowest and its highest place behind the middle
            double Edge(bool lifelike, int up)
            {
                double far = double.NaN;
                foreach (var s in r.VisualSurfaces(lifelike).Where(s => s.Key == o.Id))
                    for (double x = -0.08; x < 0; x += 1e-4)
                        if (s.Raycast(new Vec3(x, 0.21, 1 - up), new Vec3(0, 0, up), 2, out var hit) && !(up * hit.Point.Z >= up * far)) far = hit.Point.Z;
                return far;
            }

            double tail = (Quat.FromAxisAngle(Vec3.UnitY, -20 * Math.PI / 180).Rotate(new Vec3(-0.045, 0, -0.00225)) + new Vec3(0, 0, 0.01125)).Z;   // the camber's line is 2.25 mm up at the hinge
            _out.WriteLine($"the tail {Edge(true, 1) - 1:F4} m from the wing's floor, {tail:F4} expected");
            Assert.Equal(1 + tail, Edge(true, 1), 0.0002);
            Assert.Equal(Edge(true, 1), Edge(false, 1), 1e-9);

            // in a recording as it was then, and none where none was kept
            r.Replay = new ReplayMoment { Value = name => name == "aero/" + o.Id + "/delta" ? -20 : double.NaN };
            Assert.InRange(Edge(true, 1), 0.9995, 1.004);
            Assert.InRange(Edge(true, -1), 1.02, 1.026);
        }

        [Fact]
        public void ABendingWingIsDrawnByItsOwnSkin()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var o = Wing(w, "flap", tip: 0.1, sweep: 15, dihedral: 4);
            o.IsStatic = true;
            o.Parameters[WorldPhysics.FlexKey] = "true";
            // at rest the slices put back side by side are the wing
            var sizes = WorldPhysics.FlexPieceSizes(o)!;
            var pieces = FlexShape.Pieces(o, sizes);
            var middle = WingShape.Mesh(o).Bounds.Center;
            double y = -0.4, volume = 0;
            var all = new List<Vec3>();
            for (int k = 0; k < pieces.Count; k++)
            {
                var at = new Vec3(middle.X, y + sizes[k].Y / 2, middle.Z);
                y += sizes[k].Y;
                foreach (var m in pieces[k].Flaps.Select(f => f.Mesh).Prepend(pieces[k].Mesh))
                {
                    volume += Solid(m).Volume;
                    all.AddRange(m.Positions.Select(p => at + new Vec3(p.X, p.Y, p.Z) * 1e-3));
                }
            }

            Aabb got = Aabb.FromPoints(all), box = WingShape.Mesh(o).Bounds;
            _out.WriteLine($"{pieces.Count} slices, {volume * 1e6:F2} cm³ of {WingShape.Volume(o) * 1e6:F2}, {got} for {box}");
            Assert.InRange(volume / WingShape.Volume(o), 0.99, 1.01);
            Assert.True((got.Min - box.Min).Length < 1.5e-3 && (got.Max - box.Max).Length < 1.5e-3);

            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Step(0.01);
            var shown = r.VisualSurfaces(true).Where(s => s.Key == o.Id).ToList();
            Assert.Equal(pieces.Count * 2 + 1, shown.Count);   // (the slice at the root has a surface each side)
            var live = shown.Select(s => s.Bounds).Aggregate((a, b) => a.Union(b));
            Assert.True((live.Min - (box.Min + new Vec3(0, 0, 1))).Length < 4e-3 && (live.Max - (box.Max + new Vec3(0, 0, 1))).Length < 4e-3, $"{live}");
        }

        [Fact]
        public void AWingIsAddedThroughTheApi()
        {
            using var s = new ApiSession();
            JsonNode Ask(string method, string p)
            {
                var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}")!)!.AsObject();
                Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
                return r["result"]!;
            }

            Ask("world.load", new JsonObject { ["world_json"] = new WorldDocument().ToJson(), ["firmware"] = false }.ToJsonString());
            string id = (string)Ask("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"wing\",\"size\":[0.15,0.8,0.018],\"material\":\"BALSA\",\"position\":[0,0,1],\"params\":{\"control\":\"aileron\",\"control.deflection\":\"10\"}}]}")["ids"]![0]!;
            var o = Ask("world.describe", "{}")["objects"]!.AsArray().Single(x => (string)x!["id"]! == id)!;
            Assert.Equal("wing", (string)o["shape"]!);
            Assert.InRange((double)o["geometry"]!["mass"]!, 0.2, 0.25);   // 1.47 dm³ of balsa at 160 kg/m³
        }

        /// <summary>A shaft in a picture of a recording stands at the angle it was recorded at.</summary>
        [Fact]
        public void ARecordedShaftIsTurnedAsRecorded()
        {
            var w = new WorldDocument();
            var servo = w.AddComponent(PartLibrary.Default, "servo-sg90", new WorldPose());
            servo.IsStatic = true;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Step(0.01);
            List<Aabb> Boxes() => r.VisualSurfaces(true).Where(s => s.Key == servo.Id).Select(s => s.Bounds).ToList();
            double turned = 0;
            r.Replay = new ReplayMoment { Value = name => name == "pose/" + servo.Id + "/port" ? turned : double.NaN };
            var before = Boxes();
            turned = Math.PI / 2;
            var after = Boxes();
            int moved = before.Zip(after, (a, b) => (a.Max - b.Max).Length + (a.Min - b.Min).Length).Count(d => d > 1e-3);
            Assert.Equal(1, moved);
        }
    }
}
