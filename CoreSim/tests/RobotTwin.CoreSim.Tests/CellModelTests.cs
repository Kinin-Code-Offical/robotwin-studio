using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hucre-model] A robot cell's machines by the core's own generator: where their terminals are, what box they stand in, where a
    /// recording puts an arm's links and a gripper's fingers, what their lamps show, and what is seen through a mesh fence.
    /// </summary>
    public class CellModelTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public CellModelTests(ITestOutputHelper output) => _out = output;

        private static WorldObject Part(string part, string? preset = null, params (string Key, string Value)[] own)
        {
            var o = new WorldObject { Id = "M", Kind = WorldObjectKind.Component, PartId = part, PresetId = preset };
            foreach (var (key, value) in own) o.Parameters[key] = value;
            return o;
        }

        [Fact]
        public void EveryMachineHasItsTerminalsAndStandsInItsBox()
        {
            int machines = 0, pins = 0;
            foreach (var preset in Lib.Presets.Where(p => CellParts.IsCellPart(p.PartId)))
            {
                machines++;
                var o = Part(preset.PartId, preset.Id);
                var def = Lib.Find(preset.PartId)!;
                var box = CellGeometry.For(o)!;
                var body = ModelBody.Of(o, Lib)!;
                Assert.Single(WorldModels.Of(o, Lib));
                Assert.True((body.Min - box.Min).Length < 2e-6 && (body.Max - box.Max).Length < 2e-6, $"{preset.Id}: {body.Min} … {body.Max}, its box {box.Min} … {box.Max}");
                Assert.Null(body.Port);   // what moves on a machine is the machine's
                foreach (var pin in def.Pins)
                {
                    pins++;
                    Assert.True(body.Pins.TryGetValue(pin.Name, out var at), $"{preset.Id}: no terminal for {pin.Name}");
                    Assert.True(at.X > box.Min.X - 0.06 && at.X < box.Max.X + 0.06 && at.Y > box.Min.Y - 0.08 && at.Y < box.Max.Y + 0.08 && at.Z > 0 && at.Z < box.Max.Z + 0.03, $"{preset.Id}: {pin.Name} at {at}");
                }

                // its hull is its still part, in the box to the hull's grid, and wide enough to be it
                Assert.NotNull(body.Hull);
                double slack = 0.02 * (box.Max - box.Min).Length;
                Assert.All(body.Hull!, p => Assert.True(p.X > box.Min.X - slack && p.X < box.Max.X + slack && p.Y > box.Min.Y - slack && p.Y < box.Max.Y + slack && p.Z > -1e-9 && p.Z < box.Max.Z + slack, $"{preset.Id}: {p}"));
            }

            _out.WriteLine($"{machines} machines, {pins} terminals");
            Assert.True(machines >= 35 && pins >= 200);
        }

        [Fact]
        public void AMachineOfAnotherSizeHasItsTerminalsOnIt()
        {
            var plain = ModelBody.Of(Part(CellParts.ConveyorId), Lib)!;
            var other = ModelBody.Of(Part(CellParts.ConveyorId, null, ("length", "2.4"), ("width", "0.5"), ("height", "0.9")), Lib)!;
            Assert.InRange(other.Pins["RUN"].X - plain.Pins["RUN"].X, 0.39, 0.41);    // by its end
            Assert.InRange(other.Pins["RUN"].Y - plain.Pins["RUN"].Y, -0.11, -0.09);  // on its side
            Assert.InRange(other.Pins["RUN"].Z - plain.Pins["RUN"].Z, 0.29, 0.31);    // under its belt
            Assert.InRange(other.Hull!.Max(p => p.Z), 0.899, 0.901);                 // what lies on it lies at its height

            // what changes nothing of its looks makes no other model
            var def = Lib.Find(CellParts.PlcId)!;
            var preset = Lib.Presets.First(p => p.PartId == CellParts.PlcId);
            Assert.Same(PartModels.Of(def, Lib.ResolveParameters(def, preset, null)), PartModels.Of(def, Lib.ResolveParameters(def, preset, new Dictionary<string, string> { ["program"] = "Q0 := I0;" })));
        }

        /// <summary>
        /// A recording's moment has every link, finger, rod and cup where the run had it: the arm's base used to go with the tool on its
        /// flange, and its links never moved.
        /// </summary>
        [Theory]
        [InlineData("factory", 6.0)]
        [InlineData("scara", 4.0)]
        public void ARecordedMomentPutsAMachineWhereItWas(string name, double seconds)
        {
            WorldDocument World() => name == "factory" ? FactoryCell.Build() : FactoryCell.Scara();
            var w = World();
            using var live = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var arm = w.Objects.First(o => o.PartId == CellParts.ArmId);
            var start = live.Physics.MachinePieces(arm.Id).Select(p => p.Body.Position).ToList();
            for (double t = 0; t < seconds; t += 0.01) live.Step(0.01);

            var channels = MachineQuantities.Of(live.Physics, w).ToDictionary(q => "machine/" + q.Object.Id + "/" + q.Key, q => q.Read());
            using var replay = new WorldRunner(World(), new RunnerOptions { Firmware = false });
            replay.PlaceRecorded(id => live.Physics.PoseOf(id), key => channels.TryGetValue(key, out double v) ? v : double.NaN);

            double moved = 0, worst = 0;
            int pieces = 0;
            foreach (var o in w.Objects)
            {
                if (live.Physics.PoseOf(o.Id) is { } was && replay.Physics.PoseOf(o.Id) is { } now) Assert.True((was.Position - now.Position).Length < 1e-9, $"{o.Name}: {(was.Position - now.Position).Length * 1000:0.000} mm off");
                var there = replay.Physics.MachinePieces(o.Id).ToList();
                foreach (var (piece, body) in live.Physics.MachinePieces(o.Id))
                {
                    pieces++;
                    double off = (there.First(x => x.Piece == piece).Body.Position - body.Position).Length;
                    worst = Math.Max(worst, off);
                }
            }

            var links = live.Physics.MachinePieces(arm.Id).Select(p => p.Body.Position).ToList();
            for (int i = 0; i < links.Count; i++) moved = Math.Max(moved, (links[i] - start[i]).Length);
            _out.WriteLine($"{name}: {pieces} pieces, a link went {moved * 1000:0} mm, the replay is {worst * 1000:0.000} mm off at most");
            Assert.True(pieces >= 5 && moved > 0.03, $"{pieces} pieces, {moved * 1000:0} mm");
            Assert.True(worst < 2e-3, $"{worst * 1000:0.00} mm");   // (the gears' wind-up: the axes' angles do not say it)
        }

        [Fact]
        public void ALampSaysWhatItsMachineDoes()
        {
            (byte, byte, byte) green = (0x3C, 0xD0, 0x64), red = (0xE5, 0x30, 0x30), amber = (0xF2, 0xA3, 0x3B), dark = (0, 0, 0);
            (byte, byte, byte) Lamp(string part, params (string Key, double Value)[] channels) =>
                CellState.Recorded(Part(part), key => channels.Where(c => c.Key == key).Select(c => c.Value).DefaultIfEmpty(double.NaN).First())!.Lamp;
            Assert.Equal(green, Lamp(CellParts.CurtainId, ("blocked", 0)));
            Assert.Equal(red, Lamp(CellParts.CurtainId, ("blocked", 1)));
            Assert.Equal(dark, Lamp(CellParts.CurtainId));
            Assert.Equal(red, Lamp(CellParts.PlcId, ("run", 0)));
            Assert.Equal(amber, Lamp(CellParts.CylinderId, ("x", 0.02), ("coil", 1)));
            Assert.Equal(dark, Lamp(CellParts.HydraulicUnitId, ("p", 0), ("run", 0)));
            Assert.Equal(green, Lamp(CellParts.SafetyRelayId, ("state", (int)Analog.Devices.SafetyRelayState.On)));

            // and in a picture of the running cell
            var w = FactoryCell.Build();
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            r.Step(0.05);
            var curtain = w.Objects.First(o => o.PartId == CellParts.CurtainId);
            Assert.Contains(r.VisualSurfaces(true), s => s.Key == curtain.Id && s.Lamps is { Count: 1 } lamps && lamps[0] == green);
        }

        [Fact]
        public void AMeshFenceIsSeenThrough()
        {
            var w = new WorldDocument { Title = "fence" };
            w.Objects.Add(new WorldObject { Id = "F", Kind = WorldObjectKind.Component, PartId = CellParts.FenceId, IsStatic = true });
            w.Objects.Add(new WorldObject { Id = "R", Name = "red", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.6, SizeY = 0.1, SizeZ = 1.2, Color = "#E02020", IsStatic = true, Pose = new WorldPose { Y = 0.8, Z = 0.1 } });
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            int through = 0, all = 0;
            var surfaces = new SurfaceTree(r.VisualSurfaces(true).ToList());
            for (int i = 0; i < 60; i++)
                for (int k = 0; k < 60; k++)
                {
                    var from = new Vec3(-0.25 + 0.5 * i / 59, -1, 0.4 + 0.8 * k / 59);
                    all++;
                    if (surfaces.First(from, Vec3.UnitY, 10, null, out var hit) == null) through++;
                }

            _out.WriteLine($"{100.0 * through / all:0.0} % of the light goes through");
            Assert.InRange(100.0 * through / all, 83, 94);   // 3 mm wires every 50 mm cover 1 − (47/50)² = 11.6 %
        }
    }
}
