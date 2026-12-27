using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// [tel-kose] A wire with a way round the parts lies along that way. Its pieces cut the corners of it: of 2139 wires laid between
    /// parts under a plate and parts on it, 315 ran through the plate's edge and 738 through a part they are plugged into, each held
    /// by an opening that part does not have.
    /// </summary>
    public class WireWayTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public WireWayTests(ITestOutputHelper output) => _out = output;

        /// <summary>Up to three blocks on a plate and three under it, a wire from the top of each upper one to the side of each lower one.</summary>
        private static (WorldDocument World, Dictionary<string, CablePins> Pins) Deck(int seed)
        {
            var rnd = new Random(seed);
            double U(double lo, double hi) => lo + (hi - lo) * rnd.NextDouble();
            var w = new WorldDocument();
            double sx = U(0.1, 0.22), sy = U(0.06, 0.12), thick = U(0.0015, 0.005), z = U(0.05, 0.09);
            var plate = w.AddBody("plate", sx, sy, thick, new WorldPose { Z = z }, "PLA");
            var parts = new List<(WorldObject O, bool Over)>();
            for (int i = 0; i < 6; i++)
            {
                bool over = i % 2 == 0;
                double bx = U(0.015, 0.05), by = U(0.01, 0.03), bz = U(0.005, 0.025), x = U(-0.5, 0.5) * (sx - bx), y = U(-0.5, 0.5) * (sy - by);
                if (parts.Any(p => p.Over == over && Math.Abs(p.O.Pose.X - x) < (p.O.SizeX + bx) / 2 + 0.003 && Math.Abs(p.O.Pose.Y - y) < (p.O.SizeY + by) / 2 + 0.003)) continue;
                var o = w.AddBody("box", bx, by, bz, new WorldPose { X = x, Y = y, Z = over ? z + thick : z - bz }, "PLA");
                parts.Add((o, over));
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = o.Id, ObjectB = plate.Id });
            }

            var pins = new Dictionary<string, CablePins>();
            foreach (var (a, _) in parts.Where(p => p.Over))
                foreach (var (b, _) in parts.Where(p => !p.Over))
                {
                    var c = w.Connect(new CableEnd { ObjectId = a.Id, Pin = "1" }, new CableEnd { ObjectId = b.Id, Pin = "1" }, new[] { 22, 24, 26 }[rnd.Next(3)]);
                    c.Length = 0;
                    pins[c.Id] = new CablePins(new Vec3(U(-0.3, 0.3) * a.SizeX, U(-0.3, 0.3) * a.SizeY, a.SizeZ + 0.002), new Vec3(b.SizeX / 2 + 0.003, 0, b.SizeZ / 2));
                }

            return (w, pins);
        }

        [Fact]
        public void AWireRoundAPlateGoesRoundItsEdge()
        {
            int wires = 0, openings = 0, blocked = 0;
            var through = new List<string>();
            var gate = new object();
            System.Threading.Tasks.Parallel.For(0, 400, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
            {
                var (w, pins) = Deck(seed);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
                p.AttachCables(w, c => pins[c.Id], 300);
                lock (gate)
                {
                    wires += w.Cables.Count;
                    blocked += p.BlockedCables.Count;
                    openings += w.Cables.Sum(c => p.RopeOf(c.Id)!.Passages);
                    through.AddRange(p.CableCrossings().Select(x => $"{seed}: {x.English}"));
                }
            });
            _out.WriteLine($"{wires} wires, {blocked} with no way, {openings} openings; {string.Join("; ", through)}");
            Assert.True(wires > 1500);
            Assert.Equal(0, blocked);
            Assert.Equal(0, openings);
            Assert.True(through.Count <= wires / 500, string.Join("; ", through));   // a last bit where a wire settles over a corner
        }

        private static WorldDocument Rover(string motor, int motors)
        {
            var sch = new Schematic { Title = "rover" };
            void Tie(SchematicPart p, params (string Pin, string Net)[] pins)
            {
                foreach (var (pin, net) in pins) VehicleTemplates.Tie(sch, Lib, p, pin, net);
            }

            var (a, b) = Lib.Find(Lib.FindPreset(motor)!.PartId)!.MotorLeads!.Value;
            Tie(sch.AddPart(Lib, "bat-2s-lipo", new GridPoint(-30, 0)), ("+", "VBAT"), ("-", "GND"));
            Tie(sch.AddPart(Lib, "l298n", new GridPoint(28, 2)), ("12V", "VBAT"), ("GND", "GND"), ("OUT1", "LA"), ("OUT2", "LB"), ("OUT3", "RA"), ("OUT4", "RB"));
            for (int i = 0; i < motors; i++) Tie(sch.AddPart(Lib, motor, new GridPoint(60 + 20 * i, 2)), (a, i % 2 == 0 ? "LA" : "RA"), (b, i % 2 == 0 ? "LB" : "RB"));
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "empty" });
            return ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
        }

        /// <summary>The wires of a rover from its motors under the plate to the driver on it are cut long enough to go round, and go round.</summary>
        [Theory]
        [InlineData("motor-tt", 2)]
        [InlineData("motor-tt", 4)]
        [InlineData("motor-n20", 2)]
        [InlineData("motor-n20-encoder", 4)]
        [InlineData("motor-25ga370", 4)]
        [InlineData("motor-jga25-encoder", 2)]
        public void ARoversWiresReachRoundItsPlate(string motor, int motors)
        {
            var w = Rover(motor, motors);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true });
            var p = r.Physics!;
            foreach (var c in w.Cables)
                _out.WriteLine(FormattableString.Invariant($"{w.Find(c.A.ObjectId)!.Name} {c.A.Pin} – {w.Find(c.B.ObjectId)!.Name} {c.B.Pin}: {c.Length * 1000:0} mm, way {CableRouter.Length(p.RouteOf(c.Id)!) * 1000:0} mm, {p.RopeOf(c.Id)!.Passages} openings"));
            Assert.Empty(p.ShortCables);
            Assert.Empty(p.BlockedCables);
            Assert.Equal(new string[0], p.CableCrossings().Select(x => x.English));
            Assert.Equal(0, w.Cables.Sum(c => p.RopeOf(c.Id)!.Passages));
            foreach (var c in w.Cables)
            {
                double step = c.Tied ? 0.001 : 0.05;   // jumpers come in 5 cm steps; what is soldered to a motor's tabs is cut
                Assert.Equal(0, Math.Abs(c.Length / step - Math.Round(c.Length / step)), 9);
            }
        }

        /// <summary>[motor-kablosu] A motor's wires are cut to their way and tied along it: in jumpers' lengths they hung behind the ready robots' wheels down to the ground.</summary>
        [Theory]
        [InlineData("obstacle-avoider")]
        [InlineData("line-follower")]
        public void AMotorsWiresDoNotHangToTheGround(string name)
        {
            var sch = name == "line-follower" ? VehicleTemplates.LineFollower(Lib) : VehicleTemplates.ObstacleAvoider(Lib);
            var w = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, Lib);
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true });
            var p = r.Physics!;
            for (int i = 0; i < 100; i++) r.Step(0.01);
            var wires = w.Cables.Where(c => w.Find(c.A.ObjectId)!.PartId == "dc-motor" || w.Find(c.B.ObjectId)!.PartId == "dc-motor").ToList();
            Assert.Equal(4, wires.Count);
            double low = double.PositiveInfinity;
            foreach (var c in wires)
            {
                double way = CableRouter.Length(p.RouteOf(c.Id)!) + 0.024, lowest = p.RopeOf(c.Id)!.Points.Min(x => x.Z);
                low = Math.Min(low, lowest);
                _out.WriteLine(FormattableString.Invariant($"{name} {c.Id} {c.A.Pin}-{c.B.Pin}: {c.Length * 1000:0} mm for a way of {way * 1000:0} mm, lowest point {lowest * 1000:0} mm"));
                Assert.InRange(c.Length, way, 1.02 * way + 0.006);
            }

            Assert.Empty(p.ShortCables);
            Assert.True(low > 0.015, FormattableString.Invariant($"{low * 1000:0} mm"));
        }

        /// <summary>
        /// The ready worlds' own cables lie clear of their parts: a quadcopter's speed controllers held their leads inside the motors,
        /// a car's board stood on its pack's plug, an underwater robot's cell had its leads in the float.
        /// </summary>
        [Fact]
        public void TheReadyWorldsCablesAllHaveTheirWay()
        {
            var wrong = new List<string>();
            int cables = 0;
            foreach (var name in WorldCatalog.Names)
            {
                var w = WorldCatalog.Build(name, Lib)!;
                if (w.Cables.All(c => c.ElectricalOnly)) continue;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true });
                cables += r.Physics!.Ropes.Count();
                wrong.AddRange(r.Physics!.CableCrossings().Select(x => name + ": " + x.English));
                wrong.AddRange(r.Physics!.ShortCables.Select(x => name + ": short " + x.CableId));
            }

            _out.WriteLine($"{cables} cables");
            Assert.True(cables > 200);
            Assert.Equal(new string[0], wrong);
        }

        /// <summary>A wire bent round a rounded side is held by pieces 10 mm long, which dip under that side: no crossing. One that goes through is, however thin the part.</summary>
        [Theory]
        [InlineData(0.2, 0)]
        [InlineData(3.0, 1)]
        [InlineData(null, 1)]
        public void AGrazeIsNoCrossing(double? underRoundSide, int crossings)
        {
            var w = new WorldDocument();
            const double radius = 0.04;
            var part = underRoundSide is { } mm
                ? w.AddBody("cylinder", 2 * radius, 2 * radius, 0.1, new WorldPose { Y = radius - mm / 1000 }, "PLA")
                : w.AddBody("box", 0.001, 0.1, 0.1, new WorldPose(), "PLA");
            part.IsStatic = true;
            var scene = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null).Scene;
            Vec3 a = new Vec3(-0.1, 0, 0.05), b = new Vec3(0.1, 0, 0.05);
            var rope = new CableRope("w", new RopeEnd { Local = a, Exit = Vec3.UnitX }, new RopeEnd { Local = b, Exit = -Vec3.UnitX }, 0.2, 24);
            rope.LayAlong(new[] { a + new Vec3(0.02, 0, 0), b - new Vec3(0.02, 0, 0) });
            Assert.Equal(crossings, rope.Crossings(scene).Count);
        }

        /// <summary>world.check told of a run without ropes that its cables were in order whatever they ran through.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheChecksSeeTheCablesOfARunWithoutRopes(bool ropes)
        {
            string path = Path.Combine(Path.GetTempPath(), "robotwin-kablo-" + Guid.NewGuid().ToString("N") + ".rwworld");
            using var s = new ApiSession();
            JsonNode Ok(string method, string args)
            {
                var answer = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!;
                Assert.True(answer["error"] == null, method + ": " + answer["error"]?.ToJsonString());
                return answer["result"]!;
            }

            var w = Rover("motor-tt", 4);
            void Load()
            {
                w.Save(path);
                Ok("world.load", new JsonObject { ["path"] = path, ["firmware"] = false, ["cable_ropes"] = ropes }.ToJsonString());
            }

            var worst = w.Cables.OrderByDescending(c => c.Length).First();
            try
            {
                Load();
                Assert.Empty((JsonArray)Ok("world.check", "{}")["cables"]!);
                worst.Length = 0.1;
                Load();
                var check = Ok("world.check", "{}");
                _out.WriteLine(check["cables"]!.ToJsonString());
                Assert.False((bool)check["ok"]!);
                Assert.Contains((JsonArray)check["cables"]!, c => (string)c!["cable"]! == worst.Id && (string)c["kind"]! == "short");
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
