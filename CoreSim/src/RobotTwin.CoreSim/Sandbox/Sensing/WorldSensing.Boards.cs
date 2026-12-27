using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [kart-algilayici] The sensors on the design boards. Each is a part like one standing on its own, but its place is its footprint's on the
    /// board: it moves with the board, turned as it lies on it, and the board does not stand in its own sensor's way. A light sensor, a Hall sensor,
    /// a motion sensor, a microphone, an obstacle or a reflectance module on a board kept the value its drawing gave it; an IMU told the board's axes
    /// though it was mounted crosswise or underneath.
    /// </summary>
    public sealed partial class WorldSensing
    {
        /// <summary>Where a part stands on its board, in the board's frame (m), and its own body's box in its own.</summary>
        private sealed class Seat
        {
            public WorldObject Board = null!;
            public string Part = string.Empty;
            public Vec3 At, Min, Max;
            public Quat Turn = Quat.Identity;
        }

        /// <summary>A part's place on its board, by the name of the object that stands for it ("O1/U3").</summary>
        private readonly Dictionary<string, Seat> _seats = new Dictionary<string, Seat>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, WorldObject> _seated = new Dictionary<string, WorldObject>(StringComparer.OrdinalIgnoreCase);

        private Seat? SeatOf(WorldObject o) => _seats.Count > 0 && _seats.TryGetValue(o.Id, out var s) ? s : null;

        /// <summary>The object whose body a part is of: its board, or itself.</summary>
        private WorldObject Carrier(WorldObject o) => SeatOf(o)?.Board ?? o;

        /// <summary>What stands for a sensing part of a board ("O1/U3"); null: the board has none of that name, or it has no place on it.</summary>
        internal WorldObject? Seated(string fullRef) => _seated.TryGetValue(fullRef, out var o) ? o : null;

        /// <summary>The sensing parts of the boards, each with the board it is on.</summary>
        internal IEnumerable<(WorldObject Part, WorldObject Board)> OnBoards => _seats.Select(s => (_seated[s.Key], s.Value.Board));

        /// <summary>What it tells of depends on where it is.</summary>
        private static bool Feels(PartDefinition def, IReadOnlyDictionary<string, string> p, IReadOnlyList<AnalogDevice> devices) =>
            RidesAlong(def.Id) || Sounds(devices) || devices.Any(d => d is Photoresistor or UltrasonicSensor)
            || def.Id == "sensor-module" && p.TryGetValue("quantity", out var q) && q is "motion" or "sound" or "magnetic" or "obstacle" or "reflectance" or "moisture";

        /// <summary>It measures its board's motion, field, height or place on the Earth: beside the board on a header it does so all the same.</summary>
        private static bool RidesAlong(string partId) => partId is "mpu6050" or SensingParts.CompassId or SensingParts.GpsId || FeltModules.TypeOf(partId) != null;

        /// <summary>It makes a noise: on wires from the board it is heard from about where the board is.</summary>
        private static bool Sounds(IReadOnlyList<AnalogDevice> devices) => devices.Any(d => d is Buzzer or DcMotor or StepperMotor or Fan);

        /// <summary>It looks from where it stands; plugged into a header the board's drawing does not say where that is.</summary>
        internal static bool LooksFromApart(string partId) => partId is SensingParts.LidarId or SensingParts.CameraId || SensingParts.IsLineSensor(partId);

        private void BindBoards(WorldCircuit circuit, int seed)
        {
            if (_physics == null) return;
            var library = PartLibrary.Default;
            foreach (var o in _world.Objects)
            {
                if (o.Kind != WorldObjectKind.Board || _world.FindDesign(o.DesignId)?.Package.Schematic is not { } drawn) continue;
                var design = Variants.Active(drawn);   // [varyant-her-yerde]
                Pcb.BoardDocument? board = null;
                foreach (var part in design.Parts)
                {
                    if (library.Find(part.PartId) is not { } def) continue;
                    var p = design.ResolveParameters(library, part);
                    var devices = circuit.DevicesOf(o.Id, part.RefDes);
                    if (!Feels(def, p, devices)) continue;
                    board ??= PinPlaces.BoardOf(drawn, library);
                    if (board?.Components.FirstOrDefault(c => c.RefDes == part.RefDes) is not { } on || Pcb.FootprintLibrary.Get(on.FootprintId) is not { } footprint) continue;
                    string r = WorldCircuit.Prefix(o.Id) + part.RefDes;
                    var stand = new WorldObject
                    {
                        Id = r, Name = o.Name + " " + part.RefDes, Kind = WorldObjectKind.Component, PartId = part.PartId, PresetId = part.PresetId, Parameters = new Dictionary<string, string>(p)
                    };
                    var body = new Automation.ApproximateGeometry(new WorldDocument(), library).GeometryOf(stand);
                    // what only plugs into a header of the board (a LiDAR, a camera) stands somewhere beside it: the drawing does not say where
                    var seen = Models3D.PartModels.OnBoard(footprint, def, p, on.Value, on.RefDes).Bounds;
                    var apart = new Vec3(seen.X + seen.SizeX / 2, seen.Y + seen.SizeY / 2, seen.Z + seen.SizeZ / 2) - (body.Min + body.Max) * 500;
                    bool beside = seen.IsEmpty || apart.Length > 3;
                    if (beside && !RidesAlong(def.Id) && !Sounds(devices)) continue;
                    // (to the micrometre and the microradian: the last bit of a model's sines is not the same on every processor)
                    var place = Models3D.PartModels.Placement(on, board.Width, board.Height, PinPlaces.BoardThickness);
                    Vec3 In(double x, double y, double z)
                    {
                        var at = place.Transform(new Models3D.Shapes.Point3D(x, y, z));
                        return new Vec3(Math.Round(at.X * 1e3) * 1e-6, Math.Round(at.Y * 1e3) * 1e-6, Math.Round(at.Z * 1e3) * 1e-6);
                    }

                    var origin = In(0, 0, 0);
                    var along = In(1000, 0, 0) - origin;
                    var turn = Quat.FromYaw(Math.Round(Math.Atan2(along.Y, along.X), 6));
                    if (on.Side == Pcb.CopperLayer.Bottom) turn *= Quat.FromAxisAngle(Vec3.UnitX, Math.PI);
                    _seats[r] = beside ? new Seat { Board = o, Part = part.RefDes }   // (the board's own axes, from its middle)
                        : new Seat { Board = o, Part = part.RefDes, At = origin, Turn = turn.Normalized(), Min = body.Min, Max = body.Max };
                    _seated[r] = stand;
                    if (_assembly.TryGetValue(o.Id, out int group)) _assembly[r] = group;
                    var own = new Dictionary<string, string>(p, StringComparer.OrdinalIgnoreCase);
                    if (def.Id == SensingParts.GpsId) BindGps(stand, r, own, seed++);
                    if (body.SensorOrigin is { } eye && devices.OfType<UltrasonicSensor>().FirstOrDefault() is { } sonar)
                        _physics.AddRanger(r, o.Id, part.RefDes, sonar, origin + turn.Rotate(eye), turn.Rotate(body.SensorAxis.Normalized()));
                    BindAmbient(stand, r, own, devices);
                }
            }
        }

        /// <summary>A part's corners, from the middle of its box along each of its own axes (m), in the world.</summary>
        private (Vec3 Centre, Vec3 X, Vec3 Y, Vec3 Z) BoxOf(WorldObject o, Seat s)
        {
            var (at, q) = PoseOf(o);
            var half = (s.Max - s.Min) * 0.5;
            return (at + q.Rotate((s.Min + s.Max) * 0.5), q.Rotate(Vec3.UnitX * half.X), q.Rotate(Vec3.UnitY * half.Y), q.Rotate(Vec3.UnitZ * half.Z));
        }
    }
}
