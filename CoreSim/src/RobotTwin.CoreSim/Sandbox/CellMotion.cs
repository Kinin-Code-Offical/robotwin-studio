using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hucre-model] A robot cell's machine as it stands at a moment: where each of its moving pieces is in the part's own frame
    /// (metres; at rest a piece is where its model was made) and what colour its lamp shines in. Read off the running world or off
    /// a recording's machine channels (<see cref="MachineQuantities"/>), by the app's scene and by pictures made without a window.
    /// </summary>
    public sealed class CellState
    {
        /// <summary>The lamp every machine shows its state by.</summary>
        public const string LampName = "state";

        public const string Cup = "cup", Belt = "belt", Rod = "rod", Table = "table";

        /// <summary>How far apart a belt's marks are (m): it looks the same after each of these.</summary>
        public const double BeltPitch = 0.1;

        private static readonly string[] Links = Enumerable.Range(1, 8).Select(i => "link" + i).ToArray(), Axes = Enumerable.Range(1, 8).Select(i => "q" + i).ToArray();
        private static readonly string[] Fingers = { "finger1", "finger2" };

        /// <summary>The piece an arm's axis <paramref name="axis"/> (from 1) moves.</summary>
        public static string Link(int axis) => Links[axis - 1];

        /// <summary>A gripper's finger: 0 on its −Y side, 1 on its +Y side.</summary>
        public static string Finger(int i) => Fingers[i];

        private static readonly (byte R, byte G, byte B) Off = (0, 0, 0), Green = (0x3C, 0xD0, 0x64), Amber = (0xF2, 0xA3, 0x3B), Red = (0xE5, 0x30, 0x30), Blue = (0x3E, 0x7C, 0xC8), DimGreen = (0x24, 0x70, 0x34);

        private readonly List<(string Piece, Transform3 At)> _pieces = new List<(string, Transform3)>();

        private CellState()
        {
        }

        public IReadOnlyList<(string Piece, Transform3 At)> Pieces => _pieces;

        /// <summary>The lamp's colour (sRGB), black while it is dark.</summary>
        public (byte R, byte G, byte B) Lamp { get; private set; }

        /// <summary>Where a piece is; one that does not move stands as its model was made.</summary>
        public Transform3 Of(string piece)
        {
            foreach (var (name, at) in _pieces)
                if (name == piece) return at;
            return Transform3.Identity;
        }

        /// <summary>The machine in the running world, or as it stands while the world is edited (null physics); null for what is no cell part.</summary>
        public static CellState? Of(WorldObject o, WorldPhysics? physics)
        {
            if (o.Kind != WorldObjectKind.Component || !CellParts.IsCellPart(o.PartId)) return null;
            if (o.PartId == CellParts.ArmId && physics?.ArmOf(o.Id) is { } arm)
            {
                // where its links' bodies are: its gears wind up under a load, so they are not quite where its axes say
                var s = new CellState { Lamp = OfArm((int)arm.Controller.State) };
                var own = arm.BasePose.Inverse();
                var frames = arm.LinkFrames();
                for (int i = 0; i < frames.Length; i++) s._pieces.Add((Links[i], own * frames[i]));
                return s;
            }

            return Make(o, physics == null ? _ => double.NaN : key => Now(physics, o, key));
        }

        /// <summary>The machine as a recording has it: <paramref name="value"/> gives a channel of it ("x", "q3", "run"), NaN for one that was not recorded.</summary>
        public static CellState? Recorded(WorldObject o, Func<string, double> value) =>
            o.Kind == WorldObjectKind.Component && CellParts.IsCellPart(o.PartId) ? Make(o, value) : null;

        /// <summary>Whether a channel goes over in steps (a coil, a lamp), so a moment between two samples has the first one's.</summary>
        public static bool Steps(string key) => !(key is "x" or "angle" or "finger" or "finger2" or "cup" or "travel" or "dist" || Axes.Contains(key));

        private static CellState Make(WorldObject o, Func<string, double> value)
        {
            var s = new CellState();
            bool Has(string key) => !double.IsNaN(value(key));
            bool On(string key) => value(key) > 0.5;
            double At(string key) => value(key) is var x && double.IsFinite(x) ? x : 0;
            void Moved(string piece, double x, double y, double z) => s._pieces.Add((piece, Transform3.Translation(x, y, z)));
            switch (o.PartId)
            {
                case CellParts.ArmId:
                {
                    var model = CellGeometry.ModelOf(o);
                    var q = Enumerable.Range(0, model.Dof).Select(i => value(Axes[i])).ToArray();
                    bool known = q.All(double.IsFinite);
                    var frames = ArmKinematics.LinkTransforms(model, known ? q : CellGeometry.StartJoints(o));
                    for (int i = 0; i < frames.Length; i++) s._pieces.Add((Links[i], frames[i]));
                    s.Lamp = !known ? Off : Has("state") ? OfArm((int)At("state")) : Green;   // (recordings before 0.16 say no state)
                    break;
                }

                case CellParts.GripperId:
                {
                    double one = At("finger"), two = Has("finger2") ? At("finger2") : one;
                    Moved(Fingers[0], 0, one, 0);
                    Moved(Fingers[1], 0, -two, 0);
                    break;
                }

                case CellParts.VacuumId:
                    Moved(Cup, 0, 0, At("cup"));
                    break;
                case CellParts.ConveyorId:
                    Moved(Belt, At("travel") % BeltPitch, 0, 0);
                    s.Lamp = !Has("run") ? Off : On("sensor") ? Amber : DimGreen;
                    break;
                case CellParts.CylinderId:
                    Moved(Rod, At("x"), 0, 0);
                    s.Lamp = On("coil") ? Amber : Off;
                    break;
                case CellParts.RotaryId:
                    s._pieces.Add((Table, Transform3.Rotation(Vec3.UnitZ, At("angle") * Math.PI / 180)));
                    s.Lamp = On("coil") ? Amber : Off;
                    break;
                case CellParts.HydraulicCylinderId:
                    Moved(Rod, At("x"), 0, 0);
                    s.Lamp = Math.Abs(At("spool")) > 0.5 ? Amber : Off;
                    break;
                case CellParts.CurtainId:
                    s.Lamp = !Has("blocked") ? Off : On("blocked") ? Red : Green;
                    break;
                case CellParts.PlcId:
                    s.Lamp = !Has("run") ? Off : On("run") ? Green : Red;
                    break;
                case CellParts.PhotoId:
                    s.Lamp = On("out") ? Amber : Off;
                    break;
                case CellParts.HydraulicUnitId:
                    s.Lamp = (Has("run") ? On("run") : Has("p")) ? Green : Off;   // (dark once its motor protection has opened)
                    break;
                case CellParts.CompressorId:
                    s.Lamp = On("run") ? Green : Off;
                    break;
                case CellParts.ModbusIoId:
                    s.Lamp = On("run") ? Green : Off;
                    break;
                case CellParts.EstopId:
                    s.Lamp = On("pressed") ? Red : Off;
                    break;
                case CellParts.DoorSwitchId:
                    s.Lamp = On("pressed") ? Green : Off;   // the door's tongue is in
                    break;
                case CellParts.SafetyRelayId:
                    s.Lamp = !Has("state") ? Off : (SafetyRelayState)(int)At("state") switch { SafetyRelayState.On => Green, SafetyRelayState.Ready => Amber, SafetyRelayState.Fault => Red, _ => Off };
                    break;
            }

            return s;
        }

        private static (byte R, byte G, byte B) OfArm(int state) => (ArmState)state switch
        {
            ArmState.Running or ArmState.Moving => Green,
            ArmState.Paused => Amber,
            ArmState.SafetyStop or ArmState.Fault => Red,
            _ => Blue
        };

        /// <summary>A machine channel's value now, NaN for one the running world has not got (<see cref="MachineQuantities"/> records the same).</summary>
        private static double Now(WorldPhysics ph, WorldObject o, string key)
        {
            static double B(bool? b) => b is { } x ? x ? 1 : 0 : double.NaN;
            string id = o.Id;
            return (o.PartId, key) switch
            {
                (CellParts.GripperId, "finger") => ph.ToolOf(id)?.FingerTravel is { Length: > 0 } f ? f[0] : double.NaN,
                (CellParts.GripperId, "finger2") => ph.ToolOf(id)?.FingerTravel is { Length: > 1 } f ? f[1] : double.NaN,
                (CellParts.VacuumId, "cup") => ph.ToolOf(id)?.CupTravel ?? double.NaN,
                (CellParts.ConveyorId, "travel") => ph.ConveyorOf(id)?.Travel ?? double.NaN,
                (CellParts.ConveyorId, "run") => B(ph.ConveyorOf(id)?.Running),
                (CellParts.ConveyorId, "sensor") => B(ph.ConveyorOf(id)?.SensorOn),
                (CellParts.CylinderId, "x") => ph.CylinderOf(id)?.Position ?? double.NaN,
                (CellParts.CylinderId, "coil") or (CellParts.RotaryId, "coil") => B(ph.CylinderOf(id)?.Energised),
                (CellParts.RotaryId, "angle") => ph.CylinderOf(id) is { } turned ? turned.TableAngle * 180 / Math.PI : double.NaN,
                (CellParts.HydraulicCylinderId, "x") => ph.HydraulicCylinderOf(id)?.Position ?? double.NaN,
                (CellParts.HydraulicCylinderId, "spool") => ph.HydraulicCylinderOf(id)?.Spool ?? double.NaN,
                (CellParts.CurtainId, "blocked") => B(ph.CurtainOf(id)?.Blocked),
                (CellParts.PlcId, "run") => B(ph.PlcOf(id)?.Running),
                (CellParts.PhotoId, "out") => B(ph.PhotoOf(id)?.Output),
                (CellParts.HydraulicUnitId, "run") => B(ph.HydraulicUnitOf(id)?.Running),
                (CellParts.HydraulicUnitId, "p") => ph.HydraulicUnitOf(id)?.Pressure ?? double.NaN,
                (CellParts.CompressorId, "run") => B(ph.CompressorOf(id)?.Running),
                (CellParts.ModbusIoId, "run") => B(ph.ModbusDevices.Any(d => d.Object.Id == id)),
                (CellParts.DoorSwitchId, "pressed") => B(ph.LimitOf(id)?.Pressed),
                (CellParts.EstopId, "pressed") => B(ph.EmergencyStopPressed(o)),
                (CellParts.SafetyRelayId, "state") => ph.SafetyRelayOf(o) is { } relay ? (int)relay.State : double.NaN,
                _ => double.NaN
            };
        }
    }

    /// <summary>
    /// [hucre-model] What a cell shows beside its machines: the cartons its feeders brought in and the light of its curtains and
    /// photoelectric sensors, in the running world or at a recording's moment.
    /// </summary>
    public static class CellScene
    {
        public readonly struct Carton
        {
            public Carton(string id, Vec3 size, Transform3 at) => (Id, Size, At) = (id, size, at);

            public string Id { get; }

            public Vec3 Size { get; }

            public Transform3 At { get; }
        }

        /// <summary>A line of light: where it comes from, where it ends, whether something cuts it (or a sensor sees something), its half width, the spot it makes there.</summary>
        public readonly struct Beam : IEquatable<Beam>
        {
            public Beam(Vec3 from, Vec3 to, bool lit, double radius, double spot) => (From, To, Lit, Radius, Spot) = (from, to, lit, radius, spot);

            public Vec3 From { get; }

            public Vec3 To { get; }

            public bool Lit { get; }

            public double Radius { get; }

            public double Spot { get; }

            public bool Equals(Beam other) => From.Equals(other.From) && To.Equals(other.To) && Lit == other.Lit && Radius == other.Radius && Spot == other.Spot;

            public override bool Equals(object? obj) => obj is Beam b && Equals(b);

            public override int GetHashCode() => (From, To, Lit).GetHashCode();
        }

        /// <summary>A beam's light while something cuts it, and while it goes through.</summary>
        public static readonly (byte R, byte G, byte B) LitBeam = (0xFF, 0x3B, 0x30), DimBeam = (0x7A, 0x1E, 0x1E);

        /// <param name="beams">Null when the picture is a camera's: the light is infrared, or nothing in the air shows it.</param>
        public static void Take(WorldPhysics physics, ICollection<Carton> cartons, ICollection<Beam>? beams)
        {
            foreach (var sp in physics.SpawnedParts) cartons.Add(new Carton(sp.Id, sp.Size, new Transform3(sp.Body.Position, sp.Body.Orientation)));
            if (beams == null) return;
            foreach (var lc in physics.Curtains)
                foreach (var (from, to, cut) in lc.Beams) beams.Add(OfCurtain(from, to, cut));
            foreach (var ph in physics.PhotoSensors)
            {
                var (from, to, hit) = ph.Beam;
                beams.Add(OfSensor(from, to, ph.Present, hit));
            }
        }

        /// <summary>As recorded: <paramref name="value"/> gives a channel ("spawn/…", "machine/…"), NaN for one that has no value then; <paramref name="poseOf"/> where an object stood.</summary>
        public static void Take(IEnumerable<WorldObject> objects, IEnumerable<string> spawned, Func<string, double> value, Func<string, Transform3?> poseOf, ICollection<Carton> cartons, ICollection<Beam>? beams)
        {
            foreach (string id in spawned)
            {
                double V(string key) => value("spawn/" + id + "/" + key);
                if (!double.IsFinite(V("px"))) continue;   // not there yet, or already taken away
                cartons.Add(new Carton(id, new Vec3(V("sx"), V("sy"), V("sz")), new Transform3(new Vec3(V("px"), V("py"), V("pz")), new Quat(V("qw"), V("qx"), V("qy"), V("qz")).Normalized())));
            }

            if (beams == null) return;
            foreach (var o in objects)
            {
                if (o.PartId is not (CellParts.CurtainId or CellParts.PhotoId) || poseOf(o.Id) is not { } at) continue;
                double V(string key) => value("machine/" + o.Id + "/" + key);
                if (o.PartId == CellParts.CurtainId)
                {
                    if (!double.IsFinite(V("b1"))) continue;   // a recording from before the beams were kept
                    int k = 0;
                    foreach (var (a, b) in WorldPhysics.CurtainBeams(o))
                    {
                        double reach = V("b" + ++k);
                        if (!double.IsFinite(reach)) reach = 1;
                        beams.Add(OfCurtain(at.Apply(a), at.Apply(a + (b - a) * reach), reach < 0.999));
                    }
                }
                else if (V("dist") is var distance && double.IsFinite(distance))
                {
                    var line = WorldPhysics.PhotoBeam(o);
                    beams.Add(OfSensor(at.Apply(line.From), at.Apply(line.From + line.Dir * (distance > 0 ? distance : line.Range)), V("seen") > 0.5, distance > 0));
                }
            }
        }

        private static Beam OfCurtain(Vec3 from, Vec3 to, bool cut) => new Beam(from, to, cut, cut ? 0.0018 : 0.0008, cut ? 0.006 : 0);

        private static Beam OfSensor(Vec3 from, Vec3 to, bool present, bool hit) => new Beam(from, to, present, present ? 0.0015 : 0.0007, hit ? 0.004 : 0);
    }

    public sealed partial class WorldPhysics
    {
        /// <summary>[hucre-model] The bodies of a machine's moving pieces, by the names <see cref="CellState"/> places them by.</summary>
        internal IEnumerable<(string Piece, SceneBody Body)> MachinePieces(string objectId)
        {
            if (ArmOf(objectId) is { } arm)
                for (int i = 0; i < arm.Links.Count; i++) yield return (CellState.Link(i + 1), arm.Links[i]);
            if (ToolOf(objectId) is { } tool)
            {
                for (int i = 0; i < tool.Fingers.Count; i++) yield return (CellState.Finger(i), tool.Fingers[i]);
                if (tool.Cup != null) yield return (CellState.Cup, tool.Cup);
            }

            if (CylinderOf(objectId) is { } air)
            {
                yield return (air.Rotary ? CellState.Table : CellState.Rod, air.Rod);
                if (Scene.FindBody(objectId + ":plate") is { } plate) yield return (CellState.Rod, plate);
            }

            if (HydraulicCylinderOf(objectId) is { } oil) yield return (CellState.Rod, oil.Rod);
        }

        /// <summary>[hucre-model] Whether an emergency stop is pressed (its contacts forced open); null in a world without its circuit.</summary>
        public bool? EmergencyStopPressed(WorldObject o) =>
            _circuit?.ComponentRef(o.Id) is { } r && _circuit.Compiled.DevicesOf(r).OfType<Switch>().FirstOrDefault() is { } contact ? !contact.Closed : null;

        /// <summary>[hucre-model] A safety relay in the world's circuit, or null.</summary>
        public SafetyRelay? SafetyRelayOf(WorldObject o) => _circuit?.ComponentRef(o.Id) is { } r ? _circuit.Compiled.DevicesOf(r).OfType<SafetyRelay>().FirstOrDefault() : null;
    }
}
